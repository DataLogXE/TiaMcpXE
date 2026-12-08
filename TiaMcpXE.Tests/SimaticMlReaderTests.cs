// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>SimaticML reader and renderers on small synthetic V21 exports.</summary>
    [TestClass]
    public sealed class SimaticMlReaderTests
    {
        private const string Interface = "http://www.siemens.com/automation/Openness/SW/Interface/v5";
        private const string FlgNet = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v5";
        private const string Scl = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4";

        private static string Text(string composition, string text)
        {
            return "<MultilingualText CompositionName=\"" + composition + "\"><ObjectList><MultilingualTextItem CompositionName=\"Items\">"
                + "<AttributeList><Culture>en-US</Culture><Text>" + text + "</Text></AttributeList></MultilingualTextItem></ObjectList></MultilingualText>";
        }

        private static string Network(string source, string language, string title, string comment = "")
        {
            return "<SW.Blocks.CompileUnit CompositionName=\"CompileUnits\"><AttributeList><NetworkSource>" + source
                + "</NetworkSource><ProgrammingLanguage>" + language + "</ProgrammingLanguage></AttributeList><ObjectList>"
                + Text("Comment", comment) + Text("Title", title) + "</ObjectList></SW.Blocks.CompileUnit>";
        }

        private static string Local(string uid, params string[] components)
        {
            return "<Access Scope=\"LocalVariable\" UId=\"" + uid + "\"><Symbol>"
                + string.Concat(components.Select(c => "<Component Name=\"" + c + "\" />")) + "</Symbol></Access>";
        }

        private static string LadNetwork()
        {
            return "<FlgNet xmlns=\"" + FlgNet + "\"><Parts>"
                + Local("21", "a") + Local("22", "b") + Local("23", "q")
                + "<Part Name=\"Contact\" UId=\"30\" />"
                + "<Part Name=\"Contact\" UId=\"31\"><Negated Name=\"operand\" /></Part>"
                + "<Part Name=\"Coil\" UId=\"32\" />"
                + Local("24", "cmd") + Local("25", "edge") + Local("26", "x")
                + "<Part Name=\"PContact\" UId=\"33\" />"
                + "<Part Name=\"SCoil\" UId=\"34\" />"
                + "<Access Scope=\"LiteralConstant\" UId=\"27\"><Constant><ConstantValue>0</ConstantValue></Constant></Access>"
                + Local("28", "y")
                + "<Part Name=\"Move\" UId=\"35\"><TemplateValue Name=\"Card\" Type=\"Cardinality\">1</TemplateValue></Part>"
                + "<Call UId=\"36\"><CallInfo Name=\"Worker\" BlockType=\"FB\"><Instance Scope=\"GlobalVariable\" UId=\"29\"><Component Name=\"Worker_DB\" /></Instance>"
                + "<Parameter Name=\"start\" Section=\"Input\" Type=\"Bool\" /></CallInfo></Call>"
                + "</Parts><Wires>"
                + "<Wire><Powerrail /><NameCon UId=\"30\" Name=\"in\" /><NameCon UId=\"33\" Name=\"pre\" /></Wire>"
                + "<Wire><IdentCon UId=\"21\" /><NameCon UId=\"30\" Name=\"operand\" /></Wire>"
                + "<Wire><NameCon UId=\"30\" Name=\"out\" /><NameCon UId=\"31\" Name=\"in\" /></Wire>"
                + "<Wire><IdentCon UId=\"22\" /><NameCon UId=\"31\" Name=\"operand\" /></Wire>"
                + "<Wire><NameCon UId=\"31\" Name=\"out\" /><NameCon UId=\"32\" Name=\"in\" /></Wire>"
                + "<Wire><IdentCon UId=\"23\" /><NameCon UId=\"32\" Name=\"operand\" /></Wire>"
                + "<Wire><IdentCon UId=\"24\" /><NameCon UId=\"33\" Name=\"operand\" /></Wire>"
                + "<Wire><IdentCon UId=\"25\" /><NameCon UId=\"33\" Name=\"bit\" /></Wire>"
                + "<Wire><NameCon UId=\"33\" Name=\"out\" /><NameCon UId=\"34\" Name=\"in\" /><NameCon UId=\"35\" Name=\"en\" /></Wire>"
                + "<Wire><IdentCon UId=\"26\" /><NameCon UId=\"34\" Name=\"operand\" /></Wire>"
                + "<Wire><IdentCon UId=\"27\" /><NameCon UId=\"35\" Name=\"in\" /></Wire>"
                + "<Wire><NameCon UId=\"35\" Name=\"out1\" /><IdentCon UId=\"28\" /></Wire>"
                + "<Wire><NameCon UId=\"35\" Name=\"eno\" /><NameCon UId=\"36\" Name=\"en\" /></Wire>"
                + "<Wire><IdentCon UId=\"21\" /><NameCon UId=\"36\" Name=\"start\" /></Wire>"
                + "</Wires></FlgNet>";
        }

        private static string SclNetwork()
        {
            return "<StructuredText xmlns=\"" + Scl + "\">"
                + "<LineComment><Text> Check recipe</Text></LineComment><NewLine Num=\"1\" />"
                + "<Token Text=\"IF\" /><Blank Num=\"1\" />"
                + "<Access Scope=\"GlobalVariable\"><Symbol><Component Name=\"Data_DB\" /><Token Text=\".\" /><Component Name=\"run\" /></Symbol></Access>"
                + "<Blank Num=\"1\" /><Token Text=\"THEN\" /><NewLine Num=\"1\" /><Blank Num=\"4\" />"
                + "<Access Scope=\"LocalVariable\"><Symbol><Component Name=\"name\" /></Symbol></Access>"
                + "<Blank Num=\"1\" /><Token Text=\":=\" /><Blank Num=\"1\" />"
                + "<Access Scope=\"LiteralConstant\"><Constant><ConstantValue>'Recipe A'</ConstantValue></Constant></Access>"
                + "<Token Text=\";\" /><NewLine Num=\"1\" /><Blank Num=\"4\" />"
                + "<Access Scope=\"LocalVariable\"><Symbol><Component Name=\"mode\" /></Symbol></Access>"
                + "<Blank Num=\"1\" /><Token Text=\":=\" /><Blank Num=\"1\" />"
                + "<Access Scope=\"LocalConstant\"><Constant Name=\"MODE_AUTO\" /></Access><Token Text=\";\" />"
                + "<NewLine Num=\"1\" /><Token Text=\"END_IF\" /><Token Text=\";\" />"
                + "</StructuredText>";
        }

        private static string BlockXml()
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?><Document><Engineering version=\"V21\" />"
                + "<SW.Blocks.FB ID=\"0\"><AttributeList>"
                + "<Interface><Sections xmlns=\"" + Interface + "\">"
                + "<Section Name=\"Input\"><Member Name=\"start\" Datatype=\"Bool\"><Comment><MultiLanguageText Lang=\"en-US\">Start recipe</MultiLanguageText></Comment></Member></Section>"
                + "<Section Name=\"Static\"><Member Name=\"cfg\" Datatype=\"Struct\">"
                + "<Member Name=\"limit\" Datatype=\"Int\"><Comment><MultiLanguageText Lang=\"en-US\">Recipe limit</MultiLanguageText></Comment><StartValue>5</StartValue></Member>"
                + "</Member>"
                + "<Member Name=\"btn\" Datatype=\"&quot;typeButton&quot;\"><Sections><Section Name=\"None\"><Member Name=\"pressed\" Datatype=\"Bool\"><StartValue>FALSE</StartValue></Member></Section></Sections></Member>"
                + "<Member Name=\"values\" Datatype=\"Array[1..3] of Int\"><Subelement Path=\"1\"><StartValue>7</StartValue></Subelement><Subelement Path=\"2\"><StartValue>8</StartValue></Subelement></Member>"
                + "</Section></Sections></Interface>"
                + "<MemoryLayout>Optimized</MemoryLayout><Name>Recipe_FB</Name><Namespace /><Number>12</Number><ProgrammingLanguage>LAD</ProgrammingLanguage>"
                + "</AttributeList><ObjectList>" + Text("Comment", "Recipe control") + Text("Title", "Recipe FB")
                + Network(LadNetwork(), "LAD", "Logik")
                + Network(SclNetwork(), "SCL", "SCL Teil", "Limit check")
                + "</ObjectList></SW.Blocks.FB></Document>";
        }

        [TestMethod]
        public void BlockHeaderTextsAndInterfaceAreRead()
        {
            var doc = SimaticMlDocumentReader.Read(BlockXml());
            Assert.AreEqual("block", doc.Kind);
            var block = doc.Block;
            Assert.AreEqual("FB", block.BlockType);
            Assert.AreEqual("Recipe_FB", block.Name);
            Assert.AreEqual(12, block.Number);
            Assert.IsNull(block.Namespace);
            Assert.AreEqual("Recipe FB", block.Title["en-US"]);
            Assert.AreEqual("Recipe control", block.Comment["en-US"]);

            var stat = block.Interface.Single(s => s.Name == "Static");
            var cfg = stat.Members.Single(m => m.Name == "cfg");
            Assert.AreEqual("Recipe limit", cfg.Members.Single().Comment["en-US"], "Struct members are direct children.");
            Assert.AreEqual("FALSE", stat.Members.Single(m => m.Name == "btn").Members.Single().StartValue, "UDT members come in Sections.");
            var values = stat.Members.Single(m => m.Name == "values");
            Assert.AreEqual(2, values.SubelementCount);
            Assert.AreEqual("7", values.Subelements[0].Value);
        }

        [TestMethod]
        public void LadNetworkIsRenderedAsOperandStatements()
        {
            var network = SimaticMlDocumentReader.Read(BlockXml()).Block.Networks[0];
            Assert.AreEqual("flgnet", network.SourceKind);
            CollectionAssert.AreEqual(
                new[]
                {
                    "#q := #a AND NOT #b",
                    "S #x IF P_TRIG(#cmd)",
                    "Move(in: 0, out1 → #y) IF P_TRIG(#cmd)",
                    "CALL \"Worker\"[\"Worker_DB\"](start: #a) IF P_TRIG(#cmd)"
                },
                network.Statements,
                string.Join(" || ", network.Statements));
            Assert.AreEqual(0, network.Warnings.Count);
        }

        [TestMethod]
        public void SclNetworkIsRebuiltWithCommentsAndStrings()
        {
            var network = SimaticMlDocumentReader.Read(BlockXml()).Block.Networks[1];
            Assert.AreEqual("scl", network.SourceKind);
            Assert.AreEqual(
                "// Check recipe\nIF \"Data_DB\".run THEN\n    #name := 'Recipe A';\n    #mode := #MODE_AUTO;\nEND_IF;",
                network.Scl);
            Assert.AreEqual(1, network.CodeComments.Single().Line);
            Assert.AreEqual("Check recipe", network.CodeComments.Single().Text);
            Assert.AreEqual(3, network.StringConstants.Single().Line);
            Assert.AreEqual("'Recipe A'", network.StringConstants.Single().Text);
        }

        [TestMethod]
        public void TextIndexCoversAllScopes()
        {
            var occurrences = SimaticMlTextIndex.Enumerate(SimaticMlDocumentReader.Read(BlockXml()))
                .Where(o => o.Text.IndexOf("Recipe", System.StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            CollectionAssert.AreEquivalent(
                new[] { "title", "comment", "interfaceComment", "interfaceComment", "codeComment", "stringConstant" },
                occurrences.Select(o => o.Scope).ToArray());
            Assert.AreEqual("interface Static.cfg.limit", occurrences.First(o => o.Member == "cfg.limit").Location);
            Assert.AreEqual(2, occurrences.Single(o => o.Scope == "codeComment").Network);
        }

        [TestMethod]
        public void ProjectionHonorsDetailAndCulture()
        {
            var doc = SimaticMlDocumentReader.Read(BlockXml());
            var summary = SimaticMlProjection.Project(doc, new SimaticMlProjection.Options { Detail = "summary" });
            Assert.IsTrue(summary.ContainsKey("interfaceCounts"));
            Assert.IsFalse(summary.ContainsKey("interface"));
            var networks = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)summary["networks"];
            Assert.IsFalse(networks[0].ContainsKey("statements"));
            Assert.AreEqual("Limit check", ((System.Collections.Generic.Dictionary<string, string>)networks[1]["comment"])["en-US"], "summary carries network comments.");

            var full = SimaticMlProjection.Project(doc, new SimaticMlProjection.Options { Detail = "full", Network = 2, Culture = "de-DE" });
            Assert.IsFalse(full.ContainsKey("title"), "No de-DE texts in the fixture.");
            Assert.AreEqual(1, ((System.Collections.IList)full["networks"]).Count);
            Assert.ThrowsException<System.ArgumentException>(() => SimaticMlProjection.NormalizeDetail("everything"));
        }

        private static string JumpNetwork()
        {
            return "<FlgNet xmlns=\"" + FlgNet + "\"><Labels><LabelDeclaration UId=\"20\"><Label Name=\"SKIP\" /></LabelDeclaration></Labels><Parts>"
                + "<Access Scope=\"GlobalVariable\" UId=\"21\"><Symbol><Component Name=\"GB\" /><Component Name=\"M7\" /></Symbol></Access>"
                + "<Access Scope=\"Label\" UId=\"22\"><Label Name=\"SKIP\" /></Access>"
                + "<Access Scope=\"LiteralConstant\" UId=\"23\"><Constant><ConstantType>Bool</ConstantType><ConstantValue>false</ConstantValue></Constant></Access>"
                + "<Part Name=\"Contact\" UId=\"30\" /><Part Name=\"Jump\" UId=\"31\" />"
                + "<Part Name=\"Contact\" UId=\"32\" /><Part Name=\"Return\" UId=\"33\" />"
                + "<Part Name=\"TON\" Version=\"1.0\" UId=\"34\"><Instance Scope=\"LocalVariable\" UId=\"35\"><Component Name=\"instDelay\" /></Instance></Part>"
                + Local("24", "go") + Local("25", "done")
                + "<Part Name=\"Coil\" UId=\"36\" />"
                + "</Parts><Wires>"
                + "<Wire><Powerrail /><NameCon UId=\"30\" Name=\"in\" /><NameCon UId=\"32\" Name=\"in\" /></Wire>"
                + "<Wire><IdentCon UId=\"21\" /><NameCon UId=\"30\" Name=\"operand\" /></Wire>"
                + "<Wire><NameCon UId=\"30\" Name=\"out\" /><NameCon UId=\"31\" Name=\"in\" /></Wire>"
                + "<Wire><IdentCon UId=\"22\" /><NameCon UId=\"31\" Name=\"label\" /></Wire>"
                + "<Wire><IdentCon UId=\"23\" /><NameCon UId=\"32\" Name=\"operand\" /></Wire>"
                + "<Wire><NameCon UId=\"32\" Name=\"out\" /><NameCon UId=\"33\" Name=\"in\" /></Wire>"
                + "<Wire><IdentCon UId=\"24\" /><NameCon UId=\"34\" Name=\"IN\" /></Wire>"
                + "<Wire><NameCon UId=\"34\" Name=\"Q\" /><NameCon UId=\"36\" Name=\"in\" /></Wire>"
                + "<Wire><IdentCon UId=\"25\" /><NameCon UId=\"36\" Name=\"operand\" /></Wire>"
                + "</Wires></FlgNet>";
        }

        private static SimaticMlDocument JumpBlock()
        {
            return SimaticMlDocumentReader.Read(
                "<Document><SW.Blocks.FC ID=\"0\"><AttributeList><Name>Jumps</Name><ProgrammingLanguage>LAD</ProgrammingLanguage></AttributeList><ObjectList>"
                + Network(JumpNetwork(), "LAD", "Jump")
                + Network("<FlgNet xmlns=\"" + FlgNet + "\"><Parts /><Wires /></FlgNet>", "LAD", string.Empty)
                + "</ObjectList></SW.Blocks.FC></Document>");
        }

        [TestMethod]
        public void LadJumpsLabelsReturnsAndInstancesAreExplicit()
        {
            var block = JumpBlock().Block;
            var network = block.Networks[0];
            CollectionAssert.AreEqual(
                new[]
                {
                    "LABEL SKIP",
                    "JMP SKIP IF \"GB\".M7",
                    "RETURN IF false",
                    "TON[#instDelay](IN: #go)",
                    "#done := #instDelay.Q"
                },
                network.Statements,
                string.Join(" || ", network.Statements));
            Assert.IsTrue(network.Warnings.Any(w => w.Contains("Statement 3 never executes")), string.Join(" | ", network.Warnings));
            Assert.IsFalse(network.IsEmpty);
            Assert.IsTrue(block.Networks[1].IsEmpty);

            var projected = (System.Collections.Generic.List<System.Collections.Generic.Dictionary<string, object>>)SimaticMlProjection
                .Project(JumpBlock(), new SimaticMlProjection.Options { Detail = "summary" })["networks"];
            Assert.IsFalse(projected[0].ContainsKey("empty"));
            Assert.AreEqual(true, projected[1]["empty"]);
        }

        [TestMethod]
        public void LadOperandUsesAreClassified()
        {
            var uses = SimaticMlDocumentReader.Read(BlockXml()).Block.Networks[0].Uses
                .Select(u => u.Operand + "=" + u.Access + "@" + u.Statement)
                .ToList();
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    "#a=read@0", "#b=read@0", "#q=write@0", "#cmd=read@1", "#edge=write@1", "#x=write@1", "#y=write@2",
                    "#a=read@3", "\"Worker\"=call@3", "\"Worker_DB\"=call@3"
                },
                uses,
                string.Join(" | ", uses));

            var jumpUses = JumpBlock().Block.Networks[0].Uses.Select(u => u.Operand + "=" + u.Access).ToList();
            CollectionAssert.Contains(jumpUses, "#instDelay=call");
            Assert.IsFalse(jumpUses.Any(u => u.StartsWith("SKIP", System.StringComparison.Ordinal) || u.StartsWith("false", System.StringComparison.Ordinal)),
                "Labels and literals are no operands: " + string.Join(" | ", jumpUses));
        }

        [TestMethod]
        public void SclOperandUsesAreClassifiedWithLines()
        {
            var network = SimaticMlDocumentReader.Read(BlockXml()).Block.Networks[1];
            var uses = network.Uses.Select(u => u.Operand + "=" + u.Access + "@" + u.Line).ToList();
            CollectionAssert.AreEquivalent(
                new[] { "\"Data_DB\".run=read@2", "#name=write@3", "#mode=write@4", "#MODE_AUTO=read@4" },
                uses,
                string.Join(" | ", uses));

            var occurrence = SimaticMlCodeIndex.Enumerate(SimaticMlDocumentReader.Read(BlockXml())).Single(o => o.Operand == "#name");
            Assert.AreEqual("#name := 'Recipe A';", occurrence.Code);
            Assert.AreEqual(2, occurrence.Network);
        }

        [TestMethod]
        public void SclCallArgumentsAndOutputsAreClassified()
        {
            var scl = "<StructuredText xmlns=\"" + Scl + "\">"
                + "<Access Scope=\"Call\"><CallInfo BlockType=\"FC\"><Instance Scope=\"GlobalVariable\"><Component Name=\"Worker_FC\" /></Instance>"
                + "<Token Text=\"(\" /><Parameter Name=\"io\"><Token Text=\":=\" />"
                + "<Access Scope=\"GlobalVariable\"><Symbol><Component Name=\"Data_DB\" /><Token Text=\".\" /><Component Name=\"values\">"
                + "<Token Text=\"[\" /><Access Scope=\"LocalVariable\"><Symbol><Component Name=\"i\" /></Symbol></Access><Token Text=\"]\" /></Component></Symbol></Access>"
                + "</Parameter><Token Text=\",\" /><Parameter Name=\"q\"><Token Text=\"=&gt;\" />"
                + "<Access Scope=\"LocalVariable\"><Symbol><Component Name=\"result\" /></Symbol></Access></Parameter>"
                + "<Token Text=\")\" /></CallInfo></Access><Token Text=\";\" />"
                + "</StructuredText>";
            var doc = SimaticMlDocumentReader.Read(
                "<Document><SW.Blocks.FC ID=\"0\"><AttributeList><Name>Caller</Name></AttributeList><ObjectList>"
                + Network(scl, "SCL", "Aufruf") + "</ObjectList></SW.Blocks.FC></Document>");
            var uses = doc.Block.Networks[0].Uses.Select(u => u.Operand + "=" + u.Access).ToList();
            CollectionAssert.AreEquivalent(
                new[] { "\"Worker_FC\"=call", "\"Data_DB\".values[#i]=arg", "#i=read", "#result=write" },
                uses,
                string.Join(" | ", uses));
        }

        [TestMethod]
        public void OperandMatchingFollowsMemberBoundaries()
        {
            Assert.IsTrue(SimaticMlCodeIndex.MatchesOperand("\"Data_DB\".cfg.limit", "\"Data_DB\".cfg"));
            Assert.IsTrue(SimaticMlCodeIndex.MatchesOperand("\"Data_DB\".cfg[#i].x", "Data_DB.CFG"));
            Assert.IsTrue(SimaticMlCodeIndex.MatchesOperand("\"MAX\"", "MAX"));
            Assert.IsFalse(SimaticMlCodeIndex.MatchesOperand("\"Data_DB\".cfgOld", "\"Data_DB\".cfg"));
            Assert.IsFalse(SimaticMlCodeIndex.MatchesOperand("#cfg", "\"Data_DB\".cfg"));
            Assert.IsTrue(SimaticMlCodeIndex.EnclosesOperand("\"Data_DB\".kow", "\"Data_DB\".kow.loaded"));
            Assert.IsFalse(SimaticMlCodeIndex.EnclosesOperand("\"Data_DB\".kow", "\"Data_DB\".kow"), "Same operand is a direct match.");
            Assert.IsFalse(SimaticMlCodeIndex.EnclosesOperand("\"Data_DB\".ko", "\"Data_DB\".kow.loaded"));

            Assert.IsTrue(SimaticMlCodeIndex.MatchesAccess(SimaticMlOperandUse.Argument, "write"));
            Assert.IsTrue(SimaticMlCodeIndex.MatchesAccess(SimaticMlOperandUse.ReadWrite, "read"));
            Assert.IsFalse(SimaticMlCodeIndex.MatchesAccess(SimaticMlOperandUse.Read, "write"));
            Assert.IsFalse(SimaticMlCodeIndex.MatchesAccess(SimaticMlOperandUse.Write, "call"));
            Assert.AreEqual("write", SimaticMlCodeIndex.NormalizeAccessFilter("Write"));
            Assert.ThrowsException<System.ArgumentException>(() => SimaticMlCodeIndex.NormalizeAccessFilter("modify"));
        }

        [TestMethod]
        public void TagTableAndTypeAreRead()
        {
            var tagTable = SimaticMlDocumentReader.Read(
                "<Document><SW.Tags.PlcTagTable ID=\"0\"><AttributeList><Name>IO</Name></AttributeList><ObjectList>"
                + "<SW.Tags.PlcTag CompositionName=\"Tags\"><AttributeList><DataTypeName>Bool</DataTypeName><LogicalAddress>%I0.0</LogicalAddress><Name>Start</Name></AttributeList>"
                + "<ObjectList>" + Text("Comment", "Recipe button") + "</ObjectList></SW.Tags.PlcTag>"
                + "<SW.Tags.PlcUserConstant CompositionName=\"UserConstants\"><AttributeList><DataTypeName>Int</DataTypeName><Name>MAX</Name><Value>10</Value></AttributeList></SW.Tags.PlcUserConstant>"
                + "</ObjectList></SW.Tags.PlcTagTable></Document>");
            Assert.AreEqual("tagTable", tagTable.Kind);
            Assert.AreEqual("%I0.0", tagTable.TagTable.Tags.Single().Address);
            Assert.AreEqual("10", tagTable.TagTable.UserConstants.Single().Value);
            Assert.AreEqual("tagComment", SimaticMlTextIndex.Enumerate(tagTable).Single().Scope);

            var type = SimaticMlDocumentReader.Read(
                "<Document><SW.Types.PlcStruct ID=\"0\"><AttributeList><Interface><Sections xmlns=\"" + Interface + "\"><Section Name=\"None\">"
                + "<Member Name=\"index\" Datatype=\"Int\"><Comment><MultiLanguageText Lang=\"en-US\">Index</MultiLanguageText></Comment></Member>"
                + "</Section></Sections></Interface><Name>typeInfo</Name></AttributeList><ObjectList>" + Text("Title", "Info") + "</ObjectList></SW.Types.PlcStruct></Document>");
            Assert.AreEqual("type", type.Kind);
            Assert.AreEqual("typeInfo", type.Type.Name);
            Assert.AreEqual("Index", type.Type.Interface.Single().Members.Single().Comment["en-US"]);
        }
    }
}
