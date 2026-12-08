// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    public enum McpActivitySeverity
    {
        Info,
        Running,
        Success,
        Warning,
        Error
    }

    public enum McpActivityCategory
    {
        Call,
        Tia,
        System
    }

    /// <summary>One label/value pair shown in the activity detail view.</summary>
    public sealed class McpActivityField
    {
        public McpActivityField(string label, string value)
        {
            Label = label ?? string.Empty;
            Value = value ?? string.Empty;
        }

        public string Label { get; }

        public string Value { get; }
    }

    /// <summary>One raw step in the history of an activity entry (call started, bridge received, job finished, ...).</summary>
    public sealed class McpActivityEvent
    {
        public McpActivityEvent(DateTimeOffset timestamp, string text)
        {
            Timestamp = timestamp;
            Text = text ?? string.Empty;
        }

        public DateTimeOffset Timestamp { get; }

        public string Text { get; }

        public string TimeText => Timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// One row of the activity log: a tool call (start, end and background job merged into one entry) or a
    /// bridge/server message. Mutated only by <see cref="McpActivityFeed"/>; every change raises
    /// <see cref="PropertyChanged"/> for all properties.
    /// </summary>
    public sealed class McpActivityEntry : INotifyPropertyChanged
    {
        private static readonly JsonSerializerOptions IndentedJson = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly List<McpActivityEvent> _events = new List<McpActivityEvent>();
        private string _resultText;
        private string _resultDisplayText;
        private DateTimeOffset _now;

        internal McpActivityEntry(long sequence, DateTimeOffset timestamp, McpActivityCategory category, string title)
        {
            Sequence = sequence;
            Timestamp = timestamp;
            Category = category;
            Title = title ?? string.Empty;
            Message = string.Empty;
            Arguments = Array.Empty<McpActivityField>();
            Defaults = Array.Empty<McpActivityField>();
            Notices = Array.Empty<string>();
            _now = timestamp;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public long Sequence { get; }

        public DateTimeOffset Timestamp { get; }

        public McpActivityCategory Category { get; }

        public string Title { get; internal set; }

        /// <summary>Secondary line: argument summary of a call, error text, or empty for plain messages.</summary>
        public string Message { get; internal set; }

        public McpActivitySeverity Severity { get; internal set; }

        /// <summary>Optional status wording that overrides the default one of <see cref="Severity"/>.</summary>
        internal string StatusOverride { get; set; }

        public string Tool { get; internal set; }

        public string Operation { get; internal set; }

        public string ObjectKind { get; internal set; }

        public string BridgeMethod { get; internal set; }

        public long? CallId { get; internal set; }

        /// <summary>
        /// TIA Portal process the entry belongs to (the instance a call was routed to, or the session that logged a
        /// message); null for server-wide entries.
        /// </summary>
        public int? InstanceProcessId { get; internal set; }

        /// <summary>Display name of the MCP client that issued the call; null for messages.</summary>
        public string Client { get; internal set; }

        public string InstanceText => InstanceProcessId.HasValue
            ? "PID " + InstanceProcessId.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty;

        public string JobId { get; internal set; }

        public DateTimeOffset? CompletedAt { get; internal set; }

        public long? DurationMs { get; internal set; }

        public long? QueueMs { get; internal set; }

        public long? ExecMs { get; internal set; }

        public long? ResultChars { get; internal set; }

        public string ErrorCode { get; internal set; }

        public string ErrorMessage { get; internal set; }

        public string Hint { get; internal set; }

        /// <summary>Path of the spill file when the result was too large to inline (<c>fullResultPath</c>).</summary>
        public string ResultFilePath { get; internal set; }

        public IReadOnlyList<McpActivityField> Arguments { get; internal set; }

        public IReadOnlyList<McpActivityField> Defaults { get; internal set; }

        public IReadOnlyList<string> Notices { get; internal set; }

        public IReadOnlyList<McpActivityEvent> Events => _events.ToArray();

        /// <summary>Result text as returned to the MCP client (compact JSON), possibly shortened.</summary>
        public string ResultText
        {
            get => _resultText;
            internal set
            {
                _resultText = value;
                _resultDisplayText = null;
            }
        }

        /// <summary>Result text pretty-printed for reading (indented JSON when the text is JSON).</summary>
        public string ResultDisplayText => _resultDisplayText ?? (_resultDisplayText = FormatJson(_resultText));

        public bool IsCall => Category == McpActivityCategory.Call;

        public bool IsRunning => Severity == McpActivitySeverity.Running;

        public bool IsProblem => Severity == McpActivitySeverity.Warning || Severity == McpActivitySeverity.Error;

        public bool HasMessage => !string.IsNullOrEmpty(Message);

        public bool HasErrorDetails => !string.IsNullOrEmpty(ErrorCode) || !string.IsNullOrEmpty(ErrorMessage) || !string.IsNullOrEmpty(Hint);

        public bool HasHint => !string.IsNullOrEmpty(Hint);

        public bool HasArguments => Arguments.Count > 0;

        public bool HasDefaults => Defaults.Count > 0;

        public bool HasNotices => Notices.Count > 0;

        public bool HasResult => !string.IsNullOrEmpty(_resultText);

        public bool HasResultFile => !string.IsNullOrEmpty(ResultFilePath);

        public string TimeText => Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        public string TimestampText => FormatTimestamp(Timestamp);

        public string CategoryText
        {
            get
            {
                switch (Category)
                {
                    case McpActivityCategory.Call:
                        return "Call";
                    case McpActivityCategory.Tia:
                        return "TIA";
                    default:
                        return "System";
                }
            }
        }

        public string StatusText
        {
            get
            {
                if (!string.IsNullOrEmpty(StatusOverride))
                {
                    return StatusOverride;
                }

                switch (Severity)
                {
                    case McpActivitySeverity.Running:
                        return "Running";
                    case McpActivitySeverity.Success:
                        return "OK";
                    case McpActivitySeverity.Warning:
                        return "Warning";
                    case McpActivitySeverity.Error:
                        return "Error";
                    default:
                        return "Info";
                }
            }
        }

        /// <summary>Duration of a finished call, or the elapsed time of a running one; empty for messages.</summary>
        public string DurationText
        {
            get
            {
                if (DurationMs.HasValue)
                {
                    return FormatDuration(DurationMs.Value);
                }

                if (IsRunning)
                {
                    return FormatDuration((long)Math.Max(0, (_now - Timestamp).TotalMilliseconds));
                }

                return string.Empty;
            }
        }

        /// <summary>Status, timing and identity fields of the detail view (empty values left out).</summary>
        public IReadOnlyList<McpActivityField> Summary
        {
            get
            {
                var fields = new List<McpActivityField>();
                Add(fields, "Status", StatusText);
                Add(fields, "Category", CategoryText);
                Add(fields, "TIA instance", InstanceText);
                Add(fields, "Client", Client);
                Add(fields, "Started", TimestampText);
                Add(fields, "Finished", CompletedAt.HasValue ? FormatTimestamp(CompletedAt.Value) : null);
                Add(fields, IsRunning ? "Elapsed" : "Duration", DurationText);
                Add(fields, "Queue wait", QueueMs.HasValue ? FormatDuration(QueueMs.Value) : null);
                Add(fields, "Execution", ExecMs.HasValue ? FormatDuration(ExecMs.Value) : null);
                Add(fields, "Tool", Tool);
                Add(fields, "Operation", Operation);
                Add(fields, "Object kind", ObjectKind);
                Add(fields, "Bridge method", BridgeMethod);
                Add(fields, "Call ID", CallId?.ToString(CultureInfo.InvariantCulture));
                Add(fields, "Job ID", JobId);
                Add(fields, "Result size", ResultChars.HasValue ? FormatChars(ResultChars.Value) : null);
                Add(fields, "Result file", ResultFilePath);
                return fields;
            }
        }

        /// <summary>Lower-case text the search box matches against.</summary>
        public string SearchText
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(Title).Append('\n').Append(Message).Append('\n').Append(StatusText).Append('\n').Append(CategoryText);
                foreach (var part in new[] { Tool, Operation, ObjectKind, BridgeMethod, InstanceText, Client, JobId, ErrorCode, ErrorMessage, Hint })
                {
                    if (!string.IsNullOrEmpty(part))
                    {
                        sb.Append('\n').Append(part);
                    }
                }

                foreach (var argument in Arguments)
                {
                    sb.Append('\n').Append(argument.Label).Append(' ').Append(argument.Value);
                }

                return sb.ToString().ToLowerInvariant();
            }
        }

        /// <summary>Readable plain-text rendering of the whole entry (clipboard).</summary>
        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Title);
            if (HasMessage)
            {
                sb.AppendLine(Message);
            }

            sb.AppendLine();
            foreach (var field in Summary)
            {
                sb.Append(field.Label).Append(": ").AppendLine(field.Value);
            }

            if (HasErrorDetails)
            {
                sb.AppendLine().AppendLine("Error");
                AppendLine(sb, "  Code", ErrorCode);
                AppendLine(sb, "  Message", ErrorMessage);
                AppendLine(sb, "  Hint", Hint);
            }

            AppendFields(sb, "Arguments", Arguments);
            AppendFields(sb, "Defaulted", Defaults);
            if (HasNotices)
            {
                sb.AppendLine().AppendLine("Notices");
                foreach (var notice in Notices)
                {
                    sb.Append("  - ").AppendLine(notice);
                }
            }

            if (HasResult)
            {
                sb.AppendLine().AppendLine("Result").AppendLine(ResultDisplayText);
            }

            var events = Events;
            if (events.Count > 0)
            {
                sb.AppendLine().AppendLine("Timeline");
                foreach (var e in events)
                {
                    sb.Append("  ").Append(e.TimeText).Append("  ").AppendLine(e.Text);
                }
            }

            return sb.ToString().TrimEnd() + Environment.NewLine;
        }

        /// <summary>Indented JSON rendering of the whole entry (clipboard).</summary>
        public string ToJson()
        {
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["title"] = Title,
                ["status"] = StatusText,
                ["category"] = CategoryText,
                ["timestamp"] = Timestamp.ToString("o", CultureInfo.InvariantCulture)
            };
            AddJson(payload, "message", Message);
            AddJson(payload, "completedAt", CompletedAt?.ToString("o", CultureInfo.InvariantCulture));
            AddJson(payload, "durationMs", DurationMs);
            AddJson(payload, "queueMs", QueueMs);
            AddJson(payload, "execMs", ExecMs);
            AddJson(payload, "tool", Tool);
            AddJson(payload, "operation", Operation);
            AddJson(payload, "objectKind", ObjectKind);
            AddJson(payload, "bridgeMethod", BridgeMethod);
            AddJson(payload, "callId", CallId);
            AddJson(payload, "instance", InstanceProcessId);
            AddJson(payload, "client", Client);
            AddJson(payload, "jobId", JobId);
            AddJson(payload, "errorCode", ErrorCode);
            AddJson(payload, "errorMessage", ErrorMessage);
            AddJson(payload, "hint", Hint);
            if (HasArguments)
            {
                payload["arguments"] = Arguments.ToDictionary(a => a.Label, a => a.Value, StringComparer.Ordinal);
            }

            if (HasDefaults)
            {
                payload["defaulted"] = Defaults.ToDictionary(a => a.Label, a => a.Value, StringComparer.Ordinal);
            }

            if (HasNotices)
            {
                payload["notices"] = Notices;
            }

            AddJson(payload, "resultChars", ResultChars);
            AddJson(payload, "resultFile", ResultFilePath);
            if (HasResult)
            {
                payload["result"] = TryParseJson(_resultText, out var parsed) ? (object)parsed : _resultText;
            }

            var events = Events;
            if (events.Count > 0)
            {
                payload["timeline"] = events.Select(e => new Dictionary<string, string>
                {
                    ["time"] = e.Timestamp.ToString("o", CultureInfo.InvariantCulture),
                    ["text"] = e.Text
                }).ToList();
            }

            return JsonSerializer.Serialize(payload, IndentedJson);
        }

        internal void AddEvent(DateTimeOffset timestamp, string text)
        {
            _events.Add(new McpActivityEvent(timestamp, text));
        }

        internal bool HasEvent(string text)
        {
            return _events.Any(e => string.Equals(e.Text, text, StringComparison.Ordinal));
        }

        internal void SetNow(DateTimeOffset now)
        {
            _now = now;
        }

        internal void NotifyChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        public static string FormatDuration(long ms)
        {
            if (ms < 1000)
            {
                return ms.ToString(CultureInfo.InvariantCulture) + " ms";
            }

            if (ms < 60000)
            {
                return (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";
            }

            var span = TimeSpan.FromMilliseconds(ms);
            return ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min "
                + span.Seconds.ToString("00", CultureInfo.InvariantCulture) + " s";
        }

        private static string FormatChars(long chars)
        {
            return chars < 1000
                ? chars.ToString(CultureInfo.InvariantCulture) + " characters"
                : (chars / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " k characters";
        }

        private static string FormatTimestamp(DateTimeOffset timestamp)
        {
            return timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        }

        private static string FormatJson(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return TryParseJson(text, out var element) ? JsonSerializer.Serialize(element, IndentedJson) : text;
        }

        private static bool TryParseJson(string text, out JsonElement element)
        {
            element = default;
            var trimmed = text?.TrimStart();
            if (string.IsNullOrEmpty(trimmed) || (trimmed[0] != '{' && trimmed[0] != '['))
            {
                return false;
            }

            try
            {
                using (var document = JsonDocument.Parse(text))
                {
                    element = document.RootElement.Clone();
                    return true;
                }
            }
            catch (JsonException)
            {
                // Shortened or non-JSON text is shown as is.
                return false;
            }
        }

        private static void Add(List<McpActivityField> fields, string label, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                fields.Add(new McpActivityField(label, value));
            }
        }

        private static void AddJson(Dictionary<string, object> payload, string key, object value)
        {
            if (value != null && !(value is string s && s.Length == 0))
            {
                payload[key] = value;
            }
        }

        private static void AppendLine(StringBuilder sb, string label, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                sb.Append(label).Append(": ").AppendLine(value);
            }
        }

        private static void AppendFields(StringBuilder sb, string heading, IReadOnlyList<McpActivityField> fields)
        {
            if (fields.Count == 0)
            {
                return;
            }

            sb.AppendLine().AppendLine(heading);
            foreach (var field in fields)
            {
                sb.Append("  ").Append(field.Label).Append(": ").AppendLine(field.Value);
            }
        }
    }

    /// <summary>Entry counts of the whole activity log or of one TIA instance.</summary>
    public sealed class McpActivityCounts
    {
        public static readonly McpActivityCounts Empty = new McpActivityCounts();

        public int Total { get; internal set; }

        public int Calls { get; internal set; }

        public int Problems { get; internal set; }

        public int System { get; internal set; }

        public int Running { get; internal set; }

        internal void Count(McpActivityEntry entry)
        {
            Total++;
            if (entry.IsCall)
            {
                Calls++;
            }
            else
            {
                System++;
            }

            if (entry.IsProblem)
            {
                Problems++;
            }

            if (entry.IsRunning)
            {
                Running++;
            }
        }
    }

    /// <summary>
    /// In-memory activity log of the UI. Turns structured <see cref="IMcpLog"/> events (<c>call.start</c>,
    /// <c>call.end</c>, <c>job.*</c>) and plain bridge messages into entries, merging everything that belongs to one
    /// tool call into a single entry. Newest entries come first. Not thread-safe: use from one (UI) thread.
    /// </summary>
    public sealed class McpActivityFeed : INotifyPropertyChanged
    {
        public const int DefaultCapacity = 1000;

        /// <summary>Result texts above this size are shortened in memory (the client always gets the full text).</summary>
        public const int MaxResultChars = 200000;

        private const string MethodReceivedPrefix = "MCP method received: ";

        private readonly int _capacity;
        private readonly Dictionary<long, McpActivityEntry> _callsById = new Dictionary<long, McpActivityEntry>();
        private readonly Dictionary<string, McpActivityEntry> _callsByJob = new Dictionary<string, McpActivityEntry>(StringComparer.Ordinal);
        private Dictionary<int, McpActivityCounts> _instanceCounts = new Dictionary<int, McpActivityCounts>();
        private McpActivityCounts _totalCounts = McpActivityCounts.Empty;
        private long _sequence;

        public McpActivityFeed(int capacity = DefaultCapacity)
        {
            _capacity = capacity > 0 ? capacity : DefaultCapacity;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Entries, newest first.</summary>
        public ObservableCollection<McpActivityEntry> Entries { get; } = new ObservableCollection<McpActivityEntry>();

        public int TotalCount => Entries.Count;

        public int CallCount { get; private set; }

        public int ProblemCount { get; private set; }

        public int SystemCount { get; private set; }

        public int RunningCount { get; private set; }

        /// <summary>Process ids of the TIA instances that have entries in the log, ascending.</summary>
        public IReadOnlyList<int> InstanceIds => _instanceCounts.Keys.OrderBy(id => id).ToList();

        /// <summary>Counts of the whole log (<paramref name="instanceProcessId"/> null) or of one TIA instance.</summary>
        public McpActivityCounts CountsFor(int? instanceProcessId)
        {
            if (!instanceProcessId.HasValue)
            {
                return _totalCounts;
            }

            return _instanceCounts.TryGetValue(instanceProcessId.Value, out var counts) ? counts : McpActivityCounts.Empty;
        }

        /// <summary>Applies one structured log event; returns the created or updated entry (null when ignored).</summary>
        public McpActivityEntry Apply(DateTimeOffset timestamp, string level, string eventName, IReadOnlyList<(string Key, object Value)> fields)
        {
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            if (fields != null)
            {
                foreach (var (key, value) in fields)
                {
                    if (!string.IsNullOrEmpty(key) && value != null)
                    {
                        values[key] = value is McpLogDetail detail ? detail.Value : value;
                    }
                }
            }

            McpActivityEntry entry;
            switch (eventName)
            {
                case "call.start":
                    entry = ApplyCallStart(timestamp, values);
                    break;
                case "call.end":
                    entry = ApplyCallEnd(timestamp, values);
                    break;
                case "call.route":
                    entry = ApplyCallRoute(timestamp, values);
                    if (entry == null)
                    {
                        return null;
                    }

                    break;
                case "job.complete":
                    entry = ApplyJobComplete(timestamp, values);
                    break;
                case "job.cancel":
                    entry = ApplyJobCancel(timestamp, values);
                    break;
                case "job.detach":
                case "job.evict":
                    // job.detach is followed by call.end (outcome detached, with the job id); evictions are housekeeping.
                    return null;
                case "bridge":
                    return AddMessage(timestamp, Text(values, "message"));
                default:
                    entry = AddEntry(timestamp, McpActivityCategory.System, eventName ?? "event");
                    entry.Severity = SeverityOf(level);
                    entry.Message = string.Join(", ", values.Select(p => p.Key + "=" + Convert.ToString(p.Value, CultureInfo.InvariantCulture)));
                    entry.AddEvent(timestamp, (eventName ?? "event") + " " + entry.Message);
                    break;
            }

            Changed(entry);
            return entry;
        }

        /// <summary>
        /// Adds a plain bridge or server message. "MCP method received" messages of a tracked call are folded into
        /// that call's timeline instead of creating a row. Severity and category are inferred unless given.
        /// </summary>
        public McpActivityEntry AddMessage(
            DateTimeOffset timestamp,
            string message,
            McpActivitySeverity? severity = null,
            McpActivityCategory? category = null)
        {
            var instance = TakeInstancePrefix(message ?? string.Empty, out var rest);
            var text = StripClockPrefix(rest).Trim();
            if (text.Length == 0)
            {
                return null;
            }

            McpActivityEntry entry;
            if (text.StartsWith(MethodReceivedPrefix, StringComparison.Ordinal))
            {
                var method = text.Substring(MethodReceivedPrefix.Length).Trim();
                var receivedText = "Bridge received " + method;
                entry = Entries.FirstOrDefault(e => e.IsRunning
                    && e.CallId.HasValue
                    && string.Equals(e.BridgeMethod, method, StringComparison.OrdinalIgnoreCase)
                    && !e.HasEvent(receivedText));
                if (entry != null)
                {
                    entry.AddEvent(timestamp, receivedText);
                    Changed(entry);
                    return entry;
                }

                // Call without tool-call tracking (e.g. a client on the MCP TCP port).
                entry = AddEntry(timestamp, McpActivityCategory.Call, method);
                entry.InstanceProcessId = instance;
                entry.BridgeMethod = method;
                entry.Message = "Bridge method received";
                entry.Severity = severity ?? McpActivitySeverity.Info;
                entry.AddEvent(timestamp, receivedText);
                Changed(entry);
                return entry;
            }

            entry = AddEntry(timestamp, category ?? CategoryOf(text), text);
            entry.InstanceProcessId = instance;
            entry.Severity = severity ?? SeverityOf(text);
            entry.AddEvent(timestamp, text);
            Changed(entry);
            return entry;
        }

        /// <summary>Refreshes the elapsed time of running calls.</summary>
        public void Tick(DateTimeOffset now)
        {
            foreach (var entry in Entries)
            {
                if (entry.IsRunning)
                {
                    entry.SetNow(now);
                    entry.NotifyChanged();
                }
            }
        }

        /// <summary>
        /// The whole list as one indented JSON document, oldest entry first, with every entry in the shape of
        /// <see cref="McpActivityEntry.ToJson"/> (full arguments and result text). Unlike the file log, nothing is
        /// truncated, so a test session can be reviewed afterwards.
        /// </summary>
        public string ExportJson(DateTimeOffset exportedAt)
        {
            var entries = Entries.Reverse().Select(e =>
            {
                using (var doc = JsonDocument.Parse(e.ToJson()))
                {
                    return doc.RootElement.Clone();
                }
            }).ToList();
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["exportedAt"] = exportedAt.ToString("o", CultureInfo.InvariantCulture),
                ["entryCount"] = entries.Count,
                ["calls"] = CallCount,
                ["problems"] = ProblemCount,
                ["entries"] = entries
            };
            return JsonSerializer.Serialize(payload, ExportJsonOptions);
        }

        private static readonly JsonSerializerOptions ExportJsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public void Clear()
        {
            Entries.Clear();
            _callsById.Clear();
            _callsByJob.Clear();
            UpdateCounts();
        }

        private McpActivityEntry ApplyCallStart(DateTimeOffset timestamp, Dictionary<string, object> values)
        {
            var callId = Long(values, "id");
            var tool = Text(values, "tool");
            var operation = Text(values, "op");
            var objectKind = Text(values, "kind");
            var entry = AddEntry(timestamp, McpActivityCategory.Call, CallTitle(tool, operation, objectKind));
            entry.CallId = callId;
            entry.InstanceProcessId = Int(values, "instance");
            entry.Client = Text(values, "client");
            entry.Tool = tool;
            entry.Operation = operation;
            entry.ObjectKind = objectKind;
            entry.BridgeMethod = Text(values, "method");
            entry.Severity = McpActivitySeverity.Running;
            entry.Arguments = Fields(values, "arguments");
            if (entry.Arguments.Count == 0 && !string.IsNullOrEmpty(Text(values, "args")))
            {
                entry.Arguments = new[] { new McpActivityField("args", Text(values, "args")) };
            }

            entry.Message = ArgumentSummary(entry.Arguments);
            entry.AddEvent(timestamp, "Call started");
            if (callId.HasValue)
            {
                _callsById[callId.Value] = entry;
            }

            return entry;
        }

        private McpActivityEntry ApplyCallEnd(DateTimeOffset timestamp, Dictionary<string, object> values)
        {
            var callId = Long(values, "id");
            if (!callId.HasValue || !_callsById.TryGetValue(callId.Value, out var entry))
            {
                // Start not seen (cleared or evicted): show the outcome as its own entry.
                entry = ApplyCallStart(timestamp, values);
            }

            var outcome = Text(values, "outcome") ?? "ok";
            entry.InstanceProcessId = Int(values, "instance") ?? entry.InstanceProcessId;
            entry.Client = Text(values, "client") ?? entry.Client;
            entry.QueueMs = Long(values, "queueMs");
            entry.ExecMs = Long(values, "execMs");
            entry.ResultChars = Long(values, "chars");
            entry.ErrorCode = Text(values, "errorCode");
            entry.ErrorMessage = Text(values, "message");
            entry.Hint = Text(values, "hint");
            entry.Defaults = Fields(values, "defaulted");
            entry.Notices = Strings(values, "notices");
            SetResult(entry, Text(values, "result"));

            switch (outcome)
            {
                case "detached":
                    entry.JobId = Text(values, "job");
                    entry.Severity = McpActivitySeverity.Running;
                    entry.StatusOverride = "Running in background";
                    entry.SetNow(timestamp);
                    Unindex(entry);
                    if (!string.IsNullOrEmpty(entry.JobId))
                    {
                        _callsByJob[entry.JobId] = entry;
                    }

                    entry.AddEvent(timestamp, "Still running after the wait time: continued as background job " + entry.JobId);
                    return entry;
                case "error":
                    entry.Severity = McpActivitySeverity.Error;
                    entry.StatusOverride = null;
                    entry.Message = ErrorSummary(entry);
                    break;
                case "cancelled":
                    entry.Severity = McpActivitySeverity.Warning;
                    entry.StatusOverride = "Cancelled";
                    break;
                case "joined":
                    entry.JobId = Text(values, "job");
                    entry.Severity = McpActivitySeverity.Warning;
                    entry.StatusOverride = "Joined running job " + entry.JobId;
                    entry.Message = "Identical call repeated while job " + entry.JobId + " was running; no second TIA call.";
                    break;
                default:
                    entry.Severity = McpActivitySeverity.Success;
                    entry.StatusOverride = null;
                    break;
            }

            entry.DurationMs = Long(values, "durationMs");
            entry.CompletedAt = timestamp;
            entry.AddEvent(timestamp, "Call finished: " + entry.StatusText
                + (entry.DurationMs.HasValue ? " after " + McpActivityEntry.FormatDuration(entry.DurationMs.Value) : string.Empty));
            Unindex(entry);
            return entry;
        }

        private McpActivityEntry ApplyJobComplete(DateTimeOffset timestamp, Dictionary<string, object> values)
        {
            var jobId = Text(values, "job");
            if (jobId == null || !_callsByJob.TryGetValue(jobId, out var entry))
            {
                entry = AddEntry(timestamp, McpActivityCategory.Call, CallTitle(Text(values, "tool"), Text(values, "op"), null));
                entry.Tool = Text(values, "tool");
                entry.Operation = Text(values, "op");
                entry.JobId = jobId;
            }

            var status = Text(values, "status");
            entry.InstanceProcessId = Int(values, "instance") ?? entry.InstanceProcessId;
            entry.ExecMs = Long(values, "execMs") ?? entry.ExecMs;
            entry.ErrorCode = Text(values, "errorCode");
            entry.ErrorMessage = Text(values, "message");
            entry.Hint = Text(values, "hint");
            var result = Text(values, "result");
            if (result != null)
            {
                entry.ResultChars = result.Length;
                SetResult(entry, result);
            }

            switch (status)
            {
                case nameof(McpJobStatus.Failed):
                    entry.Severity = McpActivitySeverity.Error;
                    entry.StatusOverride = null;
                    entry.Message = ErrorSummary(entry);
                    break;
                case nameof(McpJobStatus.Cancelled):
                    entry.Severity = McpActivitySeverity.Warning;
                    entry.StatusOverride = "Cancelled";
                    break;
                default:
                    entry.Severity = McpActivitySeverity.Success;
                    entry.StatusOverride = null;
                    break;
            }

            entry.CompletedAt = timestamp;
            entry.DurationMs = (long)Math.Max(0, (timestamp - entry.Timestamp).TotalMilliseconds);
            entry.AddEvent(timestamp, "Background job " + jobId + " finished: " + (status ?? "unknown"));
            Unindex(entry);
            return entry;
        }

        private McpActivityEntry ApplyCallRoute(DateTimeOffset timestamp, Dictionary<string, object> values)
        {
            var callId = Long(values, "id");
            var instance = Int(values, "instance");
            if (!callId.HasValue || !instance.HasValue || !_callsById.TryGetValue(callId.Value, out var entry))
            {
                return null;
            }

            entry.InstanceProcessId = instance;
            entry.AddEvent(timestamp, "Routed to TIA instance PID " + instance.Value.ToString(CultureInfo.InvariantCulture));
            return entry;
        }

        private McpActivityEntry ApplyJobCancel(DateTimeOffset timestamp, Dictionary<string, object> values)
        {
            var jobId = Text(values, "job");
            if (jobId == null || !_callsByJob.TryGetValue(jobId, out var entry))
            {
                return null;
            }

            entry.AddEvent(timestamp, "Cancellation of background job " + jobId + " requested");
            return entry;
        }

        private McpActivityEntry AddEntry(DateTimeOffset timestamp, McpActivityCategory category, string title)
        {
            var entry = new McpActivityEntry(++_sequence, timestamp, category, title);
            Entries.Insert(0, entry);
            while (Entries.Count > _capacity)
            {
                var removed = Entries[Entries.Count - 1];
                Entries.RemoveAt(Entries.Count - 1);
                Unindex(removed);
            }

            return entry;
        }

        /// <summary>Drops the call/job index entries of a finished or evicted entry.</summary>
        private void Unindex(McpActivityEntry entry)
        {
            if (entry.CallId.HasValue
                && _callsById.TryGetValue(entry.CallId.Value, out var byId)
                && ReferenceEquals(byId, entry))
            {
                _callsById.Remove(entry.CallId.Value);
            }

            if (!string.IsNullOrEmpty(entry.JobId)
                && _callsByJob.TryGetValue(entry.JobId, out var byJob)
                && ReferenceEquals(byJob, entry))
            {
                _callsByJob.Remove(entry.JobId);
            }
        }

        private void Changed(McpActivityEntry entry)
        {
            entry?.NotifyChanged();
            UpdateCounts();
        }

        private void UpdateCounts()
        {
            var total = new McpActivityCounts();
            var byInstance = new Dictionary<int, McpActivityCounts>();
            foreach (var entry in Entries)
            {
                total.Count(entry);
                if (entry.InstanceProcessId.HasValue)
                {
                    if (!byInstance.TryGetValue(entry.InstanceProcessId.Value, out var counts))
                    {
                        counts = new McpActivityCounts();
                        byInstance[entry.InstanceProcessId.Value] = counts;
                    }

                    counts.Count(entry);
                }
            }

            _totalCounts = total;
            _instanceCounts = byInstance;
            CallCount = total.Calls;
            ProblemCount = total.Problems;
            SystemCount = total.System;
            RunningCount = total.Running;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        private static void SetResult(McpActivityEntry entry, string result)
        {
            if (result == null)
            {
                return;
            }

            entry.ResultText = result.Length > MaxResultChars
                ? result.Substring(0, MaxResultChars) + Environment.NewLine + "... (shortened to " + MaxResultChars + " characters in the activity log)"
                : result;
            entry.ResultFilePath = ExtractResultFile(result) ?? entry.ResultFilePath;
        }

        private static string ExtractResultFile(string result)
        {
            if (result.IndexOf("\"fullResultPath\"", StringComparison.Ordinal) < 0)
            {
                return null;
            }

            try
            {
                using (var document = JsonDocument.Parse(result))
                {
                    return document.RootElement.ValueKind == JsonValueKind.Object
                        && document.RootElement.TryGetProperty("fullResultPath", out var path)
                        && path.ValueKind == JsonValueKind.String
                            ? path.GetString()
                            : null;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string CallTitle(string tool, string operation, string objectKind)
        {
            var parts = new[] { tool, operation, objectKind }.Where(p => !string.IsNullOrEmpty(p)).ToArray();
            return parts.Length == 0 ? "Tool call" : string.Join(" · ", parts);
        }

        private static string ArgumentSummary(IReadOnlyList<McpActivityField> arguments)
        {
            var parts = arguments
                .Where(a => !string.Equals(a.Label, McpToolRegistry.OperationKey, StringComparison.Ordinal)
                    && !string.Equals(a.Label, McpToolRegistry.ObjectKindKey, StringComparison.Ordinal))
                .Select(a => a.Label + ": " + Shorten(a.Value, 80));
            return string.Join("   ", parts);
        }

        private static string ErrorSummary(McpActivityEntry entry)
        {
            if (string.IsNullOrEmpty(entry.ErrorCode))
            {
                return entry.ErrorMessage ?? string.Empty;
            }

            return string.IsNullOrEmpty(entry.ErrorMessage) ? entry.ErrorCode : entry.ErrorCode + ": " + entry.ErrorMessage;
        }

        private static string Shorten(string text, int max)
        {
            text = (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
            return text.Length > max ? text.Substring(0, max) + "…" : text;
        }

        private static string StripClockPrefix(string message)
        {
            // TiaBridgeService prefixes its messages with "[HH:mm:ss] "; the entry has its own timestamp.
            return message.Length >= 11 && message[0] == '[' && message[9] == ']' && message[10] == ' '
                ? message.Substring(11)
                : message;
        }

        /// <summary>
        /// Splits off the "[PID n] " prefix the session router puts in front of the messages of one TIA session; returns
        /// the process id, or null when the message has no such prefix.
        /// </summary>
        private static int? TakeInstancePrefix(string message, out string rest)
        {
            rest = message;
            const string prefix = "[PID ";
            if (!message.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }

            var end = message.IndexOf(']', prefix.Length);
            if (end < 0
                || !int.TryParse(message.Substring(prefix.Length, end - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var processId))
            {
                return null;
            }

            rest = message.Substring(end + 1).TrimStart();
            return processId;
        }

        private static McpActivityCategory CategoryOf(string text)
        {
            var tiaMarkers = new[] { "TIA", "Attached to", "Started new", "Disconnected", "Idle detach", "Force-killed", "Openness", "session" };
            return tiaMarkers.Any(m => text.IndexOf(m, StringComparison.Ordinal) >= 0)
                ? McpActivityCategory.Tia
                : McpActivityCategory.System;
        }

        private static McpActivitySeverity SeverityOf(string textOrLevel)
        {
            var text = textOrLevel ?? string.Empty;
            if (string.Equals(text, "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                return McpActivitySeverity.Error;
            }

            if (string.Equals(text, "WARN", StringComparison.OrdinalIgnoreCase))
            {
                return McpActivitySeverity.Warning;
            }

            var warningMarkers = new[] { "failed", "lost", "invalid", "must differ", "not found", "timed out", "hung", "error" };
            return warningMarkers.Any(m => text.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0)
                ? McpActivitySeverity.Warning
                : McpActivitySeverity.Info;
        }

        private static string Text(Dictionary<string, object> values, string key)
        {
            if (!values.TryGetValue(key, out var value) || value == null)
            {
                return null;
            }

            var text = Convert.ToString(value, CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(text) ? null : text;
        }

        private static long? Long(Dictionary<string, object> values, string key)
        {
            if (!values.TryGetValue(key, out var value) || value == null)
            {
                return null;
            }

            switch (value)
            {
                case long l:
                    return l;
                case int i:
                    return i;
                default:
                    return long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                        ? parsed
                        : (long?)null;
            }
        }

        private static int? Int(Dictionary<string, object> values, string key)
        {
            var value = Long(values, key);
            return value.HasValue && value.Value > 0 && value.Value <= int.MaxValue ? (int)value.Value : (int?)null;
        }

        private static IReadOnlyList<McpActivityField> Fields(Dictionary<string, object> values, string key)
        {
            if (!values.TryGetValue(key, out var value))
            {
                return Array.Empty<McpActivityField>();
            }

            switch (value)
            {
                case IEnumerable<KeyValuePair<string, string>> pairs:
                    return pairs.Select(p => new McpActivityField(p.Key, p.Value)).ToList();
                default:
                    return Array.Empty<McpActivityField>();
            }
        }

        private static IReadOnlyList<string> Strings(Dictionary<string, object> values, string key)
        {
            return values.TryGetValue(key, out var value) && value is IEnumerable<string> items
                ? items.ToList()
                : (IReadOnlyList<string>)Array.Empty<string>();
        }
    }
}
