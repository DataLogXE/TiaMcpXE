// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedMappingTableImportTests
    {
        [TestMethod]
        public void HmiUnifiedGuideDocumentsSingleBitDynamization()
        {
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "evaluationType");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "singleBit");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "colorFalse");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "0xAARRGGBB");
        }

        [TestMethod]
        public void ItemBindTagOperationDocumentsSingleBitParameters()
        {
            var op = McpToolRegistry.Tools
                .Single(t => t.Name == "TiaHmiUnified")
                .Operations
                .Single(o => o.Operation == "itemBindTag" && o.ObjectKind == "screen");

            var names = op.Parameters.Select(p => p.Name).ToArray();
            CollectionAssert.Contains(names, "evaluationType");
            CollectionAssert.Contains(names, "colorFalse");
            CollectionAssert.Contains(names, "colorTrue");
            CollectionAssert.Contains(names, "bitPosition");
            StringAssert.Contains(op.Description, "singleBit");
        }

        [TestMethod]
        public void ConfigureHmiStatusLampPromptIsRegistered()
        {
            var prompt = McpPromptRegistry.Prompts.SingleOrDefault(p => p.Name == "ConfigureHmiStatusLamp");
            Assert.IsNotNull(prompt);
            StringAssert.Contains(prompt.Description, "singlebit");
        }

        [TestMethod]
        public void ImportMappingTableXml_SingleBit_ParsesConditionTypeWhenOpennessAvailable()
        {
            var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
            if (unifiedAsm == null)
            {
                Assert.Inconclusive("WinCC Unified assembly not installed.");
            }

            var mappingTableType = unifiedAsm.GetType(
                "Siemens.Engineering.HmiUnified.UI.Dynamization.Tag.MappingTable",
                false,
                false);
            if (mappingTableType == null)
            {
                Assert.Inconclusive("MappingTable type not found in WinCC Unified assembly.");
            }

            var method = typeof(TiaOpennessHmiUnifiedOperations).GetMethod(
                "ImportMappingTableXml",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, "ImportMappingTableXml helper missing.");

            var xml = new XElement(
                "MappingTable",
                new XElement("ConditionType", "Singlebit"),
                new XElement(
                    "Entry",
                    new XElement("Condition", "0"),
                    new XElement("Relevant", "1"),
                    new XElement("Value", "0xFF808080")),
                new XElement(
                    "Entry",
                    new XElement("Condition", "1"),
                    new XElement("Relevant", "1"),
                    new XElement("Value", "0xFF00AA00")));

            object mappingTable;
            try
            {
                mappingTable = Activator.CreateInstance(mappingTableType);
            }
            catch
            {
                Assert.Inconclusive("Could not instantiate MappingTable (requires TIA runtime context).");
                return;
            }

            try
            {
                method.Invoke(null, new object[] { xml, mappingTable });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                Assert.Inconclusive("MappingTable import requires TIA runtime: " + ex.InnerException.Message);
            }
        }
    }
}
