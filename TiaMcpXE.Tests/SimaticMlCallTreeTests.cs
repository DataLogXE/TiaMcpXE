// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Call recording in the SimaticML renderers and the callTree builder on small synthetic V21 exports.</summary>
    [TestClass]
    public sealed class SimaticMlCallTreeTests
    {
        private const string FlgNet = "http://www.siemens.com/automation/Openness/SW/NetworkSource/FlgNet/v5";
        private const string Scl = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v4";

        private static string Network(string source, string language)
        {
            return "<SW.Blocks.CompileUnit CompositionName=\"CompileUnits\"><AttributeList><NetworkSource>" + source
                + "</NetworkSource><ProgrammingLanguage>" + language + "</ProgrammingLanguage></AttributeList></SW.Blocks.CompileUnit>";
        }

        private static string Instance(string scope, string name)
        {
            return "<Instance Scope=\"" + scope + "\" UId=\"40\"><Component Name=\"" + name + "\" /></Instance>";
        }

        /// <summary>LAD network with one call box; instance null for FC calls.</summary>
        private static string LadCall(string callee, string blockType, string instanceDb)
        {
            return Network(
                "<FlgNet xmlns=\"" + FlgNet + "\"><Parts><Call UId=\"21\"><CallInfo Name=\"" + callee + "\" BlockType=\"" + blockType + "\">"
                + (instanceDb == null ? string.Empty : Instance("GlobalVariable", instanceDb))
                + "</CallInfo></Call></Parts><Wires><Wire UId=\"30\"><Powerrail /><NameCon UId=\"21\" Name=\"en\" /></Wire></Wires></FlgNet>",
                "LAD");
        }

        private static string SclCall(string callee, string blockType, string instance)
        {
            return "<Access Scope=\"Call\"><CallInfo Name=\"" + callee + "\" BlockType=\"" + blockType + "\">"
                + (instance == null ? string.Empty : Instance("LocalVariable", instance))
                + "<Token Text=\"(\" /><Token Text=\")\" /></CallInfo></Access><Token Text=\";\" />";
        }

        private static SimaticMlDocument Block(string type, string name, int number, string secondaryType, params string[] networks)
        {
            return SimaticMlDocumentReader.Read(
                "<Document><Engineering version=\"V21\" /><SW.Blocks." + type + " ID=\"0\"><AttributeList><Name>" + name + "</Name>"
                + "<Number>" + number + "</Number>"
                + (secondaryType == null ? string.Empty : "<SecondaryType>" + secondaryType + "</SecondaryType>")
                + "</AttributeList><ObjectList>" + string.Concat(networks) + "</ObjectList></SW.Blocks." + type + "></Document>");
        }

        private static SimaticMlCallTreeBlock Entry(SimaticMlDocument doc, string type, bool selected = true)
        {
            return new SimaticMlCallTreeBlock
            {
                Name = doc.Block.Name,
                BlockType = type,
                GroupPath = "Program",
                Selected = selected,
                Document = doc
            };
        }

        private static List<Dictionary<string, object>> Calls(Dictionary<string, object> node)
        {
            return node.TryGetValue("calls", out var calls) ? (List<Dictionary<string, object>>)calls : new List<Dictionary<string, object>>();
        }

        private static Dictionary<string, object> Child(Dictionary<string, object> node, string block)
        {
            return Calls(node).Single(c => (string)c["block"] == block);
        }

        [TestMethod]
        public void RenderersRecordCallsWithInstances()
        {
            var lad = Block("OB", "Main", 1, "ProgramCycle", LadCall("Worker", "FB", "Worker_DB")).Block.Networks[0].Calls.Single();
            Assert.AreEqual("Worker", lad.Callee);
            Assert.AreEqual("FB", lad.BlockType);
            Assert.AreEqual("\"Worker_DB\"", lad.Instance);
            Assert.AreEqual(SimaticMlCall.InstanceDb, lad.InstanceKind);
            Assert.AreEqual(0, lad.Statement);

            var scl = Block("FB", "Worker", 2, null, Network(
                "<StructuredText xmlns=\"" + Scl + "\">" + SclCall("Sub", "FB", "instSub") + "<NewLine Num=\"1\" />"
                + SclCall("Helper", "FC", null) + "</StructuredText>", "SCL")).Block.Networks[0].Calls;
            Assert.AreEqual(2, scl.Count);
            Assert.AreEqual("#instSub", scl[0].Instance);
            Assert.AreEqual(SimaticMlCall.MultiInstance, scl[0].InstanceKind);
            Assert.AreEqual(1, scl[0].Line);
            Assert.AreEqual("Helper", scl[1].Callee);
            Assert.IsNull(scl[1].Instance);
            Assert.AreEqual(2, scl[1].Line);
        }

        [TestMethod]
        public void SclFcCallWithoutNameUsesTheGlobalInstanceAsCallee()
        {
            var doc = Block("FC", "Caller", 3, null, Network(
                "<StructuredText xmlns=\"" + Scl + "\"><Access Scope=\"Call\"><CallInfo BlockType=\"FC\">" + Instance("GlobalVariable", "Worker_FC")
                + "<Token Text=\"(\" /><Token Text=\")\" /></CallInfo></Access><Token Text=\";\" /></StructuredText>", "SCL"));
            var call = doc.Block.Networks[0].Calls.Single();
            Assert.AreEqual("Worker_FC", call.Callee);
            Assert.IsNull(call.Instance);
            Assert.IsNull(call.InstanceKind);
        }

        [TestMethod]
        public void CallTreeListsObsCalleesAndUncalledBlocks()
        {
            var main = Block("OB", "Main", 1, "ProgramCycle",
                LadCall("Worker", "FB", "Worker_DB"), LadCall("Helper", "FC", null), LadCall("Worker", "FB", "Worker_DB"),
                LadCall("Protected", "FB", "Protected_DB"));
            var cyclic = Block("OB", "Cyclic", 30, "CyclicInterrupt", LadCall("Missing", "FC", null), LadCall("Worker", "FB", "Worker2_DB"));
            var worker = Block("FB", "Worker", 2, null, Network(
                "<StructuredText xmlns=\"" + Scl + "\">" + SclCall("Sub", "FB", "instSub") + "</StructuredText>", "SCL"));
            var sub = Block("FB", "Sub", 4, null, LadCall("Helper", "FC", null), LadCall("Worker", "FB", "Worker3_DB"));
            var helper = Block("FC", "Helper", 5, null);
            var unused = Block("FB", "Unused", 6, null, LadCall("Helper", "FC", null));
            var outside = Block("FC", "Outside", 7, null);

            var tree = SimaticMlCallTree.Build(new[]
            {
                Entry(cyclic, "OB"), Entry(main, "OB"), Entry(worker, "FB"), Entry(sub, "FB"), Entry(helper, "FC"), Entry(unused, "FB"),
                Entry(outside, "FC", selected: false),
                new SimaticMlCallTreeBlock { Name = "Protected", BlockType = "FB", Number = 8, Selected = true, NotRead = "KNOW_HOW_PROTECTED" }
            });

            CollectionAssert.AreEqual(new[] { "Main", "Cyclic" }, tree.Obs.Select(o => (string)o["block"]).ToArray(), "OBs ordered by number.");
            var mainNode = tree.Obs[0];
            Assert.AreEqual("ProgramCycle", mainNode["secondaryType"]);
            Assert.AreEqual(1, mainNode["number"]);
            CollectionAssert.AreEqual(new[] { "Worker", "Helper", "Protected" }, Calls(mainNode).Select(c => (string)c["block"]).ToArray(),
                "Same callee and instance is one node, in program order.");

            var workerNode = Child(mainNode, "Worker");
            Assert.AreEqual("\"Worker_DB\"", workerNode["instance"]);
            Assert.AreEqual(SimaticMlCall.InstanceDb, workerNode["instanceKind"]);
            CollectionAssert.AreEqual(new[] { 1, 3 }, ((List<int>)workerNode["networks"]).ToArray());

            var subNode = Child(workerNode, "Sub");
            Assert.AreEqual("#instSub", subNode["instance"]);
            Assert.AreEqual(SimaticMlCall.MultiInstance, subNode["instanceKind"]);
            Assert.AreEqual(true, Child(subNode, "Worker")["recursive"], "Sub calling Worker again is a cycle.");
            Assert.IsFalse(Child(subNode, "Helper").ContainsKey("calls"), "Helper calls nothing.");

            Assert.AreEqual("KNOW_HOW_PROTECTED", Child(mainNode, "Protected")["notRead"]);

            var cyclicNode = tree.Obs[1];
            Assert.AreEqual("CyclicInterrupt", cyclicNode["secondaryType"]);
            Assert.AreEqual(McpErrorCodes.NotFound, Child(cyclicNode, "Missing")["notRead"]);
            Assert.IsTrue(Child(cyclicNode, "Worker").ContainsKey("calls"), "Each OB tree is expanded on its own.");

            CollectionAssert.AreEqual(new[] { "Unused" }, tree.NotCalled.Select(n => (string)n["block"]).ToArray(),
                "Only selected FBs/FCs without caller; Outside is not selected.");
            Assert.AreEqual("Helper", (string)Calls(tree.NotCalled[0]).Single()["block"]);
            Assert.AreEqual(5, tree.CalledBlocks);
            CollectionAssert.AreEquivalent(new[] { "Worker", "Helper", "Protected" }, SimaticMlCallTree.Callees(main).ToArray());
        }

        [TestMethod]
        public void BlockExpandedOnceIsRepeatedLaterInTheSameOb()
        {
            var main = Block("OB", "Main", 1, "ProgramCycle", LadCall("Worker", "FB", "Worker_DB"), LadCall("Worker", "FB", "Worker2_DB"));
            var worker = Block("FB", "Worker", 2, null, LadCall("Helper", "FC", null));
            var helper = Block("FC", "Helper", 3, null);

            var tree = SimaticMlCallTree.Build(new[] { Entry(main, "OB"), Entry(worker, "FB"), Entry(helper, "FC") });
            var calls = Calls(tree.Obs.Single());
            Assert.AreEqual(2, calls.Count, "Different instances are separate nodes.");
            Assert.IsTrue(calls[0].ContainsKey("calls"));
            Assert.AreEqual(true, calls[1]["repeated"]);
            Assert.IsFalse(calls[1].ContainsKey("calls"));
            Assert.AreEqual(0, tree.NotCalled.Count);
        }
    }
}
