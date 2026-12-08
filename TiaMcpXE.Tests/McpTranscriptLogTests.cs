// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Call transcripts per MCP client and TIA instance and their export: complete arguments and
    /// results, secrets redacted, one file per client and instance, export filtered by client and instance.
    /// </summary>
    [TestClass]
    public sealed class McpTranscriptLogTests
    {
        private string _directory;

        [TestInitialize]
        public void CreateDirectory()
        {
            _directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "TranscriptTests", Guid.NewGuid().ToString("N"));
        }

        [TestCleanup]
        public void DeleteDirectory()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }

        private static void Call(IMcpLog log, long id, string client, int? routedInstance, string resultText, string outcome = "ok")
        {
            log.Write("INFO", "call.start",
                ("id", id), ("tool", "TiaPlcSoftware"), ("op", "get"), ("kind", "block"), ("method", "tia.project.plc.block.get"),
                ("client", client), ("instance", null),
                ("arguments", new McpLogDetail(McpFileLog.RedactArguments(new Dictionary<string, string> { ["name"] = "Main", ["password"] = "secret" }))));
            if (routedInstance.HasValue)
            {
                log.Write("INFO", "call.route", ("id", id), ("instance", routedInstance.Value));
            }

            log.Write(outcome == "ok" ? "INFO" : "WARN", "call.end",
                ("id", id), ("tool", "TiaPlcSoftware"), ("op", "get"), ("client", client), ("instance", routedInstance),
                ("execMs", 12L), ("outcome", outcome), ("errorCode", outcome == "ok" ? null : "NOT_FOUND"),
                ("result", resultText == null ? null : new McpLogDetail(resultText)));
        }

        [TestMethod]
        public void CallsLandInOneFilePerClientAndInstanceWithFullResults()
        {
            using (var log = new McpTranscriptLog(_directory))
            {
                Call(log, 1, "Claude Code (aaaa1111)", 4711, "{\"name\":\"Main\",\"networkCount\":3}");
                Call(log, 2, "Claude Code (aaaa1111)", 4711, "{\"errorCode\":\"NOT_FOUND\"}", "error");
                Call(log, 3, "Cursor (bbbb2222)", 4711, "{\"ok\":true}");
                Call(log, 4, "Claude Code (aaaa1111)", 815, "{\"ok\":true}");
                Call(log, 5, "Claude Code (aaaa1111)", null, "{\"server\":true}");
            }

            var files = Directory.GetFiles(_directory, "*.jsonl", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(f => f).ToArray();
            CollectionAssert.AreEqual(
                new[] { "Claude_Code_(aaaa1111)__server.jsonl", "Claude_Code_(aaaa1111)__tia4711.jsonl", "Claude_Code_(aaaa1111)__tia815.jsonl", "Cursor_(bbbb2222)__tia4711.jsonl" },
                files);

            var lines = File.ReadAllLines(Directory.GetFiles(_directory, "Claude_Code_(aaaa1111)__tia4711.jsonl", SearchOption.AllDirectories).Single());
            Assert.AreEqual(2, lines.Length);
            var first = JsonDocument.Parse(lines[0]).RootElement;
            Assert.AreEqual(3, first.GetProperty("result").GetProperty("networkCount").GetInt32(), "The result is kept as JSON.");
            Assert.AreEqual("Main", first.GetProperty("arguments").GetProperty("name").GetString());
            Assert.AreNotEqual("secret", first.GetProperty("arguments").GetProperty("password").GetString(), "Secrets are redacted.");
            Assert.AreEqual(4711, first.GetProperty("instance").GetInt32(), "The routed instance is recorded.");
        }

        [TestMethod]
        public void ExportCollectsOneClientOnOneInstanceOldestFirst()
        {
            using (var log = new McpTranscriptLog(_directory))
            {
                Call(log, 1, "Claude Code (aaaa1111)", 4711, "{\"step\":1}");
                Call(log, 2, "Cursor (bbbb2222)", 4711, "{\"step\":2}");
                Call(log, 3, "Claude Code (aaaa1111)", 4711, "{\"step\":3}", "error");
                Call(log, 4, "Claude Code (aaaa1111)", 815, "{\"step\":4}");
            }

            var target = Path.Combine(_directory, "export.json");
            var export = McpTranscriptLog.Export("Claude Code (aaaa1111)", 4711, 1, _directory, target);

            Assert.AreEqual(2, export.CallCount);
            var root = JsonDocument.Parse(File.ReadAllText(target)).RootElement;
            Assert.AreEqual(1, root.GetProperty("errorCount").GetInt32());
            CollectionAssert.AreEqual(new[] { 1, 3 }, root.GetProperty("calls").EnumerateArray().Select(c => c.GetProperty("result").GetProperty("step").GetInt32()).ToArray());

            Assert.AreEqual(3, McpTranscriptLog.Export(null, 4711, 1, _directory, Path.Combine(_directory, "all.json")).CallCount, "All clients on one instance.");
            Assert.AreEqual(3, McpTranscriptLog.Export("aaaa1111", null, 1, _directory, Path.Combine(_directory, "client.json")).CallCount, "One client on all instances, by id fragment.");
        }

        [TestMethod]
        public void InstanceExportIncludesTheClientsCallsWithoutInstance()
        {
            // Live test: status, acquire and rejected calls (filed under __server) were missing.
            using (var log = new McpTranscriptLog(_directory))
            {
                Call(log, 1, "ClientA (cccc3333)", null, "{\"step\":1}");
                Call(log, 2, "ClientA (cccc3333)", 4711, "{\"step\":2}");
                Call(log, 3, "ClientA (cccc3333)", null, "{\"step\":3}", "error");
                Call(log, 4, "Cursor (bbbb2222)", null, "{\"step\":4}");
            }

            var export = McpTranscriptLog.Export("ClientA", 4711, 1, _directory, Path.Combine(_directory, "clienta.json"));
            Assert.AreEqual(3, export.CallCount);
            Assert.AreEqual(2, export.SourceFiles);
            Assert.AreEqual(3, McpTranscriptLog.Export(null, 4711, 1, _directory, Path.Combine(_directory, "all.json")).CallCount,
                "Calls without instance of a client that never used the instance stay out.");
        }
    }
}
