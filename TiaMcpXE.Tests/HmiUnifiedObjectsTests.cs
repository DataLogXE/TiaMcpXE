// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// WinCC Unified object kinds beyond screens, tags and alarms (logs, logging tags, lists, script modules, tag table
    /// groups, software): registry wiring, dotted attribute paths, and the property fallback of the object reader.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedObjectsTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

        private static object Invoke(string methodName, params object[] arguments)
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations)
                .GetMethods(Private)
                .Single(m => string.Equals(m.Name, methodName, StringComparison.Ordinal) && m.GetParameters().Length == arguments.Length);
            try
            {
                return method.Invoke(null, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static McpToolDefinition HmiTool()
        {
            return McpToolRegistry.Tools.Single(t => t.Name == "TiaHmiUnified");
        }

        [TestMethod]
        public void EveryObjectFamilyHasListAndGetOperations()
        {
            var tool = HmiTool();
            foreach (var family in TiaOpennessHmiUnifiedOperations.HmiObjectFamilies.Values)
            {
                foreach (var operation in family.NamesOnly ? new[] { "list" } : new[] { "list", "get" })
                {
                    var method = "tia.project.hmi_unified." + family.Segment + "." + operation;
                    Assert.IsTrue(tool.Operations.Any(o => o.BridgeMethod == method), "Missing " + method);
                }
            }
        }

        [TestMethod]
        public void CreateAndDeleteFollowOpennessCapabilities()
        {
            var tool = HmiTool();
            bool Has(string kind, string operation) => tool.Operations.Any(o => o.ObjectKind == kind && o.Operation == operation);

            Assert.IsTrue(Has("dataLog", "create"));
            Assert.IsTrue(Has("alarmLog", "delete"));
            Assert.IsTrue(Has("loggingTag", "create"));
            Assert.IsTrue(Has("opcUaAlarmType", "create"));
            // HmiTextListComposition has no Create; the textList create operation writes the import file itself.
            Assert.IsTrue(tool.Operations.Single(o => o.ObjectKind == "textList" && o.Operation == "create").Destructive);
            Assert.IsFalse(Has("graphicList", "create"), "HmiGraphicListComposition has no Create; lists come in through import.");
            Assert.IsFalse(Has("auditTrail", "delete"), "Audit trails cannot be deleted through Openness.");
            Assert.IsFalse(Has("systemTag", "set"));
            Assert.IsTrue(Has("software", "compile"));
        }

        [TestMethod]
        public void ResolveRoutesNewObjectKinds()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "set", ["objectKind"] = "loggingTag" };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out var method, out _));
            Assert.AreEqual("tia.project.hmi_unified.logging_tag.set", method);

            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "import", ["objectKind"] = "scriptModule" };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out method, out _));
            Assert.AreEqual("tia.project.hmi_unified.script_module.import", method);
        }

        [TestMethod]
        public void ImportIsDestructiveAndExportReadOnly()
        {
            var tool = HmiTool();
            var import = tool.Operations.Single(o => o.ObjectKind == "textList" && o.Operation == "import");
            var export = tool.Operations.Single(o => o.ObjectKind == "textList" && o.Operation == "export");
            Assert.IsTrue(import.Destructive);
            Assert.IsTrue(export.ReadOnly);
            CollectionAssert.Contains(import.Required.ToList(), "name");
        }

        [TestMethod]
        public void SplitAttributePathTrimsSegments()
        {
            CollectionAssert.AreEqual(
                new[] { "Settings", "LogTimePeriod", "Days" },
                TiaOpennessHmiUnifiedOperations.SplitAttributePath(" Settings . LogTimePeriod.Days "));
            CollectionAssert.AreEqual(new[] { "Cycle" }, TiaOpennessHmiUnifiedOperations.SplitAttributePath("Cycle"));
        }

        [TestMethod]
        public void SplitAttributePathRejectsEmptySegments()
        {
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.SplitAttributePath("Settings..Days"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.SplitAttributePath(""));
        }

        [TestMethod]
        public void RequireDefinedEnumNameListsValidValues()
        {
            var ex = Assert.ThrowsException<ArgumentException>(
                () => TiaOpennessHmiUnifiedOperations.RequireDefinedEnumName(typeof(DayOfWeek), "BackupMode", "Path"));
            StringAssert.Contains(ex.Message, "Valid values: Sunday, Monday");

            TiaOpennessHmiUnifiedOperations.RequireDefinedEnumName(typeof(DayOfWeek), "Day", "friday");
            TiaOpennessHmiUnifiedOperations.RequireDefinedEnumName(typeof(DayOfWeek), "Day", "5");
            TiaOpennessHmiUnifiedOperations.RequireDefinedEnumName(typeof(AttributeTargets), "Targets", "Class, Method");
            TiaOpennessHmiUnifiedOperations.RequireDefinedEnumName(typeof(string), "Name", "anything");
        }

        [TestMethod]
        public void SetAttributePathCoercesObjectPropertiesToTheCurrentValueType()
        {
            var alarm = new StubAnalogAlarm();
            Invoke("SetAttributePath", alarm, "ConditionValue", "42");
            Assert.AreEqual(42.0, alarm.ConditionValue);

            alarm.ConditionValue = null;
            Invoke("SetAttributePath", alarm, "ConditionValue", "abc");
            Assert.AreEqual("abc", alarm.ConditionValue);
        }

        [TestMethod]
        public void AttributeInfoWritabilityComesFromAccessMode()
        {
            Assert.AreEqual(true, TiaOpennessHmiUnifiedOperations.IsAttributeInfoWritable(new StubAttributeInfo(StubAccessMode.ReadWrite)));
            Assert.AreEqual(true, TiaOpennessHmiUnifiedOperations.IsAttributeInfoWritable(new StubAttributeInfo(StubAccessMode.Write)));
            Assert.AreEqual(false, TiaOpennessHmiUnifiedOperations.IsAttributeInfoWritable(new StubAttributeInfo(StubAccessMode.Read)));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.IsAttributeInfoWritable(new object()));
        }

        [TestMethod]
        public void UnchangedXmlScalarsAreRecognizedInTheExportTextForm()
        {
            var tag = new StubXmlTag();
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsUnchangedXmlScalar(tag, "AcquisitionCycle", new System.Xml.Linq.XElement("AcquisitionCycle", "T1s")));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsUnchangedXmlScalar(tag, "Mode", new System.Xml.Linq.XElement("Mode", "Friday")));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsUnchangedXmlScalar(tag, "LinearScaling", new System.Xml.Linq.XElement("LinearScaling", "False")));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.IsUnchangedXmlScalar(tag, "Scale", new System.Xml.Linq.XElement("Scale", "1.5")));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.IsUnchangedXmlScalar(tag, "AcquisitionCycle", new System.Xml.Linq.XElement("AcquisitionCycle", "T2s")));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.IsUnchangedXmlScalar(tag, "Mode", new System.Xml.Linq.XElement("Mode", new System.Xml.Linq.XElement("Value", "Friday"))));
        }

        [TestMethod]
        public void PartPathWalksPropertiesNamesAndIndexes()
        {
            var root = new StubPartRoot();
            root.TrendAreas.Create("Area_1");
            var area2 = root.TrendAreas.Create("Area_2");

            Assert.AreSame(root.TrendAreas, TiaOpennessHmiUnifiedOperations.WalkPartPath(root, "TrendAreas"));
            Assert.AreSame(area2, TiaOpennessHmiUnifiedOperations.WalkPartPath(root, " trendareas / area_2 "));
            Assert.AreSame(area2, TiaOpennessHmiUnifiedOperations.WalkPartPath(root, "TrendAreas/#1"));
            Assert.AreSame(root, TiaOpennessHmiUnifiedOperations.WalkPartPath(root, ""));

            var missing = Assert.ThrowsException<InvalidOperationException>(() => TiaOpennessHmiUnifiedOperations.WalkPartPath(root, "TrendAreas/#5"));
            StringAssert.Contains(missing.Message, "partGet");
            var noProperty = Assert.ThrowsException<InvalidOperationException>(() => TiaOpennessHmiUnifiedOperations.WalkPartPath(root, "Axes"));
            StringAssert.Contains(noProperty.Message, "TrendAreas");
        }

        [TestMethod]
        public void PartCreateSetDeleteUseTheCompositionOverloads()
        {
            var root = new StubPartRoot();
            TiaOpennessHmiUnifiedOperations.CreatePart(root, "TrendAreas", "Area_1", null);
            TiaOpennessHmiUnifiedOperations.CreatePart(root, "TrendAreas", null, null);
            Assert.AreEqual("Area_1", root.TrendAreas[0].Name);
            Assert.AreEqual("unnamed", root.TrendAreas[1].Name);

            TiaOpennessHmiUnifiedOperations.CreatePart(root, "Points", null, "10,20");
            Assert.AreEqual(10, root.Points[0].X);
            Assert.AreEqual(20, root.Points[0].Y);

            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.CreatePart(root, "TrendAreas/#0", "x", null));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.DeletePart(root, ""));

            TiaOpennessHmiUnifiedOperations.DeletePart(root, "TrendAreas/Area_1");
            Assert.AreEqual(1, root.TrendAreas.Count);
        }

        [TestMethod]
        public void PartDeleteClearsAFaceplateInterfaceBindingInsteadOfDeletingIt()
        {
            var root = new StubFaceplateContainer();
            var result = TiaOpennessHmiUnifiedOperations.DeletePart(root, "Interface/ParaChanged");
            Assert.AreEqual(string.Empty, root.Interface[0].Value);
            Assert.AreEqual(5, root.Interface[1].Value, "Other static values stay.");
            var text = System.Text.Json.JsonSerializer.Serialize(result);
            StringAssert.Contains(text, "\"cleared\":true");
            StringAssert.Contains(text, "\"previousValue\":\"Tag_TO_DELETE\"");

            var number = System.Text.Json.JsonSerializer.Serialize(TiaOpennessHmiUnifiedOperations.DeletePart(root, "Interface/Count"));
            StringAssert.Contains(number, "\"cleared\":false");
            StringAssert.Contains(number, "Int32 value was kept");
        }

        [TestMethod]
        public void ItemUnbindClearsAFaceplateInterfaceTagParameter()
        {
            var root = new StubFaceplateContainer();
            var text = System.Text.Json.JsonSerializer.Serialize(
                TiaOpennessHmiUnifiedOperations.UnbindScreenItemProperty(root, "Interface/ParaChanged"));
            Assert.AreEqual(string.Empty, root.Interface[0].Value);
            StringAssert.Contains(text, "\"propertyName\":\"Interface/ParaChanged\"");
            StringAssert.Contains(text, "\"previousValue\":\"Tag_TO_DELETE\"");

            var again = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessHmiUnifiedOperations.UnbindScreenItemProperty(root, "Interface/ParaChanged"));
            Assert.AreEqual(McpErrorCodes.NotFound, again.Code);
        }

        [TestMethod]
        public void PartOperationsAreRegisteredForScreenTagAndConnection()
        {
            var tool = HmiTool();
            foreach (var kind in new[] { "screen", "tag", "connection" })
            {
                foreach (var operation in new[] { "partGet", "partCreate", "partSet", "partDelete" })
                {
                    Assert.IsTrue(tool.Operations.Any(o => o.ObjectKind == kind && o.Operation == operation), "Missing " + kind + "/" + operation);
                }
            }

            Assert.IsTrue(tool.Operations.Single(o => o.ObjectKind == "screen" && o.Operation == "partGet").ReadOnly);
            Assert.IsTrue(tool.Operations.Single(o => o.ObjectKind == "tag" && o.Operation == "partDelete").Destructive);
            CollectionAssert.DoesNotContain(
                tool.Operations.Single(o => o.ObjectKind == "screen" && o.Operation == "itemEventCreate").Required.ToList(),
                "name",
                "Screen events need no item.");
            Assert.IsTrue(tool.Operations.Any(o => o.ObjectKind == "screen" && o.Operation == "itemBindScript"));
            Assert.IsTrue(tool.Operations.Any(o => o.ObjectKind == "screen" && o.Operation == "resize"));
        }

        [TestMethod]
        public void AttributeInfoValueTypeComesFromSupportedTypes()
        {
            Assert.AreEqual(typeof(DayOfWeek), TiaOpennessHmiUnifiedOperations.AttributeInfoValueType(new StubTypedAttributeInfo(typeof(object), typeof(DayOfWeek))));
            Assert.AreEqual(typeof(object), TiaOpennessHmiUnifiedOperations.AttributeInfoValueType(new StubTypedAttributeInfo(typeof(object))));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.AttributeInfoValueType(new StubAttributeInfo(StubAccessMode.ReadWrite)));
        }

        [TestMethod]
        public void SingleBitConditionEncodesTheBitNumber()
        {
            Assert.AreEqual(1L, TiaOpennessHmiUnifiedOperations.SingleBitCondition(0));
            Assert.AreEqual(4L, TiaOpennessHmiUnifiedOperations.SingleBitCondition(2));
            Assert.AreEqual(long.MinValue, TiaOpennessHmiUnifiedOperations.SingleBitCondition(63), "Bit 63 maps to the UInt64 high bit.");
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => TiaOpennessHmiUnifiedOperations.SingleBitCondition(64));
        }

        [TestMethod]
        public void SetAttributePathWritesNestedProperties()
        {
            var log = new StubLog();
            Assert.AreEqual("Settings.LogMaxSize", Invoke("SetAttributePath", log, "Settings.LogMaxSize", "250"));
            Invoke("SetAttributePath", log, "Settings.LogTimePeriod.Days", "7");
            Invoke("SetAttributePath", log, "AggregationDelay", "00:05:00");
            Invoke("SetAttributePath", log, "SegmentStartTime", "2026-10-17T06:00:00");

            Assert.AreEqual(250u, log.Settings.LogMaxSize);
            Assert.AreEqual(7u, log.Settings.LogTimePeriod.Days);
            Assert.AreEqual(TimeSpan.FromMinutes(5), log.AggregationDelay);
            Assert.AreEqual(new DateTime(2026, 10, 17, 6, 0, 0), log.SegmentStartTime);
        }

        [TestMethod]
        public void SetAttributePathRejectsScalarIntermediate()
        {
            var log = new StubLog();
            var ex = Assert.ThrowsException<InvalidOperationException>(() => Invoke("SetAttributePath", log, "Name.Length", "3"));
            StringAssert.Contains(ex.Message, "not a nested object");
        }

        [TestMethod]
        public void ResolveTagTableGroupWalksNestedPaths()
        {
            var inner = new StubGroup("Sub");
            var top = new StubGroup("Plant");
            top.Groups.Add(inner);
            var hmi = new StubHmi();
            hmi.TagTableGroups.Add(top);

            Assert.AreSame(inner, Invoke("ResolveTagTableGroup", hmi, "plant/SUB"));
            var ex = Assert.ThrowsException<InvalidOperationException>(() => Invoke("ResolveTagTableGroup", hmi, "Plant/Missing"));
            StringAssert.Contains(ex.Message, "TiaHmiUnified(list, tagTableGroup)");
        }

        [TestMethod]
        public void PlantModelAndAuditClassOperationsAreRegistered()
        {
            var tool = HmiTool();
            McpToolOperation Op(string kind, string operation) => tool.Operations.SingleOrDefault(o => o.ObjectKind == kind && o.Operation == operation);

            foreach (var kind in new[] { "plantView", "plantViewNode" })
            {
                foreach (var operation in new[] { "list", "get", "create", "delete", "set" })
                {
                    Assert.IsNotNull(Op(kind, operation), "Missing " + kind + "/" + operation);
                }
            }

            Assert.IsTrue(Op("plantView", "list").ReadOnly);
            Assert.IsTrue(Op("plantViewNode", "delete").Destructive);
            CollectionAssert.DoesNotContain(Op("plantView", "list").Required.ToList(), "device", "Plant views belong to the project.");
            CollectionAssert.Contains(Op("plantViewNode", "get").Required.ToList(), "nodePath");
            Assert.IsNotNull(Op("plantObjectTag", "set"));
            Assert.IsNull(Op("plantObjectTag", "create"), "Interface tags come from the plant object type.");
            Assert.IsTrue(Op("alarmAuditClass", "list").ReadOnly);
            foreach (var operation in new[] { "get", "create", "delete", "set" })
            {
                Assert.IsNull(
                    Op("alarmAuditClass", operation),
                    "Alarm audit classes are system-generated and reading their properties crashed TIA; no " + operation + ".");
            }
        }

        [TestMethod]
        public void ResolvePlantViewDefaultsToTheOnlyView()
        {
            var views = new StubGroupComposition { new StubGroup("Plant") };
            Assert.AreSame(views[0], TiaOpennessHmiUnifiedOperations.ResolvePlantView(views, null));
            Assert.AreSame(views[0], TiaOpennessHmiUnifiedOperations.ResolvePlantView(views, "PLANT"));

            var none = Assert.ThrowsException<InvalidOperationException>(
                () => TiaOpennessHmiUnifiedOperations.ResolvePlantView(new StubGroupComposition(), " "));
            StringAssert.Contains(none.Message, "TiaHmiUnified(create, plantView)");
        }

        [TestMethod]
        public void ResolvePlantViewNodeWalksSlashPaths()
        {
            var motor = new StubNode("Motor");
            var mixing = new StubNode("Mixing");
            mixing.PlantViewNodes.Add(motor);
            var view = new StubNode("Plant");
            view.PlantViewNodes.Add(mixing);

            Assert.AreSame(motor, TiaOpennessHmiUnifiedOperations.ResolvePlantViewNode(view, "mixing/MOTOR"));
            Assert.AreSame(mixing, TiaOpennessHmiUnifiedOperations.ResolvePlantViewNode(view, "/Mixing/"));
            var ex = Assert.ThrowsException<InvalidOperationException>(
                () => TiaOpennessHmiUnifiedOperations.ResolvePlantViewNode(view, "Mixing/Pump"));
            StringAssert.Contains(ex.Message, "TiaHmiUnified(list, plantViewNode)");
        }

        [TestMethod]
        public void FindTagTableSearchesRootThenNestedGroups()
        {
            var rootTable = new StubTable("Default tag table");
            var nestedTable = new StubTable("Motors");
            var inner = new StubGroup("Sub");
            inner.TagTables.Add(nestedTable);
            var top = new StubGroup("Plant");
            top.Groups.Add(inner);
            var hmi = new StubHmi();
            hmi.TagTables.Add(rootTable);
            hmi.TagTableGroups.Add(top);

            Assert.AreSame(rootTable, TiaOpennessHmiUnifiedOperations.FindTagTable(hmi, "Default tag table"));
            Assert.AreSame(nestedTable, TiaOpennessHmiUnifiedOperations.FindTagTable(hmi, " motors "));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.FindTagTable(hmi, "Missing"));
        }

        public sealed class StubDuration
        {
            public uint Days { get; set; }
        }

        public sealed class StubSettings
        {
            public uint LogMaxSize { get; set; }
            public StubDuration LogTimePeriod { get; } = new StubDuration();
        }

        public sealed class StubLog
        {
            public string Name { get; set; } = "DataLog_1";
            public StubSettings Settings { get; } = new StubSettings();
            public TimeSpan AggregationDelay { get; set; }
            public DateTime SegmentStartTime { get; set; }
        }

        /// <summary>V21 EngineeringAttributeInfo shape: SupportedTypes instead of ValueType/Type.</summary>
        public sealed class StubTypedAttributeInfo
        {
            public StubTypedAttributeInfo(params Type[] supportedTypes)
            {
                SupportedTypes = supportedTypes;
            }

            public string Name { get; } = "Attr";
            public IEnumerable<Type> SupportedTypes { get; }
        }

        public sealed class StubPart
        {
            public StubPart(StubPartComposition owner, string name)
            {
                Owner = owner;
                Name = name;
            }

            private StubPartComposition Owner { get; }
            public string Name { get; }

            public void Delete()
            {
                Owner.Remove(this);
            }
        }

        public sealed class StubPartComposition : List<StubPart>
        {
            public StubPart Create()
            {
                return Create("unnamed");
            }

            public StubPart Create(string name)
            {
                var part = new StubPart(this, name);
                Add(part);
                return part;
            }

            public StubPart Find(string name)
            {
                return this.FirstOrDefault(p => p.Name == name);
            }
        }

        public sealed class StubPoint
        {
            public int X { get; set; }
            public int Y { get; set; }
        }

        public sealed class StubPointComposition : List<StubPoint>
        {
            public StubPoint Create(int x, int y)
            {
                var point = new StubPoint { X = x, Y = y };
                Add(point);
                return point;
            }
        }

        public sealed class StubPartRoot
        {
            public StubPartComposition TrendAreas { get; } = new StubPartComposition();
            public StubPointComposition Points { get; } = new StubPointComposition();
        }

        public sealed class StubFaceplateContainer
        {
            public StubInterfaceComposition Interface { get; } = new StubInterfaceComposition
            {
                new HmiFaceplateInterface { PropertyName = "ParaChanged", Value = "Tag_TO_DELETE" },
                new HmiFaceplateInterface { PropertyName = "Count", Value = 5 }
            };
        }

        public sealed class StubInterfaceComposition : List<HmiFaceplateInterface>
        {
        }

        /// <summary>Shape of the V21 HmiFaceplateInterface: PropertyName, Value (object), Dynamizations, no Delete.</summary>
        public sealed class HmiFaceplateInterface
        {
            public string PropertyName { get; set; }
            public object Value { get; set; }
            public StubDynamizationComposition Dynamizations { get; } = new StubDynamizationComposition();
        }

        public sealed class StubDynamizationComposition : List<object>
        {
        }

        public sealed class StubXmlTag
        {
            public string AcquisitionCycle { get; set; } = "T1s";
            public DayOfWeek Mode { get; set; } = DayOfWeek.Friday;
            public bool LinearScaling { get; set; }
            public double Scale { get; set; } = 1.5;
        }

        /// <summary>Shape of the V21 EngineeringAttributeAccessMode flags.</summary>
        [Flags]
        public enum StubAccessMode
        {
            None = 0,
            Read = 1,
            Write = 2,
            ReadWrite = Read | Write
        }

        /// <summary>V21 EngineeringAttributeInfo: Name and AccessMode, no Writable property.</summary>
        public sealed class StubAttributeInfo
        {
            public StubAttributeInfo(StubAccessMode accessMode)
            {
                AccessMode = accessMode;
            }

            public string Name { get; } = "Attr";
            public StubAccessMode AccessMode { get; }
        }

        public sealed class StubNode
        {
            public StubNode(string name)
            {
                Name = name;
            }

            public string Name { get; }
            public List<StubNode> PlantViewNodes { get; } = new List<StubNode>();
        }

        public sealed class StubAnalogAlarm
        {
            public object ConditionValue { get; set; } = 0.0;
        }

        public sealed class StubGroupComposition : List<StubGroup>
        {
            public StubGroup Find(string name)
            {
                return this.FirstOrDefault(g => g.Name == name);
            }
        }

        public sealed class StubGroup
        {
            public StubGroup(string name)
            {
                Name = name;
            }

            public string Name { get; }
            public StubGroupComposition Groups { get; } = new StubGroupComposition();
            public StubTableComposition TagTables { get; } = new StubTableComposition();
        }

        public sealed class StubTable
        {
            public StubTable(string name)
            {
                Name = name;
            }

            public string Name { get; }
        }

        public sealed class StubTableComposition : List<StubTable>
        {
            public StubTable Find(string name)
            {
                return this.FirstOrDefault(t => t.Name == name);
            }
        }

        public sealed class StubHmi
        {
            public StubTableComposition TagTables { get; } = new StubTableComposition();
            public StubGroupComposition TagTableGroups { get; } = new StubGroupComposition();
        }
    }
}
