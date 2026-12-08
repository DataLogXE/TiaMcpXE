// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedXmlFormatTests
    {
        [TestMethod]
        public void EscapeXmlText_EscapesSpecialCharacters()
        {
            Assert.AreEqual("a&amp;b&lt;c&gt;", HmiUnifiedXmlFormat.EscapeXmlText("a&b<c>"));
        }

        [TestMethod]
        public void CreateDocumentRoot_SetsSchemaVersion()
        {
            var root = HmiUnifiedXmlFormat.CreateDocumentRoot(HmiUnifiedXmlFormat.TagTableRootName);
            Assert.AreEqual(HmiUnifiedXmlFormat.TagTableRootName, root.Name.LocalName);
            Assert.AreEqual("1", root.Attribute(HmiUnifiedXmlFormat.SchemaVersionAttribute)?.Value);
        }

        [TestMethod]
        public void ValidateSchemaVersion_RejectsMissingAttribute()
        {
            var root = new XElement(HmiUnifiedXmlFormat.ScreenRootName);
            Assert.ThrowsException<InvalidOperationException>(() => HmiUnifiedXmlFormat.ValidateSchemaVersion(root));
        }

        [TestMethod]
        public void ValidateSchemaVersion_RejectsFutureVersion()
        {
            var root = new XElement(
                HmiUnifiedXmlFormat.ScreenRootName,
                new XAttribute(HmiUnifiedXmlFormat.SchemaVersionAttribute, "99"));
            Assert.ThrowsException<InvalidOperationException>(() => HmiUnifiedXmlFormat.ValidateSchemaVersion(root));
        }

        [TestMethod]
        public void SetScalarElement_And_GetElementText_PreserveHmiHtmlBody()
        {
            var parent = new XElement("Text");
            HmiUnifiedXmlFormat.SetScalarElement(parent, "Text", "<body><p>Valve control</p></body>");
            var item = parent.Element("Text");
            Assert.IsNotNull(item);
            Assert.AreEqual("<body><p>Valve control</p></body>", HmiUnifiedXmlFormat.GetElementText(item));
        }

        [TestMethod]
        public void GetElementText_DecodesLegacyDoubleEscapedHtml()
        {
            var item = new XElement("Text", "&amp;lt;body&amp;gt;&amp;lt;p&amp;gt;Offen&amp;lt;/p&amp;gt;&amp;lt;/body&amp;gt;");
            Assert.AreEqual("<body><p>Offen</p></body>", HmiUnifiedXmlFormat.GetElementText(item));
        }

        [TestMethod]
        public void TryParseOpennessColorString_ParsesBracketForm()
        {
            Assert.IsTrue(HmiUnifiedXmlFormat.TryParseOpennessColorString(
                "Color [A=255, R=128, G=128, B=128]",
                out var a,
                out var r,
                out var g,
                out var b));
            Assert.AreEqual(255, a);
            Assert.AreEqual(128, r);
            Assert.AreEqual(128, g);
            Assert.AreEqual(128, b);
        }

        [TestMethod]
        public void NormalizeColorToHex_ConvertsOpennessColorString()
        {
            Assert.AreEqual("0xFF808080", HmiUnifiedXmlFormat.NormalizeColorToHex("Color [A=255, R=128, G=128, B=128]"));
        }

        [TestMethod]
        public void ColorToHex_And_ParseColorHex_RoundTrip()
        {
            var color = new Color(255, 10, 20, 30);
            var hex = HmiUnifiedXmlFormat.ColorToHex(color);
            Assert.AreEqual("0xFF0A141E", hex);

            var parsed = (Color)HmiUnifiedXmlFormat.ParseColorHex(hex, typeof(Color));
            Assert.AreEqual(hex, HmiUnifiedXmlFormat.ColorToHex(parsed));
        }

        private sealed class Color
        {
            public Color(byte a, byte r, byte g, byte b)
            {
                A = a;
                R = r;
                G = g;
                B = b;
            }

            public byte A { get; }
            public byte R { get; }
            public byte G { get; }
            public byte B { get; }
        }
    }
}
