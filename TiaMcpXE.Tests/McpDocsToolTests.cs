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
    /// <summary>
    /// Some MCP clients cannot call resources/read, so the guides are also served by TiaServer(docs)
    /// and results that name a guide point to that call.
    /// </summary>
    [TestClass]
    public sealed class McpDocsToolTests
    {
        [TestMethod]
        public async Task DocsWithUriReturnsTheResourceMarkdownWithoutTheBridge()
        {
            var bridgeCalled = false;
            var dispatcher = new McpJsonRpcDispatcher(
                (method, args, ct) =>
                {
                    bridgeCalled = true;
                    return Task.FromResult<object>(new { ok = true });
                },
                "TiaMcpXE-Test");

            var text = await CallToolAsync(dispatcher, "TiaServer", new { operation = "docs", uri = "hmi-unified" });

            Assert.IsFalse(bridgeCalled);
            using (var doc = JsonDocument.Parse(text))
            {
                Assert.AreEqual(McpServerInstructions.HmiUnifiedResourceUri, doc.RootElement.GetProperty("uri").GetString());
                Assert.AreEqual(McpServerInstructions.HmiUnifiedGuideMarkdown, doc.RootElement.GetProperty("markdown").GetString());
            }
        }

        [TestMethod]
        public void DocsWithoutUriListsEveryGuide()
        {
            var json = JsonSerializer.Serialize(McpJsonRpcDispatcher.BuildDocsPayload(null));
            foreach (var uri in McpServerInstructions.AllDocumentationResourceUris)
            {
                StringAssert.Contains(json, uri);
            }
        }

        [TestMethod]
        public void DocsAcceptsFullUriAndLastSegmentInAnyCase()
        {
            Assert.AreEqual(McpServerInstructions.UmacResourceUri, McpServerInstructions.ResolveDocumentationUri("tia-mcp://docs/umac"));
            Assert.AreEqual(McpServerInstructions.UmacResourceUri, McpServerInstructions.ResolveDocumentationUri(" UMAC "));
            Assert.IsNull(McpServerInstructions.ResolveDocumentationUri("tia-mcp://docs/nothing"));
        }

        [TestMethod]
        public void UnknownDocsUriListsTheSupportedOnes()
        {
            var error = Assert.ThrowsException<ArgumentException>(() => McpJsonRpcDispatcher.BuildDocsPayload("nothing"));
            StringAssert.Contains(error.Message, McpServerInstructions.RecipesResourceUri);
        }

        [TestMethod]
        public void ResultsNamingAGuideGetTheDocsHint()
        {
            var text = McpJsonRpcDispatcher.AppendDocsHint("{\"hint\":\"see tia-mcp://docs/umac\"}");
            StringAssert.Contains(text, "\"docsHint\"");
            StringAssert.Contains(text, "TiaServer(docs)");
            Assert.AreEqual("{\"ok\":true}", McpJsonRpcDispatcher.AppendDocsHint("{\"ok\":true}"));
        }

        [TestMethod]
        public async Task HelpThatNamesAGuideCarriesTheDocsHint()
        {
            var dispatcher = new McpJsonRpcDispatcher((method, args, ct) => Task.FromResult<object>(new { ok = true }), "TiaMcpXE-Test");
            var text = await CallToolAsync(dispatcher, "TiaInstance", new { operation = "help" });
            StringAssert.Contains(text, "docsHint");
        }

        [TestMethod]
        public void HandshakeNamesTheDocsTool()
        {
            StringAssert.Contains(McpServerInstructions.ServerConnectionGuideShort, "TiaServer(docs)");
        }

        private static async Task<string> CallToolAsync(McpJsonRpcDispatcher dispatcher, string tool, object arguments)
        {
            var request = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new { name = tool, arguments }
            });

            var envelope = await dispatcher.HandleAsync(request, CancellationToken.None).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope)))
            {
                var result = doc.RootElement.GetProperty("result");
                Assert.IsFalse(result.TryGetProperty("isError", out var isError) && isError.GetBoolean(), result.GetRawText());
                return result.GetProperty("content")[0].GetProperty("text").GetString();
            }
        }
    }
}
