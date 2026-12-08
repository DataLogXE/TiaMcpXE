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
    /// <summary>
    /// Several MCP clients on one dispatcher: client identity on calls, request ids and cancellations scoped per client,
    /// the reserved instance argument, job lists per client, and the client registry lifecycle.
    /// </summary>
    [TestClass]
    public sealed class McpMultiClientTests
    {
        [TestMethod]
        public async Task CancellationOfOneClientLeavesTheSameRequestIdOfAnotherClientRunning()
        {
            var release = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatcher = new McpJsonRpcDispatcher((method, args, ct) => release.Task, "TiaMcpXE-Test");
            var first = new McpClientContext("client-a");
            var second = new McpClientContext("client-b");

            var callA = dispatcher.HandleAsync(Request(7, "tools/call", new { name = "TiaServer", arguments = new { operation = "status" } }), first, CancellationToken.None);
            var callB = dispatcher.HandleAsync(Request(7, "tools/call", new { name = "TiaServer", arguments = new { operation = "status" } }), second, CancellationToken.None);

            var cancel = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/cancelled",
                ["params"] = new { requestId = 7 }
            });
            Assert.IsNull(await dispatcher.HandleAsync(cancel, first, CancellationToken.None).ConfigureAwait(false));

            Assert.AreSame(callA, await Task.WhenAny(callA, Task.Delay(5000)).ConfigureAwait(false), "Client A's call ends at once.");
            StringAssert.Contains(JsonSerializer.Serialize(callA.Result), "Request cancelled.");
            Assert.IsFalse(callB.IsCompleted, "Client B's call with the same id keeps running.");

            release.TrySetResult(new { ok = true });
            StringAssert.Contains(JsonSerializer.Serialize(await callB.ConfigureAwait(false)), "ok");
        }

        [TestMethod]
        public async Task CallsCarryTheClientAndTheInstanceArgument()
        {
            McpBridgeCall seen = null;
            var dispatcher = new McpJsonRpcDispatcher(
                (call, ct) =>
                {
                    seen = call;
                    call.OnStarted();
                    call.OnCompleted();
                    return Task.FromResult<object>(new { ok = true });
                },
                "TiaMcpXE-Test",
                McpDispatcherOptions.Passthrough);
            var client = new McpClientContext("client-a", "Claude Code");

            var (_, isError) = await CallAsync(dispatcher, client, "TiaProject", new { operation = "list", instance = "4711" }).ConfigureAwait(false);

            Assert.IsFalse(isError);
            Assert.AreSame(client, seen.Client);
            Assert.AreEqual("4711", seen.Arguments[McpToolRegistry.InstanceKey]);
        }

        [TestMethod]
        public async Task InstanceArgumentIsRejectedOnToolsWithoutSession()
        {
            var dispatcher = new McpJsonRpcDispatcher((method, args, ct) => Task.FromResult<object>(new { ok = true }), "TiaMcpXE-Test");

            var (text, isError) = await CallAsync(dispatcher, new McpClientContext("client-a"), "TiaInstance", new { operation = "list", instance = "4711" })
                .ConfigureAwait(false);

            Assert.IsTrue(isError, "TiaInstance selects instances with processId, not instance.");
            StringAssert.Contains(text, "'instance'");
        }

        [TestMethod]
        public void SessionToolsPublishTheInstanceArgument()
        {
            foreach (var tool in McpToolRegistry.Tools)
            {
                var entry = JsonSerializer.SerializeToElement(McpToolRegistry.BuildToolList()).EnumerateArray()
                    .First(t => t.GetProperty("name").GetString() == tool.Name);
                var hasInstance = entry.GetProperty("inputSchema").GetProperty("properties").TryGetProperty(McpToolRegistry.InstanceKey, out _);
                Assert.AreEqual(tool.RequiresAttachedSession, hasInstance, tool.Name);
            }
        }

        [TestMethod]
        public async Task JobListShowsOwnJobsAndCountsOtherClients()
        {
            var release = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatcher = new McpJsonRpcDispatcher(
                (call, ct) =>
                {
                    call.OnStarted();
                    return release.Task;
                },
                "TiaMcpXE-Test",
                new McpDispatcherOptions { SyncWait = TimeSpan.FromMilliseconds(50) });
            var owner = new McpClientContext("client-a");
            var other = new McpClientContext("client-b");
            try
            {
                var (pending, _) = await CallAsync(dispatcher, owner, "TiaProject", new { operation = "compile" }).ConfigureAwait(false);
                StringAssert.Contains(pending, "jobId");

                var (ownList, _) = await CallAsync(dispatcher, owner, "TiaJob", new { operation = "list" }).ConfigureAwait(false);
                var (otherList, _) = await CallAsync(dispatcher, other, "TiaJob", new { operation = "list" }).ConfigureAwait(false);
                using (var own = JsonDocument.Parse(ownList))
                using (var foreign = JsonDocument.Parse(otherList))
                {
                    Assert.AreEqual(1, own.RootElement.GetProperty("counts").GetProperty("running").GetInt32());
                    Assert.AreEqual(0, foreign.RootElement.GetProperty("counts").GetProperty("running").GetInt32());
                    Assert.AreEqual(1, foreign.RootElement.GetProperty("otherClients").GetProperty("running").GetInt32());
                }
            }
            finally
            {
                release.TrySetResult(new { ok = true });
                dispatcher.Dispose();
            }
        }

        [TestMethod]
        public async Task InitializeRecordsTheClientName()
        {
            var dispatcher = new McpJsonRpcDispatcher((method, args, ct) => Task.FromResult<object>(null), "TiaMcpXE-Test");
            var client = new McpClientContext("client-a");

            await dispatcher.HandleAsync(
                Request(1, "initialize", new { protocolVersion = "2025-06-18", clientInfo = new { name = "claude-code", version = "2.0" } }),
                client,
                CancellationToken.None).ConfigureAwait(false);

            Assert.AreEqual("claude-code", client.Name);
        }

        [TestMethod]
        public void RegistryExpiresIdleClientsButNeverTheDefaultClient()
        {
            using (var registry = new McpClientRegistry(TimeSpan.FromMinutes(1)))
            {
                var removed = new List<string>();
                registry.ClientRemoved += c => removed.Add(c.Id);
                var idle = registry.CreateNew("idle");
                registry.GetOrAdd(McpClientContext.DefaultId);

                Assert.AreEqual(0, registry.RemoveExpired(DateTime.UtcNow));
                Assert.AreEqual(1, registry.RemoveExpired(DateTime.UtcNow + TimeSpan.FromMinutes(5)));

                CollectionAssert.AreEqual(new[] { idle.Id }, removed);
                Assert.IsFalse(registry.TryGet(idle.Id, out _));
                Assert.IsTrue(registry.TryGet(McpClientContext.DefaultId, out _));
            }
        }

        [TestMethod]
        public void OneShotScriptClientsExpireBeforeTheIdleTimeout()
        {
            // Script clients open a new session per run and never send DELETE.
            using (var registry = new McpClientRegistry(TimeSpan.FromMinutes(30)))
            {
                var script = registry.CreateNew("McpCall.ps1");
                Assert.AreEqual(0, registry.RemoveExpired(DateTime.UtcNow + TimeSpan.FromMinutes(4)));
                Assert.AreEqual(1, registry.RemoveExpired(DateTime.UtcNow + TimeSpan.FromMinutes(6)));
                Assert.IsFalse(registry.TryGet(script.Id, out _));

                var bound = registry.CreateNew("claude-code");
                registry.IsInUse = c => c.Id == bound.Id;
                Assert.AreEqual(0, registry.RemoveExpired(DateTime.UtcNow + TimeSpan.FromMinutes(6)), "a bound client keeps the full idle timeout");
            }
        }

        [TestMethod]
        public void RegistryKeepsUnknownSessionIdsUsable()
        {
            using (var registry = new McpClientRegistry())
            {
                var context = registry.GetOrAdd("stale-session-id", "stdio adapter");
                Assert.AreEqual("stale-session-id", context.Id);
                Assert.AreSame(context, registry.GetOrAdd("stale-session-id"));
                Assert.IsTrue(registry.Remove("stale-session-id"));
                Assert.IsFalse(registry.Remove("stale-session-id"));
            }
        }

        private static JsonElement Request(int id, string method, object parameters)
        {
            return JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters
            });
        }

        private static async Task<(string Text, bool IsError)> CallAsync(McpJsonRpcDispatcher dispatcher, McpClientContext client, string tool, object arguments)
        {
            var response = await dispatcher.HandleAsync(Request(1, "tools/call", new { name = tool, arguments }), client, CancellationToken.None)
                .ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(response)))
            {
                var result = doc.RootElement.GetProperty("result");
                var text = result.GetProperty("content")[0].GetProperty("text").GetString();
                var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
                return (text, isError);
            }
        }
    }
}
