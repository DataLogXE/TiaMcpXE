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
    /// <summary>TiaServer(callStats): evaluation of recorded calls for the target criteria 4, 6 and 9.</summary>
    [TestClass]
    public sealed class McpCallStatisticsTests
    {
        [TestMethod]
        public void Compute_CountsErrorsCorrectionsAndInternalErrors()
        {
            var calls = new[]
            {
                Call(1, "a", "TiaPlcSoftware", "create", "error", errorCode: "INVALID_ARGUMENT"),
                Call(2, "a", "TiaPlcSoftware", "help", "ok"),
                Call(3, "a", "TiaPlcSoftware", "create", "ok", objectKind: "block"),
                Call(4, "a", "TiaDevice", "create", "error", errorCode: "ALREADY_EXISTS"),
                Call(5, "a", "TiaDevice", "list", "ok"),
                Call(6, "b", "TiaProject", "open", "error", errorCode: "INTERNAL_ERROR"),
                Call(7, "b", "TiaProject", "open", "error", errorCode: "NOT_FOUND"),
                Call(8, "b", "TiaProject", "list", "ok")
            };

            var stats = McpCallStatistics.Compute(calls);

            Assert.AreEqual(8, stats["callCount"]);
            Assert.AreEqual(2, stats["clientCount"]);
            Assert.AreEqual(4, stats["errorCount"]);
            Assert.AreEqual(50.0m, stats["errorRatePercent"]);
            Assert.AreEqual(1, stats["correctedCount"], "only the create of client a was retried successfully");
            Assert.AreEqual(25.0m, stats["correctionRatePercent"]);
            Assert.AreEqual(2, stats["notRetriedCount"], "TiaDevice(create) and the second TiaProject(open) were not retried");
            Assert.AreEqual(1, stats["internalErrorCount"]);
        }

        [TestMethod]
        public void Compute_IgnoresOtherClientsWhenLookingForTheRetry()
        {
            var calls = new[]
            {
                Call(1, "a", "TiaProject", "open", "error", errorCode: "NOT_FOUND"),
                Call(2, "b", "TiaProject", "open", "ok"),
                Call(3, "a", "TiaProject", "open", "ok")
            };

            var stats = McpCallStatistics.Compute(calls);

            Assert.AreEqual(1, stats["correctedCount"]);
        }

        [TestMethod]
        public void Compute_GivesTimingsPerOperationClassWithoutJobs()
        {
            var calls = new List<JsonElement>();
            for (var i = 1; i <= 20; i++)
            {
                calls.Add(Call(i, "a", "TiaProject", "list", "ok", durationMs: i * 10, execMs: i * 10 - 5, queueMs: 1));
            }

            calls.Add(Call(21, "a", "TiaProject", "save", "ok", durationMs: 500, execMs: 450, queueMs: 0));
            calls.Add(Call(22, "a", "TiaPlcSoftware", "delete", "ok", objectKind: "block", durationMs: 900, execMs: 880, queueMs: 0));
            calls.Add(Call(23, "a", "TiaProject", "list", "detached", durationMs: 25000));

            var stats = McpCallStatistics.Compute(calls);
            var timings = JsonDocument.Parse(JsonSerializer.Serialize(stats["timings"])).RootElement.EnumerateArray()
                .ToDictionary(t => t.GetProperty("operationClass").GetString());

            Assert.AreEqual(1, stats["jobCount"]);
            Assert.AreEqual(20, timings["read"].GetProperty("count").GetInt32(), "the detached call is not timed");
            Assert.AreEqual(100, timings["read"].GetProperty("medianMs").GetInt64());
            Assert.AreEqual(190, timings["read"].GetProperty("p95Ms").GetInt64());
            Assert.AreEqual(4, timings["read"].GetProperty("serverOverheadMedianMs").GetInt64());
            Assert.AreEqual(1, timings["write"].GetProperty("count").GetInt32());
            Assert.AreEqual(1, timings["destructive"].GetProperty("count").GetInt32());
        }

        [TestMethod]
        public void ClassifyOperation_UsesTheRegistryFlagsAndTheObjectKind()
        {
            Assert.AreEqual(McpCallStatistics.ReadClass, McpCallStatistics.ClassifyOperation("TiaProject", "list", null));
            Assert.AreEqual(McpCallStatistics.ReadClass, McpCallStatistics.ClassifyOperation("TiaPlcSoftware", "help", null));
            Assert.AreEqual(McpCallStatistics.WriteClass, McpCallStatistics.ClassifyOperation("TiaProject", "save", null));
            Assert.AreEqual(McpCallStatistics.DestructiveClass, McpCallStatistics.ClassifyOperation("TiaPlcSoftware", "delete", "block"));
            Assert.AreEqual(McpCallStatistics.ReadClass, McpCallStatistics.ClassifyOperation("TiaPlcSoftware", "get", "watchTable"));
        }

        [TestMethod]
        public void Quantile_UsesNearestRank()
        {
            var values = new long[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };

            Assert.AreEqual(5L, McpCallStatistics.Quantile(values, 0.5));
            Assert.AreEqual(10L, McpCallStatistics.Quantile(values, 0.95));
            Assert.IsNull(McpCallStatistics.Quantile(new long[0], 0.5));
        }

        [TestMethod]
        public void LoadCalls_ReadsTheTranscriptFilesOldestFirst()
        {
            var root = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "callstats-" + Guid.NewGuid().ToString("N"));
            var day = Path.Combine(root, DateTime.Today.ToString("yyyyMMdd"));
            Directory.CreateDirectory(day);
            try
            {
                File.WriteAllLines(Path.Combine(day, "ClientA__server.jsonl"), new[] { Call(2, "a", "TiaInstance", "acquire", "ok").GetRawText() });
                File.WriteAllLines(Path.Combine(day, "ClientA__tia42.jsonl"), new[] { Call(1, "a", "TiaProject", "list", "ok").GetRawText() });

                var calls = McpTranscriptLog.LoadCalls("ClientA", null, 1, root, out var sourceFiles);

                Assert.AreEqual(2, sourceFiles);
                CollectionAssert.AreEqual(new[] { "list", "acquire" }, calls.Select(c => c.GetProperty("op").GetString()).ToArray());
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static JsonElement Call(
            int second,
            string clientId,
            string tool,
            string operation,
            string outcome,
            string errorCode = null,
            string objectKind = null,
            long durationMs = 10,
            long? execMs = null,
            long? queueMs = null)
        {
            var record = new Dictionary<string, object>
            {
                ["startedAt"] = new DateTime(2026, 11, 9, 10, 0, 0).AddSeconds(second).ToString("o"),
                ["tool"] = tool,
                ["op"] = operation,
                ["clientId"] = clientId,
                ["arguments"] = objectKind == null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["objectKind"] = objectKind },
                ["outcome"] = outcome,
                ["durationMs"] = durationMs
            };
            if (errorCode != null)
            {
                record["errorCode"] = errorCode;
            }

            if (execMs.HasValue)
            {
                record["execMs"] = execMs.Value;
            }

            if (queueMs.HasValue)
            {
                record["queueMs"] = queueMs.Value;
            }

            return JsonDocument.Parse(JsonSerializer.Serialize(record)).RootElement.Clone();
        }
    }
}
