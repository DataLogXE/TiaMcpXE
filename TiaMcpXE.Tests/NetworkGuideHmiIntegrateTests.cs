// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The network guide must document integrated HMI–PLC linking as the default workflow.
    /// </summary>
    [TestClass]
    public sealed class NetworkGuideHmiIntegrateTests
    {
        private static readonly string Guide = McpServerInstructions.NetworkGuideMarkdown;

        [TestMethod]
        public void GuideDocumentsIntegrateAsDefaultForInProjectPlc()
        {
            StringAssert.Contains(Guide, "TiaNetwork(hmiConnectionIntegrate)");
            StringAssert.Contains(Guide, "TiaHmiUnified(create, connection)");
            StringAssert.Contains(Guide, "Default:");
        }

        [TestMethod]
        public void GuideDocumentsInterfaceSelectionPolicy()
        {
            StringAssert.Contains(Guide, "Interface selection for integrate");
            StringAssert.Contains(Guide, "connectedSubnetName");
            StringAssert.Contains(Guide, "recommendedForIntegrate");
            StringAssert.Contains(Guide, "partnerAddress");
        }

        [TestMethod]
        public void GuideRequiresInterfaceDiscoverBeforeIntegrate()
        {
            var discoverPosition = Guide.IndexOf("TiaNetwork(interfacesDiscover)", StringComparison.Ordinal);
            var integratePosition = Guide.IndexOf("TiaNetwork(hmiConnectionIntegrate)", StringComparison.Ordinal);
            Assert.IsTrue(discoverPosition >= 0);
            Assert.IsTrue(integratePosition > discoverPosition);
            StringAssert.DoesNotMatch(Guide, new System.Text.RegularExpressions.Regex(
                "optional if auto-detect works",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        }

        [TestMethod]
        public void GuideDocumentsManagementDiscoverForComfortPanels()
        {
            StringAssert.Contains(Guide, "TiaNetwork(hmiConnectionManagementDiscover)");
            StringAssert.Contains(Guide, "Comfort panels");
        }

        [TestMethod]
        public void GuideOrdersIntegrateBeforeUnifiedGet()
        {
            var integratePosition = Guide.IndexOf("TiaNetwork(hmiConnectionIntegrate)", System.StringComparison.Ordinal);
            var getPosition = Guide.IndexOf("TiaHmiUnified(get, connection)", System.StringComparison.Ordinal);
            Assert.IsTrue(integratePosition >= 0);
            Assert.IsTrue(getPosition > integratePosition);
        }

        [TestMethod]
        public void GettingStartedDocumentsHmiPlcIntegrateWorkflow()
        {
            var guide = McpServerInstructions.GettingStartedGuideMarkdown;
            StringAssert.Contains(guide, "WinCC Unified HMI to in-project PLC");
            StringAssert.Contains(guide, "TiaNetwork(hmiConnectionIntegrate)");
            StringAssert.Contains(guide, "Do **not** use **TiaHmiUnified(create, connection)**");
        }

        [TestMethod]
        public void GuideDocumentsEt200SpDistributedIoPartnerRules()
        {
            StringAssert.Contains(Guide, "ET200SP / distributed I/O");
            StringAssert.Contains(Guide, "plcCpuPath");
            StringAssert.Contains(Guide, "station name");
        }

        [TestMethod]
        public void IntegratePromptIsRegistered()
        {
            var prompt = System.Linq.Enumerable.SingleOrDefault(
                McpPromptRegistry.Prompts,
                p => string.Equals(p.Name, "IntegrateHmiConnection", System.StringComparison.Ordinal));
            Assert.IsNotNull(prompt);
            StringAssert.Contains(prompt.Description.ToLowerInvariant(), "integrate");
        }
    }
}
