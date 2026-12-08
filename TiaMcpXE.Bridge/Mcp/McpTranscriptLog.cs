// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Complete record of what each MCP client exchanged with each TIA instance, for reviewing and optimizing an LLM's work.
    /// Every tool call becomes one JSON line in
    /// <c>logs\transcripts\yyyyMMdd\&lt;client&gt;__tia&lt;process id&gt;.jsonl</c>: tool, operation, arguments (secrets redacted),
    /// the full result text the client received, error, defaults, notices and timings. Unlike the file log, nothing is
    /// shortened; results above the dispatcher limit already arrive as a summary with <c>fullResultPath</c>.
    /// </summary>
    public sealed class McpTranscriptLog : IMcpLog, IDisposable
    {
        /// <summary>Environment variable that switches transcripts off (<c>off</c>).</summary>
        public const string EnvironmentVariable = "TIA_MCP_TRANSCRIPTS";

        private static readonly JsonSerializerOptions LineOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly JsonSerializerOptions ExportOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly ConcurrentDictionary<string, Dictionary<string, object>> _running =
            new ConcurrentDictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        private readonly BlockingCollection<(string File, string Line)> _queue = new BlockingCollection<(string, string)>(10000);
        private readonly Thread _writer;
        private readonly string _directory;

        public McpTranscriptLog(string directory = null)
        {
            _directory = directory ?? DefaultDirectory;
            _writer = new Thread(WriteLoop) { IsBackground = true, Name = "TiaMcpXE transcripts" };
            _writer.Start();
        }

        /// <summary><c>%LOCALAPPDATA%\DataLogXE\TiaMcpXE\logs\transcripts</c>.</summary>
        public static string DefaultDirectory => Path.Combine(TiaMcpUserData.LogDirectory, "transcripts");

        /// <summary>Null when transcripts are switched off by <see cref="EnvironmentVariable"/>.</summary>
        public static McpTranscriptLog CreateDefault()
        {
            return string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable), "off", StringComparison.OrdinalIgnoreCase)
                ? null
                : new McpTranscriptLog();
        }

        public void Write(string level, string eventName, params (string Key, object Value)[] fields)
        {
            try
            {
                switch (eventName)
                {
                    case "call.start":
                        var start = new Dictionary<string, object>(StringComparer.Ordinal) { ["startedAt"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) };
                        Copy(fields, start, "id", "tool", "op", "kind", "method", "client", "clientId", "instance", "arguments");
                        if (Value(fields, "id") is object id)
                        {
                            _running[Convert.ToString(id, CultureInfo.InvariantCulture)] = start;
                        }

                        break;
                    case "call.route":
                        if (Value(fields, "id") is object routed
                            && _running.TryGetValue(Convert.ToString(routed, CultureInfo.InvariantCulture), out var entry))
                        {
                            entry["instance"] = Value(fields, "instance");
                        }

                        break;
                    case "call.end":
                        var key = Convert.ToString(Value(fields, "id"), CultureInfo.InvariantCulture) ?? string.Empty;
                        if (!_running.TryRemove(key, out var record))
                        {
                            record = new Dictionary<string, object>(StringComparer.Ordinal);
                            Copy(fields, record, "id", "tool", "op", "kind", "client");
                        }

                        record["endedAt"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);
                        if (Value(fields, "instance") is object instance)
                        {
                            record["instance"] = instance;
                        }

                        Copy(fields, record, "outcome", "errorCode", "message", "hint", "job", "queueMs", "execMs", "durationMs", "defaulted", "notices", "result");
                        Enqueue(record);
                        break;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is NotSupportedException)
            {
                // A transcript must never break a tool call; the file log keeps the call.
                System.Diagnostics.Trace.WriteLine("TiaMcpXE transcript: " + ex.Message);
            }
        }

        private static object Value((string Key, object Value)[] fields, string key)
        {
            foreach (var field in fields)
            {
                if (string.Equals(field.Key, key, StringComparison.Ordinal))
                {
                    return field.Value is McpLogDetail detail ? detail.Value : field.Value;
                }
            }

            return null;
        }

        private static void Copy((string Key, object Value)[] fields, Dictionary<string, object> target, params string[] keys)
        {
            foreach (var key in keys)
            {
                var value = Value(fields, key);
                if (value == null)
                {
                    continue;
                }

                if (value is IEnumerable<KeyValuePair<string, string>> pairs)
                {
                    target[key] = pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                }
                else if (key == "result" && value is string text && TryParseJson(text, out var json))
                {
                    // The result text the client received is JSON in almost every case; keep it readable as JSON.
                    target[key] = json;
                }
                else
                {
                    target[key] = value;
                }
            }
        }

        private static bool TryParseJson(string text, out JsonElement json)
        {
            json = default;
            var trimmed = text.TrimStart();
            if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
            {
                return false;
            }

            try
            {
                using (var doc = JsonDocument.Parse(text))
                {
                    json = doc.RootElement.Clone();
                    return true;
                }
            }
            catch (JsonException)
            {
                // Not JSON after all (e.g. plain text with a leading brace); keep the text as it is.
                return false;
            }
        }

        private void Enqueue(Dictionary<string, object> record)
        {
            var client = Convert.ToString(record.TryGetValue("client", out var c) ? c : null, CultureInfo.InvariantCulture);
            var instance = record.TryGetValue("instance", out var i) && i != null ? Convert.ToString(i, CultureInfo.InvariantCulture) : null;
            var file = Path.Combine(_directory, DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), FileName(client, instance));
            _queue.TryAdd((file, JsonSerializer.Serialize(record, LineOptions)));
        }

        /// <summary><c>&lt;client&gt;__tia&lt;pid&gt;.jsonl</c>, or <c>__server</c> for calls without a TIA instance.</summary>
        internal static string FileName(string client, string instance)
        {
            return Sanitize(string.IsNullOrWhiteSpace(client) ? "unknown-client" : client)
                   + "__" + (string.IsNullOrEmpty(instance) ? "server" : "tia" + Sanitize(instance)) + ".jsonl";
        }

        private static string Sanitize(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(value.Length);
            foreach (var ch in value.Trim())
            {
                sb.Append(Array.IndexOf(invalid, ch) >= 0 || ch == ' ' ? '_' : ch);
            }

            return sb.Length > 80 ? sb.ToString(0, 80) : sb.ToString();
        }

        private void WriteLoop()
        {
            foreach (var (file, line) in _queue.GetConsumingEnumerable())
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.AppendAllText(file, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.WriteLine("TiaMcpXE transcript write failed: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Collects every recorded call of the client whose display name or id contains <paramref name="client"/> on TIA
        /// process <paramref name="instance"/> (null = all instances), oldest first, into one indented JSON file and returns
        /// its path with the counts. <paramref name="days"/> limits how far back (default 7).
        /// </summary>
        public static TranscriptExport Export(string client, int? instance, int days = 7, string directory = null, string targetFile = null)
        {
            var calls = LoadCalls(client, instance, days, directory, out var included);
            var clientKey = string.IsNullOrWhiteSpace(client) ? null : Sanitize(client);
            var target = targetFile ?? Path.Combine(
                Path.GetTempPath(), "TiaMcpXE", "transcripts",
                "transcript_" + (clientKey ?? "all-clients") + "_" + (instance.HasValue ? "tia" + instance.Value.ToString(CultureInfo.InvariantCulture) : "all-instances")
                + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json");
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target));
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["exportedAt"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
                ["client"] = client,
                ["instance"] = instance,
                ["days"] = days,
                ["callCount"] = calls.Count,
                ["errorCount"] = calls.Count(c => c.TryGetProperty("outcome", out var o) && o.ValueKind == JsonValueKind.String && o.GetString() != "ok"),
                ["calls"] = calls
            };
            File.WriteAllText(target, JsonSerializer.Serialize(payload, ExportOptions), new UTF8Encoding(false));
            return new TranscriptExport { Path = target, CallCount = calls.Count, SourceFiles = included };
        }

        /// <summary>
        /// Reads every recorded call of the client whose display name or id contains <paramref name="client"/> (null = all
        /// clients) on TIA process <paramref name="instance"/> (null = all instances) of the last <paramref name="days"/>
        /// days, oldest first. Shared by <see cref="Export"/> and TiaServer(callStats).
        /// </summary>
        internal static List<JsonElement> LoadCalls(string client, int? instance, int days, string directory, out int sourceFiles)
        {
            var root = directory ?? DefaultDirectory;
            var files = new List<string>();
            if (System.IO.Directory.Exists(root))
            {
                var since = DateTime.Today.AddDays(-Math.Max(0, days - 1));
                foreach (var dayDir in System.IO.Directory.GetDirectories(root))
                {
                    if (DateTime.TryParseExact(Path.GetFileName(dayDir), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day >= since)
                    {
                        files.AddRange(System.IO.Directory.GetFiles(dayDir, "*.jsonl"));
                    }
                }
            }

            var calls = new List<JsonElement>();
            var clientKey = string.IsNullOrWhiteSpace(client) ? null : Sanitize(client);
            var instanceKey = instance.HasValue ? "tia" + instance.Value.ToString(CultureInfo.InvariantCulture) : null;

            // Calls without a TIA instance (status, acquire, help, rejected arguments) are filed under __server. With an
            // instance filter they belong to the export of every client that worked on that instance; without them the
            // live test exported 124 of 144 calls.
            var clientsOnInstance = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (instanceKey != null)
            {
                foreach (var file in files)
                {
                    SplitFileName(file, out var fileClient, out var fileInstance);
                    if (string.Equals(fileInstance, instanceKey, StringComparison.OrdinalIgnoreCase))
                    {
                        clientsOnInstance.Add(fileClient);
                    }
                }
            }

            var included = 0;
            foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                SplitFileName(file, out var fileClient, out var fileInstance);
                if (clientKey != null && fileClient.IndexOf(clientKey, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (instanceKey != null
                    && !string.Equals(fileInstance, instanceKey, StringComparison.OrdinalIgnoreCase)
                    && !(string.Equals(fileInstance, "server", StringComparison.OrdinalIgnoreCase) && clientsOnInstance.Contains(fileClient)))
                {
                    continue;
                }

                included++;

                foreach (var line in File.ReadAllLines(file))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    try
                    {
                        using (var doc = JsonDocument.Parse(line))
                        {
                            calls.Add(doc.RootElement.Clone());
                        }
                    }
                    catch (JsonException ex)
                    {
                        System.Diagnostics.Trace.WriteLine("TiaMcpXE transcript: skipped a damaged line in " + file + ": " + ex.Message);
                    }
                }
            }

            sourceFiles = included;
            return calls.OrderBy(c => c.TryGetProperty("startedAt", out var s) ? s.GetString() : c.TryGetProperty("endedAt", out var e) ? e.GetString() : string.Empty, StringComparer.Ordinal).ToList();
        }

        private static void SplitFileName(string file, out string fileClient, out string fileInstance)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var separator = name.LastIndexOf("__", StringComparison.Ordinal);
            fileClient = separator < 0 ? name : name.Substring(0, separator);
            fileInstance = separator < 0 ? null : name.Substring(separator + 2);
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _writer.Join(TimeSpan.FromSeconds(5));
        }

        /// <summary>Result of <see cref="Export"/>.</summary>
        public sealed class TranscriptExport
        {
            public string Path { get; set; }

            public int CallCount { get; set; }

            public int SourceFiles { get; set; }
        }
    }
}
