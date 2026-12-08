// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Selection rules for CommunicationManagement when integrating WinCC Unified HMI connections.
    /// </summary>
    [TestClass]
    public sealed class HmiConnectionIntegratePlannerTests
    {
        private static HmiConnectionIntegratePlanner.CommunicationManagementCandidate Candidate(
            string ownedByPath,
            int connectionCount)
        {
            return new HmiConnectionIntegratePlanner.CommunicationManagementCandidate
            {
                OwnedByPath = ownedByPath,
                OwnedByName = HmiConnectionIntegratePlanner.ResolveOwnedByName(ownedByPath),
                ConnectionCount = connectionCount
            };
        }

        [TestMethod]
        public void PrefersInstanceWithExistingConnections()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_1/PROFINET Interface_1", 0),
                Candidate("HMI_1/MTP1200 Unified Comfort PRO", 2)
            });

            Assert.AreEqual("HMI_1/MTP1200 Unified Comfort PRO", selected.OwnedByPath);
        }

        [TestMethod]
        public void PrefersHighestConnectionCountWhenSeveralHaveConnections()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_1/Panel", 1),
                Candidate("HMI_1/Panel/Extra", 3)
            });

            Assert.AreEqual("HMI_1/Panel/Extra", selected.OwnedByPath);
        }

        [TestMethod]
        public void FallsBackToLongestPathWhenNoneHaveConnections()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_1/IF", 0),
                Candidate("HMI_1/Panel/Module", 0)
            });

            Assert.AreEqual("HMI_1/Panel/Module", selected.OwnedByPath);
        }

        [TestMethod]
        public void EmptyStatePrefersComfortPanelModuleOverDeviceRoot()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("MXXXYYY-XPL-BP01/MXXXYYY-XPL-BP01", 0),
                Candidate("MXXXYYY-XPL-BP01/MTP1200 Unified Comfort PRO", 0),
                Candidate("MXXXYYY-XPL-BP01/HMI_1.IE_CP_1/PROFINET Interface_1", 0)
            });

            Assert.AreEqual("MXXXYYY-XPL-BP01/MTP1200 Unified Comfort PRO", selected.OwnedByPath);
        }

        [TestMethod]
        public void EmptyStateExcludesPortPathsWhenPanelModuleExists()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("MXXXYYY-XPL-BP01/HMI_1.IE_CP_1/PROFINET Interface_1/Port_1", 0),
                Candidate("MXXXYYY-XPL-BP01/MTP1200 Unified Comfort PRO", 0)
            });

            Assert.AreEqual("MXXXYYY-XPL-BP01/MTP1200 Unified Comfort PRO", selected.OwnedByPath);
        }

        [TestMethod]
        public void ConnectedStatePrefersPanelModuleOverInterfaceCm()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_1/PROFINET Interface_1", 5),
                Candidate("HMI_1/MTP1200 Unified Comfort PRO", 2)
            });

            Assert.AreEqual("HMI_1/MTP1200 Unified Comfort PRO", selected.OwnedByPath);
        }

        private static HmiConnectionIntegratePlanner.CommunicationManagementCandidate Host(
            string ownedByPath,
            int connectionCount)
        {
            var candidate = Candidate(ownedByPath, connectionCount);
            candidate.HostsHmiSoftware = true;
            return candidate;
        }

        [TestMethod]
        public void EmptyStatePrefersHmiSoftwareHostOverCommunicationProcessors()
        {
            // PC station whose runtime item was renamed like the station: name order used to pick the unconnected IE_CP_2.
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_Pump", 0),
                Candidate("HMI_Pump.IE_CP_1", 0),
                Candidate("HMI_Pump.IE_CP_2", 0),
                Host("HMI_Pump", 0)
            });

            Assert.IsTrue(selected.HostsHmiSoftware);
        }

        [TestMethod]
        public void EmptyStatePrefersHmiSoftwareHostEvenWithDeviceRootDuplicatePath()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Host("HMI_1/HMI_1", 0),
                Candidate("HMI_1/Panel Module", 0)
            });

            Assert.AreEqual("HMI_1/HMI_1", selected.OwnedByPath);
        }

        [TestMethod]
        public void ConnectedStatePrefersHmiSoftwareHostAmongInstancesWithConnections()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_1/Panel", 3),
                Host("HMI_1/HMI_RT_1", 1)
            });

            Assert.AreEqual("HMI_1/HMI_RT_1", selected.OwnedByPath);
        }

        [TestMethod]
        public void ConnectedStateKeepsConnectionOwnerWhenHostHasNone()
        {
            var selected = HmiConnectionIntegratePlanner.SelectCommunicationManagement(new[]
            {
                Candidate("HMI_1/MTP1200 Unified Comfort PRO", 2),
                Host("HMI_1/HMI_RT_1", 0)
            });

            Assert.AreEqual("HMI_1/MTP1200 Unified Comfort PRO", selected.OwnedByPath);
        }

        [TestMethod]
        public void SelectAmongSamePathPrefersHmiSoftwareHost()
        {
            var rack = Candidate("HMI_Pump", 0);
            var runtime = Host("HMI_Pump", 0);

            Assert.AreSame(runtime, HmiConnectionIntegratePlanner.SelectAmongSamePath(new[] { rack, runtime }));
            Assert.IsNull(HmiConnectionIntegratePlanner.SelectAmongSamePath(new HmiConnectionIntegratePlanner.CommunicationManagementCandidate[0]));
        }

        [TestMethod]
        public void SelectAmongSamePathFallsBackToMostConnections()
        {
            var empty = Candidate("HMI_1/Panel", 0);
            var used = Candidate("HMI_1/Panel", 2);

            Assert.AreSame(used, HmiConnectionIntegratePlanner.SelectAmongSamePath(new[] { empty, used }));
        }

        [TestMethod]
        public void CreateFailureHintNamesNonHostOwnerInsteadOfSubnet()
        {
            var hint = HmiConnectionIntegratePlanner.BuildCreateFailureHint(
                Candidate("HMI_Pump", 0), false, "PN/IE_1", "PN/IE_1");

            StringAssert.Contains(hint, "not on the DeviceItem that hosts the HmiSoftware");
            Assert.IsFalse(hint.Contains("TiaNetworkSubnet(nodeConnect)"));
        }

        [TestMethod]
        public void CreateFailureHintMentionsSubnetOnlyWhenInterfacesAreNotOnOne()
        {
            var unconnected = HmiConnectionIntegratePlanner.BuildCreateFailureHint(Host("HMI_RT_1", 0), false, null, "PN/IE_1");
            var different = HmiConnectionIntegratePlanner.BuildCreateFailureHint(Host("HMI_RT_1", 0), false, "PN/IE_2", "PN/IE_1");

            StringAssert.Contains(unconnected, "TiaNetworkSubnet(nodeConnect)");
            StringAssert.Contains(different, "'PN/IE_2'");
            StringAssert.Contains(different, "'PN/IE_1'");
        }

        [TestMethod]
        public void CreateFailureHintReportsAmbiguousPath()
        {
            var hint = HmiConnectionIntegratePlanner.BuildCreateFailureHint(Host("HMI_Pump", 0), true, "PN/IE_1", "PN/IE_1");

            StringAssert.Contains(hint, "Several DeviceItems share the path 'HMI_Pump'");
        }

        [TestMethod]
        public void ReturnsNullForEmptyInput()
        {
            Assert.IsNull(HmiConnectionIntegratePlanner.SelectCommunicationManagement(null));
            Assert.IsNull(HmiConnectionIntegratePlanner.SelectCommunicationManagement(new List<HmiConnectionIntegratePlanner.CommunicationManagementCandidate>()));
        }

        [TestMethod]
        public void IsDeviceRootDuplicatePathDetectsRepeatedSegment()
        {
            Assert.IsTrue(HmiConnectionIntegratePlanner.IsDeviceRootDuplicatePath("MXXXYYY-XPL-BP01/MXXXYYY-XPL-BP01"));
            Assert.IsFalse(HmiConnectionIntegratePlanner.IsDeviceRootDuplicatePath("MXXXYYY-XPL-BP01/MTP1200 Unified Comfort PRO"));
        }

        [TestMethod]
        public void IsNetworkTopologyOwnedByDetectsInterfaceAndPortNames()
        {
            Assert.IsTrue(HmiConnectionIntegratePlanner.IsNetworkTopologyOwnedBy("PROFINET Interface_1", null));
            Assert.IsTrue(HmiConnectionIntegratePlanner.IsNetworkTopologyOwnedBy("Port_1", "HMI_1/IF/Port_1"));
            Assert.IsFalse(HmiConnectionIntegratePlanner.IsNetworkTopologyOwnedBy("MTP1200 Unified Comfort PRO", null));
        }

        [TestMethod]
        public void SubnetPlanPutsBothInterfacesOnOneSubnet()
        {
            // Live test: integrate left both interfaces off any subnet; only the project compile told.
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.CreateAndConnectBoth, HmiConnectionIntegratePlanner.PlanSubnet(null, null, true));
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.ConnectHmi, HmiConnectionIntegratePlanner.PlanSubnet(null, "PN/IE_1", true));
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.ConnectPlc, HmiConnectionIntegratePlanner.PlanSubnet("PN/IE_1", "", true));
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.None, HmiConnectionIntegratePlanner.PlanSubnet("PN/IE_1", "pn/ie_1", true));
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.DifferentSubnets, HmiConnectionIntegratePlanner.PlanSubnet("PN/IE_1", "PN/IE_2", true));
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.Skipped, HmiConnectionIntegratePlanner.PlanSubnet(null, "PN/IE_1", false));
            Assert.AreEqual(HmiConnectionIntegratePlanner.SubnetAction.None, HmiConnectionIntegratePlanner.PlanSubnet("PN/IE_1", "PN/IE_1", false));
        }

        [TestMethod]
        public void DefaultConnectionNameIsTheFirstFreeOne()
        {
            Assert.AreEqual("HMI_Connection_1", HmiConnectionIntegratePlanner.NextFreeConnectionName(null));
            Assert.AreEqual("HMI_Connection_3", HmiConnectionIntegratePlanner.NextFreeConnectionName(new[] { "hmi_connection_1", "HMI_Connection_2", null }));
        }
    }
}
