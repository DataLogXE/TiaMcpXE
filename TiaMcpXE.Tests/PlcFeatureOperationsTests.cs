// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Openness-free helpers of the tia.project.plc.feature.* operations and the PLC compare.</summary>
    [TestClass]
    public sealed class PlcFeatureOperationsTests
    {
        [DataTestMethod]
        [DataRow("server", "ServerInterfaces")]
        [DataRow("Reference", "ReferenceNamespaces")]
        [DataRow(" simatic ", "SimaticInterfaces")]
        public void OpcUaInterfaceKindsMapToCompositions(string kind, string expected)
        {
            Assert.AreEqual(expected, TiaOpennessPlcSoftwareOperations.OpcUaCompositionName(kind));
        }

        [TestMethod]
        public void LostOpcUaNodesAreNamed()
        {
            const string head = "<UANodeSet xmlns=\"http://opcfoundation.org/UA/2011/03/UANodeSet.xsd\">";
            const string source = head + "<UAObject NodeId=\"ns=1;i=1\" BrowseName=\"1:Pump\"/><UAVariable NodeId=\"ns=1;i=2\" BrowseName=\"1:Speed\"/></UANodeSet>";

            CollectionAssert.AreEqual(
                new[] { "Speed" },
                TiaOpennessPlcSoftwareOperations.LostOpcUaNodes(source, head + "<UAObject NodeId=\"ns=3;i=9\" BrowseName=\"3:Pump\"/></UANodeSet>"));
            Assert.AreEqual(0, TiaOpennessPlcSoftwareOperations.LostOpcUaNodes(source, source).Count);
        }

        [TestMethod]
        public void UnknownOpcUaInterfaceKindIsRejected()
        {
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.OpcUaCompositionName("namespace"));
        }

        [TestMethod]
        public void SupervisionContentDefaultsToSupervisions()
        {
            Assert.AreEqual("supervisions", TiaOpennessPlcSoftwareOperations.NormalizeSupervisionContent(null, allowXlsxSettings: false));
            Assert.AreEqual("settings", TiaOpennessPlcSoftwareOperations.NormalizeSupervisionContent("Settings", allowXlsxSettings: false));
            Assert.AreEqual("settingsXlsx", TiaOpennessPlcSoftwareOperations.NormalizeSupervisionContent("settingsxlsx", allowXlsxSettings: true));
        }

        [TestMethod]
        public void SettingsXlsxIsOnlyAnImportContent()
        {
            Assert.ThrowsException<ArgumentException>(
                () => TiaOpennessPlcSoftwareOperations.NormalizeSupervisionContent("settingsXlsx", allowXlsxSettings: false));
        }

        [TestMethod]
        public void CompareLabelUsesTheExistingSide()
        {
            Assert.AreEqual("FC_Seed [FC7]", TiaOpennessPlcSoftwareOperations.CompareElementLabel("LeftMissing", "Does not exist", "FC_Seed [FC7]"));
            Assert.AreEqual("Main [OB1]", TiaOpennessPlcSoftwareOperations.CompareElementLabel("RightMissing", "Main [OB1]", "Does not exist"));
            Assert.AreEqual("Main [OB1]", TiaOpennessPlcSoftwareOperations.CompareElementLabel("ObjectsDifferent", "Main [OB1]", "Main [OB1]"));
        }
    }
}
