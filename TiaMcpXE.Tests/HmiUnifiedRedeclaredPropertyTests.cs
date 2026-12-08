// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Screen items that redeclare an inherited property (HmiToggleSwitch, HmiSlider, HmiCircleSegment, HmiEllipseSegment
    /// redeclare EventHandlers): get, scriptSearch, exportXml and itemEventCreate failed with "Ambiguous match found".
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedRedeclaredPropertyTests
    {
        public class FakeButtonEventHandlerComposition
        {
        }

        public sealed class FakeToggleSwitchEventHandlerComposition
        {
        }

        public class FakeButton
        {
            public FakeButtonEventHandlerComposition EventHandlers { get; } = new FakeButtonEventHandlerComposition();
        }

        public sealed class FakeToggleSwitch : FakeButton
        {
            public new FakeToggleSwitchEventHandlerComposition EventHandlers { get; } = new FakeToggleSwitchEventHandlerComposition();
        }

        [TestMethod]
        public void TypeGetPropertyIsAmbiguousForARedeclaredProperty()
        {
            Assert.ThrowsException<AmbiguousMatchException>(
                () => typeof(FakeToggleSwitch).GetProperty("EventHandlers", BindingFlags.Instance | BindingFlags.Public));
        }

        [TestMethod]
        public void FindPublicPropertyTakesTheMostDerivedDeclaration()
        {
            var property = TiaOpennessHmiUnifiedOperations.FindPublicProperty(typeof(FakeToggleSwitch), "EventHandlers");
            Assert.AreEqual(typeof(FakeToggleSwitchEventHandlerComposition), property.PropertyType);
            Assert.IsInstanceOfType(property.GetValue(new FakeToggleSwitch()), typeof(FakeToggleSwitchEventHandlerComposition));
            Assert.AreEqual(typeof(FakeButtonEventHandlerComposition), TiaOpennessHmiUnifiedOperations.FindPublicProperty(typeof(FakeButton), "eventhandlers", ignoreCase: true).PropertyType);
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.FindPublicProperty(typeof(FakeButton), "eventhandlers"));
        }

        [TestMethod]
        public void PartPathWalksARedeclaredProperty()
        {
            var part = TiaOpennessHmiUnifiedOperations.WalkPartPath(new FakeToggleSwitch(), "EventHandlers");
            Assert.IsInstanceOfType(part, typeof(FakeToggleSwitchEventHandlerComposition));
        }
    }
}
