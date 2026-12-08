// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>STL networks of a SimaticML export are rendered as text; samples follow SW.PlcBlocks.STL_v5.xsd.</summary>
    [TestClass]
    public sealed class SimaticMlStlRendererTests
    {
        private const string Stl = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StatementList/v5";

        private static string Local(string name)
        {
            return "<Access Scope=\"LocalVariable\"><Symbol><Component Name=\"" + name + "\" /></Symbol></Access>";
        }

        private static string Statement(string token, string operand = "", string before = "", string after = "")
        {
            return "<StlStatement>" + before + "<StlToken Text=\"" + token + "\" />" + after + operand + "</StlStatement>";
        }

        private static SimaticMlNetwork Read(string statements)
        {
            var xml = "<Document><SW.Blocks.FC ID=\"0\"><AttributeList><Name>FC_Stl</Name><ProgrammingLanguage>STL</ProgrammingLanguage></AttributeList><ObjectList>"
                + "<SW.Blocks.CompileUnit CompositionName=\"CompileUnits\"><AttributeList><NetworkSource><StatementList xmlns=\"" + Stl + "\">"
                + statements + "</StatementList></NetworkSource><ProgrammingLanguage>STL</ProgrammingLanguage></AttributeList><ObjectList />"
                + "</SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FC></Document>";
            return SimaticMlDocumentReader.Read(xml).Block.Networks.Single();
        }

        [TestMethod]
        public void BitLogicIsRenderedWithMnemonicsOperandsAndComments()
        {
            var network = Read(
                Statement("COMMENT", after: "<LineComment><Text> Start logic</Text></LineComment>")
                + Statement("A", Local("a"))
                + Statement("AN", "<Access Scope=\"GlobalVariable\"><Symbol><Component Name=\"Data_DB\" /><Component Name=\"run\" /></Symbol></Access>")
                + Statement("Assign", Local("q"), after: "<LineComment><Text> result</Text></LineComment>")
                + Statement("EMPTY_LINE")
                + Statement("Rise", Local("edge")));
            Assert.AreEqual("stl", network.SourceKind);
            Assert.AreEqual(
                "// Start logic\nA #a\nAN \"Data_DB\".run\n= #q // result\n\nFP #edge",
                network.Stl);
            Assert.AreEqual(0, network.Warnings.Count);
            Assert.IsFalse(network.IsEmpty);

            var uses = network.Uses.ToDictionary(u => u.Operand, u => u.Access);
            Assert.AreEqual(SimaticMlOperandUse.Read, uses["#a"]);
            Assert.AreEqual(SimaticMlOperandUse.Read, uses["\"Data_DB\".run"]);
            Assert.AreEqual(SimaticMlOperandUse.Write, uses["#q"]);
            Assert.AreEqual(SimaticMlOperandUse.ReadWrite, uses["#edge"]);
            Assert.AreEqual(4, network.Uses.Single(u => u.Operand == "#q").Line);
        }

        [TestMethod]
        public void LabelsJumpsAddressesAndArithmeticAreRendered()
        {
            var network = Read(
                Statement("L", "<Access Scope=\"Address\"><Address Area=\"Memory\" Type=\"Word\" BitOffset=\"80\" /></Access>",
                    before: "<LabelDeclaration><Label Name=\"M001\" /></LabelDeclaration>")
                + Statement("L", "<Access Scope=\"LiteralConstant\"><Constant><ConstantType>Int</ConstantType><ConstantValue>5</ConstantValue></Constant></Access>")
                + Statement("EQ_I")
                + Statement("JC", "<Access Scope=\"Label\"><Label Name=\"M001\" /></Access>")
                + Statement("A", "<Access Scope=\"Address\"><Address Area=\"Input\" Type=\"Bool\" BitOffset=\"9\" /></Access>")
                + Statement("A_BRACK")
                + Statement("O", "<Access Scope=\"Address\"><Address Area=\"DB\" Type=\"Bool\" BlockNumber=\"12\" BitOffset=\"17\" /></Access>")
                + Statement("BRACKET")
                + Statement("ADD_R")
                + Statement("NOP_0")
                + Statement("OPEN_DB", "<Access Scope=\"Address\"><Address Area=\"DB\" Type=\"Block_DB\" BlockNumber=\"12\" /></Access>")
                + Statement("OnDelay", "<Access Scope=\"Address\"><Address Area=\"Timer\" Type=\"Timer\" BitOffset=\"5\" /></Access>")
                + Statement("A", "<Access Scope=\"Statusword\"><Statusword Combination=\"OV\" /></Access>")
                + Statement("T", "<Access Scope=\"Address\"><Indirect Width=\"Word\" Area=\"DB\" Register=\"AR1\" BitOffset=\"16\" /></Access>"));
            CollectionAssert.AreEqual(
                new[]
                {
                    "M001: L %MW10", "L 5", "==I", "JC M001", "A %I1.1", "A(", "O %DB12.DBX2.1", ")", "+R", "NOP 0", "OPN %DB12",
                    "SD %T5", "A OV", "T DBW [AR1, P#2.0]"
                },
                network.Stl.Split('\n'),
                network.Stl);
        }

        [TestMethod]
        public void BlockCallIsRenderedAndIndexed()
        {
            var network = Read(
                Statement(
                    "CALL",
                    "<Access Scope=\"Call\"><CallInfo Name=\"Worker\" BlockType=\"FB\">"
                    + "<Instance Scope=\"GlobalVariable\"><Component Name=\"Worker_DB\" /></Instance>"
                    + "<Parameter Name=\"start\" Section=\"Input\" Type=\"Bool\">" + Local("a") + "</Parameter>"
                    + "<Parameter Name=\"done\" Section=\"Output\" Type=\"Bool\">" + Local("d") + "</Parameter>"
                    + "</CallInfo></Access>"));
            Assert.AreEqual("CALL \"Worker\", \"Worker_DB\"(start := #a, done := #d)", network.Stl);
            var call = network.Calls.Single();
            Assert.AreEqual("Worker", call.Callee);
            Assert.AreEqual("\"Worker_DB\"", call.Instance);
            Assert.AreEqual(1, call.Line);
            Assert.AreEqual(SimaticMlOperandUse.Argument, network.Uses.Single(u => u.Operand == "#a").Access);
            Assert.AreEqual(SimaticMlOperandUse.Write, network.Uses.Single(u => u.Operand == "#d").Access);
        }

        [TestMethod]
        public void StlTextIsPartOfTheFullProjectionAndTheCodeIndex()
        {
            var xml = "<Document><SW.Blocks.FC ID=\"0\"><AttributeList><Name>FC_Stl</Name><ProgrammingLanguage>STL</ProgrammingLanguage></AttributeList><ObjectList>"
                + "<SW.Blocks.CompileUnit CompositionName=\"CompileUnits\"><AttributeList><NetworkSource><StatementList xmlns=\"" + Stl + "\">"
                + Statement("A", Local("a")) + Statement("Assign", Local("q"))
                + "</StatementList></NetworkSource><ProgrammingLanguage>STL</ProgrammingLanguage></AttributeList><ObjectList />"
                + "</SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FC></Document>";
            var doc = SimaticMlDocumentReader.Read(xml);
            var full = SimaticMlProjection.Project(doc, new SimaticMlProjection.Options { Detail = "full" });
            var network = ((List<Dictionary<string, object>>)full["networks"]).Single();
            Assert.AreEqual("A #a\n= #q", network["stl"]);
            Assert.IsFalse(network.ContainsKey("warnings"));

            var write = SimaticMlCodeIndex.Enumerate(doc).Single(o => o.Access == SimaticMlOperandUse.Write);
            Assert.AreEqual("#q", write.Operand);
            Assert.AreEqual("= #q", write.Code);
        }

        [TestMethod]
        public void EmptyStatementListIsAnEmptyNetwork()
        {
            Assert.IsTrue(Read(string.Empty).IsEmpty);
        }
    }
}
