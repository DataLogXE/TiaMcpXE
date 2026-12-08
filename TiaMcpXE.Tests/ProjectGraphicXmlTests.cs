// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class ProjectGraphicXmlTests
    {
        [TestMethod]
        public void ImportXmlReferencesTheImageAsDefaultImageStream()
        {
            var xml = ProjectGraphicXml.BuildXml("Pump & Valve", "graphic files\\DefaultImageStream.png");
            StringAssert.Contains(xml, "<Hmi.Globalization.MultiLingualGraphic ID=\"0\">");
            StringAssert.Contains(xml, "<DefaultImageStream external=\"path\">graphic files\\DefaultImageStream.png</DefaultImageStream>");
            StringAssert.Contains(xml, "<Name>Pump &amp; Valve</Name>");
        }

        [TestMethod]
        public void OnlyKnownImageExtensionsAreAccepted()
        {
            Assert.IsTrue(ProjectGraphicXml.IsSupportedImage(".PNG"));
            Assert.IsTrue(ProjectGraphicXml.IsSupportedImage(".svg"));
            Assert.IsFalse(ProjectGraphicXml.IsSupportedImage(".txt"));
        }
    }
}
