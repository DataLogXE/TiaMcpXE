// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Pure parts of the fixes for system instance DBs, own idle sessions and plugNew without a name.</summary>
    [TestClass]
    public sealed class OpenItemFixTests
    {
        [TestMethod]
        public void IecTimerAndCounterInstructionsMapToTheirSystemDataType()
        {
            Assert.AreEqual("IEC_TIMER", TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("TON_TIME"));
            Assert.AreEqual("IEC_TIMER", TiaOpennessPlcSoftwareOperations.SystemInstanceDataType(" tonr "));
            Assert.AreEqual("IEC_LTIMER", TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("TP_LTIME"));
            Assert.AreEqual("IEC_COUNTER", TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("CTU_INT"));
            Assert.AreEqual("IEC_UDCOUNTER", TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("CTUD_UDINT"));
            Assert.AreEqual("IEC_TIMER", TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("\"IEC_TIMER\""));
            Assert.IsNull(TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("FB_PumpControl"));
            Assert.IsNull(TiaOpennessPlcSoftwareOperations.SystemInstanceDataType("TON_PUMP"));
            Assert.IsNull(TiaOpennessPlcSoftwareOperations.SystemInstanceDataType(null));
        }

        [TestMethod]
        public void SystemInstanceDbSourceNamesBlockAndDataType()
        {
            var source = TiaOpennessPlcSoftwareOperations.SystemInstanceDbSource("DB_Ton", "IEC_TIMER");
            StringAssert.StartsWith(source, "DATA_BLOCK \"DB_Ton\"\r\n{InstructionName := 'IEC_TIMER';");
            StringAssert.Contains(source, "NON_RETAIN\r\nIEC_TIMER\r\n\r\nBEGIN");
            StringAssert.EndsWith(source, "END_DATA_BLOCK\r\n");
        }

        [TestMethod]
        public void OnlyIdleSessionsWithTheCallersNameDoNotBlockTerminate()
        {
            var now = new DateTime(2026, 11, 9, 20, 0, 0, DateTimeKind.Utc);
            Assert.IsTrue(TiaSessionRouter.IsOwnIdleSession("McpCall", now.AddMinutes(-5), "McpCall", now));
            Assert.IsFalse(TiaSessionRouter.IsOwnIdleSession("McpCall", now.AddSeconds(-30), "McpCall", now), "a recent call still counts");
            Assert.IsFalse(TiaSessionRouter.IsOwnIdleSession("claude-code", now.AddHours(-1), "McpCall", now), "another client name");
            Assert.IsFalse(TiaSessionRouter.IsOwnIdleSession(null, now.AddHours(-1), null, now), "unnamed clients are never the same");
        }

        [TestMethod]
        public void OnlyProjectsWithUnsavedChangesBlockTerminate()
        {
            using (var doc = System.Text.Json.JsonDocument.Parse(
                "{\"items\":[{\"path\":\"C:\\\\A.ap21\",\"unsavedChanges\":true},{\"path\":\"C:\\\\B.ap21\",\"unsavedChanges\":false},{\"path\":\"C:\\\\C.ap21\"}]}"))
            {
                CollectionAssert.AreEqual(new[] { "C:\\A.ap21" }, TiaSessionRouter.UnsavedProjectPaths(doc.RootElement));
            }

            using (var empty = System.Text.Json.JsonDocument.Parse("{}"))
            {
                Assert.AreEqual(0, TiaSessionRouter.UnsavedProjectPaths(empty.RootElement).Count);
            }
        }

        [TestMethod]
        public void CatalogMatchNamesTheTypeOrItsOtherFirmware()
        {
            var catalog = new[] { "OrderNumber:6ES7 513-1AL02-0AB0/V2.8", "OrderNumber:6ES7 513-1AL02-0AB0/V2.6", "OrderNumber:6AG1 513-1AL02-2AB0/V2.9" };
            var known = System.Text.Json.JsonSerializer.Serialize(TiaSessionRouter.DescribeCatalogMatch("OrderNumber:6ES7513-1AL02-0AB0/v2.8", catalog));
            StringAssert.Contains(known, "\"known\":true");
            StringAssert.Contains(known, "\"alternatives\":null");

            var other = System.Text.Json.JsonSerializer.Serialize(TiaSessionRouter.DescribeCatalogMatch("OrderNumber:6ES7 513-1AL02-0AB0/V2.9", catalog));
            StringAssert.Contains(other, "\"known\":false");
            StringAssert.Contains(other, "0AB0/V2.8");
            Assert.IsFalse(other.Contains("6AG1"), "another order number is no alternative");

            var none = System.Text.Json.JsonSerializer.Serialize(TiaSessionRouter.DescribeCatalogMatch("OrderNumber:6AV2 128-3MB06-0AX1/21.0.1.0", catalog));
            StringAssert.Contains(none, "\"known\":false");
            StringAssert.Contains(none, "\"alternatives\":null");
        }

        [TestMethod]
        public void OnlyOrderNumberAndGsdTypesCountAsCatalogTypes()
        {
            Assert.IsTrue(TiaOpennessDeviceOperations.IsCatalogTypeIdentifier("OrderNumber:6ES7 521-1BL00-0AB0/V2.2"));
            Assert.IsTrue(TiaOpennessDeviceOperations.IsCatalogTypeIdentifier("GSD:GSDML-V2.33-VENDOR-DEVICE.XML/DAP/1"));
            Assert.IsFalse(TiaOpennessDeviceOperations.IsCatalogTypeIdentifier("System:Rack.S71500"));
            Assert.IsFalse(TiaOpennessDeviceOperations.IsCatalogTypeIdentifier(null));
        }

        [TestMethod]
        public void UnifiedPanelTemplateIsPickedByNameOrWhenItIsTheOnlyOne()
        {
            using (var doc = System.Text.Json.JsonDocument.Parse("{\"items\":[{\"name\":\"HMI_Template\"},{\"name\":\"Other\"}]}"))
            {
                var names = TiaOpennessDeviceOperations.MasterCopyNames(doc.RootElement);
                CollectionAssert.AreEqual(new[] { "HMI_Template", "Other" }, names);
                Assert.AreEqual("Other", TiaOpennessDeviceOperations.PickTemplate(names, "other", "C:\\T\\T.al21"));
                var ambiguous = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessDeviceOperations.PickTemplate(names, null, "C:\\T\\T.al21"));
                StringAssert.Contains(ambiguous.Hint, "templateMasterCopy: HMI_Template, Other");
            }

            Assert.AreEqual("Only", TiaOpennessDeviceOperations.PickTemplate(new[] { "Only" }, null, "C:\\T\\T.al21"));
            var empty = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessDeviceOperations.PickTemplate(new string[0], null, "C:\\T\\Lib\\Lib.al21"));
            StringAssert.Contains(empty.Hint, "Activate encrypted transfer");
        }

        [TestMethod]
        public void UnifiedPanelPrerequisitesOfferTheTemplateAsTestOnlyOption()
        {
            var prerequisites = TiaOpennessDeviceOperations.DescribeUnifiedPanelSecurityPrerequisites(
                "HmiSoftware", "OrderNumber:6AV2 128-3KB06-0AXx/21.0.1.0", 21, "HMI_1");
            var json = System.Text.Json.JsonSerializer.Serialize(prerequisites);
            StringAssert.Contains(json, "\"label\":\"testOnly\"");
            StringAssert.Contains(json, "\"transferTemplate\":\"default\"");
            StringAssert.Contains(json, "unencrypted");
        }

        [TestMethod]
        public void GeneratedModuleNameIsUniqueInTheStation()
        {
            Assert.AreEqual("Module_2", TiaOpennessDeviceOperations.GeneratedModuleName(2, new[] { "PLC_1", "Rail_0" }));
            Assert.AreEqual("Module_2_2", TiaOpennessDeviceOperations.GeneratedModuleName(2, new[] { "module_2" }));
            Assert.AreEqual("Module_2_3", TiaOpennessDeviceOperations.GeneratedModuleName(2, new[] { "Module_2", "Module_2_2" }));
            Assert.AreEqual("Module_7", TiaOpennessDeviceOperations.GeneratedModuleName(7, null));
        }
    }
}
