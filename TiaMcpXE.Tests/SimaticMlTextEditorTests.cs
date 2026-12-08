// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class SimaticMlTextEditorTests
    {
        private const string Xml =
            "<Document><SW.Blocks.FB ID=\"0\"><AttributeList><Interface><Sections xmlns=\"http://www.siemens.com/automation/Openness/SW/Interface/v5\">"
            + "<Section Name=\"Input\"><Member Name=\"cmd\" Datatype=\"Bool\"><Comment><MultiLanguageText Lang=\"de-DE\">Load recipe (de-DE)</MultiLanguageText>"
            + "<MultiLanguageText Lang=\"en-US\">Load recipe</MultiLanguageText></Comment></Member>"
            + "<Member Name=\"inherited\" Datatype=\"Bool\" Informative=\"true\"><Comment><MultiLanguageText Lang=\"en-US\">Recipe fixed</MultiLanguageText></Comment></Member>"
            + "</Section></Sections></Interface><Name>FB1</Name></AttributeList><ObjectList>"
            + "<MultilingualText CompositionName=\"Title\"><ObjectList><MultilingualTextItem><AttributeList><Culture>en-US</Culture><Text>Recipe FB</Text></AttributeList></MultilingualTextItem></ObjectList></MultilingualText>"
            + "<SW.Blocks.CompileUnit><AttributeList><NetworkSource><StructuredText xmlns=\"http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4\">"
            + "<Token Text=\"IF\" /><NewLine Num=\"2\" />"
            + "<LineComment><Text>Check recipes</Text></LineComment>"
            + "<Access Scope=\"LiteralConstant\"><Constant><ConstantValue>'Recipe'</ConstantValue></Constant></Access>"
            + "</StructuredText></NetworkSource></AttributeList><ObjectList>"
            + "<MultilingualText CompositionName=\"Title\"><ObjectList><MultilingualTextItem><AttributeList><Culture>en-US</Culture><Text>Number of recipes</Text></AttributeList></MultilingualTextItem></ObjectList></MultilingualText>"
            + "</ObjectList></SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FB></Document>";

        private static SimaticMlTextEdit Edit(string location, string before, string after, string culture = "en-US")
        {
            return new SimaticMlTextEdit { Object = "FB1", Location = location, Culture = culture, Before = before, After = after };
        }

        [TestMethod]
        public void ExplicitEditsAreAppliedAtTheirLocations()
        {
            var doc = XDocument.Parse(Xml);
            var results = SimaticMlTextEditor.Apply(
                doc,
                new[]
                {
                    Edit("block title", "Recipe FB", "Product FB"),
                    Edit("network 1 title", "Number of recipes", "Number of products"),
                    Edit("interface Input.cmd", "Load recipe", "Load product"),
                    Edit("network 1 line 3", "Check recipes", "Check products", null)
                },
                dryRun: false);

            CollectionAssert.AreEqual(new[] { "applied", "applied", "applied", "applied" }, results.Select(r => r.Status).ToArray());
            var text = doc.ToString();
            StringAssert.Contains(text, "Product FB");
            StringAssert.Contains(text, "Number of products");
            StringAssert.Contains(text, "Load product");
            StringAssert.Contains(text, "Check products");
            StringAssert.Contains(text, "Load recipe (de-DE)", "Other cultures are untouched.");
            StringAssert.Contains(text, "'Recipe'", "String constants are never touched.");
        }

        [TestMethod]
        public void DryRunChangesNothing()
        {
            var doc = XDocument.Parse(Xml);
            var results = SimaticMlTextEditor.Apply(doc, new[] { Edit("block title", "Recipe FB", "Product FB") }, dryRun: true);
            Assert.AreEqual("planned", results.Single().Status);
            StringAssert.Contains(doc.ToString(), "Recipe FB");
        }

        [TestMethod]
        public void StaleBeforeUnknownLocationAndProtectedTextsAreNotChanged()
        {
            var doc = XDocument.Parse(Xml);
            var results = SimaticMlTextEditor.Apply(
                doc,
                new[]
                {
                    Edit("block title", "Recipe block", "Product FB"),
                    Edit("network 7 title", "x", "y"),
                    Edit("interface Input.inherited", "Recipe fixed", "Product fixed"),
                    new SimaticMlTextEdit { Object = "FB1", Location = "network 1 line 3", Scope = "stringConstant", Before = "'Recipe'", After = "'Product'" }
                },
                dryRun: false);

            Assert.AreEqual("mismatch", results[0].Status);
            Assert.AreEqual("Recipe FB", results[0].Current);
            Assert.AreEqual("notFound", results[1].Status);
            Assert.AreEqual("notFound", results[2].Status, "Inherited comments are not addressable.");
            Assert.AreEqual("rejected", results[3].Status);
            StringAssert.Contains(doc.ToString(), "Recipe FB");
        }

        [TestMethod]
        public void CodeCommentWithLeadingBlankMatchesTrimmedSearchTextAndKeepsBlank()
        {
            var doc = XDocument.Parse(Xml.Replace("<Text>Check recipes</Text>", "<Text> Check recipes</Text>"));
            var results = SimaticMlTextEditor.Apply(doc, new[] { Edit("network 1 line 3", "Check recipes", "Check products", null) }, dryRun: false);
            Assert.AreEqual("applied", results.Single().Status);
            StringAssert.Contains(doc.ToString(), "<Text> Check products</Text>");
        }

        [TestMethod]
        public void CodeBlocksAreEditedBeforeDataBlocks()
        {
            var order = new[] { "GlobalDB", "FB", null, "InstanceDB", "OB", "FC" }
                .OrderBy(TiaOpennessPlcSoftwareOperations.EditOrder)
                .ToArray();
            CollectionAssert.AreEqual(new[] { "FB", "OB", "FC", "GlobalDB", "InstanceDB", null }, order);
        }

        [TestMethod]
        public void ScopeIsDerivedFromTextSearchLocations()
        {
            Assert.AreEqual("title", SimaticMlTextEditor.ScopeOf("block title"));
            Assert.AreEqual("networkComment", SimaticMlTextEditor.ScopeOf("network 2 comment"));
            Assert.AreEqual("interfaceComment", SimaticMlTextEditor.ScopeOf("interface Static.a.b"));
            Assert.AreEqual("codeComment", SimaticMlTextEditor.ScopeOf("network 21 line 12"));
            Assert.AreEqual("tagComment", SimaticMlTextEditor.ScopeOf("tag Start"));
        }

        [TestMethod]
        public void MultilingualTextHelperReadsAndWritesPlainText()
        {
            var en = new FakeItem("en-US", "Recipe");
            var mlt = new FakeMultilingualText(new FakeItem("de-DE", "Recipe (de-DE)"), en);
            Assert.AreEqual("Recipe", PlcMultilingualText.Read(mlt)["en-US"]);
            Assert.IsTrue(PlcMultilingualText.TrySet(mlt, "en-us", "Product", out var old));
            Assert.AreEqual("Recipe", old);
            Assert.AreEqual("Product", en.Text, "No HMI markup is added.");
            Assert.IsFalse(PlcMultilingualText.TrySet(mlt, "fr-FR", "x", out _));
        }

        public sealed class FakeLanguage
        {
            public FakeLanguage(string culture)
            {
                Culture = new CultureInfo(culture);
            }

            public CultureInfo Culture { get; }
        }

        public sealed class FakeItem
        {
            public FakeItem(string culture, string text)
            {
                Language = new FakeLanguage(culture);
                Text = text;
            }

            public FakeLanguage Language { get; }

            public string Text { get; set; }
        }

        public sealed class FakeMultilingualText
        {
            public FakeMultilingualText(params FakeItem[] items)
            {
                Items = items.ToList();
            }

            public List<FakeItem> Items { get; }
        }
    }
}
