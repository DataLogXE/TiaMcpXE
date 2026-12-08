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
    /// <summary>
    /// Compatibility checks for Claude Code (Anthropic API tool schema rules, client size limits, handshake shape,
    /// help operation, large-result spill, cancellation) and the repository's Claude Code permission hook data.
    /// </summary>
    [TestClass]
    public sealed class McpClaudeCodeCompatibilityTests
    {
        private static readonly string[] SchemaCombinators = { "oneOf", "anyOf", "allOf" };

        [TestMethod]
        public void ToolSchemasHaveNoTopLevelCombinators()
        {
            foreach (var tool in ToolListJson())
            {
                var schema = tool.GetProperty("inputSchema");
                Assert.AreEqual("object", schema.GetProperty("type").GetString());
                foreach (var combinator in SchemaCombinators)
                {
                    Assert.IsFalse(
                        schema.TryGetProperty(combinator, out _),
                        tool.GetProperty("name").GetString() + ": inputSchema must not use top-level " + combinator + ".");
                }
            }
        }

        [TestMethod]
        public void ToolSchemasExposeEveryDocumentedParameter()
        {
            var entries = ToolListJson().ToDictionary(t => t.GetProperty("name").GetString(), StringComparer.Ordinal);
            foreach (var tool in McpToolRegistry.Tools)
            {
                var properties = entries[tool.Name].GetProperty("inputSchema").GetProperty("properties");
                foreach (var parameter in tool.Operations.SelectMany(o => o.Parameters))
                {
                    Assert.IsTrue(
                        properties.TryGetProperty(parameter.Name, out _),
                        tool.Name + ": parameter '" + parameter.Name + "' missing from flat inputSchema.");
                }

                var operationEnum = properties.GetProperty(McpToolRegistry.OperationKey).GetProperty("enum")
                    .EnumerateArray().Select(e => e.GetString()).ToArray();
                CollectionAssert.Contains(operationEnum, McpToolRegistry.HelpOperation);
            }
        }

        [TestMethod]
        public void ToolDescriptionsFitClientLimit()
        {
            foreach (var tool in ToolListJson())
            {
                var length = tool.GetProperty("description").GetString().Length;
                Assert.IsTrue(
                    length <= McpToolRegistry.MaxToolDescriptionLength,
                    tool.GetProperty("name").GetString() + ": description length " + length + " exceeds "
                    + McpToolRegistry.MaxToolDescriptionLength + ".");
            }
        }

        [TestMethod]
        public void ServerInstructionsFitClientLimit()
        {
            Assert.IsTrue(
                McpServerInstructions.ServerConnectionGuideShort.Length <= McpToolRegistry.MaxToolDescriptionLength,
                "Handshake instructions length " + McpServerInstructions.ServerConnectionGuideShort.Length + ".");
        }

        [TestMethod]
        public void ToolAnnotationsReflectOperationFlags()
        {
            var entries = ToolListJson().ToDictionary(t => t.GetProperty("name").GetString(), StringComparer.Ordinal);
            foreach (var tool in McpToolRegistry.Tools)
            {
                var annotations = entries[tool.Name].GetProperty("annotations");
                Assert.AreEqual(tool.Operations.All(o => o.ReadOnly), annotations.GetProperty("readOnlyHint").GetBoolean(), tool.Name);
                Assert.AreEqual(tool.Operations.Any(o => o.Destructive), annotations.GetProperty("destructiveHint").GetBoolean(), tool.Name);
            }

            Assert.IsTrue(entries["TiaServer"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        }

        [TestMethod]
        public async Task InitializeReturnsTopLevelInstructions()
        {
            var result = await InvokeAsync(CreateDispatcher(), "initialize", new { protocolVersion = "2025-06-18" });
            Assert.AreEqual(McpServerInstructions.ServerConnectionGuideShort, result.GetProperty("instructions").GetString());
            Assert.IsFalse(result.GetProperty("serverInfo").TryGetProperty("instructions", out _));
        }

        [TestMethod]
        public async Task HelpReturnsOperationDocsWithoutCallingTheBridge()
        {
            var dispatcher = new McpJsonRpcDispatcher(
                (method, args, ct) => throw new AssertFailedException("help must not invoke the bridge"),
                "TiaMcpXE-Test");

            var result = await InvokeAsync(
                dispatcher,
                "tools/call",
                new { name = "TiaPlcSoftware", arguments = new { operation = "help", topic = "export", objectKind = "block" } });

            var text = ToolText(result);
            StringAssert.Contains(text, "Bridge: tia.project.plc.block.export");
            StringAssert.Contains(text, "\"parameters\"");

            result = await InvokeAsync(
                dispatcher,
                "tools/call",
                new { name = "TiaProject", arguments = new { operation = "help" } });
            StringAssert.Contains(ToolText(result), "\"operations\"");
        }

        [TestMethod]
        public async Task HelpWithUnknownTopicIsToolError()
        {
            var result = await InvokeAsync(
                CreateDispatcher(),
                "tools/call",
                new { name = "TiaProject", arguments = new { operation = "help", topic = "noSuchOp" } });
            Assert.IsTrue(result.GetProperty("isError").GetBoolean());
            StringAssert.Contains(ToolText(result), "Valid operations");
        }

        [TestMethod]
        public async Task ToolResultIsCompactJsonText()
        {
            var result = await InvokeAsync(
                CreateDispatcher(),
                "tools/call",
                new { name = "TiaServer", arguments = new { operation = "status" } });
            Assert.AreEqual("{\"ok\":true}", ToolText(result));
            Assert.IsFalse(result.TryGetProperty("structuredContent", out _));
        }

        [TestMethod]
        public void LargeToolResultIsSpilledToFile()
        {
            var items = Enumerable.Range(0, 2000).Select(i => new { index = i, name = "item-" + i + new string('x', 40) }).ToArray();
            var envelope = McpJsonRpcDispatcher.BuildToolResult("TiaTest", new { count = items.Length, items });
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope)))
            {
                var text = doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString();
                Assert.IsTrue(text.Length < McpJsonRpcDispatcher.MaxInlineResultChars, "Inline text must be shortened.");

                using (var summary = JsonDocument.Parse(text))
                {
                    Assert.IsTrue(summary.RootElement.GetProperty("truncated").GetBoolean());
                    Assert.AreEqual("array[2000]", summary.RootElement.GetProperty("shape").GetProperty("items").GetString());
                    var path = summary.RootElement.GetProperty("fullResultPath").GetString();
                    Assert.IsTrue(File.Exists(path));
                    try
                    {
                        using (var full = JsonDocument.Parse(File.ReadAllText(path)))
                        {
                            Assert.AreEqual(2000, full.RootElement.GetProperty("items").GetArrayLength());
                        }
                    }
                    finally
                    {
                        File.Delete(path);
                    }
                }
            }
        }

        [TestMethod]
        public async Task CancelledNotificationAbortsRunningToolCall()
        {
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatcher = new McpJsonRpcDispatcher(
                (method, args, ct) =>
                {
                    started.TrySetResult(true);
                    return release.Task; // simulates an Openness call that ignores the token
                },
                "TiaMcpXE-Test");

            var call = dispatcher.HandleAsync(
                Request(7, "tools/call", new { name = "TiaServer", arguments = new { operation = "status" } }),
                CancellationToken.None);
            await started.Task.ConfigureAwait(false);

            var notification = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/cancelled",
                ["params"] = new { requestId = 7, reason = "user pressed Esc" }
            });
            Assert.IsNull(await dispatcher.HandleAsync(notification, CancellationToken.None).ConfigureAwait(false));

            var completed = await Task.WhenAny(call, Task.Delay(5000)).ConfigureAwait(false);
            Assert.AreSame(call, completed, "Cancelled tools/call must return without waiting for the bridge.");
            StringAssert.Contains(JsonSerializer.Serialize(call.Result), "Request cancelled.");
            release.TrySetResult(new { ok = true });
        }

        private static IEnumerable<JsonElement> ToolListJson()
        {
            var json = JsonSerializer.Serialize(McpToolRegistry.BuildToolList());
            using (var doc = JsonDocument.Parse(json))
            {
                return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
            }
        }

        private static McpJsonRpcDispatcher CreateDispatcher()
        {
            return new McpJsonRpcDispatcher(
                (method, args, ct) => Task.FromResult<object>(new { ok = true }),
                "TiaMcpXE-Test");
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

        private static async Task<JsonElement> InvokeAsync(McpJsonRpcDispatcher dispatcher, string method, object parameters)
        {
            var envelope = await dispatcher.HandleAsync(Request(1, method, parameters), CancellationToken.None).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope)))
            {
                return doc.RootElement.GetProperty("result").Clone();
            }
        }

        private static string ToolText(JsonElement result)
        {
            return result.GetProperty("content")[0].GetProperty("text").GetString();
        }
    }
}
