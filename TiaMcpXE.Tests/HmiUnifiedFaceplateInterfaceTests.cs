// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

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
    /// Faceplate interface properties as binding targets (bug report: itemBindTag on a faceplate container
    /// failed with "has no property 'InHouseOrOnSite'" because only the container's own properties were searched).
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedFaceplateInterfaceTests
    {
        public sealed class FakeDynamizationComposition : IEnumerable
        {
            public IEnumerator GetEnumerator()
            {
                return new List<object>().GetEnumerator();
            }
        }

        public sealed class FakeFaceplateInterface
        {
            public string PropertyName { get; set; }

            public object Value { get; set; }

            public FakeDynamizationComposition Dynamizations { get; } = new FakeDynamizationComposition();
        }

        public sealed class FakeFaceplateInterfaceComposition : IEnumerable
        {
            public List<FakeFaceplateInterface> Items { get; } = new List<FakeFaceplateInterface>();

            public IEnumerator GetEnumerator()
            {
                return Items.GetEnumerator();
            }
        }

        public sealed class FakeFaceplateContainer
        {
            public string Name { get; set; } = "instCommInfo_2";

            public bool Visible { get; set; }

            public FakeDynamizationComposition Dynamizations { get; } = new FakeDynamizationComposition();

            public FakeFaceplateInterfaceComposition Interface { get; } = new FakeFaceplateInterfaceComposition();
        }

        private static FakeFaceplateContainer Faceplate()
        {
            var faceplate = new FakeFaceplateContainer();
            foreach (var name in new[] { "RecipeInfo", "CommInfo", "InHouseOrOnSite" })
            {
                faceplate.Interface.Items.Add(new FakeFaceplateInterface { PropertyName = name, Value = false });
            }

            return faceplate;
        }

        [TestMethod]
        public void InterfacePropertyNameResolvesToTheInterfaceElement()
        {
            var faceplate = Faceplate();
            var target = TiaOpennessHmiUnifiedOperations.ResolveBindingTarget(faceplate, "inhouseoronsite", "itemBindTag", out var property, out var isInterface);
            Assert.AreSame(faceplate.Interface.Items[2], target);
            Assert.AreEqual("InHouseOrOnSite", property);
            Assert.IsTrue(isInterface);
        }

        [TestMethod]
        public void InterfacePrefixSelectsTheInterfaceElement()
        {
            var faceplate = Faceplate();
            var target = TiaOpennessHmiUnifiedOperations.ResolveBindingTarget(faceplate, "Interface/CommInfo", "itemBindTag", out var property, out var isInterface);
            Assert.AreSame(faceplate.Interface.Items[1], target);
            Assert.AreEqual("CommInfo", property);
            Assert.IsTrue(isInterface);
        }

        [TestMethod]
        public void ContainerPropertyStaysOnTheContainer()
        {
            var faceplate = Faceplate();
            var target = TiaOpennessHmiUnifiedOperations.ResolveBindingTarget(faceplate, "visible", "itemBindTag", out var property, out var isInterface);
            Assert.AreSame(faceplate, target);
            Assert.AreEqual("Visible", property);
            Assert.IsFalse(isInterface);
        }

        private static object InvokePrivate(string methodName, params object[] arguments)
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations)
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Single(m => m.Name == methodName && m.GetParameters().Length == arguments.Length);
            return method.Invoke(null, arguments);
        }

        [TestMethod]
        public void ScreenXmlCarriesTheInterfacePropertiesAndSetsThemOnImport()
        {
            var source = Faceplate();
            source.Interface.Items[2].Value = true;
            var itemElement = new XElement("ScreenItem");
            InvokePrivate("ExportInterfaceXml", source, itemElement, System.Activator.CreateInstance(typeof(TiaOpennessHmiUnifiedOperations).GetNestedType("HmiUnifiedXmlExportContext", BindingFlags.NonPublic), true));

            var exported = itemElement.Element("Interface").Elements("InterfaceProperty").ToList();
            CollectionAssert.AreEqual(new[] { "RecipeInfo", "CommInfo", "InHouseOrOnSite" }, exported.Select(e => e.Element("PropertyName").Value).ToList());
            Assert.AreEqual("True", exported[2].Element("Value").Value);
            Assert.AreEqual("Boolean", exported[2].Element("Value").Attribute("type").Value);

            var target = Faceplate();
            target.Interface.Items.RemoveAt(0);
            var warnings = new List<string>();
            InvokePrivate("ImportInterfaceXml", itemElement, target, warnings);
            Assert.AreEqual(true, target.Interface.Items[1].Value);
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "'RecipeInfo' does not exist");
        }

        [TestMethod]
        public void CopyTargetsTakeNamesAndWildcardsAndLeaveTheSourceOut()
        {
            var items = Enumerable.Range(1, 30).Select(i => (object)new FakeFaceplateContainer { Name = "instCommInfo_" + i }).ToList();
            items.Add(new FakeFaceplateContainer { Name = "Button_1" });
            var targets = TiaOpennessHmiUnifiedOperations.SelectFaceplateTargets(items, items[0], "instCommInfo_*");
            Assert.AreEqual(29, targets.Count);
            Assert.IsFalse(targets.Contains(items[0]));

            var listed = TiaOpennessHmiUnifiedOperations.SelectFaceplateTargets(items, items[0], "[\"instCommInfo_2\", \"instcomminfo_3\"]");
            CollectionAssert.AreEqual(new[] { items[1], items[2] }, listed);

            var ex = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.SelectFaceplateTargets(items, items[0], "instCommInfo_99"));
            StringAssert.Contains(ex.Message, "instCommInfo_99");
        }

        [TestMethod]
        public void TagReplaceNeedsFromAndTo()
        {
            var replace = TiaOpennessHmiUnifiedOperations.ParseTagReplace("{\"from\":\"_1\",\"to\":\"_{n}\"}");
            Assert.AreEqual("_1", replace.Item1);
            Assert.AreEqual("_{n}", replace.Item2);
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.ParseTagReplace(null));
            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.ParseTagReplace("{\"from\":\"_1\"}"));
        }

        [TestMethod]
        public void UnknownInterfaceNameListsTheInterfaceProperties()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessHmiUnifiedOperations.ResolveBindingTarget(Faceplate(), "InHouseOrOnSit", "itemBindTag", out _, out _));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Message, "Did you mean InHouseOrOnSite");
            StringAssert.Contains(ex.Hint, "RecipeInfo, CommInfo, InHouseOrOnSite");
        }
    }
}
