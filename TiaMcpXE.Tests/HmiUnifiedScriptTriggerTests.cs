// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Trigger of a script dynamization (feature request ScriptTriggerTags): string list values for partSet
    /// and the screen XML, and the trigger arguments of itemBindScript.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedScriptTriggerTests
    {
        private static readonly string[] TriggerTypes =
        {
            "Disabled", "T1s", "T2s", "CustomCycle", "Tags", "T5s", "AutomaticTags", "T10s", "T100ms", "T250ms", "T500ms"
        };

        [TestMethod]
        public void ParseStringList_ReadsJsonArrayAndCommaSeparatedNames()
        {
            CollectionAssert.AreEqual(new[] { "TagA", "Tag, B" }, HmiUnifiedXmlFormat.ParseStringList("[\"TagA\",\"Tag, B\"]"));
            CollectionAssert.AreEqual(new[] { "TagA", "TagB" }, HmiUnifiedXmlFormat.ParseStringList(" TagA , TagB ,"));
            Assert.AreEqual(0, HmiUnifiedXmlFormat.ParseStringList("").Count);
            Assert.AreEqual(0, HmiUnifiedXmlFormat.ParseStringList("[]").Count);
        }

        [TestMethod]
        public void ParseStringList_RejectsNonStringEntriesAndBrokenJson()
        {
            Assert.ThrowsException<ArgumentException>(() => HmiUnifiedXmlFormat.ParseStringList("[1,2]"));
            Assert.ThrowsException<ArgumentException>(() => HmiUnifiedXmlFormat.ParseStringList("[\"TagA\""));
        }

        [TestMethod]
        public void CoerceStringToPropertyType_BuildsStringListForListProperties()
        {
            var list = TiaOpennessHmiUnifiedOperations.CoerceStringToPropertyType(typeof(List<string>), "[\"TagA\",\"TagB\"]");
            Assert.IsInstanceOfType(list, typeof(List<string>));
            CollectionAssert.AreEqual(new[] { "TagA", "TagB" }, (List<string>)list);

            var array = TiaOpennessHmiUnifiedOperations.CoerceStringToPropertyType(typeof(string[]), "TagA,TagB");
            CollectionAssert.AreEqual(new[] { "TagA", "TagB" }, (string[])array);

            Assert.AreEqual("TagA,TagB", TiaOpennessHmiUnifiedOperations.CoerceStringToPropertyType(typeof(string), "TagA,TagB"));
        }

        [TestMethod]
        public void StringListElement_RoundTripsEntriesIncludingEmptyOnes()
        {
            var parent = new XElement("Trigger");
            HmiUnifiedXmlFormat.SetStringListElement(parent, "Tags", new List<string> { "TagA", "", "Tag<B>" });

            var reparsed = XElement.Parse(parent.ToString());
            Assert.AreEqual(3, reparsed.Element("Tags").Elements(HmiUnifiedXmlFormat.StringListItemElement).Count());
            CollectionAssert.AreEqual(new[] { "TagA", "", "Tag<B>" }, HmiUnifiedXmlFormat.ReadStringListElement(reparsed.Element("Tags")));
            Assert.AreEqual(0, HmiUnifiedXmlFormat.ReadStringListElement(new XElement("Tags")).Count);
        }

        [TestMethod]
        public void IsStringList_AndLegacyTypeNameText()
        {
            Assert.IsTrue(HmiUnifiedXmlFormat.IsStringList(new List<string>()));
            Assert.IsFalse(HmiUnifiedXmlFormat.IsStringList("TagA"));
            Assert.IsFalse(HmiUnifiedXmlFormat.IsStringList(null));
            Assert.IsTrue(HmiUnifiedXmlFormat.IsLegacyListTypeNameText(new List<string>().ToString()));
            Assert.IsFalse(HmiUnifiedXmlFormat.IsLegacyListTypeNameText("TagA"));
        }

        [TestMethod]
        public void PlanScriptTrigger_WithoutArguments_KeepsTheDefaultTrigger()
        {
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.PlanScriptTrigger(null, " ", "", TriggerTypes));
        }

        [TestMethod]
        public void PlanScriptTrigger_DerivesTypeFromTagsOrDuration()
        {
            var tags = TiaOpennessHmiUnifiedOperations.PlanScriptTrigger(null, "[\"TagA\",\"TagB\",\"TagA\"]", null, TriggerTypes);
            Assert.AreEqual("Tags", tags.Type);
            CollectionAssert.AreEqual(new[] { "TagA", "TagB" }, tags.Tags);

            var cycle = TiaOpennessHmiUnifiedOperations.PlanScriptTrigger(null, null, "PT3S", TriggerTypes);
            Assert.AreEqual("CustomCycle", cycle.Type);
            Assert.AreEqual("PT3S", cycle.CustomDuration);

            Assert.AreEqual("T1s", TiaOpennessHmiUnifiedOperations.PlanScriptTrigger("t1s", null, null, TriggerTypes).Type);
        }

        [TestMethod]
        public void PlanScriptTrigger_RejectsContradictingArguments()
        {
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.PlanScriptTrigger("Tags", null, null, TriggerTypes));
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.PlanScriptTrigger("T1s", "TagA", null, TriggerTypes));
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.PlanScriptTrigger("CustomCycle", null, null, TriggerTypes));
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.PlanScriptTrigger("Tags", "TagA", "PT3S", TriggerTypes));
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.PlanScriptTrigger(null, "TagA", "PT3S", TriggerTypes));
        }

        [TestMethod]
        public void PlanScriptTrigger_UnknownType_ListsTheValidOnes()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessHmiUnifiedOperations.PlanScriptTrigger("Tag", null, null, TriggerTypes));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Hint, "AutomaticTags");
        }
    }
}
