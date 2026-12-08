// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiConnectionPartnerTargetPlannerTests
    {
        [TestMethod]
        public void IsStationRootPartnerPath_StationNameOnly_ReturnsTrue()
        {
            Assert.IsTrue(HmiConnectionPartnerTargetPlanner.IsStationRootPartnerPath(
                "MXXXYYY-XPL-PLC",
                "MXXXYYY-XPL-PLC"));
        }

        [TestMethod]
        public void IsStationRootPartnerPath_StationNameWithSlashes_ReturnsTrue()
        {
            Assert.IsTrue(HmiConnectionPartnerTargetPlanner.IsStationRootPartnerPath(
                "MXXXYYY-XPL-PLC",
                "/MXXXYYY-XPL-PLC/"));
        }

        [TestMethod]
        public void IsStationRootPartnerPath_CpuModule_ReturnsFalse()
        {
            Assert.IsFalse(HmiConnectionPartnerTargetPlanner.IsStationRootPartnerPath(
                "MXXXYYY-XPL-PLC",
                "CPU_1514"));
        }

        [TestMethod]
        public void IsStationRootPartnerPath_PrefixedCpuPath_ReturnsFalse()
        {
            Assert.IsFalse(HmiConnectionPartnerTargetPlanner.IsStationRootPartnerPath(
                "MXXXYYY-XPL-PLC",
                "MXXXYYY-XPL-PLC/CPU_1514"));
        }

        [TestMethod]
        public void ResolveCanonicalPartnerPath_LegacyPrefix_StripsStationName()
        {
            Assert.AreEqual(
                "CPU_1514",
                HmiConnectionPartnerTargetPlanner.ResolveCanonicalPartnerPath(
                    "MXXXYYY-XPL-PLC",
                    "MXXXYYY-XPL-PLC/CPU_1514"));
        }

        [TestMethod]
        public void ResolveCanonicalPartnerPath_ClassicS71500Cpu_Unchanged()
        {
            Assert.AreEqual(
                "CPU_1",
                HmiConnectionPartnerTargetPlanner.ResolveCanonicalPartnerPath("PLC_1", "CPU_1"));
        }

        [TestMethod]
        public void ResolveStationRootPartnerPath_TrimsWhitespace()
        {
            Assert.AreEqual(
                "MXXXYYY-XPL-PLC",
                HmiConnectionPartnerTargetPlanner.ResolveStationRootPartnerPath("  MXXXYYY-XPL-PLC  "));
        }

        [TestMethod]
        public void ShouldUseStationAsPartner_SingleHostOnStation_ReturnsTrue()
        {
            Assert.IsTrue(HmiConnectionPartnerTargetPlanner.ShouldUseStationAsPartner(
                hostIsStationDevice: true,
                plcSoftwareHostCount: 1));
        }

        [TestMethod]
        public void ShouldUseStationAsPartner_SingleHostOnCpuModule_ReturnsFalse()
        {
            Assert.IsFalse(HmiConnectionPartnerTargetPlanner.ShouldUseStationAsPartner(
                hostIsStationDevice: false,
                plcSoftwareHostCount: 1));
        }

        [TestMethod]
        public void ShouldUseStationAsPartner_MultipleHosts_ReturnsFalse()
        {
            Assert.IsFalse(HmiConnectionPartnerTargetPlanner.ShouldUseStationAsPartner(
                hostIsStationDevice: true,
                plcSoftwareHostCount: 2));
        }
    }
}
