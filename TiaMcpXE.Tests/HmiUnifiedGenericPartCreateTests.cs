// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// partCreate with partType on a composition that only offers Create&lt;T&gt;(String), such as Dynamizations (bug
    /// report: "No matching Create overload on DynamizationBaseComposition. Available: Create&lt;T&gt;(String)").
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedGenericPartCreateTests
    {
        public abstract class FakeDynamizationBase
        {
            public string PropertyName { get; set; }
        }

        public sealed class FakeTagDynamization : FakeDynamizationBase
        {
        }

        public sealed class FakeScriptDynamization : FakeDynamizationBase
        {
        }

        public sealed class FakeUnrelatedPart
        {
        }

        public sealed class FakeDynamizationBaseComposition : IEnumerable
        {
            private readonly List<FakeDynamizationBase> _items = new List<FakeDynamizationBase>();

            public FakeDynamizationBase this[int index] => _items[index];

            public T Create<T>(string propertyName)
                where T : FakeDynamizationBase, new()
            {
                var created = new T { PropertyName = propertyName };
                _items.Add(created);
                return created;
            }

            public IEnumerator GetEnumerator()
            {
                return _items.GetEnumerator();
            }
        }

        public sealed class FakeInterfaceElement
        {
            public FakeDynamizationBaseComposition Dynamizations { get; } = new FakeDynamizationBaseComposition();
        }

        private static object Property(object value, string name)
        {
            return value.GetType().GetProperty(name).GetValue(value);
        }

        [TestMethod]
        public void GenericCreateTypesAreTheConcreteElementTypes()
        {
            var names = TiaOpennessHmiUnifiedOperations.GenericCreateTypes(new FakeDynamizationBaseComposition()).Select(t => t.Name).ToList();
            CollectionAssert.AreEqual(new[] { "FakeScriptDynamization", "FakeTagDynamization" }, names);
        }

        [TestMethod]
        public void PartTypeCreatesTheElementThroughTheGenericCreate()
        {
            var root = new FakeInterfaceElement();
            var result = TiaOpennessHmiUnifiedOperations.CreatePart(root, "Dynamizations", "InHouseOrOnSite", null, "faketagdynamization");
            Assert.AreEqual("FakeTagDynamization", Property(result, "type"));
            Assert.AreEqual("InHouseOrOnSite", Property(result, "name"));
            Assert.AreEqual(0, Property(result, "index"));
            Assert.IsInstanceOfType(root.Dynamizations[0], typeof(FakeTagDynamization));
        }

        [TestMethod]
        public void PartTypeOutsideTheConstraintListsTheValidTypes()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessHmiUnifiedOperations.CreatePart(new FakeInterfaceElement(), "Dynamizations", "InHouseOrOnSite", null, "FakeUnrelatedPart"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Hint, "FakeScriptDynamization, FakeTagDynamization");
        }

        [TestMethod]
        public void WithoutPartTypeTheErrorNamesPartType()
        {
            var ex = Assert.ThrowsException<System.ArgumentException>(
                () => TiaOpennessHmiUnifiedOperations.CreatePart(new FakeInterfaceElement(), "Dynamizations", "InHouseOrOnSite", null));
            StringAssert.Contains(ex.Message, "pass partType");
            StringAssert.Contains(ex.Message, "T (partType): FakeScriptDynamization | FakeTagDynamization");
        }
    }
}
