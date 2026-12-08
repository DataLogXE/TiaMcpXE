// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedRuntimeSettingsGuideContentTests
    {
        private static readonly string Guide = McpServerInstructions.HmiUnifiedRuntimeSettingsGuideMarkdown;

        [TestMethod]
        public void RuntimeSettingsGuideDocumentsEnableForLoggingWorkflow()
        {
            StringAssert.Contains(Guide, "EnableForLogging");
            StringAssert.Contains(Guide, "TiaHmiUnified(list, languageAndFont)");
            StringAssert.Contains(Guide, "TiaHmiUnified(set, languageAndFont)");
        }

        [TestMethod]
        public void RuntimeSettingsGuideDocumentsOpcUaDeprecation()
        {
            StringAssert.Contains(Guide, "OperateAsOpcServer");
            StringAssert.Contains(Guide, "opcUa");
            StringAssert.Contains(Guide, "ActAsOPCServer");
        }

        [TestMethod]
        public void RuntimeSettingsGuideDocumentsUpssDeviceConstraint()
        {
            StringAssert.Contains(Guide, "WinCC Unified PC device version V20 or newer");
            StringAssert.Contains(Guide, "upss");
        }

        [TestMethod]
        public void RuntimeSettingsGuideWorkflowOrderListBeforeSet()
        {
            var listPos = Guide.IndexOf("TiaHmiUnified(list, languageAndFont)");
            var setPos = Guide.IndexOf("TiaHmiUnified(set, languageAndFont)");
            Assert.IsTrue(listPos >= 0);
            Assert.IsTrue(setPos > listPos);
        }

        [TestMethod]
        public void RuntimeSettingsGuideListsAllCatalogScopes()
        {
            foreach (var scope in HmiRuntimeSettingScopeCatalog.AllScopes)
            {
                StringAssert.Contains(Guide, scope);
            }
        }

        [TestMethod]
        public void HmiUnifiedGuideReferencesRuntimeSettingsResource()
        {
            StringAssert.Contains(
                McpServerInstructions.HmiUnifiedGuideMarkdown,
                McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri);
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "runtimeSetting");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "languageAndFont");
        }
    }
}
