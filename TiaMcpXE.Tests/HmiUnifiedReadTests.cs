// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Screen and tag table group traversal, the attribute reader behind bulk get, faceplate interface bindings, event
    /// script XML import, and cross-reference nesting of the WinCC Unified operations, exercised against stand-in
    /// Openness types.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedReadTests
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

        private static object NewReader()
        {
            var type = typeof(TiaOpennessHmiUnifiedOperations).GetNestedType("HmiAttributeReader", BindingFlags.NonPublic);
            return Activator.CreateInstance(type, nonPublic: true);
        }

        private static Dictionary<string, object> Read(object reader, object obj, params string[] skip)
        {
            var method = reader.GetType().GetMethods().Single(m => m.Name == "Read" && m.GetParameters().Length == 2);
            return (Dictionary<string, object>)method.Invoke(reader, new object[] { obj, skip });
        }

        private static string Field(object o, string name)
        {
            return (string)o.GetType().GetField(name).GetValue(o);
        }

        private static StubHmiSoftware Hmi()
        {
            var inner = new StubGroup("Sub", new StubScreen("Deep"));
            var top = new StubGroup("16 SV", new StubScreen("SV_Main"), new StubScreen("SV_Recipe"));
            top.Groups.Add(inner);
            var hmi = new StubHmiSoftware();
            hmi.Screens.Add(new StubScreen("Root"));
            hmi.ScreenGroups.Add(top);
            hmi.ScreenGroups.Add(new StubGroup("Empty"));
            return hmi;
        }

        [TestMethod]
        public void ScreensInNestedGroupsAreCollectedWithTheirPaths()
        {
            var screens = ((IEnumerable)Invoke("CollectScreens", Hmi(), null, true)).Cast<object>()
                .Select(s => Field(s, "Name") + "@" + Field(s, "GroupPath"))
                .ToList();
            CollectionAssert.AreEqual(new[] { "Root@", "SV_Main@16 SV", "SV_Recipe@16 SV", "Deep@16 SV/Sub" }, screens, string.Join(" | ", screens));

            var below = ((IEnumerable)Invoke("CollectScreens", Hmi(), "16 sv", false)).Cast<object>().Select(s => Field(s, "Name")).ToList();
            CollectionAssert.AreEqual(new[] { "SV_Main", "SV_Recipe" }, below, "Not recursive: only the group itself.");

            var groups = ((IEnumerable)Invoke("CollectScreenGroups", Hmi())).Cast<KeyValuePair<string, object>>().Select(g => g.Key).ToList();
            CollectionAssert.AreEqual(new[] { "16 SV", "16 SV/Sub", "Empty" }, groups);
        }

        [TestMethod]
        public void ScreenIsFoundByNameInAnyGroup()
        {
            var hmi = Hmi();
            var deep = Invoke("FindScreen", hmi, "deep");
            Assert.IsNotNull(deep);
            Assert.AreEqual("16 SV/Sub", Field(deep, "GroupPath"));
            Assert.AreSame(hmi.ScreenGroups[0].Groups[0].Screens, deep.GetType().GetField("Composition").GetValue(deep),
                "Import re-creates the screen in the composition that holds it.");
            Assert.AreEqual(string.Empty, Field(Invoke("FindScreen", hmi, "Root"), "GroupPath"));
            Assert.IsNull(Invoke("FindScreen", hmi, "Missing"));

            Assert.AreEqual("Sub", ((StubGroup)Invoke("ResolveScreenGroup", hmi, "16 SV\\Sub")).Name);
            Assert.ThrowsException<InvalidOperationException>(() => Invoke("ResolveScreenGroup", hmi, "16 SV/Nope"));
        }

        [TestMethod]
        public void AttributeReaderReadsAllAttributesAsJsonValues()
        {
            var alarm = new StubEngineeringObject(
                ("Name", "BitAlarm_1"),
                ("EventText", new MultilingualText(("en-US", "<body><p>Emergency stop &amp; door</p></body>"), ("de-DE", ""))),
                ("RaisedStateTag", "Alarm_Word"),
                ("RaisedStateTagBitNumber", 3u),
                ("TriggerMode", DayOfWeek.Monday),
                ("Origin", null),
                ("Area", string.Empty),
                ("AlarmParameterTags", new[] { "P1", "P2" }),
                ("Trigger", new StubEngineeringObject(("Type", "Cyclic"), ("Cycle", "T1s"))));

            var result = Read(NewReader(), alarm);
            Assert.AreEqual("BitAlarm_1", result["Name"]);
            var text = (IDictionary<string, object>)result["EventText"];
            Assert.AreEqual("Emergency stop & door", text["en-US"], "Formatted text becomes plain text.");
            Assert.IsFalse(text.ContainsKey("de-DE"), "Empty cultures are left out.");
            Assert.AreEqual("Alarm_Word", result["RaisedStateTag"]);
            Assert.AreEqual(3u, result["RaisedStateTagBitNumber"]);
            Assert.AreEqual("Monday", result["TriggerMode"]);
            Assert.IsFalse(result.ContainsKey("Origin") || result.ContainsKey("Area"), "Null and empty values are left out.");
            CollectionAssert.AreEqual(new object[] { "P1", "P2" }, ((IList)result["AlarmParameterTags"]).Cast<object>().ToArray());
            Assert.AreEqual("T1s", ((IDictionary<string, object>)result["Trigger"])["Cycle"]);
            Assert.AreEqual(1, alarm.GetAttributesCalls, "All attributes in one GetAttributes call.");
        }

        [TestMethod]
        public void AttributeReaderAddsTypedTextProperties()
        {
            var alarm = new StubAlarm();
            var result = Read(NewReader(), alarm);
            Assert.AreEqual("Kette blockiert", ((IDictionary<string, object>)result["EventText"])["de-DE"],
                "MultilingualText properties outside GetAttributeInfos are read too.");
            Assert.IsFalse(result.ContainsKey("InfoText"), "Empty texts are left out.");

            var withoutTexts = NewReader();
            withoutTexts.GetType().GetProperty("IncludeTextProperties").SetValue(withoutTexts, false, null);
            var plain = Read(withoutTexts, alarm);
            Assert.IsFalse(plain.ContainsKey("EventText"), "Alarm get reads texts only with includeTexts.");
            Assert.AreEqual("Alarm_Word", plain["RaisedStateTag"]);
        }

        [TestMethod]
        public void AttributeReaderFallsBackToSingleReadsWhenTheBatchFails()
        {
            var obj = new StubEngineeringObject(("Name", "Tag_1"), ("PlcTag", "\"DB\".x")) { FailBatch = true };
            var result = Read(NewReader(), obj);
            Assert.AreEqual("\"DB\".x", result["PlcTag"]);
        }

        [TestMethod]
        public void ScreenItemsCarryDynamizationsAndEventScripts()
        {
            var item = new StubScreenItem("IOField_1");
            item.Dynamizations.Add(new StubEngineeringObject(("DynamizationType", "Tag"), ("PropertyName", "ProcessValue"), ("Tag", "RO_Speed")));
            item.EventHandlers.Add(new StubEventHandler("Tapped", new StubEngineeringObject(("ScriptCode", "Tags('x').Write(1);"), ("Async", false))));
            var screen = new StubScreen("Main");
            screen.ScreenItems.Add(item);
            var reference = Invoke("FindScreen", new StubHmiSoftware { Screens = { screen } }, "Main");

            var json = (Dictionary<string, object>)Invoke("ReadScreen", reference, TiaOpennessHmiUnifiedOperations.ScreenDetailItems, NewReader());
            Assert.AreEqual(1, json["itemCount"]);
            var entry = (Dictionary<string, object>)((IList)json["items"])[0];
            Assert.AreEqual("StubScreenItem", entry["type"]);
            Assert.IsFalse(entry.ContainsKey("attributes"), "Item attributes only with detail full.");
            var dynamization = (IDictionary<string, object>)((IList)entry["dynamizations"])[0];
            Assert.AreEqual("RO_Speed", dynamization["Tag"]);
            var handler = (IDictionary<string, object>)((IList)entry["events"])[0];
            Assert.AreEqual("Tapped", handler["eventType"]);
            Assert.AreEqual("Tags('x').Write(1);", handler["ScriptCode"]);

            var summary = (Dictionary<string, object>)Invoke("ReadScreen", reference, TiaOpennessHmiUnifiedOperations.ScreenDetailSummary, NewReader());
            Assert.IsFalse(summary.ContainsKey("items"));
            var full = (Dictionary<string, object>)Invoke("ReadScreen", reference, TiaOpennessHmiUnifiedOperations.ScreenDetailFull, NewReader());
            Assert.AreEqual(10, ((IDictionary<string, object>)((Dictionary<string, object>)((IList)full["items"])[0])["attributes"])["Left"]);
        }

        [TestMethod]
        public void FaceplateContainersCarryTheirInterfaceBindings()
        {
            var faceplate = new StubFaceplateContainer("FP_Motor");
            var bound = new StubFaceplateInterface("Speed", null);
            bound.Dynamizations.Add(new StubEngineeringObject(("DynamizationType", "Tag"), ("PropertyName", "Speed"), ("Tag", "M1_Speed")));
            bound.PropertyEventHandlers.Add(new StubEventHandler("Change", new StubEngineeringObject(("ScriptCode", "HMIRuntime.Trace('x');"))));
            faceplate.Interface.Add(bound);
            faceplate.Interface.Add(new StubFaceplateInterface("Motor", new HmiTag { Name = "M1_UDT" }));
            faceplate.Interface.Add(new StubFaceplateInterface("Unused", null));
            faceplate.Interface.Add(new StubFaceplateInterface(
                "TextOn",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><ProjectText><body><p>Backup &amp; Restore</p></body></ProjectText>"));
            var screen = new StubScreen("Main");
            screen.ScreenItems.Add(faceplate);
            screen.ScreenItems.Add(new StubScreenItem("Text_1"));
            var reference = Invoke("FindScreen", new StubHmiSoftware { Screens = { screen } }, "Main");

            var json = (Dictionary<string, object>)Invoke("ReadScreen", reference, TiaOpennessHmiUnifiedOperations.ScreenDetailItems, NewReader());
            var items = (IList)json["items"];
            var entries = ((IList)((Dictionary<string, object>)items[0])["interface"]).Cast<IDictionary<string, object>>().ToList();
            CollectionAssert.AreEqual(new[] { "Speed", "Motor", "Unused", "TextOn" }, entries.Select(e => (string)e["propertyName"]).ToArray());
            Assert.AreEqual("Backup & Restore", entries[3]["value"], "Formatted text values become plain text.");
            var dynamization = (IDictionary<string, object>)((IList)entries[0]["dynamizations"])[0];
            Assert.AreEqual("M1_Speed", dynamization["Tag"], "Tag dynamization on the interface property.");
            Assert.AreEqual("M1_UDT", entries[1]["value"], "Tag values are reported by name.");
            Assert.IsFalse(entries[2].ContainsKey("value") || entries[2].ContainsKey("dynamizations"), "Unbound properties carry only their name.");
            Assert.IsFalse(((Dictionary<string, object>)items[1]).ContainsKey("interface"), "Only faceplate containers have an interface.");
            Assert.IsFalse(entries[0].ContainsKey("propertyEvents"), "Interface property events only with detail full.");

            var full = (Dictionary<string, object>)Invoke("ReadScreen", reference, TiaOpennessHmiUnifiedOperations.ScreenDetailFull, NewReader());
            var fullEntry = (IDictionary<string, object>)((IList)((Dictionary<string, object>)((IList)full["items"])[0])["interface"])[0];
            var propertyEvent = (IDictionary<string, object>)((IList)fullEntry["propertyEvents"])[0];
            Assert.AreEqual("HMIRuntime.Trace('x');", propertyEvent["ScriptCode"]);
        }

        [TestMethod]
        public void TagTablesInNestedGroupsAreFound()
        {
            var sub = new StubTagTableGroup("Sub", new StubTagTable("Deep_Tags"));
            var line = new StubTagTableGroup("Line 1", new StubTagTable("L1_Tags"));
            line.Groups.Add(sub);
            var hmi = new StubHmiSoftware();
            hmi.TagTables.Add(new StubTagTable("Default tag table"));
            hmi.TagTableGroups.Add(line);

            var refs = ((IEnumerable)Invoke("EnumerateTagTables", hmi)).Cast<object>().ToList();
            var tables = refs
                .Select(t => ((StubTagTable)t.GetType().GetField("Table").GetValue(t)).Name + "@" + Field(t, "GroupPath"))
                .ToList();
            CollectionAssert.AreEqual(new[] { "Default tag table@", "L1_Tags@Line 1", "Deep_Tags@Line 1/Sub" }, tables, string.Join(" | ", tables));
            Assert.AreSame(hmi.TagTables, refs[0].GetType().GetField("Composition").GetValue(refs[0]));
            Assert.AreSame(sub.TagTables, refs[2].GetType().GetField("Composition").GetValue(refs[2]), "XML import re-creates the table in the group that holds it.");

            Assert.AreEqual("Deep_Tags", ((StubTagTable)Invoke("FindTagTable", hmi, "deep_tags")).Name);
            Assert.AreEqual("Default tag table", ((StubTagTable)Invoke("FindTagTable", hmi, " Default tag table ")).Name);
            Assert.IsNull(Invoke("FindTagTable", hmi, "Missing"));
        }

        [TestMethod]
        public void ScreenXmlImportWritesEventScriptAttributes()
        {
            var item = new StubImportItem();
            var element = XElement.Parse(
                "<ScreenItem><EventHandlers><EventHandler><EventType>Tapped</EventType>"
                + "<ScriptCode>Tags('x').Write(1);</ScriptCode></EventHandler></EventHandlers></ScreenItem>");
            var warnings = new List<string>();
            Invoke("ImportEventHandlersXml", element, item, warnings);

            var handler = item.EventHandlers.Single();
            Assert.AreEqual("Tapped", handler.EventType);
            Assert.AreEqual("Tags('x').Write(1);", handler.Script.GetAttribute("ScriptCode"), string.Join(" | ", warnings));
        }

        [TestMethod]
        public void PlainTextKeepsParagraphsAsLines()
        {
            Assert.AreEqual("Zeile 1\nZeile 2", TiaOpennessHmiUnifiedOperations.PlainText("<body><p>Zeile 1</p><p>Zeile 2</p></body>"));
            Assert.AreEqual("a < b", TiaOpennessHmiUnifiedOperations.PlainText("a < b"));
        }


        public sealed class StubComposition<T> : List<T>
            where T : class
        {
            public T Find(string name)
            {
                return this.FirstOrDefault(o => string.Equals((string)o.GetType().GetProperty("Name").GetValue(o, null), name, StringComparison.Ordinal));
            }
        }

        public sealed class StubHmiSoftware
        {
            public StubComposition<StubScreen> Screens { get; } = new StubComposition<StubScreen>();

            public StubComposition<StubGroup> ScreenGroups { get; } = new StubComposition<StubGroup>();

            public StubComposition<StubTagTable> TagTables { get; } = new StubComposition<StubTagTable>();

            public StubComposition<StubTagTableGroup> TagTableGroups { get; } = new StubComposition<StubTagTableGroup>();
        }

        public sealed class StubTagTable
        {
            public StubTagTable(string name)
            {
                Name = name;
            }

            public string Name { get; }
        }

        public sealed class StubTagTableGroup
        {
            public StubTagTableGroup(string name, params StubTagTable[] tables)
            {
                Name = name;
                TagTables.AddRange(tables);
            }

            public string Name { get; }

            public StubComposition<StubTagTable> TagTables { get; } = new StubComposition<StubTagTable>();

            public StubComposition<StubTagTableGroup> Groups { get; } = new StubComposition<StubTagTableGroup>();
        }

        public sealed class StubGroup
        {
            public StubGroup(string name, params StubScreen[] screens)
            {
                Name = name;
                Screens.AddRange(screens);
            }

            public string Name { get; }

            public StubComposition<StubScreen> Screens { get; } = new StubComposition<StubScreen>();

            public StubComposition<StubGroup> Groups { get; } = new StubComposition<StubGroup>();
        }

        public sealed class StubScreen
        {
            public StubScreen(string name)
            {
                Name = name;
            }

            public string Name { get; }

            public List<StubEngineeringObject> ScreenItems { get; } = new List<StubEngineeringObject>();

            public IEnumerable<string> GetAttributeInfos()
            {
                return Enumerable.Empty<string>();
            }
        }

        public class StubEngineeringObject
        {
            private readonly List<(string Name, object Value)> _attributes;

            public StubEngineeringObject(params (string Name, object Value)[] attributes)
            {
                _attributes = attributes.ToList();
            }

            public bool FailBatch { get; set; }

            public int GetAttributesCalls { get; private set; }

            public IEnumerable<StubAttributeInfo> GetAttributeInfos()
            {
                return _attributes.Select(a => new StubAttributeInfo { Name = a.Name, Writable = true }).ToList();
            }

            public IList<object> GetAttributes(IList<string> names)
            {
                GetAttributesCalls++;
                if (FailBatch)
                {
                    throw new InvalidOperationException("Attribute not supported.");
                }

                return names.Select(GetAttribute).ToList();
            }

            public object GetAttribute(string name)
            {
                return _attributes.First(a => a.Name == name).Value;
            }

            public void SetAttribute(string name, object value)
            {
                var index = _attributes.FindIndex(a => a.Name == name);
                if (index < 0)
                {
                    throw new InvalidOperationException("Attribute not supported: " + name);
                }

                _attributes[index] = (name, value);
            }
        }

        public sealed class StubAlarm : StubEngineeringObject
        {
            public StubAlarm()
                : base(("Name", "BitAlarm_2"), ("RaisedStateTag", "Alarm_Word"))
            {
            }

            public MultilingualText EventText { get; } = new MultilingualText(("de-DE", "<body><p>Kette blockiert</p></body>"));

            public MultilingualText InfoText { get; } = new MultilingualText(("de-DE", ""));
        }

        public sealed class StubScreenItem : StubEngineeringObject
        {
            public StubScreenItem(string name)
                : base(("Name", name), ("Left", 10), ("Visible", true))
            {
                Name = name;
            }

            public string Name { get; }

            public List<StubEngineeringObject> Dynamizations { get; } = new List<StubEngineeringObject>();

            public List<StubEventHandler> EventHandlers { get; } = new List<StubEventHandler>();
        }

        public sealed class StubFaceplateContainer : StubEngineeringObject
        {
            public StubFaceplateContainer(string name)
                : base(("Name", name), ("ContainedType", "Motor_Faceplate"))
            {
                Name = name;
            }

            public string Name { get; }

            public List<StubEngineeringObject> Dynamizations { get; } = new List<StubEngineeringObject>();

            public List<StubFaceplateInterface> Interface { get; } = new List<StubFaceplateInterface>();
        }

        public sealed class StubFaceplateInterface
        {
            public StubFaceplateInterface(string propertyName, object value)
            {
                PropertyName = propertyName;
                Value = value;
            }

            public string PropertyName { get; }

            public object Value { get; }

            public List<StubEngineeringObject> Dynamizations { get; } = new List<StubEngineeringObject>();

            public List<StubEventHandler> PropertyEventHandlers { get; } = new List<StubEventHandler>();
        }

        public sealed class HmiTag
        {
            public string Name { get; set; }
        }

        public enum StubEventType
        {
            None,
            Tapped
        }

        /// <summary>Screen item whose EventHandlers.Create(eventType) returns handlers with an empty Script object.</summary>
        public sealed class StubImportItem
        {
            public StubEventHandlerComposition EventHandlers { get; } = new StubEventHandlerComposition();

            public object GetComposition(string name)
            {
                return name == "EventHandlers" ? EventHandlers : null;
            }
        }

        public sealed class StubEventHandlerComposition : List<StubEventHandler>
        {
            public StubEventHandler Create(StubEventType eventType)
            {
                var handler = new StubEventHandler(eventType.ToString(), new StubEngineeringObject(("ScriptCode", string.Empty)));
                Add(handler);
                return handler;
            }
        }

        public sealed class StubEventHandler
        {
            public StubEventHandler(string eventType, StubEngineeringObject script)
            {
                EventType = eventType;
                Script = script;
            }

            public string EventType { get; }

            public StubEngineeringObject Script { get; }
        }

        public sealed class StubAttributeInfo
        {
            public string Name { get; set; }

            public bool Writable { get; set; }
        }

        public sealed class MultilingualText
        {
            public MultilingualText(params (string Culture, string Text)[] items)
            {
                Items = items.Select(i => new StubTextItem(i.Culture, i.Text)).ToList();
            }

            public List<StubTextItem> Items { get; }
        }

        public sealed class StubTextItem
        {
            private readonly string _text;

            public StubTextItem(string culture, string text)
            {
                Language = new StubLanguage { Culture = new CultureInfo(culture) };
                _text = text;
            }

            public StubLanguage Language { get; }

            public object GetAttribute(string name)
            {
                return name == "Text" ? _text : null;
            }
        }

        public sealed class StubLanguage
        {
            public CultureInfo Culture { get; set; }
        }
    }
}
