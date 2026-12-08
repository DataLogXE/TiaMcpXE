// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenPEData;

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

    private static int Main()
    {
        // A fault ends the process at once with an exit code; no Windows error dialog may keep it alive.
        SetErrorMode(SemFailCriticalErrors | SemNoGpFaultErrorBox);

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
            case ProjectLockedException:
                return "PROJECT_LOCKED";
            case CorruptProjectException:
                return "CORRUPT_PROJECT";
            case UnsupportedVersionException:
                return "UNSUPPORTED_VERSION";
            case UnsupportedFormatException:
                return "UNSUPPORTED_FORMAT";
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
