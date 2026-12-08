// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Strategy parsing, attribute diffs and write order of TiaDevice(move).</summary>
    [TestClass]
    public sealed class DeviceMovePlannerTests
    {
        [TestMethod]
        public void StrategyDefaultsToDirect()
        {
            Assert.AreEqual(DeviceMovePlanner.StrategyDirect, DeviceMovePlanner.ParseStrategy(null));
            Assert.AreEqual(DeviceMovePlanner.StrategyDirect, DeviceMovePlanner.ParseStrategy("  "));
            Assert.AreEqual(DeviceMovePlanner.StrategyDirect, DeviceMovePlanner.ParseStrategy("Direct"));
        }

        [TestMethod]
        public void StrategyAcceptsCopyDeleteSpellings()
        {
            foreach (var raw in new[] { "copyDelete", "CopyDelete", "copy-delete", "copy_delete" })
            {
                Assert.AreEqual(DeviceMovePlanner.StrategyCopyDelete, DeviceMovePlanner.ParseStrategy(raw), raw);
            }
        }

        [TestMethod]
        public void UnknownStrategyIsInvalidArgument()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(() => DeviceMovePlanner.ParseStrategy("aml"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Hint, "copyDelete");
        }

        [TestMethod]
        public void DiffReportsChangedAndMissingAttributes()
        {
            var expected = new Dictionary<string, string> { ["Address"] = "192.0.2.10", ["PnDeviceName"] = "et200sp", ["Same"] = "1" };
            var actual = new Dictionary<string, string> { ["Address"] = "192.0.2.11", ["Same"] = "1", ["Extra"] = "x" };

            var diffs = DeviceMovePlanner.DiffAttributes(expected, actual);

            CollectionAssert.AreEqual(new[] { "Address", "Extra", "PnDeviceName" }, diffs.Select(d => d.Name).ToArray());
            Assert.AreEqual("192.0.2.11", diffs[0].Actual);
            Assert.IsNull(diffs[1].Expected);
            Assert.IsNull(diffs[2].Actual);
        }

        [TestMethod]
        public void DiffOfEqualAttributesIsEmpty()
        {
            var values = new Dictionary<string, string> { ["Address"] = "203.0.113.1" };
            Assert.AreEqual(0, DeviceMovePlanner.DiffAttributes(values, new Dictionary<string, string>(values)).Count);
        }

        [TestMethod]
        public void GatingAttributesAreWrittenFirst()
        {
            var order = DeviceMovePlanner.OrderAttributeWrites(new[] { "PnDeviceName", "Address", "PnDeviceNameAutoGeneration", "IpProtocolSelection" });

            CollectionAssert.AreEqual(new[] { "IpProtocolSelection", "PnDeviceNameAutoGeneration", "Address", "PnDeviceName" }, order);
        }

        [TestMethod]
        public void ComparableValueSkipsObjects()
        {
            Assert.AreEqual("12", DeviceMovePlanner.ComparableValue(12));
            Assert.AreEqual("true", DeviceMovePlanner.ComparableValue(true));
            Assert.AreEqual("1.5", DeviceMovePlanner.ComparableValue(1.5));
            Assert.AreEqual(string.Empty, DeviceMovePlanner.ComparableValue(null));
            Assert.IsNull(DeviceMovePlanner.ComparableValue(new object()));
        }

        [TestMethod]
        public void ItemKeyJoinsChildIndexes()
        {
            Assert.AreEqual("0/2/1", DeviceMovePlanner.ItemKey(new[] { 0, 2, 1 }));
        }
    }
}
