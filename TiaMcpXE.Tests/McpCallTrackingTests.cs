// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class McpCallTrackingTests
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions();

        [TestMethod]
        public void AppendFieldsAddsPropertiesToObjects()
        {
            var fields = new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("durationMs", 12L),
                new KeyValuePair<string, object>("notices", new[] { "a" })
            };
            Assert.AreEqual("{\"ok\":true,\"durationMs\":12,\"notices\":[\"a\"]}", McpToolResultText.AppendFields("{\"ok\":true}", fields, Options));
            Assert.AreEqual("{\"durationMs\":12,\"notices\":[\"a\"]}", McpToolResultText.AppendFields("{}", fields, Options));
        }

        [TestMethod]
        public void AppendFieldsLeavesArraysScalarsAndExistingKeysAlone()
        {
            var fields = new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("durationMs", 5L) };
            Assert.AreEqual("[1,2]", McpToolResultText.AppendFields("[1,2]", fields, Options));
            Assert.AreEqual("\"x\"", McpToolResultText.AppendFields("\"x\"", fields, Options));
            Assert.AreEqual("{\"durationMs\":1}", McpToolResultText.AppendFields("{\"durationMs\":1}", fields, Options));
        }

        [TestMethod]
        public async Task TrackedDispatcherReportsTimingDefaultsAndNotices()
        {
            var dispatcher = new McpJsonRpcDispatcher(
                async (call, ct) =>
                {
                    await Task.Delay(30).ConfigureAwait(false);
                    call.OnStarted();
                    using (TiaMcpCallContext.Enter(call, ct))
                    {
                        TiaMcpCallContext.RecordDefault("path", "C:\\p\\a.ap21");
                        TiaMcpCallContext.AddNotice("Auto-attached to TIA Portal process 1.");
                    }

                    call.OnCompleted();
                    return new { ok = true };
                },
                "TiaMcpXE-Test",
                new McpDispatcherOptions());

            var text = await CallToolAsync(dispatcher, new { name = "TiaServer", arguments = new { operation = "ping" } }).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(text))
            {
                var root = doc.RootElement;
                Assert.IsTrue(root.GetProperty("ok").GetBoolean());
                Assert.IsTrue(root.GetProperty("durationMs").GetInt64() >= 25);
                Assert.IsTrue(root.GetProperty("queueMs").GetInt64() >= 25, "queueMs covers the delay before OnStarted.");
                Assert.AreEqual("C:\\p\\a.ap21", root.GetProperty("defaulted").GetProperty("path").GetString());
                Assert.AreEqual("Auto-attached to TIA Portal process 1.", root.GetProperty("notices")[0].GetString());
            }
        }

        [TestMethod]
        public async Task ErrorResultsCarryTiming()
        {
            var dispatcher = new McpJsonRpcDispatcher(
                (call, ct) => Task.FromException<object>(new TiaMcpException(McpErrorCodes.NotConsistent, "FB1 is not consistent.")),
                "TiaMcpXE-Test",
                new McpDispatcherOptions());
            var text = await CallToolAsync(dispatcher, new { name = "TiaServer", arguments = new { operation = "ping" } }).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(text))
            {
                Assert.AreEqual("NOT_CONSISTENT", doc.RootElement.GetProperty("errorCode").GetString());
                Assert.IsTrue(doc.RootElement.TryGetProperty("durationMs", out _));
            }
        }

        [TestMethod]
        public void CallContextIsNoOpOutsideACall()
        {
            TiaMcpCallContext.AddNotice("ignored");
            TiaMcpCallContext.RecordDefault("k", "v");
            TiaMcpCallContext.ReportProgress(1, 2);
            Assert.AreEqual(CancellationToken.None, TiaMcpCallContext.CancellationToken);
        }

        [TestMethod]
        public void LogLineFormatRedactsSecretsAndQuotesSpaces()
        {
            var line = McpFileLog.FormatLine(
                new DateTimeOffset(2026, 10, 14, 10, 11, 12, 345, TimeSpan.FromHours(2)),
                "info",
                "call.end",
                new (string, object)[] { ("tool", "TiaProject"), ("password", "geheim"), ("message", "a b"), ("skipped", null) });
            Assert.AreEqual("2026-10-14T10:11:12.345+02:00 INFO call.end tool=TiaProject password=*** message=\"a b\"", line);

            var args = McpFileLog.FormatArguments(new Dictionary<string, string> { ["name"] = "FB1", ["safetyPassword"] = "x" });
            Assert.AreEqual("name:FB1,safetyPassword:***", args);
        }

        [TestMethod]
        public void FileLogWritesAndRollsOverBySize()
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "log-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var log = new McpFileLog(directory, maxFileBytes: 200))
                {
                    for (var i = 0; i < 10; i++)
                    {
                        log.Write("INFO", "call.end", ("index", i), ("padding", new string('x', 40)));
                    }
                }

                var files = Directory.GetFiles(directory, "tiamcpxe-*.log");
                Assert.IsTrue(files.Length >= 2, "Size limit must start a new file.");
                var lines = files.SelectMany(File.ReadAllLines).ToArray();
                Assert.AreEqual(10, lines.Length);
                Assert.IsTrue(lines.All(l => l.Contains(" INFO call.end index=")));
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        [TestMethod]
        public void FileLogNeverThrowsForUnwritableDirectory()
        {
            var blocker = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "blocker-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(blocker));
            File.WriteAllText(blocker, "file, not a directory");
            try
            {
                using (var log = new McpFileLog(Path.Combine(blocker, "logs")))
                {
                    log.Write("INFO", "x");
                }
            }
            finally
            {
                File.Delete(blocker);
            }
        }

        private static async Task<string> CallToolAsync(McpJsonRpcDispatcher dispatcher, object parameters)
        {
            var request = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = parameters });
            var response = await dispatcher.HandleAsync(request, CancellationToken.None).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(response)))
            {
                return doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
            }
        }
    }
}
