// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Pins the TIA archive policy contract so LLMs map archive/unpack intents to Openness MCP ops, not generic zip tools.
    /// </summary>
    [TestClass]
    public sealed class TiaArchiveGuideContentTests
    {
        private static readonly string[] ArchiveOperations =
        {
            "TiaLibrary(archive)",
            "TiaLibrary(retrieve)",
            "TiaProject(archive)",
            "TiaProject(retrieve)"
        };

        [TestMethod]
        public void HandshakeInstructionsDocumentArchivePolicy()
        {
            var text = McpServerInstructions.ServerConnectionGuideShort;
            AssertArchivePolicyCore(text);
        }

        [TestMethod]
        public void ConnectionGuideDocumentsArchivePolicy()
        {
            AssertArchivePolicyCore(McpServerInstructions.ConnectionGuideMarkdown);
        }

        [TestMethod]
        public void GettingStartedGuideDocumentsArchivePolicy()
        {
            AssertArchivePolicyCore(McpServerInstructions.GettingStartedGuideMarkdown);
        }

        [TestMethod]
        public void LibraryGuideDocumentsZalArchiveWorkflow()
        {
            var guide = McpServerInstructions.LibraryGuideMarkdown;
            StringAssert.Contains(guide, ".zal*");
            StringAssert.Contains(guide, "TiaLibrary(archive)");
            StringAssert.Contains(guide, "TiaLibrary(retrieve)");
            StringAssert.Contains(guide, "generic zip tools");
            Assert.IsFalse(guide.Contains("optional **TiaLibrary(open)**"));
        }

        [TestMethod]
        public void ArchivePolicyContainsNoLegacyUnarchive()
        {
            foreach (var text in new[]
            {
                McpServerInstructions.ServerConnectionGuideShort,
                McpServerInstructions.TiaArchivePolicyMarkdown,
                McpServerInstructions.ConnectionGuideMarkdown,
                McpServerInstructions.GettingStartedGuideMarkdown,
                McpServerInstructions.LibraryGuideMarkdown
            })
            {
                Assert.IsFalse(text.Contains("unarchive"), "Legacy unarchive reference in guide text.");
            }
        }

        [TestMethod]
        public void ArchiveToolOperationsMentionExplicitOverride()
        {
            foreach (var toolName in new[] { "TiaLibrary", "TiaProject" })
            {
                foreach (var operation in new[] { "archive", "retrieve" })
                {
                    var description = McpToolRegistry.Tools
                        .Single(t => string.Equals(t.Name, toolName, StringComparison.Ordinal))
                        .Operations
                        .Single(o => string.Equals(o.Operation, operation, StringComparison.Ordinal))
                        .Description;

                    StringAssert.Contains(description, "explicitly");
                }
            }
        }

        [TestMethod]
        public void ProjectArchiveOperationsMentionZapSuffix()
        {
            var archive = McpToolRegistry.Tools
                .Single(t => string.Equals(t.Name, "TiaProject", StringComparison.Ordinal))
                .Operations
                .Single(o => string.Equals(o.Operation, "archive", StringComparison.Ordinal));
            var retrieve = McpToolRegistry.Tools
                .Single(t => string.Equals(t.Name, "TiaProject", StringComparison.Ordinal))
                .Operations
                .Single(o => string.Equals(o.Operation, "retrieve", StringComparison.Ordinal));

            StringAssert.Contains(archive.Description, ".zap*");
            StringAssert.Contains(retrieve.Description, ".zap*");
        }

        [TestMethod]
        public void McpRegistryProjectRetrieveOperationExists()
        {
            var retrieve = McpToolRegistry.Tools
                .Single(t => string.Equals(t.Name, "TiaProject", StringComparison.Ordinal))
                .Operations
                .Single(o => string.Equals(o.Operation, "retrieve", StringComparison.Ordinal));
            Assert.AreEqual("tia.project.retrieve", retrieve.BridgeMethod);
            StringAssert.Contains(retrieve.Description, "retrieved");
        }

        private static void AssertArchivePolicyCore(string text)
        {
            foreach (var operation in ArchiveOperations)
            {
                StringAssert.Contains(text, operation);
            }

            StringAssert.Contains(text, ".zal*");
            StringAssert.Contains(text, ".zap*");
            StringAssert.Contains(text, "Expand-Archive");
            StringAssert.Contains(text, "explicitly");
        }
    }
}
