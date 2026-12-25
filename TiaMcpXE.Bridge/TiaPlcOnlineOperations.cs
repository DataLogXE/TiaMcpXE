// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TiaPlcOnline: a direct connection to a CPU without TIA Portal: S7-1200 and S7-1500 (S7CommPlus), S7-300 and S7-400
    /// (protocol s7comm, reading only). The connection itself runs in
    /// TiaMcpXE.OfflineReader.exe with OpenPEData.Online (<see cref="OfflineReaderClient"/>), one process and one
    /// connection per call; this class checks the arguments, the allowed target addresses and the paths and builds the
    /// result. It runs in the MCP host, independent of any TIA session.
    /// </summary>
    public sealed class TiaPlcOnlineOperations
    {
        /// <summary>Prefix of the bridge methods of TiaPlcOnline.</summary>
        public const string MethodPrefix = "plconline.";

        /// <summary>Prefix of the online operations in a request to the reader process.</summary>
        public const string ReaderPrefix = "online.";

        private const int MaxTimeoutSeconds = 600;
        private const int DefaultTimeoutSeconds = 60;

        /// <summary>IP address or host name: letters, digits, dots, hyphens, colons (IPv6) and a zone index.</summary>
        private static readonly Regex HostPattern = new Regex(@"^[A-Za-z0-9._:%\-\[\]]{1,253}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private readonly OfflineReaderClient _reader;

        public TiaPlcOnlineOperations(OfflineReaderClient reader)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        }

        /// <summary>Runs one plconline.* bridge method; returns a JSON-serializable result.</summary>
        public async Task<object> ExecuteAsync(
            string method,
            StringLookupArgs args,
            ITiaCallContextSink context,
            CancellationToken cancellationToken)
        {
            var readerArguments = new Dictionary<string, string>(StringComparer.Ordinal);
            string operation;
            var needsHost = true;
            // Every operation only reads the CPU, except writeValues and setOperatingState, which need Write access.
            var access = AllowedTargetAddresses.OnlineAccess.Read;
            var minimumTimeoutSeconds = 0;
            var defaultTimeoutSeconds = DefaultTimeoutSeconds;
            switch (method)
            {
                case "plconline.status":
                    operation = "status";
                    break;
                case "plconline.blocks":
                    operation = "blocks";
                    Pass(readerArguments, "type", args.Get("type", null));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "includeSystemObjects", args.Get("includeSystemObjects", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "plconline.block_source":
                    operation = "blockSource";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "a block as type and number (FB12, DB5) or its name, a JSON array of those or a wildcard on the name (TiaPlcOnline(blocks) lists them)"));
                    Pass(readerArguments, "mnemonics", args.Get("mnemonics", null));
                    PassProject(readerArguments, args.Get("projectPath", null));
                    Pass(readerArguments, "program", args.Get("program", null));
                    break;
                case "plconline.block_networks":
                    operation = "blockNetworks";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "one code block as type and number (OB1, FB12, FC3) or its name (TiaPlcOnline(blocks) lists them)"));
                    Pass(readerArguments, "detail", args.Get("detail", null));
                    break;
                case "plconline.db_values":
                    operation = "dbValues";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "one data block as DB and number (DB5) or its name (TiaPlcOnline(blocks) with type DB lists them)"));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    PassProject(readerArguments, args.Get("projectPath", null));
                    Pass(readerArguments, "program", args.Get("program", null));
                    break;
                case "plconline.tags":
                    operation = "tags";
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "withValues", args.Get("withValues", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "plconline.read_values":
                    operation = "readValues";
                    Pass(readerArguments, "variables", Required(args.Get("variables", null), "variables", "a JSON array of PLC tags (name or address such as %M10.0) and data block variables (\"DbName\".Member)"));
                    break;
                case "plconline.watch":
                    operation = "watch";
                    Pass(readerArguments, "variables", Required(args.Get("variables", null), "variables", "a JSON array of PLC tags (name or address such as %M10.0) and data block variables (\"DbName\".Member)"));
                    Pass(readerArguments, "durationSeconds", args.Get("durationSeconds", null));
                    Pass(readerArguments, "cycleMs", args.Get("cycleMs", null));
                    Pass(readerArguments, "maxChanges", args.Get("maxChanges", null));
                    Pass(readerArguments, "mode", args.Get("mode", null));
                    minimumTimeoutSeconds = Seconds(args.Get("durationSeconds", null), 5, 1, 300, "durationSeconds") + 30;
                    break;
                case "plconline.write_values":
                    operation = "writeValues";
                    Pass(readerArguments, "values", Required(args.Get("values", null), "values", "a JSON object of variable and value, e.g. {\"Motor_On\":\"TRUE\",\"\\\"Data\\\".Speed\":\"42\"}"));
                    Confirm(args.Get("allowWrite", null), "allowWrite", "writeValues changes values in the running CPU and can move a machine", "Nothing was written.");
                    readerArguments["allowWrite"] = "true";
                    access = AllowedTargetAddresses.OnlineAccess.Write;
                    break;
                case "plconline.set_operating_state":
                    operation = "setOperatingState";
                    Pass(readerArguments, "state", Required(args.Get("state", null), "state", "run or stop"));
                    Confirm(args.Get("allowStateChange", null), "allowStateChange", "setOperatingState switches the CPU to RUN or STOP and can stop or start a machine", "Nothing was changed.");
                    readerArguments["allowStateChange"] = "true";
                    access = AllowedTargetAddresses.OnlineAccess.Write;
                    break;
                case "plconline.diagnostics":
                    operation = "diagnostics";
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "plconline.alarms":
                    operation = "alarms";
                    Pass(readerArguments, "language", args.Get("language", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "plconline.hardware":
                    operation = "hardware";
                    Pass(readerArguments, "onlyFaults", args.Get("onlyFaults", null));
                    break;
                case "plconline.profinet":
                    operation = "profinet";
                    break;
                case "plconline.upload":
                    operation = "upload";
                    Pass(readerArguments, "keepXml", args.Get("keepXml", null));
                    readerArguments["targetPath"] = TiaMcpPathGuard.EnsureOutputDirectoryOutside(
                        args.Get("targetPath", null) ?? DefaultFolder("upload"),
                        null,
                        "targetPath");
                    defaultTimeoutSeconds = MaxTimeoutSeconds;
                    break;
                case "plconline.monitor_check":
                    operation = "monitorCheck";
                    Pass(readerArguments, "block", args.Get("block", null));
                    break;
                case "plconline.call_paths":
                    operation = "callPaths";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "one FB or FC as type and number (FB12) or its name (TiaPlcOnline(blocks) lists them)"));
                    defaultTimeoutSeconds = 180;
                    break;
                case "plconline.monitor":
                    operation = "monitor";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "one code block as type and number (OB1, FB12, FC3) or its name (TiaPlcOnline(blocks) lists them)"));
                    Pass(readerArguments, "callInstance", args.Get("callInstance", null));
                    Pass(readerArguments, "samples", args.Get("samples", null));
                    Pass(readerArguments, "sampleTimeoutSeconds", args.Get("sampleTimeoutSeconds", null));
                    Pass(readerArguments, "detail", args.Get("detail", null));
                    minimumTimeoutSeconds = Seconds(args.Get("sampleTimeoutSeconds", null), 5, 1, 120, "sampleTimeoutSeconds")
                        * Seconds(args.Get("samples", null), 1, 1, 50, "samples") + 60;
                    break;
                case "plconline.block_files":
                    operation = "blockFiles";
                    needsHost = false;
                    readerArguments["folder"] = TiaMcpPathGuard.EnsureFileOrDirectoryExists(
                        Required(args.Get("folder", null), "folder", "a folder with block folders, as TiaPlcOnline(upload) with keepXml true writes them"),
                        "block folder");
                    Pass(readerArguments, "block", args.Get("block", null));
                    Pass(readerArguments, "detail", args.Get("detail", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown method: " + method);
            }

            string host = null;
            if (needsHost)
            {
                host = AllowedAddress(Host(args.Get("host", null)), "TiaPlcOnline(" + operation + ")", context, access);
                readerArguments["host"] = host;
                Pass(readerArguments, "protocol", args.Get("protocol", null)?.Trim().ToLowerInvariant());
                Pass(readerArguments, "rack", args.Get("rack", null));
                Pass(readerArguments, "slot", args.Get("slot", null));
                Pass(readerArguments, "port", args.Get("port", null));
                Pass(readerArguments, "userName", args.Get("userName", null));
                Pass(readerArguments, "requestTimeoutSeconds", args.Get("requestTimeoutSeconds", null));
                if (args.TryGetRaw("password", out var password) && !string.IsNullOrEmpty(password))
                {
                    // Not trimmed: a password may start or end with a blank. It reaches the reader on stdin only.
                    readerArguments["password"] = password;
                }
            }

            var timeout = ReadTimeout(args.Get("timeoutSeconds", null), defaultTimeoutSeconds, minimumTimeoutSeconds, context);
            var response = await _reader.InvokeAsync(ReaderPrefix + operation, string.Empty, readerArguments, timeout, cancellationToken).ConfigureAwait(false);
            return BuildResult(operation, host, response);
        }

        private static object BuildResult(string operation, string host, OfflineReaderResponse response)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (host != null)
            {
                result["host"] = host;
            }

            if (response.Data.ValueKind == JsonValueKind.Object)
            {
                // connection (host, port, encrypted, loggedIn) is the same for every operation: first in the result.
                if (response.Data.TryGetProperty("connection", out var connection))
                {
                    result["connection"] = connection;
                }

                var data = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var property in response.Data.EnumerateObject())
                {
                    if (property.Name != "connection")
                    {
                        data[property.Name] = property.Value;
                    }
                }

                result[operation] = data;
            }

            result["reader"] = new { durationMs = response.ElapsedMs };
            return result;
        }

        /// <summary>The default target folder of an operation that writes files: %TEMP%\TiaMcpXE\&lt;kind&gt;\&lt;time&gt;.</summary>
        internal static string DefaultFolder(string kind)
        {
            return Path.Combine(Path.GetTempPath(), "TiaMcpXE", kind, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture));
        }

        internal static string Host(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(
                    "args.host is required: the IP address or host name of the CPU, e.g. 192.168.0.1 "
                    + "(TiaProjectFile(communication) shows the addresses of a project).");
            }

            var host = value.Trim();
            if (!HostPattern.IsMatch(host))
            {
                throw new ArgumentException("args.host must be an IP address or host name such as 192.168.0.1, not '" + host + "' (no protocol, path or port; the port goes to args.port).");
            }

            return host;
        }

        /// <summary>
        /// The IPv4 address the call connects to: the host itself, or the address its name resolves to. It must be one of
        /// the addresses the user allowed for <paramref name="access"/> in the TiaMcpXE window (<see cref="AllowedTargetAddresses"/>),
        /// as for every other online and download operation; the connection then goes to exactly the checked address.
        /// </summary>
        internal static string AllowedAddress(string host, string operation, ITiaCallContextSink context, AllowedTargetAddresses.OnlineAccess access)
        {
            var address = host;
            if (!AllowedTargetAddresses.IsValidEntry(host) || host.IndexOf('/') >= 0)
            {
                IPAddress[] resolved;
                try
                {
                    resolved = Dns.GetHostAddresses(host);
                }
                catch (Exception ex) when (ex is SocketException || ex is ArgumentException)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.PlcConnectionFailed,
                        "The host name '" + host + "' could not be resolved: " + ex.Message,
                        "Pass the IPv4 address of the CPU as host, e.g. 192.168.0.1 (TiaProjectFile(communication) shows the addresses of a project).");
                }

                var ipv4 = Array.Find(resolved, a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ipv4 == null)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "The host '" + host + "' has no IPv4 address; TiaPlcOnline connects by IPv4.",
                        "Pass the IPv4 address of the CPU as host, e.g. 192.168.0.1.");
                }

                address = ipv4.ToString();
                context?.AddNotice("host " + host + " was resolved to " + address + "; the connection goes to that address.");
            }

            AllowedTargetAddresses.Refuse(new[] { address }, operation, access);
            return address;
        }

        /// <summary>
        /// timeoutSeconds of the call: the given value, else the default of the operation; never below what the operation
        /// needs by its own arguments (watch duration, monitor samples), which is told in a notice.
        /// </summary>
        internal static TimeSpan ReadTimeout(string raw, int defaultSeconds, int minimumSeconds, ITiaCallContextSink context)
        {
            int seconds;
            if (string.IsNullOrWhiteSpace(raw))
            {
                seconds = Math.Max(defaultSeconds, minimumSeconds);
            }
            else if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds)
                     || seconds < 1 || seconds > MaxTimeoutSeconds)
            {
                throw new ArgumentException("args.timeoutSeconds must be an integer from 1 to " + MaxTimeoutSeconds + ", not '" + raw.Trim() + "'.");
            }
            else if (seconds < minimumSeconds)
            {
                context?.AddNotice("timeoutSeconds " + seconds + " is shorter than this call needs; " + Math.Min(minimumSeconds, MaxTimeoutSeconds) + " s was used.");
                seconds = minimumSeconds;
            }

            return TimeSpan.FromSeconds(Math.Min(seconds, MaxTimeoutSeconds));
        }

        private static int Seconds(string raw, int defaultValue, int min, int max, string key)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return defaultValue;
            }

            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
            {
                throw new ArgumentException("args." + key + " must be an integer from " + min + " to " + max + ", not '" + raw.Trim() + "'.");
            }

            return value;
        }

        /// <summary>An operation that changes the CPU runs only with its explicit confirmation argument set to true.</summary>
        private static void Confirm(string value, string key, string what, string nothingDone)
        {
            if (!string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    what + ": pass " + key + " true to confirm. " + nothingDone,
                    "Ask the user before you change a real CPU. Repeat the call with " + key + " true when the change is wanted.");
            }
        }

        private static string Required(string value, string key, string what)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required: " + what + ".");
            }

            return value;
        }

        /// <summary>projectPath (protocol s7comm): the STEP 7 V5 project that gives names to the blocks of the CPU.</summary>
        private static void PassProject(IDictionary<string, string> target, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                target["projectPath"] = TiaMcpPathGuard.EnsureFileOrDirectoryExists(value, "STEP 7 project");
            }
        }

        private static void Pass(IDictionary<string, string> target, string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                target[key] = value.Trim();
            }
        }
    }
}
