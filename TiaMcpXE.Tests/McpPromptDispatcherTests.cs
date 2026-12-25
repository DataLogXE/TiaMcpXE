// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>JSON-RPC integration tests for MCP prompt and resource methods.</summary>
    [TestClass]
    public sealed class McpPromptDispatcherTests
    {
        [TestMethod]
        public async Task InitializeDeclaresPromptsCapability()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(dispatcher, "initialize", new { protocolVersion = "2024-11-05" });
            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, "\"prompts\"");
        }

        [TestMethod]
        public async Task UnknownMethodIsAJsonRpcError()
        {
            var response = await InvokeAsync(CreateDispatcher(), "no/such/method", new { });
            using (var json = JsonDocument.Parse(JsonSerializer.Serialize(response)))
            {
                Assert.AreEqual(-32601, json.RootElement.GetProperty("error").GetProperty("code").GetInt32());
                Assert.IsFalse(json.RootElement.TryGetProperty("result", out _));
            }
        }

        [TestMethod]
        public async Task PromptsListIsNotEmptyAndContainsGettingStarted()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(dispatcher, "prompts/list", new { });
            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, "GettingStarted");
            StringAssert.Contains(json, "\"prompts\"");
        }

        [TestMethod]
        public async Task PromptsGetReturnsUserMessage()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(
                dispatcher,
                "prompts/get",
                new
                {
                    name = "CheckBridgeStatus",
                    arguments = new { }
                });

            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, "\"role\":\"user\"");
            StringAssert.Contains(json, "TiaServer(status)");
        }

        [TestMethod]
        public async Task PromptsGetWithArgumentsSubstitutesValues()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(
                dispatcher,
                "prompts/get",
                new
                {
                    name = "AttachToRunningTia",
                    arguments = new { processId = "4242" }
                });

            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, "4242");
        }

        [TestMethod]
        public async Task PromptsGetUnknownPromptReturnsError()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(
                dispatcher,
                "prompts/get",
                new { name = "NoSuchPrompt", arguments = new { } });

            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, "\"error\"");
        }

        [TestMethod]
        public async Task PromptsGetMissingRequiredArgumentReturnsError()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(
                dispatcher,
                "prompts/get",
                new { name = "OpenProject", arguments = new { } });

            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, "\"error\"");
        }

        [TestMethod]
        public async Task ResourcesListIncludesHmiUnifiedGuide()
        {
            var dispatcher = CreateDispatcher();
            var response = await InvokeAsync(dispatcher, "resources/list", new { });
            var json = JsonSerializer.Serialize(response);
            StringAssert.Contains(json, McpServerInstructions.HmiUnifiedResourceUri);
        }

        [TestMethod]
        public async Task ToolsCall_SerializesThreadAffinedBridgeResultWithoutError()
        {
            var dispatcher = new McpJsonRpcDispatcher(
                (method, args, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult<object>(
                        TiaBridgeResultMaterializer.Materialize(
                            new { probe = new ThreadAffinedProbe() }));
                },
                "TiaMcpXE-Test");

            var response = await InvokeAsync(
                dispatcher,
                "tools/call",
                new
                {
                    name = "TiaServer",
                    arguments = new { operation = "status" }
                });

            var json = JsonSerializer.Serialize(response);
            StringAssert.DoesNotMatch(json, new System.Text.RegularExpressions.Regex("\"error\""));
            StringAssert.Contains(json, "42");
        }

        [TestMethod]
        public void DocumentationResourceListMatchesAllUris()
        {
            var list = McpServerInstructions.BuildDocumentationResourceList();
            Assert.AreEqual(McpServerInstructions.AllDocumentationResourceUris.Length, list.Length);
        }

        private static McpJsonRpcDispatcher CreateDispatcher()
        {
            return new McpJsonRpcDispatcher(
                (method, args, ct) => Task.FromResult<object>(new { ok = true }),
                "TiaMcpXE-Test");
        }

        private static async Task<object> InvokeAsync(McpJsonRpcDispatcher dispatcher, string method, object parameters)
        {
            var request = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = method,
                ["params"] = parameters
            });

            var envelope = await dispatcher.HandleAsync(request, CancellationToken.None).ConfigureAwait(false);
            var envelopeJson = JsonSerializer.Serialize(envelope);
            using (var doc = JsonDocument.Parse(envelopeJson))
            {
                if (doc.RootElement.TryGetProperty("error", out _))
                {
                    return JsonSerializer.Deserialize<object>(envelopeJson);
                }

                return JsonSerializer.Deserialize<object>(
                    doc.RootElement.GetProperty("result").GetRawText());
            }
        }

        private sealed class ThreadAffinedProbe
        {
            private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;

            public int Value =>
                _threadId == Thread.CurrentThread.ManagedThreadId
                    ? 42
                    : throw new InvalidOperationException("Cross-thread operation is not valid in Openness within STA.");
        }
    }
}
