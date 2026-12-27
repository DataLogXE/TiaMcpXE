// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Measures the MCP <c>tools/list</c> payload that every client loads into its context and caps it, so the
    /// tool list cannot grow unnoticed (size of the tool list measured and limited).
    /// Raise a limit only on purpose.
    /// </summary>
    [TestClass]
    public sealed class McpToolListSizeTests
    {
        /// <summary>Upper limit for the serialized <c>tools/list</c> payload (about 62,000 tokens; raised from 200,000 for TiaProjectFile, to 206,000 for its kinds, list and get, and to 214,000 for TiaPlcOnline, simaticMl and the render elements, to 219,000 for TiaMultiuser, and to 224,000 for S7-PLCSIM Advanced, cycle control, events, display and network mapping in TiaPlcSim, and to 229,000 for TiaStep7Project and S7-300/400 in TiaPlcOnline, and to 236,000 for TiaTestSuite, and to 250,000 for TiaSafetyValidation, central users, web applications, certificate services and R/H systems).</summary>
        private const int MaxTotalCharacters = 250_000;

        /// <summary>Upper limit for the serialized entry of a single tool.</summary>
        private const int MaxToolCharacters = 36_000;

        [TestMethod]
        public void ToolList_StaysWithinSizeLimits()
        {
            var sizes = McpToolRegistry.BuildToolList()
                .Select(entry => JsonSerializer.Serialize(entry))
                .Select(json => new { Name = JsonDocument.Parse(json).RootElement.GetProperty("name").GetString(), json.Length })
                .OrderByDescending(s => s.Length)
                .ToArray();
            var total = sizes.Sum(s => s.Length);
            Console.WriteLine("tools/list: " + total + " characters (~" + (total / 4) + " tokens)");
            foreach (var size in sizes)
            {
                Console.WriteLine("  " + size.Name + ": " + size.Length);
            }

            Assert.IsTrue(total <= MaxTotalCharacters,
                "tools/list has " + total + " characters, limit " + MaxTotalCharacters + ". Shorten descriptions or move detail into help/resources.");
            var tooLarge = sizes.Where(s => s.Length > MaxToolCharacters).Select(s => s.Name + " (" + s.Length + ")").ToArray();
            Assert.AreEqual(0, tooLarge.Length, "Tools above " + MaxToolCharacters + " characters: " + string.Join(", ", tooLarge));
        }

        [TestMethod]
        public void OperationIndex_MergesObjectKindsWithTheSameEntry()
        {
            var tool = McpToolRegistry.Tools.First(t => t.Name == "TiaPlcSoftware");
            var index = McpToolRegistry.BuildOperationArgumentDescription(tool);

            StringAssert.Contains(index, "list/block|tagTable|type|watchTable|technologyObject [ro]: enumerate objects;");
            StringAssert.Contains(index, "setText/block|type: set title or comment (req: name, field, text);");
            StringAssert.Contains(index, "setText/tagTable: set tag comment (req: name, tagName, text);");
            Assert.AreEqual(1, CountOccurrences(index, "list/block"), "each operation and entry appears once");
        }

        [TestMethod]
        public void UsedByNote_NamesAnOperationAloneWhenAllItsKindsUseTheParameter()
        {
            var tool = McpToolRegistry.Tools.First(t => t.Name == "TiaPlcSoftware");

            var allKinds = tool.Operations.Where(o => o.Operation == "export").Select(o => "export/" + o.ObjectKind);
            Assert.AreEqual("export", McpToolRegistry.CompactOperationLabels(tool, allKinds));
            Assert.AreEqual("get/block|type, compile",
                McpToolRegistry.CompactOperationLabels(tool, new[] { "get/block", "compile/block", "get/type" }));
        }

        [TestMethod]
        public void UsedByNote_KeepsPlainOperationNamesForToolsWithoutObjectKind()
        {
            var tool = McpToolRegistry.Tools.First(t => t.Name == "TiaProject");

            Assert.AreEqual("open, close", McpToolRegistry.CompactOperationLabels(tool, new[] { "open", "close" }));
        }

        [TestMethod]
        public void ArgumentsWithDifferentValues_AreDescribedPerOperation()
        {
            Assert.AreEqual(
                "blockNetworks: Optional summary (no xml, no operands) or full (default). "
                + "monitor: Optional text (default) or structured (adds networks or steps). "
                + "blockFiles: Optional summary (default) or full (xml and operands).",
                Description("TiaPlcOnline", "detail"));

            var block = Description("TiaPlcOnline", "block");
            StringAssert.Contains(block, "blockSource: Block as type and number (FB12, DB5) or name; JSON array or wildcard for several.");
            StringAssert.Contains(block, "dbValues: One data block: DB and number (DB5) or name.");
            StringAssert.Contains(block, "blockNetworks, monitor: One code block");

            StringAssert.Contains(Description("TiaDevice", "dryRun"), "move: Optional true with strategy copyDelete");
        }

        private static string Description(string tool, string argument)
        {
            var entry = McpToolRegistry.BuildToolList()
                .Select(e => JsonDocument.Parse(JsonSerializer.Serialize(e)).RootElement)
                .Single(e => e.GetProperty("name").GetString() == tool);
            return entry.GetProperty("inputSchema").GetProperty("properties").GetProperty(argument).GetProperty("description").GetString();
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }
    }
}
