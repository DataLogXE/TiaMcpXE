// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Assignment rules for TiaNetworkProvision(preview) and TiaNetworkProvision(apply). The planner is
    /// deliberately free of Openness types so these cases run without TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class TiaNetworkProvisionPlannerTests
    {
        private const string Subnet = "PN/IE_1";
        private const string IoSystem = "PROFINET IO-System";

        private static NetworkProvisionCandidate Drive(
            string name,
            string address = "",
            string subnet = "",
            string ioSystem = "",
            int? pnDeviceNumber = null)
        {
            return new NetworkProvisionCandidate(
                name, name, name + "/Interface", address, subnet, ioSystem, currentPnDeviceNumber: pnDeviceNumber);
        }

        private static NetworkProvisionPlanResult Plan(
            IEnumerable<NetworkProvisionCandidate> candidates,
            string startAddress = "198.18.10.40",
            string subnetMask = "255.255.0.0",
            IEnumerable<NetworkProvisionOverride> overrides = null,
            bool skipExisting = false)
        {
            return TiaNetworkProvisionPlanner.Plan(
                candidates,
                startAddress,
                subnetMask,
                defaultGateway: null,
                targetSubnetName: Subnet,
                targetIoSystemName: IoSystem,
                overrides: overrides,
                skipExisting: skipExisting);
        }

        private static string AddressOf(NetworkProvisionPlanResult result, string deviceKey)
        {
            var step = result.Steps.FirstOrDefault(s => s.Candidate.DeviceKey == deviceKey);
            Assert.IsNotNull(step, "No step for " + deviceKey);
            return step.TargetAddress;
        }

        [TestMethod]
        public void AssignsConsecutiveAddressesInNaturalDeviceOrder()
        {
            var candidates = new[] { Drive("Drive_10"), Drive("Drive_2"), Drive("Drive_1") };

            var result = Plan(candidates);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            CollectionAssert.AreEqual(
                new[] { "Drive_1", "Drive_2", "Drive_10" },
                result.Steps.Select(s => s.Candidate.DeviceKey).ToArray());
            Assert.AreEqual("198.18.10.40", AddressOf(result, "Drive_1"));
            Assert.AreEqual("198.18.10.41", AddressOf(result, "Drive_2"));
            Assert.AreEqual("198.18.10.42", AddressOf(result, "Drive_10"));
            Assert.AreEqual("198.18.10.43", result.NextAddress);
        }

        [TestMethod]
        public void AddressCounterRollsOverTheOctetBoundary()
        {
            var candidates = new[] { Drive("Drive_1"), Drive("Drive_2"), Drive("Drive_3") };

            var result = Plan(candidates, startAddress: "198.18.10.254");

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            Assert.AreEqual("198.18.10.254", AddressOf(result, "Drive_1"));
            Assert.AreEqual("198.18.10.255", AddressOf(result, "Drive_2"));
            Assert.AreEqual("198.18.11.0", AddressOf(result, "Drive_3"));
        }

        [TestMethod]
        public void SkipsTheNetworkAddressOfTheMask()
        {
            var result = Plan(new[] { Drive("Drive_1") }, startAddress: "198.18.0.0");

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            Assert.AreEqual("198.18.0.1", AddressOf(result, "Drive_1"));
        }

        [TestMethod]
        public void ReportsWhenTheRangeLeavesTheSubnet()
        {
            var candidates = new[] { Drive("Drive_1"), Drive("Drive_2") };

            var result = Plan(candidates, startAddress: "198.18.10.254", subnetMask: "255.255.255.0");

            Assert.AreEqual("198.18.10.254", AddressOf(result, "Drive_1"));
            Assert.IsTrue(result.HasConflicts);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "leaves the subnet");
        }

        [TestMethod]
        public void ExplicitAddressWinsAndTheCounterSkipsIt()
        {
            var candidates = new[] { Drive("Drive_1"), Drive("Drive_2"), Drive("Drive_3") };
            var overrides = new[]
            {
                new NetworkProvisionOverride("Drive_3", null, "198.18.10.41", null, null)
            };

            var result = Plan(candidates, overrides: overrides);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            Assert.AreEqual("198.18.10.40", AddressOf(result, "Drive_1"));
            Assert.AreEqual("198.18.10.42", AddressOf(result, "Drive_2"));
            Assert.AreEqual("198.18.10.41", AddressOf(result, "Drive_3"));

            var explicitStep = result.Steps.Single(s => s.Candidate.DeviceKey == "Drive_3");
            Assert.IsTrue(explicitStep.AddressIsExplicit);
            Assert.IsFalse(result.Steps.Single(s => s.Candidate.DeviceKey == "Drive_1").AddressIsExplicit);
        }

        [TestMethod]
        public void OverrideCarriesProfinetNameAndDeviceNumber()
        {
            var overrides = new[]
            {
                new NetworkProvisionOverride("Drive_1", "Custom/Interface", "198.18.10.90", "drive-one", 7)
            };

            var result = Plan(new[] { Drive("Drive_1") }, overrides: overrides);

            var step = result.Steps.Single();
            Assert.AreEqual("Custom/Interface", step.DeviceItemPath);
            Assert.AreEqual("198.18.10.90", step.TargetAddress);
            Assert.AreEqual("drive-one", step.ProfinetName);
            Assert.AreEqual(7, step.PnDeviceNumber);
        }

        [TestMethod]
        public void DetectsDuplicateExplicitAddresses()
        {
            var candidates = new[] { Drive("Drive_1"), Drive("Drive_2") };
            var overrides = new[]
            {
                new NetworkProvisionOverride("Drive_1", null, "198.18.10.50", null, null),
                new NetworkProvisionOverride("Drive_2", null, "198.18.10.50", null, null)
            };

            var result = Plan(candidates, overrides: overrides);

            Assert.IsTrue(result.HasConflicts);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "Duplicate IPv4 address 198.18.10.50");
        }

        [TestMethod]
        public void RejectsExplicitBroadcastAddress()
        {
            var overrides = new[]
            {
                new NetworkProvisionOverride("Drive_1", null, "198.18.255.255", null, null)
            };

            var result = Plan(new[] { Drive("Drive_1") }, overrides: overrides);

            Assert.IsTrue(result.HasConflicts);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "broadcast address");
        }

        [TestMethod]
        public void ReportsUnknownStationInOverrides()
        {
            var overrides = new[]
            {
                new NetworkProvisionOverride("Drive_9", null, "198.18.10.50", null, null)
            };

            var result = Plan(new[] { Drive("Drive_1") }, overrides: overrides);

            Assert.IsTrue(result.HasConflicts);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "unknown station 'Drive_9'");
        }

        [TestMethod]
        public void ReportsStationWithoutDetectedInterface()
        {
            var candidate = new NetworkProvisionCandidate(
                "Drive_1", "Drive_1", null, string.Empty, string.Empty, string.Empty, "2 interfaces found");

            var result = Plan(new[] { candidate });

            Assert.AreEqual(0, result.Steps.Count);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "no network interface detected");
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "2 interfaces found");
        }

        [TestMethod]
        public void ReportsMissingAddressWhenNoStartAddressIsGiven()
        {
            var result = Plan(new[] { Drive("Drive_1") }, startAddress: null);

            Assert.AreEqual(0, result.Steps.Count);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "no address");
        }

        [TestMethod]
        public void EmptySelectionIsAConflict()
        {
            var result = Plan(new NetworkProvisionCandidate[0]);

            Assert.AreEqual(0, result.Steps.Count);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "No stations selected");
        }

        [TestMethod]
        public void SkipExistingDropsWorkForAlreadyProvisionedStations()
        {
            var provisioned = Drive("Drive_1", "198.18.10.40", Subnet, IoSystem);

            var skipping = Plan(new[] { provisioned }, skipExisting: true).Steps.Single();
            Assert.IsFalse(skipping.HasWork);

            var rewriting = Plan(new[] { provisioned }).Steps.Single();
            Assert.IsFalse(rewriting.HasWork);
        }

        [TestMethod]
        public void SkipExistingSkipsIoConnectWhenPnPresentButIoNameMissing()
        {
            var gsdConnected = new NetworkProvisionCandidate(
                "8x Drive PN/Drive PN_3",
                "Drive PN_3",
                "Drive PN_3/Interface",
                "198.18.10.40",
                Subnet,
                string.Empty,
                currentPnDeviceNumber: 40);

            Assert.IsTrue(gsdConnected.IsIoSystemConnected);

            var step = Plan(new[] { gsdConnected }, skipExisting: true).Steps.Single();

            Assert.IsFalse(step.ConnectIoSystem);
            Assert.IsFalse(step.HasWork);
        }

        [TestMethod]
        public void SkipExistingStillWritesPartiallyProvisionedStations()
        {
            var partial = Drive("Drive_1", "198.18.10.40", Subnet, ioSystem: string.Empty);

            var step = Plan(new[] { partial }, skipExisting: true).Steps.Single();

            Assert.IsFalse(step.ConnectSubnet);
            Assert.IsFalse(step.WriteAddress);
            Assert.IsTrue(step.ConnectIoSystem);
            Assert.IsTrue(step.HasWork);
        }

        [TestMethod]
        public void TryParseOverridesReadsAllDocumentedKeys()
        {
            const string json = "[{\"device\":\"8x Drives/Drive_1\",\"deviceItemPath\":\"Drive_1/Interface\","
                + "\"address\":\"198.18.10.40\",\"profinetName\":\"drive-one\",\"pnDeviceNumber\":3}]";

            Assert.IsTrue(TiaNetworkProvisionPlanner.TryParseOverrides(json, out var overrides, out var error), error);
            var entry = overrides.Single();
            Assert.AreEqual("8x Drives/Drive_1", entry.DeviceKey);
            Assert.AreEqual("Drive_1/Interface", entry.DeviceItemPath);
            Assert.AreEqual("198.18.10.40", entry.Address);
            Assert.AreEqual("drive-one", entry.ProfinetName);
            Assert.AreEqual(3, entry.PnDeviceNumber);
        }

        [TestMethod]
        public void TryParseOverridesAcceptsEmptyInput()
        {
            Assert.IsTrue(TiaNetworkProvisionPlanner.TryParseOverrides(null, out var overrides, out _));
            Assert.AreEqual(0, overrides.Count);
        }

        [TestMethod]
        public void TryParseOverridesRejectsNonArrayAndMissingDevice()
        {
            Assert.IsFalse(TiaNetworkProvisionPlanner.TryParseOverrides("{}", out _, out var objectError));
            StringAssert.Contains(objectError, "must be a JSON array");

            Assert.IsFalse(
                TiaNetworkProvisionPlanner.TryParseOverrides("[{\"address\":\"198.18.10.40\"}]", out _, out var keyError));
            StringAssert.Contains(keyError, "missing the 'device' key");
        }

        [TestMethod]
        public void CompareDeviceNamesSortsDigitRunsNumerically()
        {
            var names = new[] { "Drive_10", "Drive_1", "Drive_2", "Drive_20", "Drive_3" };

            var sorted = names.OrderBy(n => n, Comparer<string>.Create(TiaNetworkProvisionPlanner.CompareDeviceNames)).ToArray();

            CollectionAssert.AreEqual(
                new[] { "Drive_1", "Drive_2", "Drive_3", "Drive_10", "Drive_20" },
                sorted);
        }

        [TestMethod]
        public void Ipv4RoundTripsAndRejectsMalformedInput()
        {
            Assert.IsTrue(TiaNetworkProvisionPlanner.TryParseIpv4("198.18.10.40", out var value, out _));
            Assert.AreEqual("198.18.10.40", TiaNetworkProvisionPlanner.FormatIpv4(value));

            Assert.IsFalse(TiaNetworkProvisionPlanner.TryParseIpv4("198.18.10", out _, out var octetError));
            StringAssert.Contains(octetError, "four dot separated octets");

            Assert.IsFalse(TiaNetworkProvisionPlanner.TryParseIpv4("198.18.10.256", out _, out var rangeError));
            StringAssert.Contains(rangeError, "0..255");
        }

        [TestMethod]
        public void TryComputePnFromIpOctetUsesLastOctet()
        {
            Assert.IsTrue(
                TiaNetworkProvisionPlanner.TryComputePnFromIpOctet("198.18.10.59", out var pn, out var error),
                error);
            Assert.AreEqual(59, pn);

            Assert.IsFalse(
                TiaNetworkProvisionPlanner.TryComputePnFromIpOctet("not-an-ip", out _, out var parseError));
            StringAssert.Contains(parseError, "IPv4");
        }

        [TestMethod]
        public void AutomaticAddressesSkipAddressesOtherNodesHoldOnTheSubnet()
        {
            // Live test: the ET 200SP got 192.0.2.2, which the MTP700 panel already held.
            var occupied = new Dictionary<string, string>
            {
                ["192.0.2.1"] = "PLC_1511 (PLC_1511/PROFINET interface_1)",
                ["192.0.2.2"] = "MTP700_Panel (MTP700_Panel.IE_CP_1/PROFINET Interface_1)"
            };

            var result = TiaNetworkProvisionPlanner.Plan(
                new[] { Drive("ET200SP_1"), Drive("ET200SP_2") },
                "192.0.2.2",
                "255.255.255.0",
                null,
                Subnet,
                IoSystem,
                null,
                false,
                occupied);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            Assert.AreEqual("192.0.2.3", AddressOf(result, "ET200SP_1"));
            Assert.AreEqual("192.0.2.4", AddressOf(result, "ET200SP_2"));
        }

        [TestMethod]
        public void ExplicitAddressHeldByAnotherNodeIsAConflict()
        {
            var occupied = new Dictionary<string, string> { ["192.0.2.2"] = "MTP700_Panel" };
            var overrides = new[] { new NetworkProvisionOverride("ET200SP_1", null, "192.0.2.2", null, null) };

            var result = TiaNetworkProvisionPlanner.Plan(
                new[] { Drive("ET200SP_1") }, null, "255.255.255.0", null, Subnet, IoSystem, overrides, false, occupied);

            Assert.IsTrue(result.HasConflicts);
            StringAssert.Contains(result.Conflicts[0], "already used by MTP700_Panel");
        }

        [TestMethod]
        public void FindFreeAddressSkipsUsedNetworkAndBroadcast()
        {
            Assert.AreEqual("192.0.2.3", TiaNetworkProvisionPlanner.FindFreeAddress("192.0.2.2", "255.255.255.0", new[] { "192.0.2.1", "192.0.2.2" }));
            Assert.AreEqual("192.0.2.1", TiaNetworkProvisionPlanner.FindFreeAddress("192.0.2.254", null, new[] { "192.0.2.254" }),
                "Wraps to the start of the range without the network and broadcast address.");
            Assert.IsNull(TiaNetworkProvisionPlanner.FindFreeAddress("203.0.113.1", "255.255.255.252", new[] { "203.0.113.1", "203.0.113.2" }));
            Assert.IsNull(TiaNetworkProvisionPlanner.FindFreeAddress("not-an-ip", null, null));
        }

        [TestMethod]
        public void DefaultGatewayMapsToUseRouterThenRouterAddress()
        {
            Assert.IsTrue(TiaNetworkProvisionPlanner.TryMapDefaultGateway(" 192.0.2.1 ", out var writes, out var error), error);

            CollectionAssert.AreEqual(new[] { "UseRouter", "RouterAddress" }, writes.Select(w => w.Key).ToArray());
            Assert.AreEqual(true, writes[0].Value);
            Assert.AreEqual("192.0.2.1", writes[1].Value);
        }

        [TestMethod]
        public void EmptyOrZeroGatewaySwitchesTheRouterOffAndNullLeavesItUnchanged()
        {
            foreach (var off in new[] { string.Empty, "  ", "0.0.0.0" })
            {
                Assert.IsTrue(TiaNetworkProvisionPlanner.TryMapDefaultGateway(off, out var writes, out _), off);
                Assert.AreEqual(1, writes.Count, off);
                Assert.AreEqual("UseRouter", writes[0].Key);
                Assert.AreEqual(false, writes[0].Value);
            }

            Assert.IsTrue(TiaNetworkProvisionPlanner.TryMapDefaultGateway(null, out var none, out _));
            Assert.AreEqual(0, none.Count);
        }

        [TestMethod]
        public void InvalidDefaultGatewayIsAPlanConflict()
        {
            Assert.IsFalse(TiaNetworkProvisionPlanner.TryMapDefaultGateway("192.0.2", out _, out var error));
            StringAssert.Contains(error, "defaultGateway");

            var result = TiaNetworkProvisionPlanner.Plan(
                new[] { Drive("Drive_1") }, "198.18.10.40", "255.255.0.0", "gateway", Subnet, IoSystem, null, false);

            Assert.IsTrue(result.HasConflicts);
            Assert.IsTrue(result.Conflicts.Any(c => c.Contains("defaultGateway")), string.Join(" | ", result.Conflicts));
        }

        [TestMethod]
        public void ConnectorStateWinsOverPnDeviceNumberHeuristic()
        {
            // A PN number alone (e.g. read from a controller) does not mean the station is an IO device of a system.
            var notConnected = new NetworkProvisionCandidate(
                "PLC_2", "PLC_2", "PLC_2/PROFINET interface_1", "198.18.10.40", Subnet, string.Empty,
                currentPnDeviceNumber: 1, ioSystemConnected: false);

            Assert.IsFalse(notConnected.IsIoSystemConnected);
            Assert.IsTrue(Plan(new[] { notConnected }, skipExisting: true).Steps.Single().ConnectIoSystem);

            var connectedWithoutName = new NetworkProvisionCandidate(
                "IO_1", "IO_1", "IO_1/Interface", "198.18.10.40", Subnet, string.Empty, ioSystemConnected: true);

            Assert.IsTrue(connectedWithoutName.IsIoSystemConnected);
            Assert.IsFalse(Plan(new[] { connectedWithoutName }, skipExisting: true).Steps.Single().ConnectIoSystem);
        }

        [TestMethod]
        public void StationOnAnotherIoSystemIsPlannedToMove()
        {
            var elsewhere = new NetworkProvisionCandidate(
                "IO_1", "IO_1", "IO_1/Interface", "198.18.10.40", Subnet, "PROFINET IO-System (100)", ioSystemConnected: true);

            var step = Plan(new[] { elsewhere }, skipExisting: true).Steps.Single();

            Assert.IsTrue(step.ConnectIoSystem, "apply disconnects it from the old IO system, then connects it.");
        }
    }
}
