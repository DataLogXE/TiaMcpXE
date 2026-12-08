// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedRangeMappingTests
    {
        private const string ValidRangeJson =
            "[{\"from\":0,\"to\":25,\"value\":\"0xFF00AA00\"},"
            + "{\"from\":25,\"to\":75,\"value\":\"0xFFFFCC00\"},"
            + "{\"from\":75,\"to\":100,\"value\":\"0xFFCC0000\"}]";

        [TestMethod]
        public void ParseRangeEntriesJson_Valid()
        {
            var entries = HmiUnifiedRangeMapping.ParseRangeEntriesJson(ValidRangeJson);
            Assert.AreEqual(3, entries.Count);
            Assert.AreEqual(0, entries[0].From);
            Assert.AreEqual(25, entries[0].To);
            Assert.AreEqual("0xFF00AA00", entries[0].Value);
            Assert.AreEqual(1, entries[0].Relevant);
            Assert.AreEqual(26, entries[1].From);
            Assert.AreEqual(75, entries[1].To);
            Assert.AreEqual(76, entries[2].From);
            Assert.AreEqual(100, entries[2].To);
        }

        [TestMethod]
        public void ParseRangeEntriesJson_TouchingBoundaries_NormalizesLikeOpenness()
        {
            var json = "[{\"from\":0,\"to\":50,\"value\":\"a\"},{\"from\":50,\"to\":100,\"value\":\"b\"}]";
            var entries = HmiUnifiedRangeMapping.ParseRangeEntriesJson(json);
            Assert.AreEqual(2, entries.Count);
            Assert.AreEqual(0, entries[0].From);
            Assert.AreEqual(50, entries[0].To);
            Assert.AreEqual(51, entries[1].From);
            Assert.AreEqual(100, entries[1].To);
        }

        [TestMethod]
        public void ParseRangeEntriesJson_Overlap_Throws()
        {
            var json = "[{\"from\":0,\"to\":50,\"value\":\"a\"},{\"from\":40,\"to\":100,\"value\":\"b\"}]";
            var ex = Assert.ThrowsException<ArgumentException>(
                () => HmiUnifiedRangeMapping.ParseRangeEntriesJson(json));
            StringAssert.Contains(ex.Message, "overlap");
        }

        [TestMethod]
        public void ParseRangeEntriesJson_InvalidJson_Throws()
        {
            Assert.ThrowsException<FormatException>(
                () => HmiUnifiedRangeMapping.ParseRangeEntriesJson("{not-an-array}"));
        }

        [TestMethod]
        public void ParseRangeEntriesJson_EmptyArray_Throws()
        {
            Assert.ThrowsException<ArgumentException>(
                () => HmiUnifiedRangeMapping.ParseRangeEntriesJson("[]"));
        }

        [TestMethod]
        public void HmiUnifiedGuideDocumentsRangeDynamization()
        {
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "evaluationType");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "range");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "rangeEntries");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "MappingTable");
        }

        [TestMethod]
        public void ItemBindTagOperationDocumentsRangeParameters()
        {
            var op = McpToolRegistry.Tools
                .Single(t => t.Name == "TiaHmiUnified")
                .Operations
                .Single(o => o.Operation == "itemBindTag" && o.ObjectKind == "screen");

            var names = op.Parameters.Select(p => p.Name).ToArray();
            CollectionAssert.Contains(names, "evaluationType");
            CollectionAssert.Contains(names, "rangeEntries");
            StringAssert.Contains(op.Description, "range");
            StringAssert.Contains(op.Parameters.Single(p => p.Name == "evaluationType").Description, "range");
        }

        [TestMethod]
        public void ConfigureHmiRangeDynamizationPromptIsRegistered()
        {
            var prompt = McpPromptRegistry.Prompts.SingleOrDefault(p => p.Name == "ConfigureHmiRangeDynamization");
            Assert.IsNotNull(prompt);
            StringAssert.Contains(prompt.Description, "range");
        }
    }
}
