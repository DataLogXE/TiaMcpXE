// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class McpActivityFeedTests
    {
        private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.FromHours(2));

        [TestMethod]
        public void FileLogSkipsDetailFields()
        {
            var line = McpFileLog.FormatLine(
                T0,
                "INFO",
                "call.end",
                new (string, object)[] { ("id", 1L), ("result", new McpLogDetail("{\"big\":true}")), ("outcome", "ok") });
            Assert.AreEqual("2026-10-15T09:00:00.000+02:00 INFO call.end id=1 outcome=ok", line);
        }

        [TestMethod]
        public void RedactArgumentsSortsAndMasksSecrets()
        {
            var redacted = McpFileLog.RedactArguments(new Dictionary<string, string> { ["path"] = "C:\\a.ap21", ["safetyPassword"] = "x" });
            CollectionAssert.AreEqual(new[] { "path", "safetyPassword" }, redacted.Select(p => p.Key).ToArray());
            Assert.AreEqual("***", redacted[1].Value);
        }

        [TestMethod]
        public void CallStartAndEndMergeIntoOneEntry()
        {
            var feed = new McpActivityFeed();
            var started = Start(feed, 7, "TiaInstance", "attach", ("processId", "22916"));
            Assert.AreEqual(McpActivitySeverity.Running, started.Severity);
            Assert.AreEqual(1, feed.RunningCount);

            var ended = feed.Apply(T0.AddMilliseconds(212), "INFO", "call.end", new (string, object)[]
            {
                ("id", 7L), ("tool", "TiaInstance"), ("op", "attach"), ("queueMs", 4L), ("execMs", 187L), ("durationMs", 212L),
                ("outcome", "ok"), ("chars", 13), ("result", new McpLogDetail("{\"ok\":true}")),
                ("notices", new McpLogDetail(new[] { "Auto-attached." }))
            });

            Assert.AreSame(started, ended);
            Assert.AreEqual(1, feed.Entries.Count);
            Assert.AreEqual(McpActivitySeverity.Success, ended.Severity);
            Assert.AreEqual("OK", ended.StatusText);
            Assert.AreEqual("TiaInstance · attach", ended.Title);
            Assert.AreEqual("processId: 22916", ended.Message);
            Assert.AreEqual("212 ms", ended.DurationText);
            Assert.AreEqual(187L, ended.ExecMs);
            Assert.AreEqual("Auto-attached.", ended.Notices.Single());
            StringAssert.Contains(ended.ResultDisplayText, "\"ok\": true");
            Assert.AreEqual(0, feed.RunningCount);
            Assert.AreEqual(1, feed.CallCount);
            CollectionAssert.AreEqual(new[] { "Call started", "Call finished: OK after 212 ms" }, ended.Events.Select(e => e.Text).ToArray());
        }

        [TestMethod]
        public void ErrorCallShowsCodeMessageAndHint()
        {
            var feed = new McpActivityFeed();
            Start(feed, 3, "TiaPlcSoftware", "compile");
            var entry = feed.Apply(T0.AddSeconds(2), "WARN", "call.end", new (string, object)[]
            {
                ("id", 3L), ("outcome", "error"), ("errorCode", "NOT_CONSISTENT"), ("durationMs", 2100L),
                ("message", "FB1 is not consistent."), ("hint", "Compile the block first.")
            });

            Assert.AreEqual(McpActivitySeverity.Error, entry.Severity);
            Assert.AreEqual("NOT_CONSISTENT: FB1 is not consistent.", entry.Message);
            Assert.AreEqual("Compile the block first.", entry.Hint);
            Assert.IsTrue(entry.HasErrorDetails);
            Assert.AreEqual("2.1 s", entry.DurationText);
            Assert.AreEqual(1, feed.ProblemCount);
            StringAssert.Contains(entry.SearchText, "not_consistent");
        }

        [TestMethod]
        public void DetachedCallIsCompletedByJobEvent()
        {
            var feed = new McpActivityFeed();
            Start(feed, 9, "TiaProject", "compile");
            var entry = feed.Apply(T0.AddSeconds(25), "WARN", "call.end", new (string, object)[]
            {
                ("id", 9L), ("outcome", "detached"), ("job", "job-1"), ("durationMs", 25000L)
            });
            Assert.AreEqual(McpActivitySeverity.Running, entry.Severity);
            Assert.AreEqual("Running in background", entry.StatusText);
            Assert.AreEqual("job-1", entry.JobId);

            feed.Tick(T0.AddSeconds(30));
            Assert.AreEqual("30.0 s", entry.DurationText);

            var done = feed.Apply(T0.AddSeconds(40), "INFO", "job.complete", new (string, object)[]
            {
                ("job", "job-1"), ("status", McpJobStatus.Succeeded), ("execMs", 39000L), ("result", new McpLogDetail("{\"state\":\"Completed\"}"))
            });

            Assert.AreSame(entry, done);
            Assert.AreEqual(1, feed.Entries.Count);
            Assert.AreEqual(McpActivitySeverity.Success, done.Severity);
            Assert.AreEqual("40.0 s", done.DurationText);
            StringAssert.Contains(done.ResultText, "Completed");
            Assert.AreEqual(0, feed.RunningCount);
        }

        [TestMethod]
        public void MethodReceivedIsFoldedIntoTheRunningCall()
        {
            var feed = new McpActivityFeed();
            var call = Start(feed, 1, "TiaInstance", "info", method: "tia.instance.info");

            var folded = feed.AddMessage(T0, "[09:00:00] MCP method received: tia.instance.info");
            Assert.AreSame(call, folded);
            Assert.AreEqual(1, feed.Entries.Count);
            Assert.IsTrue(call.Events.Any(e => e.Text == "Bridge received tia.instance.info"));

            var untracked = feed.AddMessage(T0, "[09:00:01] MCP method received: tia.project.list");
            Assert.AreEqual(2, feed.Entries.Count);
            Assert.AreEqual("tia.project.list", untracked.Title);
            Assert.AreEqual(McpActivityCategory.Call, untracked.Category);
        }

        [TestMethod]
        public void MessagesGetCategoryAndSeverityWithoutClockPrefix()
        {
            var feed = new McpActivityFeed();
            var lost = feed.AddMessage(T0, "[09:00:00] TIA session lost: process exited");
            Assert.AreEqual("TIA session lost: process exited", lost.Title);
            Assert.AreEqual(McpActivityCategory.Tia, lost.Category);
            Assert.AreEqual(McpActivitySeverity.Warning, lost.Severity);

            var started = feed.AddMessage(T0, "MCP-HTTP: http://127.0.0.1:47124/mcp", McpActivitySeverity.Success, McpActivityCategory.System);
            Assert.AreEqual(McpActivitySeverity.Success, started.Severity);
            Assert.AreEqual(2, feed.SystemCount);
            Assert.AreSame(started, feed.Entries[0], "Newest entries come first.");
        }

        [TestMethod]
        public void CapacityDropsOldestEntries()
        {
            var feed = new McpActivityFeed(capacity: 3);
            for (var i = 0; i < 5; i++)
            {
                feed.AddMessage(T0.AddSeconds(i), "message " + i);
            }

            CollectionAssert.AreEqual(new[] { "message 4", "message 3", "message 2" }, feed.Entries.Select(e => e.Title).ToArray());
        }

        [TestMethod]
        public void SpilledResultExposesFileAndJsonIsValid()
        {
            var feed = new McpActivityFeed();
            Start(feed, 2, "TiaPlcSoftware", "list", ("path", "C:\\p\\a.ap21"));
            var spilled = JsonSerializer.Serialize(new { truncated = true, fullResultPath = "C:\\Temp\\r.json" });
            var entry = feed.Apply(T0.AddSeconds(1), "INFO", "call.end", new (string, object)[]
            {
                ("id", 2L), ("outcome", "ok"), ("result", new McpLogDetail(spilled))
            });

            Assert.AreEqual("C:\\Temp\\r.json", entry.ResultFilePath);
            using (var doc = JsonDocument.Parse(entry.ToJson()))
            {
                Assert.AreEqual("TiaPlcSoftware · list", doc.RootElement.GetProperty("title").GetString());
                Assert.AreEqual("C:\\p\\a.ap21", doc.RootElement.GetProperty("arguments").GetProperty("path").GetString());
                Assert.IsTrue(doc.RootElement.GetProperty("result").GetProperty("truncated").GetBoolean());
            }

            StringAssert.Contains(entry.ToText(), "Result file: C:\\Temp\\r.json");
        }

        [TestMethod]
        public async Task DispatcherEventsProduceAnErrorEntryWithDetails()
        {
            var log = new RecordingLog();
            var dispatcher = new McpJsonRpcDispatcher(
                (call, ct) => Task.FromException<object>(new TiaMcpException(McpErrorCodes.NotConsistent, "FB1 is not consistent.")),
                "TiaMcpXE-Test",
                new McpDispatcherOptions { Log = log });

            var request = JsonSerializer.SerializeToElement(new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "tools/call",
                @params = new { name = "TiaServer", arguments = new { operation = "ping" } }
            });
            await dispatcher.HandleAsync(request, CancellationToken.None).ConfigureAwait(false);

            var feed = new McpActivityFeed();
            foreach (var (level, eventName, fields) in log.Events)
            {
                feed.Apply(T0, level, eventName, fields);
            }

            var entry = feed.Entries.Single();
            Assert.AreEqual(McpActivitySeverity.Error, entry.Severity);
            Assert.AreEqual("NOT_CONSISTENT", entry.ErrorCode);
            Assert.AreEqual("FB1 is not consistent.", entry.ErrorMessage);
            Assert.IsTrue(entry.HasHint, "The mapper's hint reaches the activity log.");
            Assert.AreEqual("TiaServer · ping", entry.Title);
            StringAssert.Contains(entry.ResultText, "NOT_CONSISTENT");
        }

        [TestMethod]
        public void RoutedCallsAndSessionMessagesAreCountedPerInstance()
        {
            var feed = new McpActivityFeed();
            var call = Start(feed, 5, "TiaProject", "list");
            Assert.IsNull(call.InstanceProcessId, "The instance is unknown until the router picks it.");

            feed.Apply(T0.AddMilliseconds(5), "INFO", "call.route", new (string, object)[] { ("id", 5L), ("instance", 4711) });
            Assert.AreEqual(4711, call.InstanceProcessId);
            Assert.AreEqual(1, feed.CountsFor(4711).Running);

            var message = feed.AddMessage(T0.AddSeconds(1), "[PID 4711] [09:00:01] Attached to TIA Portal process 4711.");
            Assert.AreEqual(4711, message.InstanceProcessId);
            Assert.AreEqual("Attached to TIA Portal process 4711.", message.Title);
            Assert.IsNull(feed.AddMessage(T0.AddSeconds(2), "Server ready.").InstanceProcessId);

            feed.Apply(T0.AddSeconds(3), "INFO", "call.end", new (string, object)[]
            {
                ("id", 5L), ("outcome", "ok"), ("instance", 4711), ("client", "claude-code (1a2b3c4d)"), ("durationMs", 3000L)
            });

            CollectionAssert.AreEqual(new[] { 4711 }, feed.InstanceIds.ToArray());
            Assert.AreEqual(3, feed.CountsFor(null).Total);
            Assert.AreEqual(2, feed.CountsFor(4711).Total);
            Assert.AreEqual(1, feed.CountsFor(4711).Calls);
            Assert.AreEqual(0, feed.CountsFor(4711).Running);
            Assert.AreEqual(0, feed.CountsFor(999).Total);
            Assert.AreEqual("claude-code (1a2b3c4d)", call.Client);
            StringAssert.Contains(call.ToText(), "TIA instance: PID 4711");
            using (var doc = JsonDocument.Parse(call.ToJson()))
            {
                Assert.AreEqual(4711, doc.RootElement.GetProperty("instance").GetInt32());
            }

            feed.Clear();
            Assert.AreEqual(0, feed.InstanceIds.Count);
        }

        [TestMethod]
        public async Task DispatcherLogsTheInstanceAndClientOfARoutedCall()
        {
            var log = new RecordingLog();
            var dispatcher = new McpJsonRpcDispatcher(
                (call, ct) =>
                {
                    call.TargetProcessId = 1234;
                    return Task.FromResult<object>(new { ok = true });
                },
                "TiaMcpXE-Test",
                new McpDispatcherOptions { Log = log });

            var request = JsonSerializer.SerializeToElement(new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "tools/call",
                @params = new { name = "TiaServer", arguments = new { operation = "ping" } }
            });
            await dispatcher.HandleAsync(request, CancellationToken.None).ConfigureAwait(false);

            Assert.IsTrue(log.Events.Any(e => e.EventName == "call.route"), "Routing is logged while the call runs.");
            var feed = new McpActivityFeed();
            foreach (var (level, eventName, fields) in log.Events)
            {
                feed.Apply(T0, level, eventName, fields);
            }

            var entry = feed.Entries.Single();
            Assert.AreEqual(1234, entry.InstanceProcessId);
            Assert.IsFalse(string.IsNullOrEmpty(entry.Client));
        }

        private static McpActivityEntry Start(
            McpActivityFeed feed,
            long id,
            string tool,
            string operation,
            (string Key, string Value) argument = default,
            string method = null)
        {
            var arguments = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("operation", operation) };
            if (argument.Key != null)
            {
                arguments.Add(new KeyValuePair<string, string>(argument.Key, argument.Value));
            }

            return feed.Apply(T0, "INFO", "call.start", new (string, object)[]
            {
                ("id", id), ("tool", tool), ("op", operation), ("method", method), ("arguments", new McpLogDetail(arguments))
            });
        }

        private sealed class RecordingLog : IMcpLog
        {
            private readonly object _gate = new object();
            private readonly List<(string, string, (string Key, object Value)[])> _events = new List<(string, string, (string Key, object Value)[])>();

            public IReadOnlyList<(string Level, string EventName, (string Key, object Value)[] Fields)> Events
            {
                get
                {
                    lock (_gate)
                    {
                        return _events.ToList();
                    }
                }
            }

            public void Write(string level, string eventName, params (string Key, object Value)[] fields)
            {
                lock (_gate)
                {
                    _events.Add((level, eventName, fields));
                }
            }
        }
    }
}
