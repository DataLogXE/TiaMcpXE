// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Offline AML reading for TiaCax(inspect) and the TiaCax tool contract.</summary>
    [TestClass]
    public sealed class CaxAmlDocumentTests
    {
        private const string SampleAml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
            + "<CAEXFile FileName=\"Sample.aml\" SchemaVersion=\"2.15\">"
            + "<AdditionalInformation><WriterHeader><WriterName>Totally Integrated Automation Portal</WriterName>"
            + "<WriterVendor>Sample Vendor</WriterVendor><WriterVersion>21</WriterVersion><WriterRelease>2100.0000.0.0</WriterRelease>"
            + "<LastWritingDateTime>2026-10-18T08:00:00Z</LastWritingDateTime></WriterHeader></AdditionalInformation>"
            + "<AdditionalInformation DocumentVersions=\"Recommendations\"><Document DocumentIdentifier=\"AR APC\" Version=\"1.4.0\" /></AdditionalInformation>"
            + "<InstanceHierarchy Name=\"Sample\">"
            + "<InternalElement ID=\"p\" Name=\"Project1\">"
            + "<InternalElement ID=\"d1\" Name=\"PLC_1\">"
            + "<InternalElement ID=\"r1\" Name=\"Rack_0\">"
            + "<InternalElement ID=\"c1\" Name=\"PLC_1\">"
            + "<Attribute Name=\"TypeIdentifier\" AttributeDataType=\"xs:string\"><Value>OrderNumber:6ES7 515-2FN03-0AB0/V4.1</Value></Attribute>"
            + "<Attribute Name=\"PositionNumber\" AttributeDataType=\"xs:int\"><Value>1</Value></Attribute>"
            + "<InternalElement ID=\"t1\" Name=\"Default tag table\">"
            + "<ExternalInterface ID=\"x1\" Name=\"Start\" RefBaseClassPath=\"AutomationProjectConfigurationInterfaceClassLib/Tag\">"
            + "<Attribute Name=\"DataType\" AttributeDataType=\"xs:string\"><Value>Bool</Value></Attribute>"
            + "<Attribute Name=\"LogicalAddress\" AttributeDataType=\"xs:string\"><Value>%I0.0</Value></Attribute>"
            + "</ExternalInterface>"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/TagTable\" />"
            + "</InternalElement>"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/DeviceItem\" />"
            + "</InternalElement>"
            + "<InternalElement ID=\"m1\" Name=\"DI 16x24VDC_1\">"
            + "<Attribute Name=\"TypeIdentifier\" AttributeDataType=\"xs:string\"><Value>OrderNumber:6ES7 521-1BH00-0AB0</Value></Attribute>"
            + "<Attribute Name=\"PositionNumber\" AttributeDataType=\"xs:int\"><Value>2</Value></Attribute>"
            + "<Attribute Name=\"Address\"><Attribute Name=\"1\">"
            + "<Attribute Name=\"StartAddress\" AttributeDataType=\"xs:int\"><Value>0</Value></Attribute>"
            + "<Attribute Name=\"Length\" AttributeDataType=\"xs:int\"><Value>16</Value></Attribute>"
            + "<Attribute Name=\"IoType\" AttributeDataType=\"xs:string\"><Value>Input</Value></Attribute>"
            + "</Attribute></Attribute>"
            + "<ExternalInterface ID=\"ch0\" Name=\"Channel_DI_0\" RefBaseClassPath=\"AutomationProjectConfigurationInterfaceClassLib/Channel\">"
            + "<Attribute Name=\"Number\" AttributeDataType=\"xs:int\"><Value>0</Value></Attribute>"
            + "</ExternalInterface>"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/DeviceItem\" />"
            + "</InternalElement>"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/DeviceItem\" />"
            + "</InternalElement>"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/Device\" />"
            + "</InternalElement>"
            + "<InternalElement ID=\"s1\" Name=\"PN/IE_1\">"
            + "<Attribute Name=\"Type\" AttributeDataType=\"xs:string\"><Value>Ethernet</Value></Attribute>"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/Subnet\" />"
            + "</InternalElement>"
            + "<InternalLink Name=\"Link_1\" RefPartnerSideA=\"s1:Node\" RefPartnerSideB=\"c1:Node\" />"
            + "<SupportedRoleClass RefRoleClassPath=\"AutomationProjectConfigurationRoleClassLib/AutomationProject\" />"
            + "</InternalElement>"
            + "</InstanceHierarchy>"
            + "</CAEXFile>";

        private static Dictionary<string, object> InspectSample(string element = null, bool includeTree = false, int? maxDepth = null)
        {
            return CaxAmlDocument.Inspect(XDocument.Parse(SampleAml), element, includeTree, maxDepth);
        }

        private static object Prop(object o, string name) => o.GetType().GetProperty(name).GetValue(o, null);

        [TestMethod]
        public void SummaryListsWriterDevicesSubnetsAndTags()
        {
            var result = InspectSample();

            Assert.AreEqual("2.15", result["schemaVersion"]);
            Assert.AreEqual("21", Prop(result["writer"], "version"));
            Assert.AreEqual("AR APC", Prop(((object[])result["documentVersions"])[0], "id"));

            var devices = (object[])result["devices"];
            Assert.AreEqual(1, devices.Length);
            Assert.AreEqual("Project1/PLC_1", Prop(devices[0], "path"));
            Assert.AreEqual(3, Prop(devices[0], "deviceItemCount"));
            var heads = (object[])Prop(devices[0], "headItems");
            CollectionAssert.Contains(heads.Select(h => (string)Prop(h, "typeIdentifier")).ToArray(), "OrderNumber:6ES7 515-2FN03-0AB0/V4.1");

            var subnet = ((object[])result["subnets"]).Single();
            Assert.AreEqual("Ethernet", ((Dictionary<string, string>)Prop(subnet, "attributes"))["Type"]);

            var tagTable = ((object[])result["tagTables"]).Single();
            Assert.AreEqual(1, Prop(tagTable, "tagCount"));
            var tag = ((object[])Prop(tagTable, "tags")).Single();
            Assert.AreEqual("%I0.0", ((Dictionary<string, string>)Prop(tag, "attributes"))["LogicalAddress"]);

            Assert.AreEqual(1, result["internalLinkCount"]);
            Assert.AreEqual(3, ((Dictionary<string, int>)result["roleCounts"])["DeviceItem"]);
            Assert.AreEqual(1, ((Dictionary<string, int>)result["interfaceCounts"])["Channel"]);
            Assert.IsFalse(result.ContainsKey("tree"));
        }

        [TestMethod]
        public void ElementReturnsSubtreeWithAddressesAndInterfaces()
        {
            var result = InspectSample(element: "DI 16x24VDC_1");

            var node = ((object[])result["tree"]).Single();
            Assert.AreEqual("Project1/PLC_1/Rack_0/DI 16x24VDC_1", Prop(node, "path"));
            Assert.AreEqual("DeviceItem", Prop(node, "role"));
            var address = (Dictionary<string, string>)((object[])Prop(node, "addresses")).Single();
            Assert.AreEqual("16", address["Length"]);
            Assert.AreEqual("Input", address["IoType"]);
            Assert.IsFalse(((Dictionary<string, string>)Prop(node, "attributes")).ContainsKey("Address"));
            Assert.AreEqual("Channel", Prop(((object[])Prop(node, "interfaces")).Single(), "class"));
        }

        [TestMethod]
        public void MaxDepthCutsTheTree()
        {
            var result = InspectSample(includeTree: true, maxDepth: 1);

            var project = ((object[])result["tree"]).Single();
            var station = ((object[])Prop(project, "children")).First();
            Assert.AreEqual(1, Prop(station, "childCount"));
            Assert.IsNull(Prop(station, "children"));
            Assert.IsNotNull(Prop(project, "links"));
        }

        [TestMethod]
        public void UnknownElementIsNotFound()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(() => InspectSample(element: "Missing"));
            Assert.AreEqual(McpErrorCodes.NotFound, ex.Code);
        }

        [TestMethod]
        public void NonCaexDocumentIsRejected()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(() => CaxAmlDocument.Inspect(XDocument.Parse("<Document />"), null, false, null));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
        }

        [TestMethod]
        public void InspectReadsAFileFromDisk()
        {
            var path = Path.Combine(Path.GetTempPath(), "CaxAmlDocumentTests_" + Guid.NewGuid().ToString("N") + ".aml");
            File.WriteAllText(path, SampleAml);
            try
            {
                var result = (Dictionary<string, object>)CaxAmlDocument.Inspect(path, null, false, null);
                Assert.AreEqual(Path.GetFullPath(path), result["path"]);
                Assert.IsTrue((long)result["fileSize"] > 0);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void TiaCaxToolExposesExportImportInspect()
        {
            var tool = McpToolRegistry.Tools.Single(t => t.Name == "TiaCax");
            var ops = tool.Operations.ToDictionary(o => o.Operation);

            Assert.IsTrue(ops["export"].ReadOnly);
            Assert.IsTrue(ops["import"].Destructive);
            Assert.IsTrue(ops["inspect"].ReadOnly);
            CollectionAssert.AreEqual(new[] { "sourcePath" }, ops["import"].Required);
            StringAssert.Contains(ops["import"].Parameters.Single(p => p.Name == "importOption").Description, "RetainTiaDevice");
            StringAssert.Contains(CaxGuide(), "OverwriteTiaDevice");
        }

        [TestMethod]
        public void ProblemsAreWarningLeavesWithTheirObjectChain()
        {
            var flat = new List<CaxTransferMessage>
            {
                new CaxTransferMessage(0, "Warning", "Initializing the import process...") { IsLeaf = false },
                new CaxTransferMessage(1, "Warning", "The import file is being analyzed...") { IsLeaf = false },
                new CaxTransferMessage(2, "Warning", "The subnet PN/IE_1 of type Ethernet already exists."),
                new CaxTransferMessage(2, "Warning", "ET200SP_Pump is being imported.") { IsLeaf = false },
                new CaxTransferMessage(3, "Warning", "Rack_0 is being imported.") { IsLeaf = false },
                new CaxTransferMessage(4, "Information", "DI_1 is being imported."),
                new CaxTransferMessage(4, "Warning", "F-DI_1 is being imported.") { IsLeaf = false },
                new CaxTransferMessage(5, "Warning", "The attribute value is write-protected."),
                new CaxTransferMessage(1, "Error", "device HMI_Pump is being skipped. The required attribute TypeIdentifier is invalid or missing.")
            };

            var problems = CaxTransferMessage.Problems(flat, 10);

            Assert.AreEqual(3, problems.Length);
            Assert.IsNull(Prop(problems[0], "context"));
            Assert.AreEqual("ET200SP_Pump/Rack_0/F-DI_1", Prop(problems[1], "context"));
            Assert.AreEqual("Error", Prop(problems[2], "state"));
            Assert.AreEqual(1, CaxTransferMessage.Problems(flat, 1).Length);
        }

        [TestMethod]
        public void ObjectNameReadsProgressMessages()
        {
            Assert.AreEqual("PN/IE_1", CaxTransferMessage.ObjectName("Subnet: PN/IE_1 is being exported."));
            Assert.AreEqual("Server module_1", CaxTransferMessage.ObjectName("Server module_1 is being imported."));
            Assert.IsNull(CaxTransferMessage.ObjectName("The import file is being analyzed..."));
        }

        private static string CaxGuide() => McpServerInstructions.TryGetDocumentationMarkdown(McpServerInstructions.CaxResourceUri);
    }
}
