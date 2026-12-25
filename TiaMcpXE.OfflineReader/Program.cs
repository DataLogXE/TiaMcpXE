// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenPEData;
using OpenPEData.Projects.Step7;
using OpenPEData.Projects.Tia;
using OpenPEData.Online;
using OpenPEData.Online.S7CommPlus;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// One process per call: reads one request (JSON, UTF-8) from stdin until end of file, runs one read operation with
/// OpenPEData and writes one response (JSON, UTF-8) to stdout. The process never outlives its parent: it ends when
/// stdin closes without a request, when the parent process ends, and when its time limit is over; the parent
/// additionally keeps it in a Windows Job Object with JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE.
/// </summary>
internal static class Program
{
    /// <summary>The response is on stdout (<c>ok</c> true).</summary>
    internal const int ExitOk = 0;

    /// <summary>The operation failed; the response on stdout holds <c>error</c>.</summary>
    internal const int ExitOperationFailed = 1;

    /// <summary>No request or an unreadable one (stdin closed early, e.g. the parent ended before it wrote).</summary>
    internal const int ExitBadRequest = 2;

    /// <summary>The parent process ended while the operation ran.</summary>
    internal const int ExitParentEnded = 3;

    /// <summary>The time limit of the request passed (the parent normally ends the process before).</summary>
    internal const int ExitTimeLimit = 4;

    /// <summary>The process stays this long after the time limit of the request, so the parent reports the timeout itself.</summary>
    private static readonly TimeSpan TimeLimitGrace = TimeSpan.FromSeconds(10);

    private static readonly JsonWriterOptions WriterOptions = new JsonWriterOptions
    {
        Indented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Argument of the serve mode: many requests, projects stay open between them (<see cref="ProjectCache"/>).</summary>
    internal const string ServeArgument = "--serve";

    private static int Main(string[] args)
    {
        // A fault ends the process at once with an exit code; no Windows error dialog may keep it alive.
        SetErrorMode(SemFailCriticalErrors | SemNoGpFaultErrorBox);
        if (args.Length > 0 && string.Equals(args[0], ServeArgument, StringComparison.Ordinal))
        {
            return Serve(args);
        }

        ReaderRequest request;
        try
        {
            request = ReaderRequest.Parse(ReadStandardInput());
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException || ex is IOException)
        {
            Console.Error.WriteLine("No valid request on stdin: " + ex.Message);
            return ExitBadRequest;
        }

        StartParentWatch(request.ParentProcessId);
        using var timeLimit = new CancellationTokenSource(request.Timeout);
        using var hardLimit = new Timer(
            _ => Environment.Exit(ExitTimeLimit),
            null,
            request.Timeout + TimeLimitGrace,
            Timeout.InfiniteTimeSpan);

        JsonObject response;
        int exitCode;
        try
        {
            response = new JsonObject { ["ok"] = true };
            ReaderOperations.Run(request, response, timeLimit.Token);
            response["cached"] = false;
            exitCode = ExitOk;
        }
        catch (Exception ex) when (ex is not SelfTestCrashException)
        {
            response = new JsonObject { ["ok"] = false, ["error"] = DescribeError(ex, timeLimit.IsCancellationRequested) };
            exitCode = ExitOperationFailed;
        }

        try
        {
            WriteResponse(response);
        }
        catch (IOException ex)
        {
            // The parent closed the pipe (it gave up the call); there is nobody to report to.
            Console.Error.WriteLine("The response could not be written: " + ex.Message);
            return ExitParentEnded;
        }

        return exitCode;
    }

    /// <summary>
    /// Serve mode: requests and responses as frames (4-byte little-endian length, then UTF-8 JSON) on stdin and stdout,
    /// one after the other, until stdin ends. The parent ends the process when a call takes too long or the process was
    /// idle for a while; it also keeps it in a Job Object, and the process ends itself when the parent ends.
    /// </summary>
    private static int Serve(string[] args)
    {
        if (args.Length >= 3 && args[1] == "--parent" && int.TryParse(args[2], out var parent))
        {
            StartParentWatch(parent);
        }

        ProjectCache.Enabled = true;
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        try
        {
            while (true)
            {
                var frame = ReadFrame(stdin);
                if (frame == null)
                {
                    return ExitOk;
                }

                JsonObject response;
                try
                {
                    var request = ReaderRequest.Parse(new UTF8Encoding(false).GetString(frame));
                    using var timeLimit = new CancellationTokenSource(request.Timeout);
                    ProjectCache.ResetCallState();
                    try
                    {
                        response = new JsonObject { ["ok"] = true };
                        ReaderOperations.Run(request, response, timeLimit.Token);
                        response["cached"] = ProjectCache.LastCached ?? false;
                    }
                    catch (Exception ex) when (ex is not SelfTestCrashException)
                    {
                        response = new JsonObject { ["ok"] = false, ["error"] = DescribeError(ex, timeLimit.IsCancellationRequested) };
                        if (ex is OutOfMemoryException || ex is CorruptProjectException)
                        {
                            ProjectCache.Clear();
                            GC.Collect();
                        }
                    }
                }
                catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException)
                {
                    response = new JsonObject
                    {
                        ["ok"] = false,
                        ["error"] = new JsonObject { ["code"] = "INVALID_ARGUMENT", ["message"] = "No valid request: " + ex.Message, ["exception"] = ex.GetType().Name }
                    };
                }

                WriteFrame(stdout, response);
            }
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine("The parent closed the pipe: " + ex.Message);
            return ExitParentEnded;
        }
        finally
        {
            ProjectCache.Clear();
        }
    }

    /// <summary>One frame from the stream; null at the end of the stream before a frame starts.</summary>
    private static byte[]? ReadFrame(Stream stream)
    {
        var header = new byte[4];
        if (!ReadExactly(stream, header, allowEnd: true))
        {
            return null;
        }

        var length = BitConverter.ToInt32(header, 0);
        if (length <= 0 || length > 64 * 1024 * 1024)
        {
            throw new IOException("Invalid frame length " + length + ".");
        }

        var payload = new byte[length];
        ReadExactly(stream, payload, allowEnd: false);
        return payload;
    }

    private static bool ReadExactly(Stream stream, byte[] buffer, bool allowEnd)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n <= 0)
            {
                if (read == 0 && allowEnd)
                {
                    return false;
                }

                throw new IOException("The stream ended inside a frame.");
            }

            read += n;
        }

        return true;
    }

    private static void WriteFrame(Stream stream, JsonObject response)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            response.WriteTo(writer);
        }

        stream.Write(BitConverter.GetBytes((int)buffer.Length), 0, 4);
        buffer.Position = 0;
        buffer.CopyTo(stream);
        stream.Flush();
    }

    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoGpFaultErrorBox = 0x0002;

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    private static string ReadStandardInput()
    {
        using var stdin = Console.OpenStandardInput();
        using var reader = new StreamReader(stdin, new UTF8Encoding(false));
        var text = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("stdin closed without a request.");
        }

        return text;
    }

    private static void WriteResponse(JsonObject response)
    {
        using var stdout = Console.OpenStandardOutput();
        using var buffered = new BufferedStream(stdout, 1 << 16);
        using (var writer = new Utf8JsonWriter(buffered, WriterOptions))
        {
            response.WriteTo(writer);
        }

        buffered.Flush();
    }

    /// <summary>
    /// Ends this process when the parent ends. The Job Object of the parent does the same from outside; this watch also
    /// covers a parent that could not create one.
    /// </summary>
    private static void StartParentWatch(int? parentProcessId)
    {
        if (parentProcessId == null)
        {
            return;
        }

        Process parent;
        try
        {
            parent = Process.GetProcessById(parentProcessId.Value);
        }
        catch (ArgumentException)
        {
            Environment.Exit(ExitParentEnded);
            return;
        }

        var watch = new Thread(() =>
        {
            try
            {
                parent.WaitForExit();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                // The parent cannot be watched (no access); the Job Object and the time limit still end this process.
                Console.Error.WriteLine("Parent watch stopped: " + ex.Message);
                return;
            }

            Environment.Exit(ExitParentEnded);
        })
        {
            IsBackground = true,
            Name = "ParentWatch"
        };
        watch.Start();
    }

    private static JsonObject DescribeError(Exception ex, bool timeLimitPassed)
    {
        var error = new JsonObject
        {
            ["code"] = ErrorCode(ex, timeLimitPassed),
            ["message"] = ex.Message,
            ["exception"] = ex.GetType().Name
        };
        if (ex is OpenPEDataException reader && !string.IsNullOrEmpty(reader.Path))
        {
            error["path"] = reader.Path;
        }

        if (ex is UnsupportedVersionException version)
        {
            error["version"] = version.Version.ToString();
            error["supportedVersions"] = new JsonArray(TiaVersion.Supported.Select(v => (JsonNode)v.ToString()).ToArray());
        }

        if (ex.InnerException != null)
        {
            error["inner"] = ex.InnerException.GetType().Name + ": " + ex.InnerException.Message;
        }

        return error;
    }

    private static string ErrorCode(Exception ex, bool timeLimitPassed)
    {
        switch (ex)
        {
            case PlcAccessDeniedException:
                return "PLC_ACCESS_DENIED";
            case PlcOperationNotAllowedException:
                return "PLC_NOT_ALLOWED";
            case PlcOperationNotSupportedException:
                return "PLC_NOT_SUPPORTED";
            case PlcConnectionException when ex.Message.Contains("request is too long", StringComparison.OrdinalIgnoreCase):
                return "PLC_REQUEST_TOO_LONG";
            case PlcConnectionException:
                return "PLC_CONNECTION";
            case ProjectLockedException:
                return "PROJECT_LOCKED";
            case CorruptProjectException:
                return "CORRUPT_PROJECT";
            case UnsupportedVersionException:
                return "UNSUPPORTED_VERSION";
            case UnsupportedFormatException:
                return "UNSUPPORTED_FORMAT";
            case NotAStep7ProjectException:
                return "NOT_A_STEP7_PROJECT";
            case NotATiaProjectException:
                return "NOT_A_TIA_PROJECT";
            case OperationCanceledException when timeLimitPassed:
                return "TIME_LIMIT";
            case OutOfMemoryException:
                return "OUT_OF_MEMORY";
            case ReaderArgumentException:
                return "INVALID_ARGUMENT";
            case ReaderNotFoundException:
                return "NOT_FOUND";
            case UnauthorizedAccessException:
            case IOException:
                return "IO_ERROR";
            default:
                return "INTERNAL";
        }
    }
}

/// <summary>An argument of the request has an invalid value.</summary>
internal sealed class ReaderArgumentException : Exception
{
    public ReaderArgumentException(string message)
        : base(message)
    {
    }
}

/// <summary>The project has no object with the requested name.</summary>
internal sealed class ReaderNotFoundException : Exception
{
    public ReaderNotFoundException(string message)
        : base(message)
    {
    }
}

/// <summary>The request of the parent: operation, path, string arguments, parent process id and time limit.</summary>
internal sealed class ReaderRequest
{
    private readonly Dictionary<string, string> _arguments;

    private ReaderRequest(string operation, string path, Dictionary<string, string> arguments, int? parentProcessId, TimeSpan timeout)
    {
        Operation = operation;
        Path = path;
        _arguments = arguments;
        ParentProcessId = parentProcessId;
        Timeout = timeout;
    }

    public string Operation { get; }

    public string Path { get; }

    public int? ParentProcessId { get; }

    public TimeSpan Timeout { get; }

    public static ReaderRequest Parse(string json)
    {
        if (!(JsonNode.Parse(json) is JsonObject root))
        {
            throw new InvalidOperationException("The request is no JSON object.");
        }

        var operation = (string?)root["operation"];
        if (string.IsNullOrWhiteSpace(operation))
        {
            throw new InvalidOperationException("The request has no operation.");
        }

        var arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root["arguments"] is JsonObject given)
        {
            foreach (var pair in given)
            {
                if (pair.Value != null)
                {
                    arguments[pair.Key] = pair.Value.GetValueKind() == JsonValueKind.String
                        ? pair.Value.GetValue<string>()
                        : pair.Value.ToJsonString();
                }
            }
        }

        var timeoutMs = (long?)root["timeoutMs"] ?? 60000;
        if (timeoutMs < 1 || timeoutMs > 24L * 60 * 60 * 1000)
        {
            throw new InvalidOperationException("timeoutMs is out of range.");
        }

        return new ReaderRequest(
            operation.Trim(),
            (string?)root["path"] ?? string.Empty,
            arguments,
            (int?)root["parentProcessId"],
            TimeSpan.FromMilliseconds(timeoutMs));
    }

    public string? Text(string key)
    {
        return _arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    /// <summary>The argument as it was sent, without trimming (a password may start or end with a blank); null when empty.</summary>
    public string? Raw(string key)
    {
        return _arguments.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) ? value : null;
    }

    public bool Flag(string key, bool defaultValue = false)
    {
        var text = Text(key);
        if (text == null)
        {
            return defaultValue;
        }

        if (bool.TryParse(text, out var value))
        {
            return value;
        }

        throw new ReaderArgumentException("Argument " + key + " must be true or false, not '" + text + "'.");
    }

    public long? Number(string key)
    {
        var text = Text(key);
        if (text == null)
        {
            return null;
        }

        if (long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        throw new ReaderArgumentException("Argument " + key + " must be an integer, not '" + text + "'.");
    }

    public long Number(string key, long defaultValue, long min, long max)
    {
        var value = Number(key) ?? defaultValue;
        if (value < min || value > max)
        {
            throw new ReaderArgumentException("Argument " + key + " must be " + min + " to " + max + ", not " + value + ".");
        }

        return value;
    }}
