// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Property event handlers in the screen XML (live: exportXml left the ProcessValue Change script of a
    /// slider out and still answered exported true).
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedScreenXmlEventTests
    {
        public enum FakePropertyEventType
        {
            None,
            Change,
            QualityCodeChange
        }

        public sealed class FakePropertyEventHandler
        {
            public string PropertyName { get; set; }

            public FakePropertyEventType EventType { get; set; }
        }

        public sealed class FakePropertyEventHandlerComposition : IEnumerable
        {
            public List<FakePropertyEventHandler> Items { get; } = new List<FakePropertyEventHandler>();

            public FakePropertyEventHandler Create(string propertyName, FakePropertyEventType eventType)
            {
                var handler = new FakePropertyEventHandler { PropertyName = propertyName, EventType = eventType };
                Items.Add(handler);
                return handler;
            }

            public IEnumerator GetEnumerator()
            {
                return Items.GetEnumerator();
            }
        }

        public sealed class FakeScreenItem
        {
            public string Name { get; set; } = "sld1";

            public FakePropertyEventHandlerComposition PropertyEventHandlers { get; } = new FakePropertyEventHandlerComposition();
        }

        private static object InvokePrivate(string methodName, params object[] arguments)
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations)
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Single(m => m.Name == methodName && m.GetParameters().Length == arguments.Length);
            return method.Invoke(null, arguments);
        }

        private static object ExportContext()
        {
            return Activator.CreateInstance(
                typeof(TiaOpennessHmiUnifiedOperations).GetNestedType("HmiUnifiedXmlExportContext", BindingFlags.NonPublic),
                true);
        }

        [TestMethod]
        public void PropertyEventHandlersAreExportedAndCreatedAgainOnImport()
        {
            var source = new FakeScreenItem();
            source.PropertyEventHandlers.Create("ProcessValue", FakePropertyEventType.Change);
            source.PropertyEventHandlers.Create("Visible", FakePropertyEventType.QualityCodeChange);
            var itemElement = new XElement("ScreenItem");
            InvokePrivate("ExportPropertyEventHandlersXml", source, itemElement, ExportContext());

            var exported = itemElement.Element("PropertyEventHandlers").Elements("PropertyEventHandler").ToList();
            Assert.AreEqual(2, exported.Count);
            Assert.AreEqual("ProcessValue", exported[0].Element("PropertyName").Value);
            Assert.AreEqual("Change", exported[0].Element("EventType").Value);
            Assert.AreEqual("QualityCodeChange", exported[1].Element("EventType").Value);

            var target = new FakeScreenItem();
            var warnings = new List<string>();
            InvokePrivate("ImportPropertyEventHandlersXml", itemElement, target, warnings);
            Assert.AreEqual(0, warnings.Count, string.Join("; ", warnings));
            Assert.AreEqual(2, target.PropertyEventHandlers.Items.Count);
            Assert.AreEqual("Visible", target.PropertyEventHandlers.Items[1].PropertyName);
            Assert.AreEqual(FakePropertyEventType.QualityCodeChange, target.PropertyEventHandlers.Items[1].EventType);
        }

        [TestMethod]
        public void ObjectWithoutPropertyEventsAddsNoElement()
        {
            var itemElement = new XElement("ScreenItem");
            InvokePrivate("ExportPropertyEventHandlersXml", new FakeScreenItem(), itemElement, ExportContext());
            Assert.IsNull(itemElement.Element("PropertyEventHandlers"));
        }

        [TestMethod]
        public void UnknownEventTypeIsReportedInWarnings()
        {
            var itemElement = new XElement(
                "ScreenItem",
                new XElement(
                    "PropertyEventHandlers",
                    new XElement("PropertyEventHandler", new XElement("PropertyName", "ProcessValue"), new XElement("EventType", "Pressed"))));
            var target = new FakeScreenItem();
            var warnings = new List<string>();
            InvokePrivate("ImportPropertyEventHandlersXml", itemElement, target, warnings);
            Assert.AreEqual(0, target.PropertyEventHandlers.Items.Count);
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "ProcessValue/Pressed");
        }
    }
}
