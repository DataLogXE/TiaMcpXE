// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>The answer of one OfflineReader call: <c>file</c>, <c>readState</c> and <c>data</c> of the response.</summary>
    public sealed class OfflineReaderResponse
    {
        /// <summary>What the path is (path, kind, version, isArchive, warnings).</summary>
        public JsonElement File { get; set; }

        /// <summary>Which saved state was read; JSON null when the project was not loaded (probe).</summary>
        public JsonElement ReadState { get; set; }

        /// <summary>Result of the operation; JSON null when the operation has none (readState).</summary>
        public JsonElement Data { get; set; }

        public long ElapsedMs { get; set; }

        public long PeakMemoryBytes { get; set; }

        public int ProcessId { get; set; }

        /// <summary>True when the reader had the unchanged project open from an earlier call (serve mode).</summary>
        public bool Cached { get; set; }
    }

    /// <summary>
    /// Calls TiaMcpXE.OfflineReader.exe (net10.0, reads TIA project files with the NuGet package OpenPEData): one process
    /// per call through <see cref="OfflineReaderProcessHost"/>, request and response as JSON. Faults of the process and
    /// errors of the reader become <see cref="TiaMcpException"/> with errorCode, message and hint.
    /// </summary>
    public sealed class OfflineReaderClient : IDisposable
    {
        public const string ExecutableFileName = "TiaMcpXE.OfflineReader.exe";

        /// <summary>Folder of the reader next to the host executable (its own folder: it brings its own .NET runtime).</summary>
        public const string ExecutableFolderName = "OfflineReader";

        /// <summary>Optional full path of the reader executable (development and tests).</summary>
        public const string ExecutablePathVariable = "TIAMCPXE_OFFLINE_READER_EXE";

        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(OfflineReaderRunOptions.DefaultTimeoutMs);
        public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(10);

        /// <summary>The JSON of a project nests deeper than the default of 64 (screen items, structured members).</summary>
        private const int MaxJsonDepth = 512;

        /// <summary>0 turns the warm reader processes off: every call starts its own process.</summary>
        public const string CacheVariable = "TIAMCPXE_OFFLINE_READER_CACHE";

        /// <summary>Operations that load nothing or test the process: always a process of their own.</summary>
        private static readonly HashSet<string> OneCallOperations = new HashSet<string>(StringComparer.Ordinal) { "probe", "selfTest" };

        private readonly string _executablePath;
        private readonly bool _ownsHost;
        private readonly OfflineReaderWarmPool _warm = new OfflineReaderWarmPool();

        public OfflineReaderClient(string executablePath = null, OfflineReaderProcessHost host = null)
        {
            _executablePath = executablePath;
            _ownsHost = host == null;
            Host = host ?? new OfflineReaderProcessHost();
        }

        public OfflineReaderProcessHost Host { get; }

        /// <summary>Keeps projects open between calls (serve-mode processes); default on unless <see cref="CacheVariable"/> is 0.</summary>
        public bool KeepProjectsOpen { get; set; } = System.Environment.GetEnvironmentVariable(CacheVariable) != "0";

        /// <summary>Serve-mode processes that run (tests, status).</summary>
        public int WarmProcessCount => _warm.Count;

        private long? _memoryLimitBytes;

        /// <summary>
        /// Memory limit of each reader process. Unless set (tests), <see cref="OfflineReaderMemorySettings.Resolve()"/>
        /// on every call: environment variable, else three quarters of the installed memory (4 to 16 GB).
        /// </summary>
        public long MemoryLimitBytes
        {
            get => _memoryLimitBytes ?? OfflineReaderMemorySettings.Resolve().Bytes;
            set => _memoryLimitBytes = value;
        }

        private OfflineReaderMemoryLimit CurrentMemoryLimit()
        {
            return _memoryLimitBytes.HasValue
                ? new OfflineReaderMemoryLimit((int)(_memoryLimitBytes.Value / (1024 * 1024)), "explicit")
                : OfflineReaderMemorySettings.Resolve();
        }

        /// <summary>Environment variables for the reader process (tests).</summary>
        public IDictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The reader executable: explicit path, <see cref="ExecutablePathVariable"/>, or the folder next to this host.</summary>
        public string ExecutablePath
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_executablePath))
                {
                    return _executablePath;
                }

                var fromEnvironment = System.Environment.GetEnvironmentVariable(ExecutablePathVariable);
                return !string.IsNullOrWhiteSpace(fromEnvironment)
                    ? fromEnvironment.Trim()
                    : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ExecutableFolderName, ExecutableFileName);
            }
        }

        /// <summary>TIA Portal versions the offline reader is tested with (OpenPEData).</summary>
        public static readonly string[] SupportedTiaVersions = { "V19", "V20", "V21" };

        /// <summary>
        /// Whether TiaProjectFile can work: installed (the executable exists), its file version and the supported TIA
        /// versions; for TiaServer(status) and TiaInstance(info), so a missing reader shows before the first call.
        /// </summary>
        public object Describe()
        {
            var executable = ExecutablePath;
            var installed = File.Exists(executable);
            string version = null;
            if (installed)
            {
                try
                {
                    version = System.Diagnostics.FileVersionInfo.GetVersionInfo(executable).FileVersion;
                }
                catch (FileNotFoundException)
                {
                    installed = false;
                }
            }

            var memory = CurrentMemoryLimit();
            return new
            {
                installed,
                version,
                supportedTiaVersions = SupportedTiaVersions,
                memoryLimitMb = memory.Megabytes,
                memoryLimitSource = memory.Source,
                memoryLimitWarning = memory.Warning,
                tool = "TiaProjectFile",
                note = installed
                    ? "TiaProjectFile reads projects and archives without TIA Portal: use it first for reading (kinds, list, get, search)."
                    : "The offline reader is missing (" + executable + "): TiaProjectFile fails with OFFLINE_READER_FAILED. "
                        + "Install TiaMcpXE again; read with the Openness tools meanwhile."
            };
        }

        /// <summary>Runs one read operation in its own process and returns its response.</summary>
        public async Task<OfflineReaderResponse> InvokeAsync(
            string operation,
            string path,
            IDictionary<string, string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            var executable = ExecutablePath;
            if (!File.Exists(executable))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OfflineReaderFailed,
                    "The offline reader is not installed: " + executable + " is missing.",
                    "Install TiaMcpXE again (the setup contains the folder " + ExecutableFolderName + "), or build the solution in a development checkout.");
            }

            var memory = CurrentMemoryLimit();
            var options = new OfflineReaderRunOptions
            {
                ExecutablePath = executable,
                TimeoutMs = (int)Math.Min(Math.Max(1, timeout.TotalMilliseconds), MaxTimeout.TotalMilliseconds),
                MemoryLimitBytes = _memoryLimitBytes ?? memory.Bytes,
                MemoryLimitSource = memory.Source
            };
            foreach (var pair in Environment)
            {
                options.Environment[pair.Key] = pair.Value;
            }

            OfflineReaderRunResult run;
            try
            {
                var request = BuildRequest(operation, path, arguments, options.TimeoutMs);
                run = KeepProjectsOpen && !OneCallOperations.Contains(operation) && !IsOnline(operation) && !IsStep7(operation)
                    ? await _warm.RunAsync(WarmKey(path), options, request, cancellationToken).ConfigureAwait(false)
                    : await Host.RunAsync(options, request, cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception ex)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OfflineReaderFailed,
                    "The offline reader could not be started (" + executable + "): " + ex.Message,
                    "Check that the file is complete and not blocked by security software; install TiaMcpXE again when it stays.",
                    ex);
            }
            catch (ObjectDisposedException)
            {
                throw new TiaMcpException(McpErrorCodes.Cancelled, "The server is stopping; the offline reader was not started.");
            }

            return Interpret(run, operation, options, cancellationToken);
        }

        /// <summary>
        /// Operations of TiaPlcOnline (online.*): one process and one connection per call, never a warm process, so no
        /// session stays open in the CPU and no password stays in memory.
        /// </summary>
        internal static bool IsOnline(string operation)
        {
            return operation != null && operation.StartsWith(TiaPlcOnlineOperations.ReaderPrefix, StringComparison.Ordinal);
        }

        /// <summary>Operations of TiaStep7Project (step7.*): STEP 7 V5 projects open in moments, so no warm process keeps them.</summary>
        internal static bool IsStep7(string operation)
        {
            return operation != null && operation.StartsWith(TiaStep7ProjectOperations.ReaderPrefix, StringComparison.Ordinal);
        }

        /// <summary>The tool that an operation of the reader belongs to.</summary>
        private static string ToolOf(string operation)
        {
            return IsOnline(operation) ? "TiaPlcOnline" : IsStep7(operation) ? "TiaStep7Project" : "TiaProjectFile";
        }

        /// <summary>The operation as the tool names it, without the prefix of the reader.</summary>
        private static string TopicOf(string operation)
        {
            return IsOnline(operation)
                ? operation.Substring(TiaPlcOnlineOperations.ReaderPrefix.Length)
                : IsStep7(operation) ? operation.Substring(TiaStep7ProjectOperations.ReaderPrefix.Length) : operation;
        }

        /// <summary>Tool call text of an operation for hints: TiaPlcOnline(status) or TiaProjectFile(content).</summary>
        private static string CallOf(string operation)
        {
            return ToolOf(operation) + "(" + TopicOf(operation) + ")";
        }

        private static string WarmKey(string path)
        {
            try
            {
                return Path.GetFullPath(path ?? string.Empty).TrimEnd('\\', '/').ToUpperInvariant();
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return (path ?? string.Empty).ToUpperInvariant();
            }
        }

        internal static string BuildRequest(string operation, string path, IDictionary<string, string> arguments, int timeoutMs)
        {
            var request = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["operation"] = operation,
                ["path"] = path ?? string.Empty,
                ["parentProcessId"] = System.Diagnostics.Process.GetCurrentProcess().Id,
                ["timeoutMs"] = timeoutMs,
                ["arguments"] = arguments ?? new Dictionary<string, string>()
            };
            return JsonSerializer.Serialize(request);
        }

        private static OfflineReaderResponse Interpret(OfflineReaderRunResult run, string operation, OfflineReaderRunOptions options, CancellationToken cancellationToken)
        {
            var seconds = (options.TimeoutMs / 1000.0).ToString("0.#", CultureInfo.InvariantCulture);
            if (!run.ProcessEnded)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InternalError,
                    "Windows did not end the offline reader process " + run.ProcessId + " within the wait time.",
                    "TiaServer(diagnosticsPackage) collects the logs; the process ends at the latest with the server.");
            }

            switch (run.Outcome)
            {
                case OfflineReaderOutcome.Cancelled:
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TiaMcpException(McpErrorCodes.Cancelled, "The server is stopping; the offline reader was ended.");
                case OfflineReaderOutcome.TimedOut:
                    throw TimeoutError(operation, seconds);
                case OfflineReaderOutcome.OutputTooLarge:
                    throw new TiaMcpException(
                        McpErrorCodes.OfflineReaderFailed,
                        "The result of " + operation + " is larger than " + (options.MaxOutputBytes / (1024 * 1024)) + " MB; the offline reader was ended.",
                        "Narrow the call: TiaProjectFile(structure) for the overview, TiaProjectFile(content) with device and one of block, tagTable, dataType or screen.");
            }

            JsonElement root;
            if (!TryParseResponse(run.StandardOutput, out root))
            {
                throw ProcessFault(run, operation, options, seconds);
            }

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                return new OfflineReaderResponse
                {
                    File = Property(root, "file"),
                    ReadState = Property(root, "readState"),
                    Data = Property(root, "data"),
                    ElapsedMs = run.ElapsedMs,
                    PeakMemoryBytes = run.PeakMemoryBytes,
                    ProcessId = run.ProcessId,
                    Cached = root.TryGetProperty("cached", out var cached) && cached.ValueKind == JsonValueKind.True
                };
            }

            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                throw ReaderError(error, operation, seconds, run, options);
            }

            throw ProcessFault(run, operation, options, seconds);
        }

        private static bool TryParseResponse(byte[] output, out JsonElement root)
        {
            root = default(JsonElement);
            if (output == null || output.Length == 0)
            {
                return false;
            }

            try
            {
                using (var document = JsonDocument.Parse(new ReadOnlyMemory<byte>(output), new JsonDocumentOptions { MaxDepth = MaxJsonDepth }))
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return false;
                    }

                    root = document.RootElement.Clone();
                    return true;
                }
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static JsonElement Property(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out var value) ? value : default(JsonElement);
        }

        private static TiaMcpException TimeoutError(string operation, string seconds)
        {
            if (IsOnline(operation))
            {
                return new TiaMcpException(
                    McpErrorCodes.OfflineReaderTimeout,
                    CallOf(operation) + " did not finish within " + seconds + " s and was ended; the connection to the CPU was closed.",
                    "Pass a higher timeoutSeconds (max " + (int)MaxTimeout.TotalSeconds + "), or narrow the call: one block, fewer "
                    + "variables, a shorter durationSeconds or fewer samples.");
            }

            if (IsStep7(operation))
            {
                return new TiaMcpException(
                    McpErrorCodes.OfflineReaderTimeout,
                    CallOf(operation) + " did not finish within " + seconds + " s and was ended.",
                    "Pass a higher timeoutSeconds (max " + (int)MaxTimeout.TotalSeconds + "), or narrow the call with program, block or name.");
            }

            return new TiaMcpException(
                McpErrorCodes.OfflineReaderTimeout,
                "The offline reader did not finish " + operation + " within " + seconds + " s and was ended.",
                "Pass a higher timeoutSeconds (max " + (int)MaxTimeout.TotalSeconds + "), or narrow the call: TiaProjectFile(structure) "
                + "is faster than TiaProjectFile(content) without a selector.");
        }

        private static TiaMcpException MemoryError(string operation, OfflineReaderRunResult run, OfflineReaderRunOptions options)
        {
            return new TiaMcpException(
                McpErrorCodes.OfflineReaderMemoryLimit,
                "The offline reader needed more than its memory limit of " + (options.MemoryLimitBytes / (1024 * 1024)) + " MB for "
                + operation + " (peak " + (run.PeakMemoryBytes / (1024 * 1024)) + " MB) and was ended.",
                MemoryHint(),
                details: MemoryDetails(run, options, null));
        }

        /// <summary>How to raise the limit, then how to need less.</summary>
        private static string MemoryHint()
        {
            return "Raise the limit: the user sets the environment variable " + OfflineReaderMemorySettings.Variable + " (MB, for "
                + "example 8192) and restarts TiaMcpXE; details.installedMemoryMb is the memory of this PC. Or narrow the call "
                + "(TiaProjectFile(structure), or TiaProjectFile(content) with a selector).";
        }

        /// <summary>Peak, limit and its source for OFFLINE_READER_MEMORY_LIMIT.</summary>
        internal static object MemoryDetails(OfflineReaderRunResult run, OfflineReaderRunOptions options, JsonElement? readerError)
        {
            return new
            {
                peakMemoryMb = run == null ? (long?)null : run.PeakMemoryBytes / (1024 * 1024),
                memoryLimitMb = options == null ? (long?)null : options.MemoryLimitBytes / (1024 * 1024),
                memoryLimitSource = options?.MemoryLimitSource,
                defaultMemoryLimitMb = OfflineReaderMemorySettings.DefaultMegabytes,
                installedMemoryMb = OfflineReaderMemorySettings.InstalledMemoryMegabytes,
                variable = OfflineReaderMemorySettings.Variable,
                readerCode = readerError.HasValue ? Text(readerError.Value, "code") : null,
                exception = readerError.HasValue ? Text(readerError.Value, "exception") : null,
                inner = readerError.HasValue ? Text(readerError.Value, "inner") : null
            };
        }

        /// <summary>The process ended without a usable response: exit code and the end of stderr go to the details.</summary>
        private static TiaMcpException ProcessFault(OfflineReaderRunResult run, string operation, OfflineReaderRunOptions options, string seconds)
        {
            // Exit code 4: the reader ended itself at its own time limit (the host normally ends it before).
            if (run.ExitCode == 4)
            {
                return TimeoutError(operation, seconds);
            }

            if (options.MemoryLimitBytes > 0 && run.PeakMemoryBytes >= options.MemoryLimitBytes * 0.9)
            {
                return MemoryError(operation, run, options);
            }

            var exitCode = run.ExitCode.HasValue
                ? run.ExitCode.Value + " (0x" + unchecked((uint)run.ExitCode.Value).ToString("X8", CultureInfo.InvariantCulture) + ")"
                : "unknown";
            return new TiaMcpException(
                McpErrorCodes.OfflineReaderFailed,
                "The offline reader ended without a result for " + operation + " (exit code " + exitCode + ").",
                "Repeat the call once" + (IsOnline(operation) || IsStep7(operation) ? string.Empty : "; TiaProjectFile(verify) checks the project files")
                + ". When it stays, send the details with "
                + "TiaServer(diagnosticsPackage).",
                details: new
                {
                    exitCode = run.ExitCode,
                    standardError = string.IsNullOrEmpty(run.StandardError) ? null : run.StandardError,
                    outputBytes = run.StandardOutput?.Length ?? 0,
                    elapsedMs = run.ElapsedMs
                });
        }

        /// <summary>Maps the error the reader reported (OpenPEData exception or argument fault) to a tool error.</summary>
        internal static TiaMcpException ReaderError(
            JsonElement error,
            string operation,
            string seconds,
            OfflineReaderRunResult run = null,
            OfflineReaderRunOptions options = null)
        {
            var code = Text(error, "code");
            var message = Text(error, "message") ?? "The offline reader reported an error.";
            var inner = Text(error, "inner");
            var details = new
            {
                readerCode = code,
                exception = Text(error, "exception"),
                inner,
                path = Text(error, "path"),
                version = Text(error, "version"),
                supportedVersions = error.TryGetProperty("supportedVersions", out var supported) ? (object)supported : null
            };
            var online = IsOnline(operation);
            switch (code)
            {
                case "PLC_CONNECTION":
                    return new TiaMcpException(
                        McpErrorCodes.PlcConnectionFailed,
                        message,
                        PlcConnectionHint(message),
                        details: new { readerCode = code, host = Text(error, "path"), inner });
                case "PLC_ACCESS_DENIED":
                    return new TiaMcpException(
                        McpErrorCodes.PlcAccessDenied,
                        message,
                        "Pass password (the password of an access level) or userName and password (CPU with user management). "
                        + "TiaPlcOnline(status) returns protectionLevel, the access level this connection has.",
                        details: new { readerCode = code, host = Text(error, "path"), inner });
                case "PLC_NOT_ALLOWED":
                    return new TiaMcpException(
                        McpErrorCodes.PlcOperationNotAllowed,
                        message,
                        "This CPU or block is refused on purpose and no argument changes that. TiaPlcOnline(monitorCheck) lists the "
                        + "rules of the CPU and, with block, why a block can or cannot be monitored. Values of a fail-safe CPU are "
                        + "only written in a simulation.",
                        details: new { readerCode = code, host = Text(error, "path"), inner });
                case "PLC_REQUEST_TOO_LONG":
                    // The connection works; an S7-1500 without TLS (older firmware) takes only short requests.
                    return new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        message,
                        "This CPU (older firmware without TLS) takes only short requests; this one was not sent and nothing was changed. "
                        + "writeValues: pass fewer values per call. monitor: the block has too many values for the program status "
                        + "here; monitor a smaller block, or follow single variables with TiaPlcOnline(watch).",
                        details: new { readerCode = code, host = Text(error, "path"), inner });
                case "PLC_NOT_SUPPORTED":
                    return new TiaMcpException(
                        McpErrorCodes.PlcOperationNotAllowed,
                        message,
                        "This CPU does not offer that over protocol s7comm. For an S7-1200 or S7-1500 leave out protocol: only "
                        + "readValues and watch work there over s7comm.",
                        details: new { readerCode = code, host = Text(error, "path"), inner });
                case "PROJECT_LOCKED":
                    return new TiaMcpException(
                        McpErrorCodes.ProjectFileLocked,
                        message,
                        "Another program holds a file of the project. Repeat the call; when TIA Portal is saving the project, wait "
                        + "until the save ends. TiaInstance(list) shows which instance has the project open.",
                        details: details);
                case "CORRUPT_PROJECT":
                    return new TiaMcpException(
                        McpErrorCodes.ProjectFileCorrupt,
                        message,
                        "The project files cannot be read as a whole. TiaProjectFile(verify) names the damaged part; open the "
                        + "project in TIA Portal or use a backup or archive.",
                        details: details);
                case "UNSUPPORTED_VERSION":
                case "UNSUPPORTED_FORMAT":
                    return new TiaMcpException(
                        McpErrorCodes.ProjectFileVersionUnsupported,
                        message,
                        "The offline reader is tested with the versions in details.supportedVersions. Pass allowUnknownVersion true "
                        + "to read the project anyway (the result can be incomplete), or open it in TIA Portal.",
                        details: details);
                case "NOT_A_TIA_PROJECT":
                    return new TiaMcpException(
                        McpErrorCodes.NotATiaProject,
                        message,
                        "Pass a project folder, its .apNN file, a multiuser session (.amcNN/.alsNN), a .zapNN archive, a library folder, its .alNN file or a .zalNN "
                        + "archive. TiaProjectFile(probe) tells what a path is. A STEP 7 V5 project (.s7p, .s7l) is read with TiaStep7Project.",
                        details: details);
                case "NOT_A_STEP7_PROJECT":
                    return new TiaMcpException(
                        McpErrorCodes.NotAStep7Project,
                        message,
                        "Pass the folder of a STEP 7 V5 project or library, its .s7p or .s7l file or a .zip archive of it. A TIA Portal "
                        + "project (.apNN, .zapNN) is read with TiaProjectFile.",
                        details: details);
                case "TIME_LIMIT":
                    return TimeoutError(operation, seconds);
                case "OUT_OF_MEMORY":
                    return new TiaMcpException(
                        McpErrorCodes.OfflineReaderMemoryLimit,
                        "The offline reader ran out of memory for " + operation
                        + (options == null ? string.Empty : " (limit " + (options.MemoryLimitBytes / (1024 * 1024)) + " MB"
                            + (run == null ? string.Empty : ", peak " + (run.PeakMemoryBytes / (1024 * 1024)) + " MB") + ")")
                        + ": " + message,
                        MemoryHint(),
                        details: MemoryDetails(run, options, error));
                case "INVALID_ARGUMENT":
                    return new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        message,
                        "Call " + ToolOf(operation) + " with operation help and topic=" + TopicOf(operation) + " for the arguments.");
                case "NOT_FOUND":
                    return new TiaMcpException(
                        McpErrorCodes.NotFound,
                        message,
                        online
                            ? "TiaPlcOnline(blocks) lists the blocks in the CPU, TiaPlcOnline(tags) the PLC tags and TiaPlcOnline(dbValues) the variables of a data block."
                            : IsStep7(operation)
                                ? "TiaStep7Project(overview) lists the S7 programs and stations, TiaStep7Project(blocks) the blocks, TiaStep7Project(symbols) the symbols."
                            : "TiaProjectFile(structure) lists the devices, blocks, tag tables, data types and screens of the file.");
                case "IO_ERROR":
                    return new TiaMcpException(
                        McpErrorCodes.OfflineReaderFailed,
                        message + (inner == null ? string.Empty : " | " + inner),
                        "A file or folder could not be read or written; check the path and its access rights.",
                        details: details);
                default:
                    return new TiaMcpException(
                        McpErrorCodes.OfflineReaderFailed,
                        "The offline reader failed in " + CallOf(operation) + ": " + message,
                        (online || IsStep7(operation) ? "Repeat the call once." : "TiaProjectFile(verify) checks the project files.")
                        + " When it stays, send the details with TiaServer(diagnosticsPackage).",
                        details: details);
            }
        }

        /// <summary>What to try next after a connection fault, from what the reader reported.</summary>
        internal static string PlcConnectionHint(string message)
        {
            var text = message ?? string.Empty;
            if (text.IndexOf("dictionar", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "The folder OfflineReader\\dictionaries of the installation is missing: install TiaMcpXE again. status, blocks, "
                    + "dbValues, tags, readValues, watch, diagnostics, alarms, hardware and profinet work without it.";
            }

            if (text.IndexOf("did not answer in time", StringComparison.OrdinalIgnoreCase) >= 0
                && text.IndexOf("Could not connect", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "No CPU answered at this address, so a higher requestTimeoutSeconds does not help. Check host and port "
                    + "(default 102): is the CPU powered and reachable from this computer (firewall, subnet, VPN)? For a "
                    + "simulated CPU: TiaPlcSim(list) must show the instance powered on. TiaProjectFile(communication) shows the "
                    + "addresses configured in a project. TiaPlcOnline(status) is the simplest test.";
            }

            if (text.IndexOf("did not answer in time", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "The CPU was reached but one request took longer than requestTimeoutSeconds (default 10): pass a higher "
                    + "requestTimeoutSeconds, or narrow the call (one block, fewer variables).";
            }

            if (text.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "TiaPlcOnline(blocks) lists the blocks in the CPU, TiaPlcOnline(tags) the PLC tags and TiaPlcOnline(dbValues) the "
                    + "variables of a data block. A data block variable is written \"DbName\".Member, a PLC tag by name or address (%M10.0).";
            }

            if (text.IndexOf("cannot be written", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Write the value as in the block editors: TRUE or FALSE, 42, 1.5, T#2s, 'text'. TiaPlcOnline(readValues) shows the "
                    + "current value and its notation.";
            }

            return "Check host and port (default 102): this computer must reach the CPU on that TCP port (firewall, subnet, VPN). An "
                + "S7-300 or S7-400 needs protocol s7comm (and slot when the CPU is not in slot 2 or 3). TiaProjectFile(communication) shows the addresses configured in a project. "
                + "TiaPlcOnline(status) is the simplest test.";
        }

        private static string Text(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        public void Dispose()
        {
            _warm.Dispose();
            if (_ownsHost)
            {
                Host.Dispose();
            }
        }
    }
}
