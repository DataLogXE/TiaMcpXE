// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedLiveFixTests
    {
        [TestMethod]
        public void NormalizeEventTypeName_MapsCommonAliases()
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations).GetMethod(
                "NormalizeEventTypeName",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);

            Assert.AreEqual("Tapped", method.Invoke(null, new object[] { "Click" }));
            Assert.AreEqual("Tapped", method.Invoke(null, new object[] { "click" }));
            Assert.AreEqual("Down", method.Invoke(null, new object[] { "Press" }));
            Assert.AreEqual("Up", method.Invoke(null, new object[] { "Release" }));
            Assert.AreEqual("Activated", method.Invoke(null, new object[] { "Activated" }));
        }

        [TestMethod]
        public void ParseItemAssignments_KeepsOrderAndJsonScalars()
        {
            var assignments = TiaOpennessHmiUnifiedOperations.ParseItemAssignments(
                null, null, "{\"Left\":20,\"Visible\":false,\"Text\":\"Pump\"}");

            CollectionAssert.AreEqual(new[] { "Left", "Visible", "Text" }, assignments.Select(a => a.Key).ToArray());
            CollectionAssert.AreEqual(new[] { "20", "false", "Pump" }, assignments.Select(a => a.Value).ToArray());
        }

        [TestMethod]
        public void ParseItemAssignments_SingleAttributeAndConflicts()
        {
            var single = TiaOpennessHmiUnifiedOperations.ParseItemAssignments(" Width ", "120", null);
            Assert.AreEqual(1, single.Count);
            Assert.AreEqual("Width", single[0].Key);
            Assert.AreEqual("120", single[0].Value);

            Assert.ThrowsException<System.ArgumentException>(
                () => TiaOpennessHmiUnifiedOperations.ParseItemAssignments("Width", "1", "{\"Left\":1}"));
            Assert.ThrowsException<System.ArgumentException>(
                () => TiaOpennessHmiUnifiedOperations.ParseItemAssignments(null, null, "[1]"));
        }

        [TestMethod]
        public void HmiUnifiedGuideDocumentsYamlFallbackAndEventAliases()
        {
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "exportXml");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "often unavailable");
        }

        [TestMethod]
        public void ItemEventCreateDocumentsEventAliases()
        {
            var op = McpToolRegistry.Tools
                .Single(t => t.Name == "TiaHmiUnified")
                .Operations
                .Single(o => o.Operation == "itemEventCreate" && o.ObjectKind == "screen");

            StringAssert.Contains(op.Parameters.Single(p => p.Name == "eventType").Description, "Click");
            StringAssert.Contains(op.Parameters.Single(p => p.Name == "eventType").Description, "Tapped");
        }

        [TestMethod]
        public void CoerceTagAttributeValue_ParsesNumericStartValueAlias()
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations).GetMethod(
                "CoerceTagAttributeValue",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);

            var result = method.Invoke(null, new object[] { new object(), "PlcStartValue", "42" });
            Assert.AreEqual(42, result);
            Assert.AreEqual(42, method.Invoke(null, new object[] { new object(), "InitialValue", "42" }), "StartValue writes InitialValue.");
        }

        [TestMethod]
        public void ResolveEventTypeName_MatchesTheNamesOfStringKeyedCompositions()
        {
            var valid = new[] { "Tapped", "ValueChanged", "MyCustomEvent" };
            Assert.AreEqual("MyCustomEvent", TiaOpennessHmiUnifiedOperations.ResolveEventTypeName("mycustomevent", valid));
            Assert.AreEqual("Tapped", TiaOpennessHmiUnifiedOperations.ResolveEventTypeName("Click", valid));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.ResolveEventTypeName("Loaded", valid));
            Assert.AreEqual("Loaded", TiaOpennessHmiUnifiedOperations.ResolveEventTypeName(" Loaded ", new string[0]),
                "Without a list of valid names the request goes to TIA as given.");
        }

        [TestMethod]
        public void ReplaceFormattedBodyParagraphText_WritesOneParagraphPerLineAndDropsFieldInfos()
        {
            Assert.AreEqual(
                "<body><p>X</p></body>",
                TiaOpennessHmiUnifiedOperations.ReplaceFormattedBodyParagraphText("<body><p>A</p><p>B</p></body>", "X"));
            Assert.AreEqual(
                "<body><p align=\"center\">L1</p><p align=\"center\">L2 &amp; more</p></body>",
                TiaOpennessHmiUnifiedOperations.ReplaceFormattedBodyParagraphText(
                    "<body><p align=\"center\"><span>Old</span></p></body>", "L1\r\nL2 & more"));
            Assert.AreEqual(
                "<body><p>Level high</p></body>",
                TiaOpennessHmiUnifiedOperations.ReplaceFormattedBodyParagraphText(
                    "<body><p>Level <field ref=\"0\" /></p></body><fieldinfos><fieldinfo name=\"0\"><domaindata><format length=\"5\" />"
                    + "</domaindata></fieldinfo></fieldinfos>",
                    "Level high"));
            Assert.AreEqual(
                "<body><p>New</p></body>",
                TiaOpennessHmiUnifiedOperations.ReplaceFormattedBodyParagraphText("<body><p/></body>", "New"));
        }
    }
}
