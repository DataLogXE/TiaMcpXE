// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Openness-free helpers of the tia.hw.* hardware feature operations.</summary>
    [TestClass]
    public sealed class HardwareFeatureOperationsTests
    {
        /// <summary>Bit-mask enum without [Flags], like Openness WebserverUserPermissions.</summary>
        private enum Permissions
        {
            None = 0,
            DoDiagnosis = 1,
            ReadTag = 2,
            ModifyTag = 4
        }

        [TestMethod]
        public void InterruptBlockNamesAreTakenOutOfTheAttributes()
        {
            var attributes = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
                "{\"HardwareInterruptRisingEdgeInterrupt\":\"PLC_1/OB_HW\",\"HardwareInterruptRisingEdgeActive\":true,\"HardwareInterruptRisingEdgeEventName\":\"Edge\"}");

            var taken = TiaOpennessDeviceOperations.TakeInterruptBlockNames(attributes);

            Assert.AreEqual(1, taken.Count);
            Assert.AreEqual("PLC_1/OB_HW", taken[0].Value);
            Assert.AreEqual(2, attributes.Count);
        }

        [TestMethod]
        public void HexBytesAcceptSpacesDashesAndPrefix()
        {
            CollectionAssert.AreEqual(new byte[] { 0x01, 0x0A, 0xFF }, TiaOpennessDeviceOperations.ParseHexBytes("01 0a FF"));
            CollectionAssert.AreEqual(new byte[] { 0x01, 0x0A, 0xFF }, TiaOpennessDeviceOperations.ParseHexBytes("01-0A-FF"));
            CollectionAssert.AreEqual(new byte[] { 0x01, 0x0A, 0xFF }, TiaOpennessDeviceOperations.ParseHexBytes("0x010AFF"));
        }

        [TestMethod]
        public void InvalidHexIsRejected()
        {
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessDeviceOperations.ParseHexBytes("0A1"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessDeviceOperations.ParseHexBytes("GG"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessDeviceOperations.ParseHexBytes(" "));
        }

        [TestMethod]
        public void IdenticalCompareStatesAreRecognized()
        {
            Assert.IsTrue(TiaOpennessDeviceOperations.IsIdenticalCompareState("ObjectsIdentical"));
            Assert.IsTrue(TiaOpennessDeviceOperations.IsIdenticalCompareState("FolderContentsIdentical"));
            Assert.IsTrue(TiaOpennessDeviceOperations.IsIdenticalCompareState("CompareIrrelevant"));
            Assert.IsFalse(TiaOpennessDeviceOperations.IsIdenticalCompareState("ObjectsDifferent"));
            Assert.IsFalse(TiaOpennessDeviceOperations.IsIdenticalCompareState("LeftMissing"));
            Assert.IsFalse(TiaOpennessDeviceOperations.IsIdenticalCompareState(null));
        }

        [TestMethod]
        public void StricterAccessLevelIsSetBeforeThePasswords()
        {
            // V21: passwords can only be set for levels higher than the configured access level.
            Assert.IsTrue(TiaOpennessDeviceOperations.ShouldSetAccessLevelBeforePasswords("FullAccess", "HMIAccess"));
            Assert.IsTrue(TiaOpennessDeviceOperations.ShouldSetAccessLevelBeforePasswords("FullAccessIncludingFailsafe", "NoAccess"));
            Assert.IsFalse(TiaOpennessDeviceOperations.ShouldSetAccessLevelBeforePasswords("NoAccess", "ReadAccess"));
            Assert.IsFalse(TiaOpennessDeviceOperations.ShouldSetAccessLevelBeforePasswords("HMIAccess", "HMIAccess"));
            Assert.IsFalse(TiaOpennessDeviceOperations.ShouldSetAccessLevelBeforePasswords("None", "HMIAccess"));
        }

        [TestMethod]
        public void AccessLevelNoneIsReserved()
        {
            Assert.IsTrue(TiaOpennessDeviceOperations.IsReservedAccessLevel("None"));
            Assert.IsTrue(TiaOpennessDeviceOperations.IsReservedAccessLevel(" none "));
            Assert.IsFalse(TiaOpennessDeviceOperations.IsReservedAccessLevel("NoAccess"));
        }

        /// <summary>Stands in for an Openness object whose value exists only as a dynamic attribute.</summary>
        public sealed class AttributeOnly
        {
            public string Name => "DI_1";

            public object GetAttribute(string name)
            {
                if (name == "OrderNumber")
                {
                    return "6ES7 521-1BL00-0AB0";
                }

                throw new InvalidOperationException("not supported");
            }
        }

        [TestMethod]
        public void DynamicAttributesAreReadWhenNoPropertyExists()
        {
            var item = new AttributeOnly();
            Assert.AreEqual("6ES7 521-1BL00-0AB0", TiaOpennessDeviceOperations.GetModeledOrAttributeString(item, "OrderNumber"));
            Assert.AreEqual("DI_1", TiaOpennessDeviceOperations.GetModeledOrAttributeString(item, "Name"));
            Assert.IsNull(TiaOpennessDeviceOperations.GetModeledOrAttributeString(new object(), "Comment"));
        }

        [TestMethod]
        public void BitMaskEnumWithoutFlagsIsFormattedAsNames()
        {
            Assert.AreEqual("DoDiagnosis, ReadTag", TiaOpennessDeviceOperations.FormatEnumFlags((Permissions)3));
            Assert.AreEqual("DoDiagnosis, ReadTag, ModifyTag", TiaOpennessDeviceOperations.FormatEnumFlags((Permissions)7));
            Assert.AreEqual("ReadTag", TiaOpennessDeviceOperations.FormatEnumFlags(Permissions.ReadTag));
            Assert.AreEqual("None", TiaOpennessDeviceOperations.FormatEnumFlags(Permissions.None));
            Assert.AreEqual("ModifyTag, 8", TiaOpennessDeviceOperations.FormatEnumFlags((Permissions)12));
        }
    }
}
