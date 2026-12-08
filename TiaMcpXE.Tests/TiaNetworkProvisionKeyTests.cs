// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaNetworkProvisionKeyTests
    {
        [TestMethod]
        public void ResolveStationDeviceKeyUsesPathWhenGrouped()
        {
            var key = TiaNetworkProvisionKeys.ResolveStationDeviceKey(
                "8x Drive PN/Drive PN_3",
                "Drive PN_3");

            Assert.AreEqual("8x Drive PN/Drive PN_3", key);
        }

        [TestMethod]
        public void ResolveStationDeviceKeyDoesNotDuplicateStationName()
        {
            var key = TiaNetworkProvisionKeys.ResolveStationDeviceKey(
                "8x Drive PN/Drive PN_3",
                "Drive PN_3");

            Assert.IsFalse(key.EndsWith("/Drive PN_3/Drive PN_3"));
        }

        [TestMethod]
        public void ResolveStationDeviceKeyFallsBackToNameWhenPathEmpty()
        {
            var key = TiaNetworkProvisionKeys.ResolveStationDeviceKey(string.Empty, "PLC_1");
            Assert.AreEqual("PLC_1", key);
        }

        [TestMethod]
        public void SplitDeviceKeySeparatesGroupAndName()
        {
            TiaNetworkProvisionKeys.SplitDeviceKey(
                "8x Drive PN/Drive PN_3",
                "Drive PN_3",
                out var groupPath,
                out var name);

            Assert.AreEqual("8x Drive PN", groupPath);
            Assert.AreEqual("Drive PN_3", name);
        }

        [TestMethod]
        public void SplitDeviceKeyHandlesUngroupedStation()
        {
            TiaNetworkProvisionKeys.SplitDeviceKey("PLC_1", "PLC_1", out var groupPath, out var name);

            Assert.AreEqual(string.Empty, groupPath);
            Assert.AreEqual("PLC_1", name);
        }
    }
}
