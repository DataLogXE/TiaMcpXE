// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Findings of the live test (an MCP client with a small model building a CPU 1511, MTP700 and ET 200SP
    /// project): wrong help topics, classic SCL in documentWrite, the activity export and the data folder.
    /// </summary>
    [TestClass]
    public sealed class LiveTestFindingsTests
    {
        private static string HelpError(string tool, string topic)
        {
            var args = new Dictionary<string, string>
            {
                [McpToolRegistry.OperationKey] = McpToolRegistry.HelpOperation,
                ["topic"] = topic
            };
            try
            {
                McpToolRegistry.TryBuildHelp(tool, args, out _);
            }
            catch (McpToolInvocationException ex)
            {
                return ex.Message;
            }

            Assert.Fail("help for '" + topic + "' on " + tool + " did not fail");
            return null;
        }

        [TestMethod]
        public void HelpTopicOfAnotherToolPointsToThatTool()
        {
            StringAssert.Contains(HelpError("TiaServer", "TiaJob"), "'TiaJob' is a tool");
            StringAssert.Contains(HelpError("TiaServer", "TiaJob"), "result");
            StringAssert.Contains(
                HelpError("TiaProject", "plcMasterSecretUnprotect"),
                "is an operation of TiaProjectSecurity: call TiaProjectSecurity with operation help and topic=plcMasterSecretUnprotect");
            StringAssert.Contains(HelpError("TiaProject", "noSuchOperation"), "Valid operations: list");
        }

        [TestMethod]
        public void UnknownOperationOfAnotherToolPointsToThatTool()
        {
            var args = new Dictionary<string, string> { [McpToolRegistry.OperationKey] = "plcMasterSecretGet" };
            Assert.IsFalse(McpToolRegistry.TryResolveOperation("TiaProject", args, out _, out _, out var error));
            StringAssert.Contains(error, "operation of TiaProjectSecurity");
        }

        [TestMethod]
        public void ClassicSclDataBlockGetsTheSdTemplate()
        {
            const string classic = "DATA_BLOCK \"DB_HMI_Werte\"\n{ S7_Optimized_Block := 'true' }\nVERSION : 0.1\n   VAR\n      Wert1 : Int;\n   END_VAR\nBEGIN\nEND_DATA_BLOCK";
            CollectionAssert.AreEqual(
                new[] { "VERSION : x.y", "BEGIN", "{ S7_Optimized_Block := 'TRUE' }" },
                new List<string>(TiaOpennessPlcSoftwareOperations.FindClassicSclMarkers(classic)));
            var hint = TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Line number 3: Syntax Error" }, classic);
            StringAssert.Contains(hint, "classic SCL");
            StringAssert.Contains(hint, "TiaPlcSoftware(sourceImport)");
            StringAssert.Contains(hint, "DATA_BLOCK \"DB_Values\"\nVAR");

            const string sd = "DATA_BLOCK \"DB_Values\"\nVAR\n   Version : Int;\n   Value1 : Int;\nEND_VAR\nEND_DATA_BLOCK";
            Assert.AreEqual(0, TiaOpennessPlcSoftwareOperations.FindClassicSclMarkers(sd).Count, "A member named Version is no marker.");
            StringAssert.Contains(TiaOpennessPlcSoftwareOperations.SdImportHint(null, sd), "SD data block syntax");
            StringAssert.Contains(TiaOpennessPlcSoftwareOperations.SdImportHint(null, "FUNCTION \"FC_x\" : Void"), "RUNG wire#powerrail");
        }

        [TestMethod]
        public void ActivityExportContainsEveryEntryOldestFirstWithFullResult()
        {
            var feed = new McpActivityFeed();
            var now = DateTimeOffset.Now;
            var longResult = new string('x', 5000);
            feed.Apply(now, "INFO", "call.start", new List<(string, object)> { ("id", 1L), ("tool", "TiaProject"), ("op", "list") });
            feed.Apply(now, "INFO", "call.end", new List<(string, object)> { ("id", 1L), ("tool", "TiaProject"), ("op", "list"), ("outcome", "ok"), ("result", new McpLogDetail("{\"text\":\"" + longResult + "\"}")) });
            feed.Apply(now.AddSeconds(1), "INFO", "call.start", new List<(string, object)> { ("id", 2L), ("tool", "TiaDevice"), ("op", "typeSearch") });

            using (var doc = JsonDocument.Parse(feed.ExportJson(now)))
            {
                var entries = doc.RootElement.GetProperty("entries");
                Assert.AreEqual(2, doc.RootElement.GetProperty("entryCount").GetInt32());
                Assert.AreEqual("list", entries[0].GetProperty("operation").GetString(), "Oldest entry first.");
                Assert.AreEqual(longResult, entries[0].GetProperty("result").GetProperty("text").GetString(), "Results are not truncated.");
            }
        }

        [TestMethod]
        public void UserDataLivesOutsideTheVelopackInstallFolder()
        {
            var install = TiaMcpUserData.LegacyDirectory.TrimEnd('\\') + "\\";
            Assert.IsFalse(TiaMcpUserData.Directory.StartsWith(install, StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(TiaMcpUserData.LogDirectory.StartsWith(install, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(Path.Combine(TiaMcpUserData.Directory, AllowedTargetAddresses.FileName), AllowedTargetAddresses.FilePath);
        }

        [TestMethod]
        public void TagNameAsStaticProcessValueGetsANotice()
        {
            // Live test 2: IO fields showed nothing at runtime because ProcessValue held the tag name as text.
            var notice = TiaOpennessHmiUnifiedOperations.ProcessValueTextNotice(new[] { new KeyValuePair<string, string>("ProcessValue", "MyDB_Var1") });
            StringAssert.Contains(notice, "itemBindTag");
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.ProcessValueTextNotice(new[] { new KeyValuePair<string, string>("ProcessValue", "12.5") }));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.ProcessValueTextNotice(new[] { new KeyValuePair<string, string>("Left", "MyDB_Var1") }));
        }

        [TestMethod]
        public void OperationWithOneObjectKindNeedsNoObjectKind()
        {
            Assert.AreEqual("screen", McpToolRegistry.SingleObjectKind("TiaHmiUnified", "itemBindTag"));
            Assert.IsNull(McpToolRegistry.SingleObjectKind("TiaHmiUnified", "create"), "create exists for many kinds");
            Assert.IsNull(McpToolRegistry.SingleObjectKind("TiaProject", "list"), "no objectKind at all");
        }

        [TestMethod]
        public void PlcSoftwareCompileDescriptionNamesTheHardwareGap()
        {
            var args = new Dictionary<string, string> { [McpToolRegistry.OperationKey] = "compile", [McpToolRegistry.ObjectKindKey] = "block" };
            Assert.IsTrue(McpToolRegistry.TryResolveOperation("TiaPlcSoftware", args, out _, out var op, out var error), error);
            StringAssert.Contains(op.Description, "hardware configuration of the CPU");
        }
    }
}
