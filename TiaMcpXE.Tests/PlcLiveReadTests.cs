// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>TiaPlcSoftware(liveRead): parsing of the exported DB snapshot (SW.Interface.Snapshot.xsd).</summary>
    [TestClass]
    public sealed class PlcLiveReadTests
    {
        private const string Snapshot =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><Document><SW.Blocks.InterfaceSnapshot ID=\"0\"><AttributeList>"
            + "<SnapshotValues><Value Path=\"Level\" Type=\"Real\">42.5</Value><Value Path=\"Pump.Running\" Type=\"Bool\">TRUE</Value>"
            + "<Value Path=\"Pump.Hours\" Type=\"DInt\">-2_147_483_648</Value><Value Path=\"Recipe[1]\" Type=\"Int\">3</Value>"
            + "<Value Path=\"PumpX\" Type=\"Int\">9</Value></SnapshotValues></AttributeList></SW.Blocks.InterfaceSnapshot></Document>";

        [TestMethod]
        public void SnapshotValuesAreParsedWithPathTypeAndValue()
        {
            var values = TiaOpennessPlcSoftwareOperations.ParseSnapshotValues(Snapshot, null);
            Assert.AreEqual(5, values.Count);
            Assert.AreEqual("Level", values[0].Path);
            Assert.AreEqual("Real", values[0].Type);
            Assert.AreEqual("42.5", values[0].Value);
            Assert.AreEqual("-2147483648", values[2].Value, "Digit groups of integers are removed.");
        }

        [TestMethod]
        public void MemberFilterSelectsAPathAndItsSubMembersOnly()
        {
            var values = TiaOpennessPlcSoftwareOperations.ParseSnapshotValues(Snapshot, new[] { "Pump", "\"Recipe\"" });
            CollectionAssert.AreEqual(new[] { "Pump.Running", "Pump.Hours", "Recipe[1]" }, values.Select(v => v.Path).ToArray());
        }
    }
}
