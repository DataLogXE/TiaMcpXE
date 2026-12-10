// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>TiaBatch(run) and the expectedContentHash parsing of TiaPlcSoftware writes.</summary>
    [TestClass]
    public sealed class McpBatchTests
    {
        [TestMethod]
        public async Task BatchRunsEveryCallInOrderAndLabelsResults()
        {
            var seen = new ConcurrentQueue<string>();
            var dispatcher = new McpJsonRpcDispatcher(Recording(seen, failOn: null), "TiaMcpXE-Test", Options());
            var calls = "[{\"id\":\"a\",\"tool\":\"TiaProject\",\"operation\":\"list\"},"
                + "{\"tool\":\"TiaPlcSoftware\",\"operation\":\"list\",\"objectKind\":\"block\"}]";
            var (text, isError) = await CallAsync(dispatcher, "TiaBatch", new { operation = "run", calls }).ConfigureAwait(false);
            Assert.IsFalse(isError, text);
            using (var doc = JsonDocument.Parse(text))
            {
                var root = doc.RootElement;
                Assert.AreEqual(2, root.GetProperty("succeeded").GetInt32());
                var results = root.GetProperty("results");
                Assert.AreEqual("a", results[0].GetProperty("id").GetString());
                Assert.AreEqual("2", results[1].GetProperty("id").GetString(), "A call without id is labelled with its position.");
                Assert.AreEqual("block", results[1].GetProperty("objectKind").GetString());
                Assert.AreEqual("tia.project.list", results[0].GetProperty("result").GetProperty("method").GetString());
            }

            CollectionAssert.AreEqual(new[] { "tia.project.list", "tia.project.plc.block.list" }, seen.ToArray());
        }

        [TestMethod]
        public async Task BatchStopsAtTheFirstFailureAndSkipsTheRest()
        {
            var seen = new ConcurrentQueue<string>();
            var dispatcher = new McpJsonRpcDispatcher(Recording(seen, failOn: "tia.project.save"), "TiaMcpXE-Test", Options());
            var calls = "[{\"tool\":\"TiaProject\",\"operation\":\"list\"},{\"tool\":\"TiaProject\",\"operation\":\"save\"},"
                + "{\"tool\":\"TiaProject\",\"operation\":\"compile\"}]";
            var (text, _) = await CallAsync(dispatcher, "TiaBatch", new { operation = "run", calls }).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(text))
            {
                var root = doc.RootElement;
                Assert.AreEqual(1, root.GetProperty("succeeded").GetInt32());
                Assert.AreEqual(1, root.GetProperty("failed").GetInt32());
                Assert.AreEqual(1, root.GetProperty("skipped").GetInt32());
                var results = root.GetProperty("results");
                Assert.AreEqual("CONTENT_CHANGED", results[1].GetProperty("error").GetProperty("errorCode").GetString());
                Assert.AreEqual("skipped", results[2].GetProperty("status").GetString());
            }

            Assert.AreEqual(2, seen.Count, "compile never reached the bridge.");

            var (continued, _) = await CallAsync(
                dispatcher, "TiaBatch", new { operation = "run", calls, continueOnError = true }).ConfigureAwait(false);
            StringAssert.Contains(continued, "\"succeeded\":2");
        }

        [TestMethod]
        public async Task InvalidCallRejectsTheWholeBatchBeforeAnythingRuns()
        {
            var seen = new ConcurrentQueue<string>();
            var dispatcher = new McpJsonRpcDispatcher(Recording(seen, failOn: null), "TiaMcpXE-Test", Options());
            var calls = "[{\"tool\":\"TiaProject\",\"operation\":\"list\"},{\"tool\":\"TiaProject\",\"operation\":\"save\",\"bogus\":\"1\"}]";
            var (text, isError) = await CallAsync(dispatcher, "TiaBatch", new { operation = "run", calls }).ConfigureAwait(false);
            Assert.IsTrue(isError);
            StringAssert.Contains(text, "calls[1]");
            StringAssert.Contains(text, "bogus");
            Assert.AreEqual(0, seen.Count);
        }

        [TestMethod]
        public void BatchRefusesNestedJobAndHelpCallsAndTooManyCalls()
        {
            foreach (var bad in new[]
            {
                "[{\"tool\":\"TiaBatch\",\"operation\":\"run\",\"calls\":[]}]",
                "[{\"tool\":\"TiaJob\",\"operation\":\"list\"}]",
                "[{\"tool\":\"TiaProject\",\"operation\":\"help\"}]",
                "[{\"operation\":\"list\"}]",
                "[{\"id\":\"x\",\"tool\":\"TiaProject\",\"operation\":\"list\"},{\"id\":\"x\",\"tool\":\"TiaProject\",\"operation\":\"list\"}]",
                "[]",
                "{}"
            })
            {
                Assert.ThrowsException<ArgumentException>(() => McpJsonRpcDispatcher.ValidateBatchCalls(bad, null), bad);
            }

            var tooMany = "[" + string.Join(",", Enumerable.Repeat("{\"tool\":\"TiaProject\",\"operation\":\"list\"}", McpToolRegistry.MaxBatchCalls + 1)) + "]";
            Assert.ThrowsException<ArgumentException>(() => McpJsonRpcDispatcher.ValidateBatchCalls(tooMany, null));
        }

        [TestMethod]
        public void BatchDefaultsObjectKindAndInstanceLikeSingleCalls()
        {
            var items = McpJsonRpcDispatcher.ValidateBatchCalls(
                "[{\"tool\":\"TiaPlcSoftware\",\"operation\":\"tagCreate\",\"name\":\"T\",\"tagName\":\"A\",\"dataType\":\"Bool\",\"logicalAddress\":\"%M0.0\"}]",
                "1234");
            Assert.AreEqual(1, items.Count);
            Assert.AreEqual("tagTable", items[0].ObjectKind);
        }

        [TestMethod]
        public void ExpectedContentHashTakesAHashForNameOrAMapOfNames()
        {
            var single = TiaOpennessPlcSoftwareOperations.ParseExpectedContentHashes("ABC", "FB_Pump", "m");
            Assert.AreEqual("ABC", single["fb_pump"]);

            var map = TiaOpennessPlcSoftwareOperations.ParseExpectedContentHashes("{\"FB_A\":\"1\",\"FB_B\":\"absent\"}", null, "m");
            Assert.AreEqual(2, map.Count);
            Assert.AreEqual(TiaOpennessPlcSoftwareOperations.AbsentContentHash, map["FB_B"]);

            Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.ParseExpectedContentHashes("ABC", null, "m"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.ParseExpectedContentHashes("{\"FB_A\":1}", null, "m"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.ParseExpectedContentHashes("{", null, "m"));
        }

        [TestMethod]
        public void ContentHashKindFollowsTheBridgeMethod()
        {
            Assert.AreEqual("block", TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod("tia.project.plc.block.network.write"));
            Assert.AreEqual("tagTable", TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod("tia.project.plc.tag_table.tag.set"));
            Assert.AreEqual("type", TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod("tia.project.plc.type.import"));
            Assert.AreEqual("watchTable", TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod("tia.project.plc.watch_table.entry.add"));
            Assert.IsNull(TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod("tia.project.plc.technology_object.delete"));
            Assert.IsNull(TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod("tia.project.save"));
        }

        [TestMethod]
        public void PlcWritesOfHashableKindsDocumentExpectedContentHash()
        {
            var tool = McpToolRegistry.Tools.Single(t => t.Name == "TiaPlcSoftware");
            foreach (var op in new[] { ("networkWrite", "block"), ("import", "type"), ("tagSet", "tagTable"), ("entryAdd", "watchTable"), ("delete", "block") })
            {
                var operation = tool.Operations.Single(o => o.Operation == op.Item1 && o.ObjectKind == op.Item2);
                Assert.IsTrue(operation.Parameters.Any(p => p.Name == "expectedContentHash"), op.ToString());
            }

            Assert.IsFalse(tool.Operations.Where(o => o.ReadOnly).Any(o => o.Parameters.Any(p => p.Name == "expectedContentHash")));
            Assert.IsFalse(tool.Operations.Where(o => o.ObjectKind == "technologyObject").Any(o => o.Parameters.Any(p => p.Name == "expectedContentHash")));
        }

        /// <summary>
        /// Bug report: TiaProjectFile(list) and (get) rejected every call because the dispatcher took objectKind as routing
        /// key. objectKind is their own argument and must reach the bridge, directly and inside TiaBatch.
        /// </summary>
        [TestMethod]
        public async Task ProjectFileListAndGetReceiveTheirObjectKind()
        {
            var seen = new ConcurrentQueue<string>();
            var dispatcher = new McpJsonRpcDispatcher(
                (call, ct) =>
                {
                    call.Arguments.TryGetValue("objectKind", out var kind);
                    seen.Enqueue(call.BridgeMethod + ":" + kind);
                    call.OnStarted();
                    call.OnCompleted();
                    return Task.FromResult<object>(new { method = call.BridgeMethod });
                },
                "TiaMcpXE-Test",
                Options());

            var (list, listError) = await CallAsync(dispatcher, "TiaProjectFile", new { operation = "list", objectKind = "faceplate", path = "C:\\P" }).ConfigureAwait(false);
            Assert.IsFalse(listError, list);
            var (get, getError) = await CallAsync(dispatcher, "TiaProjectFile", new { operation = "get", objectKind = "faceplate", name = "FP_A", path = "C:\\P" }).ConfigureAwait(false);
            Assert.IsFalse(getError, get);
            var calls = "[{\"tool\":\"TiaProjectFile\",\"operation\":\"get\",\"objectKind\":\"faceplate\",\"name\":\"FP_A\",\"path\":\"C:\\\\P\"}]";
            var (batch, batchError) = await CallAsync(dispatcher, "TiaBatch", new { operation = "run", calls }).ConfigureAwait(false);
            Assert.IsFalse(batchError, batch);

            CollectionAssert.AreEqual(
                new[] { "projectfile.list:faceplate", "projectfile.get:faceplate", "projectfile.get:faceplate" },
                seen.ToArray());

            var (missing, missingError) = await CallAsync(dispatcher, "TiaProjectFile", new { operation = "list", path = "C:\\P" }).ConfigureAwait(false);
            Assert.IsTrue(missingError);
            StringAssert.Contains(missing, "(see kinds)", "the error quotes the whole parameter description");
        }

        private static McpDispatcherOptions Options()
        {
            return new McpDispatcherOptions { SyncWait = TimeSpan.FromSeconds(10) };
        }

        private static McpJsonRpcDispatcher.TrackedBridgeInvoker Recording(ConcurrentQueue<string> seen, string failOn)
        {
            return (call, ct) =>
            {
                seen.Enqueue(call.BridgeMethod);
                call.OnStarted();
                call.OnCompleted();
                if (call.BridgeMethod == failOn)
                {
                    return Task.FromException<object>(new TiaMcpException(McpErrorCodes.ContentChanged, "changed"));
                }

                return Task.FromResult<object>(new { method = call.BridgeMethod });
            };
        }

        private static async Task<(string Text, bool IsError)> CallAsync(McpJsonRpcDispatcher dispatcher, string tool, object arguments)
        {
            var request = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } });
            var response = await dispatcher.HandleAsync(request, CancellationToken.None).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(response)))
            {
                var result = doc.RootElement.GetProperty("result");
                return (result.GetProperty("content")[0].GetProperty("text").GetString(), result.GetProperty("isError").GetBoolean());
            }
        }
    }
}
