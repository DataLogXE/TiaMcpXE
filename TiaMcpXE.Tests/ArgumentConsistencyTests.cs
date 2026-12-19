// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Single failed calls of the filling station test run and the empty partPath.</summary>
    [TestClass]
    public sealed class ArgumentConsistencyTests
    {
        private static McpToolOperation Resolve(string tool, string operation, string objectKind)
        {
            var args = new Dictionary<string, string>
            {
                [McpToolRegistry.OperationKey] = operation,
                [McpToolRegistry.ObjectKindKey] = objectKind
            };
            Assert.IsTrue(McpToolRegistry.TryResolveOperation(tool, args, out _, out var op, out var error), error);
            return op;
        }

        [TestMethod]
        public void MissingArgumentTextIsNotCutAtAnAbbreviation()
        {
            Assert.AreEqual("Device name.", McpArgumentValidator.FirstSentence("Device name. Optional in groups."));
            Assert.AreEqual(
                "Name in device groups allowed (e.g. Line1/Plc).",
                McpArgumentValidator.FirstSentence("Name in device groups allowed (e.g. Line1/Plc). Second sentence."));
            Assert.AreEqual("Optional max. entries per page.", McpArgumentValidator.FirstSentence("Optional max. entries per page."));
            Assert.AreEqual("No stop at all", McpArgumentValidator.FirstSentence(" No stop at all "));
        }

        [TestMethod]
        public void HelpTopicThatNamesAnObjectKindListsItsOperations()
        {
            var args = new Dictionary<string, string> { ["operation"] = "help", ["topic"] = "discreteAlarm" };
            Assert.IsTrue(McpToolRegistry.TryBuildHelp("TiaHmiUnified", args, out var help));
            var json = JsonSerializer.Serialize(help);
            StringAssert.Contains(json, "\"operation\":\"create\"");
            StringAssert.Contains(json, "\"objectKind\":\"discreteAlarm\"");
            Assert.IsFalse(json.Contains("\"objectKind\":\"screen\""), "only the operations of the named kind are listed");
        }

        [TestMethod]
        public void HelpTopicStillPrefersAnOperationOverAnObjectKind()
        {
            foreach (var tool in McpToolRegistry.Tools.Where(t => t.HasObjectKind))
            {
                var kinds = tool.Operations.Select(o => o.ObjectKind).Where(k => k != null).Distinct().ToArray();
                var clash = tool.Operations.Select(o => o.Operation).Intersect(kinds, System.StringComparer.OrdinalIgnoreCase).ToArray();
                Assert.AreEqual(0, clash.Length, tool.Name + ": an operation and an objectKind share the name " + string.Join(", ", clash));
            }
        }

        [TestMethod]
        public void ObjectKindFollowsFromAnArgumentOnlyOneKindDocuments()
        {
            Assert.AreEqual(
                "block",
                McpToolRegistry.ObjectKindFromArguments("TiaPlcSoftware", "create", new[] { "operation", "name", "blockType", "instanceOf" }));
            Assert.IsNull(
                McpToolRegistry.ObjectKindFromArguments("TiaPlcSoftware", "create", new[] { "operation", "name" }),
                "name alone fits several kinds");
            Assert.IsNull(McpToolRegistry.ObjectKindFromArguments("TiaPlcSoftware", "create", new[] { "operation" }));
            Assert.IsNull(McpToolRegistry.ObjectKindFromArguments("TiaPlcSoftware", "create", new[] { "operation", "noSuchArgument" }));
        }

        [TestMethod]
        public void ScriptSearchTakesScreenNameAsNames()
        {
            var op = Resolve("TiaHmiUnified", "scriptSearch", "screen");
            var args = new Dictionary<string, string> { ["device"] = "HMI_1", ["pattern"] = "Open", ["screenName"] = "Operate" };
            var notes = McpArgumentValidator.ApplyArgumentAliases("TiaHmiUnified", op, args);
            Assert.AreEqual(1, notes.Count);
            Assert.AreEqual("Operate", args["names"]);
            Assert.IsFalse(args.ContainsKey("screenName"));
            Assert.IsNull(McpArgumentValidator.CheckUnknownArguments("TiaHmiUnified", op, args.Keys));

            var both = new Dictionary<string, string> { ["names"] = "A", ["screenName"] = "B" };
            Assert.AreEqual(0, McpArgumentValidator.ApplyArgumentAliases("TiaHmiUnified", op, both).Count);
            Assert.IsNotNull(McpArgumentValidator.CheckUnknownArguments("TiaHmiUnified", op, both.Keys));
        }

        [TestMethod]
        public void AliasIsNotAppliedWhereTheOperationDocumentsTheName()
        {
            var op = Resolve("TiaHmiUnified", "itemList", "screen");
            var args = new Dictionary<string, string> { ["device"] = "HMI_1", ["screenName"] = "Operate" };
            Assert.AreEqual(0, McpArgumentValidator.ApplyArgumentAliases("TiaHmiUnified", op, args).Count);
            Assert.AreEqual("Operate", args["screenName"]);
        }

        [TestMethod]
        public void UnknownAlarmClassIsRejectedWithTheValidOnes()
        {
            var known = new[] { "Warning", "Alarm", "Notification" };
            Assert.AreEqual("Warning", TiaOpennessHmiUnifiedOperations.ResolveAlarmClassName("warning", known));
            Assert.AreEqual("Alarm", TiaOpennessHmiUnifiedOperations.ResolveAlarmClassName(" Alarm ", known));

            var ex = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.ResolveAlarmClassName("Error", known));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Message, "Alarm, Notification, Warning");

            Assert.AreEqual("Error", TiaOpennessHmiUnifiedOperations.ResolveAlarmClassName("Error", new string[0]), "no check without a class list");
        }

        [TestMethod]
        public void EmptyPartPathIsTheRootObject()
        {
            var op = Resolve("TiaHmiUnified", "partSet", "screen");
            var args = new Dictionary<string, string>
            {
                ["device"] = "HMI_1", ["screenName"] = "Screen_1", ["partPath"] = string.Empty, ["attribute"] = "Height", ["value"] = "480"
            };
            Assert.IsNull(McpArgumentValidator.CheckMissingRequiredArguments("TiaHmiUnified", op, args));

            args.Remove("partPath");
            var missing = McpArgumentValidator.CheckMissingRequiredArguments("TiaHmiUnified", op, args);
            Assert.IsNotNull(missing);
            StringAssert.Contains(missing.Message, "'partPath'");
        }
    }
}
