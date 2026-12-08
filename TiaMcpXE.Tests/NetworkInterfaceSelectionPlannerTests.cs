// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class NetworkInterfaceSelectionPlannerTests
    {
        private static NetworkInterfaceCandidate Candidate(
            string path,
            string subnet = null,
            string address = null,
            bool hasIoSystem = false)
        {
            return new NetworkInterfaceCandidate
            {
                DeviceItemPath = path,
                ConnectedSubnetName = subnet,
                Address = address,
                HasIoSystem = hasIoSystem
            };
        }

        [TestMethod]
        public void Select_SingleCandidate_ReturnsSingleCandidateReason()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(
                new[] { Candidate("CPU_1/PROFINET interface_1", "PN/IE_1", "192.0.2.10") },
                null,
                "PLC_1");

            Assert.IsTrue(result.Success);
            Assert.AreEqual("singleCandidate", result.Reason);
            Assert.AreEqual("CPU_1/PROFINET interface_1", result.Selected.DeviceItemPath);
        }

        [TestMethod]
        public void Select_MultipleCandidates_OneSubnetConnected_PicksSubnetConnected()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(
                new[]
                {
                    Candidate("MXXXYYY-XPL-PLC/MXXXYYY-XPL-PLC/PROFINET interface X1", address: "192.0.2.1"),
                    Candidate("MXXXYYY-XPL-PLC/BA 2xRJ45/PROFINET-Schnittstelle_1", "PN/IE_1", "192.0.2.10")
                },
                null,
                "MXXXYYY-XPL-PLC");

            Assert.IsTrue(result.Success);
            Assert.AreEqual("subnetConnected", result.Reason);
            Assert.AreEqual("MXXXYYY-XPL-PLC/BA 2xRJ45/PROFINET-Schnittstelle_1", result.Selected.DeviceItemPath);
        }

        [TestMethod]
        public void Select_MultipleCandidates_NoneSubnetConnected_Fails()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(
                new[]
                {
                    Candidate("CPU_1/IF_A"),
                    Candidate("CPU_1/IF_B")
                },
                null,
                "PLC_1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "none is connected to a project subnet");
        }

        [TestMethod]
        public void Select_NoneSubnetConnected_PicksFirstEthernetInterface()
        {
            var dp = Candidate("PLC_1/DP interface_1");
            dp.InterfaceType = "Profibus";
            var x1 = Candidate("PLC_1/PROFINET interface_1");
            x1.InterfaceType = "Ethernet";
            var x2 = Candidate("PLC_1/PROFINET interface_2");
            x2.InterfaceType = "Ethernet";

            var result = NetworkInterfaceSelectionPlanner.Select(new[] { dp, x1, x2 }, null, "PLC_1");

            Assert.IsTrue(result.Success);
            Assert.AreEqual("firstEthernet", result.Reason);
            Assert.AreEqual("PLC_1/PROFINET interface_1", result.Selected.DeviceItemPath);
            Assert.AreSame(x1, NetworkInterfaceSelectionPlanner.RecommendedForIntegrate(new[] { dp, x1, x2 }));
        }

        [TestMethod]
        public void Select_OneSubnetConnected_WinsOverFirstEthernet()
        {
            var x1 = Candidate("HMI_1.IE_CP_1/PROFINET Interface_1");
            x1.InterfaceType = "Ethernet";
            var x2 = Candidate("HMI_1.IE_CP_2/PROFINET Interface_GBit", "PN/IE_1");
            x2.InterfaceType = "Ethernet";

            var result = NetworkInterfaceSelectionPlanner.Select(new[] { x1, x2 }, null, "HMI_1");

            Assert.AreEqual("subnetConnected", result.Reason);
            Assert.AreSame(x2, result.Selected);
        }

        [TestMethod]
        public void Select_MultipleSubnetConnected_Fails()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(
                new[]
                {
                    Candidate("CPU_1/IF_A", "PN/IE_1"),
                    Candidate("CPU_1/IF_B", "PN/IE_2")
                },
                null,
                "PLC_1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "Several subnet-connected");
        }

        [TestMethod]
        public void Select_ExplicitPath_OverridesAutomatic()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(
                new[]
                {
                    Candidate("CPU_1/IF_A", "PN/IE_1"),
                    Candidate("CPU_1/IF_B", "PN/IE_2")
                },
                "PLC_1/CPU_1/IF_B",
                "PLC_1");

            Assert.IsTrue(result.Success);
            Assert.AreEqual("explicit", result.Reason);
            Assert.AreEqual("CPU_1/IF_B", result.Selected.DeviceItemPath);
        }

        [TestMethod]
        public void Select_ExplicitPathNotFound_MentionsNoCreateFallback()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(
                new[] { Candidate("CPU_1/IF_A", "PN/IE_1") },
                "CPU_1/IF_B",
                "PLC_1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "Do not use TiaHmiUnified(create, connection)");
        }

        [TestMethod]
        public void Select_NoCandidates_Fails()
        {
            var result = NetworkInterfaceSelectionPlanner.Select(new List<NetworkInterfaceCandidate>(), null, "PLC_1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Error, "No network interface");
        }

        [TestMethod]
        public void ComputeRecommendedForIntegrate_SingleCandidate_ReturnsTrue()
        {
            Assert.IsTrue(NetworkInterfaceSelectionPlanner.ComputeRecommendedForIntegrate(
                new[] { Candidate("CPU_1/IF") }));
        }

        [TestMethod]
        public void ComputeRecommendedForIntegrate_ExactlyOneSubnetConnected_ReturnsTrue()
        {
            Assert.IsTrue(NetworkInterfaceSelectionPlanner.ComputeRecommendedForIntegrate(
                new[]
                {
                    Candidate("CPU_1/IF_A"),
                    Candidate("CPU_1/IF_B", "PN/IE_1")
                }));
        }

        [TestMethod]
        public void ComputeRecommendedForIntegrate_Ambiguous_ReturnsFalse()
        {
            Assert.IsFalse(NetworkInterfaceSelectionPlanner.ComputeRecommendedForIntegrate(
                new[]
                {
                    Candidate("CPU_1/IF_A", "PN/IE_1"),
                    Candidate("CPU_1/IF_B", "PN/IE_2")
                }));
        }
    }
}
