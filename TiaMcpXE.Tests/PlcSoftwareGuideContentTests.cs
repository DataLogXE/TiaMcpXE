// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Regression checks for PLC SimaticML guidance in <see cref="McpServerInstructions.PlcSoftwareGuideMarkdown"/>.
    /// </summary>
    [TestClass]
    public sealed class PlcSoftwareGuideContentTests
    {
        private static readonly string Guide = McpServerInstructions.PlcSoftwareGuideMarkdown;

        [TestMethod]
        public void PlcSoftwareGuideDocumentsFcCallWithGlobalVariableInstance()
        {
            StringAssert.Contains(Guide, "Instance Scope=\"GlobalVariable\"");
            StringAssert.Contains(Guide, "BlockType=\"FC\"");
            StringAssert.Contains(Guide, "silently removes");
        }

        [TestMethod]
        public void PlcSoftwareGuideDocumentsFcStaticRestriction()
        {
            StringAssert.Contains(Guide, "Section 'Static' is not valid for this block");
            StringAssert.Contains(Guide, "Static");
        }

        [TestMethod]
        public void PlcSoftwareGuideDocumentsSilentImportLossAndReExport()
        {
            StringAssert.Contains(Guide, "Silent import loss");
            StringAssert.Contains(Guide, "re-export");
        }

        [TestMethod]
        public void PlcSoftwareGuideDocumentsStructuredTextV4()
        {
            StringAssert.Contains(Guide, "StructuredText/v4");
        }

        [TestMethod]
        public void PlcSoftwareGuideDocumentsRetrofitWorkflowOrder()
        {
            var tagTablePos = Guide.IndexOf("export, tagTable");
            var blockPos = Guide.IndexOf("export, block)", tagTablePos);
            var mainPos = Guide.IndexOf("Main", blockPos);
            Assert.IsTrue(tagTablePos >= 0, "Retrofit section should mention tagTable export.");
            Assert.IsTrue(blockPos > tagTablePos, "FC block export should follow tagTable in retrofit workflow.");
            Assert.IsTrue(mainPos > blockPos, "Main OB step should follow FC block in retrofit workflow.");
        }
    }
}
