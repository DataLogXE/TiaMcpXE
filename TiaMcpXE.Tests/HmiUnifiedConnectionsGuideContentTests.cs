// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The connections guide is the long-form contract an LLM reads before calling objectKind connection,
    /// so the facts it must carry are pinned here.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedConnectionsGuideContentTests
    {
        private static readonly string Guide = McpServerInstructions.HmiUnifiedConnectionsGuideMarkdown;

        [TestMethod]
        public void GuideDocumentsEveryConnectionOperation()
        {
            var operations = McpToolRegistry.Tools
                .Single(t => string.Equals(t.Name, "TiaHmiUnified", StringComparison.Ordinal))
                .Operations
                .Where(o => string.Equals(o.ObjectKind, "connection", StringComparison.Ordinal))
                .Select(o => o.Operation)
                .ToArray();

            Assert.AreEqual(13, operations.Length, "expected the full connection surface (9 + partGet/partCreate/partSet/partDelete)");
            foreach (var operation in operations)
            {
                StringAssert.Contains(Guide, "TiaHmiUnified(" + operation + ", connection)");
            }
        }

        [TestMethod]
        public void GuideDocumentsEveryCatalogProperty()
        {
            foreach (var property in HmiConnectionPropertyCatalog.ReadProperties)
            {
                StringAssert.Contains(Guide, property);
                StringAssert.Contains(Guide, HmiConnectionPropertyCatalog.ToJsonField(property));
            }
        }

        [TestMethod]
        public void GuideMarksTopologyPropertiesReadOnly()
        {
            foreach (var property in HmiConnectionPropertyCatalog.ReadOnlyProperties)
            {
                StringAssert.Contains(Guide, "| " + property + " | ");
            }

            StringAssert.Contains(Guide, "**no**");
            StringAssert.Contains(Guide, "network topology");
        }

        [TestMethod]
        public void GuideTellsCallersToReadAnExistingAddressInsteadOfGuessing()
        {
            StringAssert.Contains(Guide, "InitialAddress");
            StringAssert.Contains(Guide, "do not guess");
            StringAssert.Contains(Guide, "TiaHmiUnified(get, connection)");
        }

        [TestMethod]
        public void GuideDocumentsIntegrateDefaultBeforeCreate()
        {
            StringAssert.Contains(Guide, "Before you create");
            StringAssert.Contains(Guide, "TiaNetwork(hmiConnectionIntegrate)");
            var beforeCreate = Guide.IndexOf("Before you create", StringComparison.Ordinal);
            var createOp = Guide.IndexOf("TiaHmiUnified(create, connection)", StringComparison.Ordinal);
            Assert.IsTrue(beforeCreate >= 0);
            Assert.IsTrue(createOp > beforeCreate);
        }

        [TestMethod]
        public void GuideOrdersValidateAfterIntegrateWorkflow()
        {
            var workflowStart = Guide.IndexOf("### End-to-end workflow (in-project PLC)", StringComparison.Ordinal);
            Assert.IsTrue(workflowStart >= 0);
            var workflow = Guide.Substring(workflowStart);

            var integratePosition = workflow.IndexOf("TiaNetwork(hmiConnectionIntegrate)", StringComparison.Ordinal);
            var validatePosition = workflow.IndexOf("TiaHmiUnified(validate, connection)", StringComparison.Ordinal);
            var setPosition = workflow.IndexOf("TiaHmiUnified(set, connection)", StringComparison.Ordinal);
            Assert.IsTrue(integratePosition >= 0);
            Assert.IsTrue(validatePosition > integratePosition);
            Assert.IsTrue(setPosition > validatePosition);
            StringAssert.Contains(workflow, "partnerAddress");
        }

        [TestMethod]
        public void GuideRequiresCrossReferenceCheckBeforeDelete()
        {
            StringAssert.Contains(Guide, "TiaHmiUnified(crossReferenceList, connection)");
            StringAssert.Contains(Guide, "serviceAvailable");
            var crossReferencePosition = Guide.IndexOf(
                "### crossReferenceList before delete", StringComparison.Ordinal);
            Assert.IsTrue(crossReferencePosition >= 0, "guide needs a dedicated pre-delete section");
        }

        [TestMethod]
        public void GuideDocumentsTagBindingRoundTrip()
        {
            StringAssert.Contains(Guide, "TiaHmiUnified(set, tag)");
            StringAssert.Contains(Guide, "TiaHmiUnified(get, tag)");
            StringAssert.Contains(Guide, "attribute** Connection");
        }

        [TestMethod]
        public void GuideDocumentsObjectKindIsMandatoryEvenForUniqueOperations()
        {
            StringAssert.Contains(Guide, "objectKind");
            StringAssert.Contains(Guide, "validate** and **crossReferenceList");
        }

        [TestMethod]
        public void GuideDocumentsExportImportAvailabilityCaveat()
        {
            StringAssert.Contains(Guide, "notSupportedByOpenness");
            StringAssert.Contains(Guide, "targetPath");
            StringAssert.Contains(Guide, "sourcePath");
            StringAssert.Contains(Guide, "exportDir");
        }

        [TestMethod]
        public void GuideDocumentsLicenseAndClassicHmiBoundary()
        {
            StringAssert.Contains(Guide, "LicenseNotFoundException");
            StringAssert.Contains(Guide, "HmiTarget");
            StringAssert.Contains(Guide, "HmiSoftware");
        }

        [TestMethod]
        public void GuideDistinguishesItselfFromTheSessionConnectionResource()
        {
            StringAssert.Contains(Guide, McpServerInstructions.ConnectionResourceUri);
            StringAssert.Contains(Guide, "### Do not confuse with");
        }

        [TestMethod]
        public void GuideDocumentsRenameConsequence()
        {
            StringAssert.Contains(Guide, "Rename allowed");
            StringAssert.Contains(Guide, "returns the new name");
        }

        [TestMethod]
        public void ConnectionPromptsAreRegistered()
        {
            foreach (var name in new[]
            {
                "ConfigureHmiConnection",
                "IntegrateHmiConnection",
                "ExportHmiConnection",
                "ReadHmiUnifiedConnectionsGuide"
            })
            {
                var prompt = McpPromptRegistry.Prompts.SingleOrDefault(
                    p => string.Equals(p.Name, name, StringComparison.Ordinal));
                Assert.IsNotNull(prompt, "prompt not registered: " + name);
                StringAssert.Contains(prompt.Description, "connection");
            }
        }

        [TestMethod]
        public void ConfigureConnectionPromptPrefersIntegrateWhenPlcDeviceGiven()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "Project_1",
                ["device"] = "HMI_1",
                ["name"] = "Connection_1",
                ["plcDevice"] = "PLC_1"
            };
            Assert.IsTrue(McpPromptRegistry.TryRenderPrompt("ConfigureHmiConnection", args, out var rendered, out _));

            var integratePosition = rendered.IndexOf("TiaNetwork(hmiConnectionIntegrate)", StringComparison.Ordinal);
            var createPosition = rendered.IndexOf("TiaHmiUnified(create, connection)", StringComparison.Ordinal);
            var validatePosition = rendered.IndexOf("TiaHmiUnified(validate, connection)", StringComparison.Ordinal);
            Assert.IsTrue(integratePosition > 0);
            Assert.IsTrue(createPosition < 0, "integrate path must not mention create");
            Assert.IsTrue(validatePosition > integratePosition);
        }

        [TestMethod]
        public void ConfigureConnectionPromptUsesCreateShellWhenNoPlcDevice()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "Project_1",
                ["device"] = "HMI_1",
                ["name"] = "Connection_1"
            };
            Assert.IsTrue(McpPromptRegistry.TryRenderPrompt("ConfigureHmiConnection", args, out var rendered, out _));

            var createPosition = rendered.IndexOf("TiaHmiUnified(create, connection)", StringComparison.Ordinal);
            var setPosition = rendered.IndexOf("TiaHmiUnified(set, connection)", StringComparison.Ordinal);
            var validatePosition = rendered.IndexOf("TiaHmiUnified(validate, connection)", StringComparison.Ordinal);
            Assert.IsTrue(createPosition > 0);
            Assert.IsTrue(setPosition > createPosition);
            Assert.IsTrue(validatePosition > setPosition);
        }

        [TestMethod]
        public void ExportConnectionPromptOffersTheCloneFallback()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "Project_1",
                ["device"] = "HMI_1",
                ["name"] = "Connection_1",
                ["targetPath"] = @"C:\\temp\\connection.xml"
            };
            Assert.IsTrue(McpPromptRegistry.TryRenderPrompt("ExportHmiConnection", args, out var rendered, out _));

            StringAssert.Contains(rendered, "notSupportedByOpenness");
            StringAssert.Contains(rendered, "TiaHmiUnified(get, connection)");
            StringAssert.Contains(rendered, "not exportDir");
        }

        [TestMethod]
        public void HmiUnifiedGuideDocumentsIntegrateBeforeCreateInConnectionsSection()
        {
            var guide = McpServerInstructions.HmiUnifiedGuideMarkdown;
            var connectionsPos = guide.IndexOf("### Connections", StringComparison.Ordinal);
            Assert.IsTrue(connectionsPos >= 0);
            var integratePos = guide.IndexOf("TiaNetwork(hmiConnectionIntegrate)", connectionsPos, StringComparison.Ordinal);
            var createPos = guide.IndexOf("TiaHmiUnified(create, connection)", connectionsPos, StringComparison.Ordinal);
            Assert.IsTrue(integratePos > connectionsPos);
            Assert.IsTrue(createPos > integratePos);
            StringAssert.Contains(guide, "do not");
        }

        [TestMethod]
        public void IntegratePromptWarnsAgainstCreateFallback()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = "Project_1",
                ["hmiDevice"] = "HMI_1",
                ["plcDevice"] = "PLC_1",
                ["connectionName"] = "Connection_1"
            };
            Assert.IsTrue(McpPromptRegistry.TryRenderPrompt("IntegrateHmiConnection", args, out var rendered, out _));
            StringAssert.Contains(rendered.ToLowerInvariant(), "do not fall back to create");
        }

        [TestMethod]
        public void HmiUnifiedGuideReferencesConnectionsResource()
        {
            StringAssert.Contains(
                McpServerInstructions.HmiUnifiedGuideMarkdown,
                McpServerInstructions.HmiUnifiedConnectionsResourceUri);
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "**connection**");
        }
    }
}
