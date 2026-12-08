// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Feature request "direct access before XML" : member paths of structured HMI tags,
    /// several screen items per call, the XML import guard (justification, plan, diff, round trip) and the help guide.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedDirectAccessTests
    {
        [TestMethod]
        public void MemberPathSplitsRootSegmentsAndIndices()
        {
            var path = HmiTagMemberPath.TryParse(" DB_Visu_recipe.station[0].line[1].slot[7].count ");

            Assert.IsNotNull(path);
            Assert.AreEqual("DB_Visu_recipe", path.Root);
            Assert.AreEqual(0, path.RootIndices.Count);
            CollectionAssert.AreEqual(new[] { "station", "line", "slot", "count" }, path.Segments.Select(s => s.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "0" }, path.Segments[0].Indices.ToArray());
            CollectionAssert.AreEqual(new[] { "7" }, path.Segments[2].Indices.ToArray());
            Assert.AreEqual(0, path.Segments[3].Indices.Count);
            Assert.AreEqual("DB_Visu_recipe.station[0].line[1].slot[7].count", path.Text);
        }

        [TestMethod]
        public void MemberPathKeepsRootIndicesAndMultiDimensionalIndices()
        {
            var path = HmiTagMemberPath.TryParse("Values[3].grid[1, 2]");

            Assert.AreEqual("Values", path.Root);
            CollectionAssert.AreEqual(new[] { "3" }, path.RootIndices.ToArray());
            CollectionAssert.AreEqual(new[] { "1,2" }, path.Segments[0].Indices.ToArray());
            Assert.IsNotNull(HmiTagMemberPath.TryParse("Values[3]"), "an array element of a root tag is a member path");
        }

        [TestMethod]
        public void PlainNamesAndBrokenPathsAreNoMemberPaths()
        {
            Assert.IsNull(HmiTagMemberPath.TryParse("Level_Pct"));
            Assert.IsNull(HmiTagMemberPath.TryParse(".a"));
            Assert.IsNull(HmiTagMemberPath.TryParse("a..b"));
            Assert.IsNull(HmiTagMemberPath.TryParse("a.b."));
            Assert.IsNull(HmiTagMemberPath.TryParse("a[1"));
            Assert.IsNull(HmiTagMemberPath.TryParse("a[]"));
            Assert.IsNull(HmiTagMemberPath.TryParse("a[1]b"));
            Assert.IsNull(HmiTagMemberPath.TryParse(null));
        }

        [TestMethod]
        public void MemberCandidatesCoverFlatAndNestedArrayElements()
        {
            CollectionAssert.AreEqual(new[] { "push[0]", "push", "[0]", "0" }, HmiTagMemberPath.CandidateNames("push", "0").ToArray());
            CollectionAssert.AreEqual(new[] { "count" }, HmiTagMemberPath.CandidateNames("count", null).ToArray());
        }

        [TestMethod]
        public void ElementaryTypesHaveNoMembersButStructsAndUdtsMay()
        {
            Assert.IsTrue(HmiTagMemberPath.IsElementaryDataType("Int"));
            Assert.IsTrue(HmiTagMemberPath.IsElementaryDataType("bool"));
            Assert.IsTrue(HmiTagMemberPath.IsElementaryDataType("WString[20]"));
            // Live: an HMI tag on a PLC struct array reads HmiDataType Struct, TagType Simple, no members.
            Assert.IsFalse(HmiTagMemberPath.IsElementaryDataType("Struct"));
            Assert.IsFalse(HmiTagMemberPath.IsElementaryDataType("Array[0..1] of Int"));
            Assert.IsFalse(HmiTagMemberPath.IsElementaryDataType("UDT_Recipe"));
            Assert.IsFalse(HmiTagMemberPath.IsElementaryDataType(""));
        }

        [TestMethod]
        public void BulkSelectionIsRecognized()
        {
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection("IOField_1", null, null, null));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection(null, " ", null, null));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection("instCheckbox_*", null, null, null));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection("Item_?", null, null, null));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection(null, "[\"a\",\"b\"]", null, null));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection(null, null, "HmiFaceplateContainer", null));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsBulkItemSelection(null, null, null, "FP_Checkbox"));
        }

        [TestMethod]
        public void ItemsAreSelectedByNamesAndWildcardsInScreenOrder()
        {
            var items = new List<string> { "instCheckbox_1_Rotation", "Text_1", "instCheckbox_2_Rotation", "instCheckbox_2_Enable" };

            var selected = TiaOpennessHmiUnifiedOperations.SelectItemsByName(items, new[] { "text_1", "instCheckbox_*_Rotation" }, s => s);

            CollectionAssert.AreEqual(new[] { "instCheckbox_1_Rotation", "Text_1", "instCheckbox_2_Rotation" }, selected);
            CollectionAssert.AreEqual(items, TiaOpennessHmiUnifiedOperations.SelectItemsByName(items, new string[0], s => s));
        }

        [TestMethod]
        public void UnknownExactItemNameFailsBeforeAnythingChanges()
        {
            var items = new List<string> { "A_1", "A_2" };

            var ex = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.SelectItemsByName(items, new[] { "A_*", "B_1" }, s => s));

            Assert.AreEqual(McpErrorCodes.NotFound, ex.Code);
            StringAssert.Contains(ex.Message, "B_1");
            StringAssert.Contains(ex.Message, "Nothing was changed");
        }

        [TestMethod]
        public void TypeFilterMatchesClassAndFaceplateTypeWithOrWithoutVersion()
        {
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", null, "HmiFaceplateContainer", null));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", null, "FaceplateContainer", null));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiIOField", null, "HmiFaceplateContainer", null));

            const string contained = "V0.1.0\\FP_Checkbox";
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", contained, null, "FP_Checkbox"));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", contained, null, "V0.1.0\\FP_Checkbox"));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", contained, null, "FP_Checkbox V0.1.0"));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", contained, null, "FP_*"));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiFaceplateContainer", contained, null, "V0.2.0\\FP_Checkbox"));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.MatchesItemTypeFilter("HmiIOField", null, null, "FP_Checkbox"));
        }

        [TestMethod]
        public void TagNamePlaceholdersTakeTheItemNameAndItsTrailingNumber()
        {
            Assert.AreEqual("Motor_12.Running", TiaOpennessHmiUnifiedOperations.ExpandItemPlaceholders("Motor_{n}.Running", "instMotor_12"));
            Assert.AreEqual("instMotor_12_Tag", TiaOpennessHmiUnifiedOperations.ExpandItemPlaceholders("{name}_Tag", "instMotor_12"));
            Assert.AreEqual("Motor_", TiaOpennessHmiUnifiedOperations.ExpandItemPlaceholders("Motor_{n}", "instMotor"));
            Assert.AreEqual("Level", TiaOpennessHmiUnifiedOperations.ExpandItemPlaceholders("Level", "x_1"));
        }

        [TestMethod]
        public void InterfaceAssignmentsAreRecognized()
        {
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsInterfaceAssignment("Interface/Enable"));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsInterfaceAssignment(" interface/Event"));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.IsInterfaceAssignment("Interface/"));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.IsInterfaceAssignment("StraightScale.EndValue"));
        }

        [TestMethod]
        public void DiffFindsInterfaceValueChangesThatItemSetCanWrite()
        {
            var current = Screen(Checkbox("cb_1", "False"), Checkbox("cb_2", "False"), Checkbox("cb_3", "True"));
            var incoming = Screen(Checkbox("cb_1", "True"), Checkbox("cb_2", "True"), Checkbox("cb_3", "True"));

            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "ScreenItems");

            Assert.IsTrue(diff.HasChanges);
            Assert.IsTrue(diff.AllDirect);
            Assert.AreEqual(2, diff.Changed.Count);
            Assert.AreEqual(1, diff.UnchangedCount);
            CollectionAssert.AreEqual(new[] { "Interface/Enable" }, diff.ChangedProperties);
            Assert.AreEqual("True", diff.Changed[0].Changes[0].Value);
            Assert.AreEqual(3, diff.ExistingCount);
        }

        [TestMethod]
        public void DiffMarksNewItemsTypeChangesAndDynamizationsAsNotDirect()
        {
            var current = Screen(Checkbox("cb_1", "False"));
            var changedType = Checkbox("cb_1", "False");
            changedType.Element("Type").Value = "HmiButton";
            var withDynamization = Screen(changedType, Checkbox("cb_new", "False"));
            withDynamization.Element("ScreenItems").Elements().First().Add(
                new XElement("Dynamizations", new XElement("Dynamization", new XElement("PropertyName", "BackColor"), new XElement("Tag", "Level"))));

            var diff = HmiUnifiedXmlDiff.Compare(current, withDynamization, "ScreenItems");

            Assert.IsFalse(diff.AllDirect);
            CollectionAssert.AreEqual(new[] { "cb_new" }, diff.Added);
            var changes = diff.Changed.Single().Changes;
            Assert.IsFalse(changes.Single(c => c.Property == "Type").Direct);
            Assert.IsFalse(changes.Single(c => c.Property == "Dynamizations/BackColor").Direct);
        }

        [TestMethod]
        public void DiffWritesLeafAndNestedPropertiesWithTheirItemSetNames()
        {
            var current = Screen(Item("io", new XElement("Left", "10"), new XElement("StraightScale", new XElement("EndValue", "100"))));
            var incoming = Screen(Item("io", new XElement("Left", "20"), new XElement("StraightScale", new XElement("EndValue", "200"))));

            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "ScreenItems");

            CollectionAssert.AreEquivalent(new[] { "Left", "StraightScale.EndValue" }, diff.ChangedProperties);
            Assert.IsTrue(diff.AllDirect);
        }

        [TestMethod]
        public void DiffReportsMultilingualTextsPerLanguage()
        {
            var current = Screen(Item("txt", Text(("de-DE", "Start"), ("en-US", "Start"))));
            var incoming = Screen(Item("txt", Text(("de-DE", "Start"), ("en-US", "Run"))));

            var change = HmiUnifiedXmlDiff.Compare(current, incoming, "ScreenItems").Changed.Single().Changes.Single();

            Assert.AreEqual("Text", change.Property);
            Assert.AreEqual("en-US", change.Language);
            Assert.AreEqual("Run", change.Value);
            Assert.IsTrue(change.Direct);
        }

        [TestMethod]
        public void DiffIgnoresIndentationAndPropertiesTheFileLeavesOut()
        {
            var current = Screen(Item("io", new XElement("Left", "10"), new XElement("Top", "5")));
            var incoming = XElement.Parse("<Screen><Name>S</Name><ScreenItems>\n  <ScreenItem>\n    <Type>HmiIOField</Type>\n    <Name>io</Name>\n    <Left>10</Left>\n  </ScreenItem>\n</ScreenItems></Screen>");

            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "ScreenItems");

            Assert.IsFalse(diff.HasChanges);
            Assert.AreEqual(1, diff.UnchangedCount);
        }

        [TestMethod]
        public void DiffTreatsLineBreaksOfAFileReadFromDiskAsEqual()
        {
            // Smoke test: a script dynamization exported and compared at once showed as changed, because the
            // file read from disk has LF where the live object has CR LF.
            var script = new XElement("Dynamization", new XElement("PropertyName", "Visible"), new XElement("ScriptCode", "let a = 1;\r\nreturn true;"));
            var current = Screen(Item("io", new XElement("Dynamizations", script), new XElement("ToolTip", "a\r\nb")));
            var incoming = XElement.Parse(Screen(Item("io", new XElement("Dynamizations", new XElement(script)), new XElement("ToolTip", "a\r\nb"))).ToString());

            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "ScreenItems");

            Assert.IsFalse(diff.HasChanges, string.Join(", ", diff.ChangedProperties));
        }

        [TestMethod]
        public void DiffReportsRemovedTagsOfATagTable()
        {
            var current = new XElement("TagTable", new XElement("Name", "T"),
                new XElement("HmiTagComposition", Tag("A", "Int"), Tag("B", "Bool")));
            var incoming = new XElement("TagTable", new XElement("Name", "T"),
                new XElement("HmiTagComposition", Tag("A", "DInt")));

            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "HmiTagComposition");

            CollectionAssert.AreEqual(new[] { "B" }, diff.Removed);
            Assert.AreEqual("DataType", diff.Changed.Single().Changes.Single().Property);
            Assert.IsFalse(diff.AllDirect, "a removed tag needs more than set/tag");
        }

        [TestMethod]
        public void ImportWithoutJustificationIsRefusedWithItsOwnCode()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(() => HmiXmlImportPolicy.RequireJustification(null, null, "screen 'S'"));
            Assert.AreEqual(McpErrorCodes.XmlJustificationRequired, ex.Code);
            StringAssert.Contains(ex.Hint, "topic=directVsXml");

            var unknown = Assert.ThrowsException<TiaMcpException>(() => HmiXmlImportPolicy.RequireJustification("faster", null, "screen 'S'"));
            Assert.AreEqual(McpErrorCodes.XmlJustificationRequired, unknown.Code);
        }

        [TestMethod]
        public void JustificationIsCanonicalAndNoDirectOperationNamesTheGap()
        {
            Assert.AreEqual(HmiXmlImportPolicy.NewObject, HmiXmlImportPolicy.RequireJustification("NEWOBJECT", null, "x"));
            Assert.AreEqual(HmiXmlImportPolicy.CrossProjectTransfer, HmiXmlImportPolicy.RequireJustification("crossProjectTransfer", null, "x"));
            var ex = Assert.ThrowsException<TiaMcpException>(() => HmiXmlImportPolicy.RequireJustification("noDirectOperation", " ", "x"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            Assert.AreEqual(HmiXmlImportPolicy.NoDirectOperation, HmiXmlImportPolicy.RequireJustification("noDirectOperation", "ScriptDynamization trigger", "x"));
        }

        [TestMethod]
        public void EstimatesFollowTheMeasuredScreen()
        {
            Assert.AreEqual(567, HmiXmlImportPolicy.EstimateScreenImportSeconds(192), "9:24 min import of 192 items");
            Assert.AreEqual(144, HmiXmlImportPolicy.EstimateScreenExportSeconds(192), "2:24 min export of 192 items");
            Assert.AreEqual(32, HmiXmlImportPolicy.EstimateDirectSeconds(32));
            Assert.AreEqual(0, HmiXmlImportPolicy.EstimateScreenImportSeconds(-1));
        }

        [TestMethod]
        public void RoundTripHintNamesTheObjectWithinTheWindowOnly()
        {
            var exported = new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc);
            var name = "RoundTrip_" + Guid.NewGuid().ToString("N");
            HmiXmlImportPolicy.RecordExport("screen", "HMI_1", name, exported);

            var hint = HmiXmlImportPolicy.RoundTripHint("screen", null, name, exported.AddMinutes(12));
            StringAssert.Contains(hint, "round trip detected on " + name);
            StringAssert.Contains(hint, "itemSet");
            Assert.IsNull(HmiXmlImportPolicy.RoundTripHint("screen", null, name, exported.AddMinutes(61)));
            Assert.IsNull(HmiXmlImportPolicy.RoundTripHint("tagTable", null, name, exported.AddMinutes(1)));
        }

        [TestMethod]
        public void HelpTopicDirectVsXmlReturnsTheTableWithExamples()
        {
            var args = new Dictionary<string, string> { ["operation"] = "help", ["topic"] = "directVsXml" };

            Assert.IsTrue(McpToolRegistry.TryBuildHelp("TiaHmiUnified", args, out var help));

            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(help)))
            {
                var table = doc.RootElement.GetProperty("table");
                Assert.IsTrue(table.GetArrayLength() >= 14);
                foreach (var row in table.EnumerateArray())
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(row.GetProperty("task").GetString()));
                    using (var example = JsonDocument.Parse(row.GetProperty("example").GetString()))
                    {
                        Assert.IsTrue(example.RootElement.TryGetProperty("operation", out _), "every example is a JSON call");
                    }
                }

                StringAssert.Contains(doc.RootElement.GetProperty("rule").GetString(), "LAST RESORT");
            }

            Assert.IsNull(McpHelpGuides.TryGet("TiaPlcSoftware", "directVsXml"));
        }

        [TestMethod]
        public void GuideExamplesUseOnlyDocumentedArguments()
        {
            var tool = McpToolRegistry.Tools.First(t => t.Name == "TiaHmiUnified");
            var guide = JsonSerializer.Serialize(McpHelpGuides.TryGet("TiaHmiUnified", "directVsXml"));
            using (var doc = JsonDocument.Parse(guide))
            {
                foreach (var row in doc.RootElement.GetProperty("table").EnumerateArray())
                {
                    using (var example = JsonDocument.Parse(row.GetProperty("example").GetString()))
                    {
                        var call = example.RootElement;
                        if (call.TryGetProperty("tool", out var toolName) && toolName.GetString() != "TiaHmiUnified")
                        {
                            continue;
                        }

                        var operation = call.GetProperty("operation").GetString();
                        var kind = call.GetProperty("objectKind").GetString();
                        var op = tool.Operations.SingleOrDefault(o => o.Operation == operation && o.ObjectKind == kind);
                        Assert.IsNotNull(op, operation + "/" + kind);
                        foreach (var property in call.EnumerateObject().Select(p => p.Name).Where(n => n != "operation" && n != "objectKind"))
                        {
                            Assert.IsTrue(op.Parameters.Any(p => p.Name == property), operation + "/" + kind + ": " + property);
                        }
                    }
                }
            }
        }

        [TestMethod]
        public void HandshakeAndImportOperationsCarryTheRule()
        {
            StringAssert.Contains(McpServerInstructions.ServerConnectionGuideShort, "topic=directVsXml");
            StringAssert.Contains(McpServerInstructions.ServerConnectionGuideShort, "LAST RESORT");
            var tool = McpToolRegistry.Tools.First(t => t.Name == "TiaHmiUnified");
            foreach (var kind in new[] { "screen", "tagTable" })
            {
                var import = tool.Operations.Single(o => o.Operation == "importXml" && o.ObjectKind == kind);
                StringAssert.StartsWith(import.Summary, "LAST RESORT");
                foreach (var name in new[] { "justification", "missingOperation", "confirmReplace", "saveFirst" })
                {
                    Assert.IsTrue(import.Parameters.Any(p => p.Name == name), kind + ": " + name);
                }
            }

            foreach (var operation in new[] { "itemSet", "itemBindTag", "itemUnbind", "itemDelete" })
            {
                var op = tool.Operations.Single(o => o.Operation == operation && o.ObjectKind == "screen");
                Assert.IsTrue(op.Parameters.Any(p => p.Name == "names"), operation);
                Assert.IsTrue(op.Parameters.Any(p => p.Name == "containedType"), operation);
            }
        }

        [TestMethod]
        public void MultiuserFilesAreRefusedBeforeTiaIsCalled()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessProjectOperations.RefuseMultiuserFile(@"C:\Projects\Sample.amc21"));
            Assert.AreEqual(McpErrorCodes.UnsafeTarget, ex.Code);
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessProjectOperations.RefuseMultiuserFile(@"C:\Projects\Session.ALS20"));
            TiaOpennessProjectOperations.RefuseMultiuserFile(@"C:\Projects\Pump.ap21");
            TiaOpennessProjectOperations.RefuseMultiuserFile(@"C:\Projects\Pump.ap19");
        }

        private static XElement Screen(params XElement[] items)
        {
            return new XElement("Screen", new XElement("Name", "S"), new XElement("Width", "1280"), new XElement("ScreenItems", items));
        }

        private static XElement Item(string name, params XElement[] properties)
        {
            return new XElement("ScreenItem", new XElement("Type", "HmiIOField"), new XElement("Name", name), properties);
        }

        private static XElement Checkbox(string name, string enable)
        {
            return new XElement(
                "ScreenItem",
                new XElement("Type", "HmiFaceplateContainer"),
                new XElement("Name", name),
                new XElement("ContainedType", "V0.1.0\\FP_Checkbox"),
                new XElement(
                    "Interface",
                    new XElement("InterfaceProperty", new XElement("PropertyName", "Enable"), new XElement("Value", new XAttribute("type", "String"), enable)),
                    new XElement("InterfaceProperty", new XElement("PropertyName", "Event"), new XElement("Value", new XAttribute("type", "String"), "Evt"))));
        }

        private static XElement Text(params (string Language, string Text)[] entries)
        {
            return new XElement("Text", entries.Select(e => new XElement("Item", new XElement("Language", e.Language), new XElement("Text", e.Text))));
        }

        private static XElement Tag(string name, string dataType)
        {
            return new XElement("HmiTag", new XElement("Name", name), new XElement("DataType", dataType));
        }
    }
}
