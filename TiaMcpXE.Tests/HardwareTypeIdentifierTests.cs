// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Type identifier handling for TiaDeviceItem(plugNew), TiaDeviceItem(changeType) and
    /// TiaDeviceItem(moduleTypeSearch); runs without TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class HardwareTypeIdentifierTests
    {
        [TestMethod]
        public void BareOrderNumberGetsOrderNumberPrefixAndKeepsSpaces()
        {
            Assert.AreEqual(
                "OrderNumber:6ES7 521-1BL00-0AB0/V2.2",
                HardwareTypeIdentifier.Normalize("  6ES7 521-1BL00-0AB0/V2.2 "));
        }

        [TestMethod]
        public void KnownPrefixesAreRecased()
        {
            Assert.AreEqual("OrderNumber:6ES7516-3AN01-0AB0/V2.9", HardwareTypeIdentifier.Normalize("ordernumber:6ES7516-3AN01-0AB0/V2.9"));
            Assert.AreEqual("GSD:SI05816A.GSD/M", HardwareTypeIdentifier.Normalize("gsd:SI05816A.GSD/M"));
            Assert.AreEqual("System:Rack.ET200SP", HardwareTypeIdentifier.Normalize("SYSTEM: Rack.ET200SP"));
        }

        [TestMethod]
        public void UnknownFormsPassThrough()
        {
            Assert.AreEqual("PLC_1", HardwareTypeIdentifier.Normalize("PLC_1"));
        }

        [TestMethod]
        public void EmptyOrPrefixOnlyIsRejected()
        {
            Assert.ThrowsException<ArgumentException>(() => HardwareTypeIdentifier.Normalize("  "));
            Assert.ThrowsException<ArgumentException>(() => HardwareTypeIdentifier.Normalize("OrderNumber:"));
        }

        [TestMethod]
        public void VersionSegmentIsDetectedAndStripped()
        {
            Assert.IsTrue(HardwareTypeIdentifier.HasVersionSegment("OrderNumber:6ES7 521-1BL00-0AB0/V2.2"));
            Assert.IsFalse(HardwareTypeIdentifier.HasVersionSegment("OrderNumber:6ES7 521-1BL00-0AB0"));
            Assert.AreEqual(
                "OrderNumber:6ES7 521-1BL00-0AB0",
                HardwareTypeIdentifier.StripVersionSegment("OrderNumber:6ES7 521-1BL00-0AB0/V2.2"));
        }

        [TestMethod]
        public void NonVersionLastSegmentIsKept()
        {
            Assert.AreEqual("GSD:SI05816A.GSD/M", HardwareTypeIdentifier.StripVersionSegment("GSD:SI05816A.GSD/M"));
            Assert.AreEqual("System:Rack.ET200SP", HardwareTypeIdentifier.StripVersionSegment("System:Rack.ET200SP"));
        }

        [TestMethod]
        public void BitAddressIsFormattedAsByteDotBit()
        {
            Assert.AreEqual("0.0", HardwareTypeIdentifier.FormatBitAddress(0));
            Assert.AreEqual("12.5", HardwareTypeIdentifier.FormatBitAddress(101));
            Assert.IsNull(HardwareTypeIdentifier.FormatBitAddress(-1));
        }

        [TestMethod]
        public void CloneHeadPrefersCpuOverRailAndModules()
        {
            var items = new[]
            {
                new KeyValuePair<string, string>("OrderNumber:6ES7 590-1***0-0AA0", "None"),
                new KeyValuePair<string, string>(null, "None"),
                new KeyValuePair<string, string>("OrderNumber:6ES7 521-1BL00-0AB0/V2.2", "None"),
                new KeyValuePair<string, string>("OrderNumber:6ES7 515-2AM02-0AB0/V2.9", "CPU")
            };
            Assert.AreEqual("OrderNumber:6ES7 515-2AM02-0AB0/V2.9", HardwareTypeIdentifier.SelectCloneHeadTypeIdentifier(items));
        }

        [TestMethod]
        public void CloneHeadFallsBackToHeadModuleThenFirstVersionedOrderNumber()
        {
            Assert.AreEqual(
                "OrderNumber:6ES7 155-6AU01-0BN0/V4.2",
                HardwareTypeIdentifier.SelectCloneHeadTypeIdentifier(new[]
                {
                    new KeyValuePair<string, string>("System:Rack.ET200SP", "None"),
                    new KeyValuePair<string, string>("OrderNumber:6ES7 131-6BF01-0BA0/V1.1", "None"),
                    new KeyValuePair<string, string>("OrderNumber:6ES7 155-6AU01-0BN0/V4.2", "HM")
                }));
            Assert.AreEqual(
                "OrderNumber:6AV2 128-3GB06-0AX1/V19.0.0.0",
                HardwareTypeIdentifier.SelectCloneHeadTypeIdentifier(new[]
                {
                    new KeyValuePair<string, string>("System:Device.HMI", null),
                    new KeyValuePair<string, string>("OrderNumber:6AV2 128-3GB06-0AX1/V19.0.0.0", "None")
                }));
            Assert.IsNull(HardwareTypeIdentifier.SelectCloneHeadTypeIdentifier(new[]
            {
                new KeyValuePair<string, string>("System:Device.S71500", "None")
            }));
        }

        [TestMethod]
        public void FirmwareProbeOutcomeNamesItsOwnVersionAndFlattensMessage()
        {
            Assert.AreEqual(
                "9.9 (OrderNumber:6ES7515-2AM02-0AB0/V9.9): not in the installed hardware catalog",
                TiaBridgeService.FormatFirmwareProbeOutcome("9.9", "OrderNumber:6ES7515-2AM02-0AB0/V9.9", "not in the installed hardware catalog"));
            Assert.AreEqual("x: a b", TiaBridgeService.FormatFirmwareProbeOutcome("x", null, " a\r\n\r\n b "));
        }

        [TestMethod]
        public void DuplicateCreateAttemptsAreCollapsed()
        {
            var attempts = new List<string> { "[T/V3.0] No hardware object", "[T/V3.0] No hardware object", "[T/V3.0] other" };
            TiaOpennessDeviceOperations.RemoveDuplicateAttempts(attempts);
            CollectionAssert.AreEqual(new[] { "[T/V3.0] No hardware object", "[T/V3.0] other" }, attempts);
        }

        [TestMethod]
        public void UnifiedPanelFirmwareWithoutVIsAVersionSegment()
        {
            Assert.AreEqual(
                "OrderNumber:6AV2 128-3MB06-0AXx",
                HardwareTypeIdentifier.StripVersionSegment("OrderNumber:6AV2 128-3MB06-0AXx/21.0.1.0"));
            Assert.IsFalse(HardwareTypeIdentifier.IsFirmwareSegment("DAP1"));
            Assert.IsFalse(HardwareTypeIdentifier.IsFirmwareSegment("21"));
            Assert.AreEqual(
                "OrderNumber:6AV2 128-3MB06-0AXx/21.0.1.0",
                HardwareTypeIdentifier.SelectCloneHeadTypeIdentifier(new[]
                {
                    new KeyValuePair<string, string>("OrderNumber:6AV2 128-3MB06-0AXx/21.0.1.0", "None"),
                    new KeyValuePair<string, string>(null, "None")
                }));
            CollectionAssert.AreEqual(
                new[] { "OrderNumber:6AV2 128-3MB06-0AXx/19.0.0.2", "OrderNumber:6AV2 128-3MB06-0AXx/21.0.1.0" },
                HardwareTypeIdentifier.SortByFirmware(new[] { "OrderNumber:6AV2 128-3MB06-0AXx/21.0.1.0", "OrderNumber:6AV2 128-3MB06-0AXx/19.0.0.2" }));
        }

        [TestMethod]
        public void NewSubnetGetsFirstFreeTiaStyleName()
        {
            Assert.AreEqual("PN/IE_1", TiaOpennessNetworkOperations.NextFreeSubnetName(new string[0], null));
            Assert.AreEqual("PN/IE_3", TiaOpennessNetworkOperations.NextFreeSubnetName(new[] { "PN/IE_1", "pn/ie_2", "PROFIBUS_1" }, "Profinet"));
            Assert.AreEqual("PROFIBUS_2", TiaOpennessNetworkOperations.NextFreeSubnetName(new[] { "PROFIBUS_1" }, "Profibus"));
        }

        [TestMethod]
        public void DiscoveryRowsAreReadFromDictionaries()
        {
            var row = new Dictionary<string, object> { { "hasNetworkInterface", true }, { "deviceItemPath", "IE_CP_1/PROFINET Interface_1" } };
            Assert.AreEqual(true, TiaOpennessNetworkOperations.ReadDiscoveryRowValue(row, "hasNetworkInterface"));
            Assert.AreEqual("IE_CP_1/PROFINET Interface_1", TiaOpennessNetworkOperations.ReadDiscoveryRowValue(row, "deviceItemPath"));
            Assert.IsNull(TiaOpennessNetworkOperations.ReadDiscoveryRowValue(row, "missing"));
            Assert.AreEqual("x", TiaOpennessNetworkOperations.ReadDiscoveryRowValue(new { deviceItemPath = "x" }, "deviceItemPath"));
        }

        [TestMethod]
        public void AttributeAccessModeWriteFlagMeansWritable()
        {
            Assert.AreEqual(false, EngineeringAttributeAccess.IsWritableAccessMode(1));
            Assert.AreEqual(true, EngineeringAttributeAccess.IsWritableAccessMode(3));
            Assert.AreEqual(true, EngineeringAttributeAccess.IsWritableAccessMode("ReadWrite"));
            Assert.AreEqual(false, EngineeringAttributeAccess.IsWritableAccessMode("Read"));
            Assert.IsNull(EngineeringAttributeAccess.IsWritableAccessMode(null));
            Assert.AreEqual(true, EngineeringAttributeAccess.IsWritable(new { Name = "PnDeviceName", AccessMode = System.IO.FileAccess.ReadWrite }));
            Assert.AreEqual(false, EngineeringAttributeAccess.IsWritable(new { Name = "NodeType", AccessMode = System.IO.FileAccess.Read }));
            Assert.AreEqual(false, EngineeringAttributeAccess.IsWritable(new { Writable = false }));
        }

        [TestMethod]
        public void AttributeSupportedTypesAreRead()
        {
            CollectionAssert.AreEqual(
                new[] { typeof(System.IO.FileAccess) },
                EngineeringAttributeAccess.SupportedTypes(new { Name = "MediaRedundancyRole", SupportedTypes = new[] { typeof(System.IO.FileAccess) } }));
            Assert.AreEqual(0, EngineeringAttributeAccess.SupportedTypes(new { Name = "X" }).Length);
            Assert.AreEqual(0, EngineeringAttributeAccess.SupportedTypes(null).Length);
        }

        [TestMethod]
        public void FirmwareVariantsAreSortedNumerically()
        {
            CollectionAssert.AreEqual(
                new[]
                {
                    "OrderNumber:6ES7 531-7KF00-0AB0/V1.0",
                    "OrderNumber:6ES7 531-7KF00-0AB0/V2.2",
                    "OrderNumber:6ES7 531-7KF00-0AB0/V2.10",
                    "OrderNumber:6ES7 531-7KF00-0AB0/V3"
                },
                HardwareTypeIdentifier.SortByFirmware(new[]
                {
                    "OrderNumber:6ES7 531-7KF00-0AB0/V2.10",
                    "OrderNumber:6ES7 531-7KF00-0AB0/V3",
                    null,
                    "OrderNumber:6ES7 531-7KF00-0AB0/V1.0",
                    "OrderNumber:6ES7 531-7KF00-0AB0/V2.2"
                }));
        }
    }
}
