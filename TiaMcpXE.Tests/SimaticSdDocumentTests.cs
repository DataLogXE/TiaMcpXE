// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class SimaticSdDocumentTests
    {
        private const string LadDocument =
            "{\r\n    S7_Optimized := \"TRUE\";\r\n    S7_PreferredLanguage := \"LAD\"\r\n}\r\n"
            + "FUNCTION \"FC_LadSeed\" : Void\r\n    VAR_INPUT\r\n        \"a\" : Bool;\r\n    END_VAR\r\n\r\n"
            + "    {\r\n        S7_Language := \"LAD\";\r\n        S7_NetworkTitle := \"MLC_4Ez\"\r\n    }\r\n"
            + "    NETWORK\r\n        RUNG wire#powerrail\r\n            Contact( #\"a\" )\r\n            Coil( #q )\r\n        END_RUNG\r\n    END_NETWORK\r\n"
            + "    { S7_Language := \"LAD\" }\r\n    NETWORK\r\n        RUNG wire#powerrail\r\n"
            + "            { S7_GenerateENO := \"TRUE\" }\r\n            Move(\r\n                in := #x,\r\n                out1 => #y\r\n            )\r\n"
            + "        END_RUNG\r\n    END_NETWORK\r\nEND_FUNCTION";

        [TestMethod]
        public void ParseSplitsNetworksWithPragmasAndRendersUnchanged()
        {
            var doc = SimaticSdDocument.Parse(LadDocument);
            Assert.AreEqual(2, doc.Networks.Count);
            Assert.AreEqual("LAD", doc.Networks[0].Language);
            Assert.AreEqual("MLC_4Ez", doc.Networks[0].Pragmas["S7_NetworkTitle"]);
            Assert.IsTrue(doc.Networks[0].Code.StartsWith("RUNG wire#powerrail\n    Contact( #\"a\" )"));
            Assert.IsTrue(doc.Networks[1].Code.Contains("{ S7_GenerateENO := \"TRUE\" }"), "inner pragmas stay in the code");
            Assert.AreEqual(LadDocument, doc.Render());
        }

        [TestMethod]
        public void NormalizeBodyAcceptsFullNetworkBlocks()
        {
            var body = SimaticSdDocument.NormalizeBody("NETWORK\n    RUNG #a\n        Coil( #q )\n    END_RUNG\nEND_NETWORK");
            CollectionAssert.AreEqual(new[] { "RUNG #a", "    Coil( #q )", "END_RUNG" }, body);
        }

        [TestMethod]
        public void TryReadNameFindsDeclaration()
        {
            Assert.IsTrue(SimaticSdDocument.TryReadName(LadDocument, out var kind, out var name));
            Assert.AreEqual("FUNCTION", kind);
            Assert.AreEqual("FC_LadSeed", name);
            Assert.IsTrue(SimaticSdDocument.TryReadName("TYPE\r\n    UDT_McpTest : STRUCT\r\n        speed : Real;", out kind, out name));
            Assert.AreEqual("TYPE", kind);
            Assert.AreEqual("UDT_McpTest", name);

            // documentGet of a global DB returns the name unquoted and without a colon.
            Assert.IsTrue(SimaticSdDocument.TryReadName("{ S7_Optimized := \"TRUE\" }\r\nDATA_BLOCK PumpHmi\r\n    VAR\r\n", out kind, out name));
            Assert.AreEqual("DATA_BLOCK", kind);
            Assert.AreEqual("PumpHmi", name);
        }

        [TestMethod]
        public void ResourcesRoundTripPlainQuotedAndBlockScalars()
        {
            var res = SimaticSdResources.Parse("MultiLingualTexts:\r\n  - id: MLC_1\r\n    en-US: Series contacts\r\n    de-DE: \"Reihe \\\"A\\\"\"\r\n"
                + "  - id: MLC_2\r\n    en-US: |-\r\n      line one\r\n      line two\r\n");
            Assert.AreEqual("Series contacts", res.Texts["MLC_1"]["en-US"]);
            Assert.AreEqual("Reihe \"A\"", res.Texts["MLC_1"]["de-DE"]);
            Assert.AreEqual("line one\nline two", res.Texts["MLC_2"]["en-US"]);
            var again = SimaticSdResources.Parse(res.Render());
            Assert.AreEqual("line one\nline two", again.Texts["MLC_2"]["en-US"]);
            Assert.AreEqual("MLC_MCP3", res.NewId("MLC_MCP"));
        }

        [TestMethod]
        public void SetBlockAttributeAddsSortedEntryAndKeepsNetworks()
        {
            Assert.IsNull(SimaticSdDocument.GetBlockAttribute(LadDocument, "S7_BlockTitle"));
            var withTitle = SimaticSdDocument.SetBlockAttribute(LadDocument, "S7_BlockTitle", "MLC_MCPB1");
            Assert.IsTrue(withTitle.StartsWith(
                "{\r\n    S7_BlockTitle := \"MLC_MCPB1\";\r\n    S7_Optimized := \"TRUE\";\r\n    S7_PreferredLanguage := \"LAD\"\r\n}\r\nFUNCTION \"FC_LadSeed\""));
            Assert.AreEqual("MLC_MCPB1", SimaticSdDocument.GetBlockAttribute(withTitle, "S7_BlockTitle"));
            Assert.AreEqual(2, SimaticSdDocument.Parse(withTitle).Networks.Count);

            // A source without attribute pragma gets one in front of the declaration.
            var bare = SimaticSdDocument.SetBlockAttribute("DATA_BLOCK PumpHmi\r\nEND_DATA_BLOCK", "S7_BlockComment", "MLC_MCPB2");
            Assert.AreEqual("{\r\n    S7_BlockComment := \"MLC_MCPB2\"\r\n}\r\nDATA_BLOCK PumpHmi\r\nEND_DATA_BLOCK", bare);
        }

        [TestMethod]
        public void ExportedFilesGetMissingBlockTitleFromTheBlock()
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var dcl = Path.Combine(directory, "FC_LadSeed.s7dcl");
                File.WriteAllText(dcl, LadDocument, new UTF8Encoding(true));
                var block = new FakeBlock
                {
                    Title = new SimaticMlTextEditorTests.FakeMultilingualText(new SimaticMlTextEditorTests.FakeItem("en-US", "Pump control")),
                    Comment = new SimaticMlTextEditorTests.FakeMultilingualText(new SimaticMlTextEditorTests.FakeItem("en-US", string.Empty))
                };

                Assert.IsTrue(TiaOpennessPlcSoftwareOperations.AddMissingBlockTextsToFiles(block, dcl));
                var source = File.ReadAllText(dcl, Encoding.UTF8).TrimStart('﻿');
                var titleId = SimaticSdDocument.GetBlockAttribute(source, "S7_BlockTitle");
                Assert.IsNotNull(titleId);
                Assert.IsNull(SimaticSdDocument.GetBlockAttribute(source, "S7_BlockComment"), "An empty comment is not added.");
                var res = SimaticSdResources.Parse(File.ReadAllText(Path.ChangeExtension(dcl, ".s7res"), Encoding.UTF8).TrimStart('﻿'));
                Assert.AreEqual("Pump control", res.Texts[titleId]["en-US"]);
                Assert.AreEqual(2, SimaticSdDocument.Parse(source).Networks.Count);

                // A second pass finds the title in the document and leaves the files alone.
                Assert.IsFalse(TiaOpennessPlcSoftwareOperations.AddMissingBlockTextsToFiles(block, dcl));
                Assert.IsFalse(TiaOpennessPlcSoftwareOperations.AddMissingBlockTextsToFiles(block, Path.Combine(directory, "missing.s7dcl")));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        public sealed class FakeBlock
        {
            public object Title { get; set; }

            public object Comment { get; set; }
        }
    }
}
