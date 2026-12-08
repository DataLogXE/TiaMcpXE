// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class DeviceItemPathHelperTests
    {
        [TestMethod]
        public void BuildChildPath_WithPrefix_AppendsSegment()
        {
            Assert.AreEqual("CPU_1/PROFINET interface_1", DeviceItemPathHelper.BuildChildPath("CPU_1", "PROFINET interface_1"));
        }

        [TestMethod]
        public void BuildChildPath_WithoutPrefix_ReturnsName()
        {
            Assert.AreEqual("MXXXYYY-XPL-PLC", DeviceItemPathHelper.BuildChildPath(string.Empty, "MXXXYYY-XPL-PLC"));
        }

        [TestMethod]
        public void BuildResolutionCandidates_StationRootPath_ReturnsAsIs()
        {
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates(
                "MXXXYYY-XPL-PLC",
                "BA 2xRJ45/PROFINET-Schnittstelle_1");
            CollectionAssert.AreEqual(
                new[] { "BA 2xRJ45/PROFINET-Schnittstelle_1" },
                candidates.ToArray());
        }

        [TestMethod]
        public void BuildResolutionCandidates_DevicePrefixedInterfacePath_IncludesLegacyStrip()
        {
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates(
                "MXXXYYY-XPL-PLC",
                "MXXXYYY-XPL-PLC/BA 2xRJ45/PROFINET-Schnittstelle_1");
            CollectionAssert.AreEqual(
                new[]
                {
                    "MXXXYYY-XPL-PLC/BA 2xRJ45/PROFINET-Schnittstelle_1",
                    "BA 2xRJ45/PROFINET-Schnittstelle_1"
                },
                candidates.ToArray());
        }

        [TestMethod]
        public void BuildResolutionCandidates_DeviceNameOnly_KeepsCpuNameForNameCollision()
        {
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates(
                "MXXXYYY-XPL-PLC",
                "MXXXYYY-XPL-PLC");
            CollectionAssert.AreEqual(new[] { "MXXXYYY-XPL-PLC" }, candidates.ToArray());
        }

        [TestMethod]
        public void BuildResolutionCandidates_NestedCpuUnderStationName_IncludesBothVariants()
        {
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates(
                "MXXXYYY-XPL-PLC",
                "MXXXYYY-XPL-PLC/MXXXYYY-XPL-PLC");
            CollectionAssert.AreEqual(
                new[] { "MXXXYYY-XPL-PLC/MXXXYYY-XPL-PLC", "MXXXYYY-XPL-PLC" },
                candidates.ToArray());
        }

        [TestMethod]
        public void BuildResolutionCandidates_InterfaceUnderCpuNameCollision_IncludesBothVariants()
        {
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates(
                "MXXXYYY-XPL-PLC",
                "MXXXYYY-XPL-PLC/PN-X1");
            CollectionAssert.AreEqual(
                new[] { "MXXXYYY-XPL-PLC/PN-X1", "PN-X1" },
                candidates.ToArray());
        }

        [TestMethod]
        public void BuildResolutionCandidates_TrimsSlashes()
        {
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates("PLC_1", "/CPU_1/IF/");
            CollectionAssert.AreEqual(new[] { "CPU_1/IF" }, candidates.ToArray());
        }

        [TestMethod]
        public void ToCanonicalPath_LegacyPrefix_StripsWhenNotEmpty()
        {
            Assert.AreEqual(
                "BA 2xRJ45/PROFINET-Schnittstelle_1",
                DeviceItemPathHelper.ToCanonicalPath(
                    "MXXXYYY-XPL-PLC",
                    "MXXXYYY-XPL-PLC/BA 2xRJ45/PROFINET-Schnittstelle_1"));
        }

        [TestMethod]
        public void ToCanonicalPath_StationNameOnly_UnchangedForNameCollision()
        {
            Assert.AreEqual(
                "MXXXYYY-XPL-PLC",
                DeviceItemPathHelper.ToCanonicalPath("MXXXYYY-XPL-PLC", "MXXXYYY-XPL-PLC"));
        }
    }
}
