// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Regression tests for fixed problems.</summary>
    [TestClass]
    public sealed class RegressionTests
    {
        [TestMethod]
        public void AlarmParameterAttributeAcceptsListIndexAndOneBasedNumber()
        {
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.TryParseAlarmParameterAttribute("AlarmParameterTags", out var all));
            Assert.AreEqual(-1, all);
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.TryParseAlarmParameterAttribute("AlarmParameterTags[2]", out var zeroBased));
            Assert.AreEqual(2, zeroBased);
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.TryParseAlarmParameterAttribute("alarmparametertag1", out var oneBased));
            Assert.AreEqual(0, oneBased);
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.TryParseAlarmParameterAttribute("AlarmClass", out _));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.TryParseAlarmParameterAttribute("AlarmParameterTag0", out _));
        }

        [TestMethod]
        public void AlarmParameterTagsMergeKeepsPositions()
        {
            var current = new[] { "Old", "Keep", "", "", "", "", "", "", "", "" };
            var one = TiaOpennessHmiUnifiedOperations.MergeAlarmParameterTags(current, 0, " Level_Pct ");
            Assert.AreEqual("Level_Pct", one[0]);
            Assert.AreEqual("Keep", one[1]);
            Assert.AreEqual("Old", current[0], "The current list is not modified.");

            var json = TiaOpennessHmiUnifiedOperations.MergeAlarmParameterTags(current, -1, "[\"A\", \"\", \"C\"]");
            CollectionAssert.AreEqual(new[] { "A", "", "C", "", "", "", "", "", "", "" }, json);
            var comma = TiaOpennessHmiUnifiedOperations.MergeAlarmParameterTags(current, -1, "A,,C");
            CollectionAssert.AreEqual(json, comma);
            var cleared = TiaOpennessHmiUnifiedOperations.MergeAlarmParameterTags(current, -1, string.Empty);
            CollectionAssert.AreEqual(Enumerable.Repeat(string.Empty, 10).ToArray(), cleared);

            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.MergeAlarmParameterTags(current, 10, "X"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.MergeAlarmParameterTags(current, -1, "1,2,3,4,5,6,7,8,9,10,11"));
        }

        /// <summary>Markup TIA V21 stored for a parameter field inserted in the TIA UI (read live from Level_High_95).</summary>
        private const string TiaFieldMarkup =
            "<body><p>Tank level high (95 %) <field ref=\"0\" /></p></body><fieldinfos><fieldinfo name=\"0\" "
            + "domaintype=\"HMIAlarmParameter1WithoutCommonTextList\"><reference TargetID=\"@OpenLink\"><name>"
            + "Siemens.Simatic.Hmi.Utah.Alarm.HmiAnalogAlarm:Level_High_95</name></reference><domaindata><format "
            + "displaytype=\"Decimal\" length=\"5\" precision=\"0\" alignment=\"Right\" zeropadding=\"False\" /></domaindata>"
            + "</fieldinfo></fieldinfos>";

        [TestMethod]
        public void AlarmTextPlaceholdersMatchTiaMarkup()
        {
            Assert.AreEqual(TiaFieldMarkup, HmiAlarmTextFields.BuildMarkup("Tank level high (95 %) {param1}", "HmiAnalogAlarm", "Level_High_95"));
            Assert.AreEqual("Tank level high (95 %) {param1}", TiaOpennessHmiUnifiedOperations.PlainText(TiaFieldMarkup));

            var two = HmiAlarmTextFields.BuildMarkup("A <{param2:6.1}> & {param1}\nline 2", "HmiDiscreteAlarm", "Fault");
            StringAssert.Contains(two, "<p>A &lt;<field ref=\"0\" />&gt; &amp; <field ref=\"1\" /></p><p>line 2</p>");
            StringAssert.Contains(two, "domaintype=\"HMIAlarmParameter2WithoutCommonTextList\"");
            StringAssert.Contains(two, "HmiDiscreteAlarm:Fault");
            Assert.AreEqual("A <{param2:6.1}> & {param1}\nline 2", TiaOpennessHmiUnifiedOperations.PlainText(two));
            CollectionAssert.AreEquivalent(new[] { 2, 1 }, HmiAlarmTextFields.PlaceholderParameters("{param2:6.1} {param1} {param1}"));
            Assert.IsFalse(HmiAlarmTextFields.HasPlaceholders("Level {1}"));
            Assert.ThrowsException<ArgumentException>(() => HmiAlarmTextFields.BuildMarkup("{param11}", "HmiAnalogAlarm", "x"));
        }

        /// <summary>
        /// TIA Portal V19 Openness refuses parameter fields in alarm texts even in the markup its own UI writes (live
        ///); the server says so before calling TIA.
        /// </summary>
        [TestMethod]
        public void AlarmTextPlaceholdersAreRefusedBeforeV20()
        {
            try
            {
                HmiAlarmTextFields.MajorVersionOverride = 19;
                var refused = Assert.ThrowsException<TiaMcpException>(() => HmiAlarmTextFields.ThrowIfFieldsNotWritable());
                Assert.AreEqual(McpErrorCodes.NotSupportedInVersion, refused.Code);
                StringAssert.Contains(refused.Hint, "Insert parameter field");

                HmiAlarmTextFields.MajorVersionOverride = 20;
                HmiAlarmTextFields.ThrowIfFieldsNotWritable();
            }
            finally
            {
                HmiAlarmTextFields.MajorVersionOverride = null;
            }
        }
        [TestMethod]
        public void AllowedAddressesMatchHostsAndNetworks()
        {
            var entries = new[] { "198.51.100.240", "198.51.100.241", "198.18.0.0/15", "bogus", "203.0.113.4/40" };
            Assert.IsTrue(AllowedTargetAddresses.Matches("198.51.100.241", entries));
            Assert.IsTrue(AllowedTargetAddresses.Matches(" 198.19.30.40 ", entries));
            Assert.IsFalse(AllowedTargetAddresses.Matches("198.51.100.237", entries), "An address off the list is not allowed.");
            Assert.IsFalse(AllowedTargetAddresses.Matches("203.0.113.4", entries), "Invalid prefixes are ignored.");
            Assert.IsFalse(AllowedTargetAddresses.Matches("not-an-ip", entries));
        }

        [TestMethod]
        public void AllowListFileKeepsAddressesAndDescriptionsButNoTicks()
        {
            var text = AllowedTargetAddresses.FormatFile(new[]
            {
                new AllowedTargetAddresses.Entry { Address = " 192.0.2.10 ", Description = "PLCSIM\r\nline 1" },
                new AllowedTargetAddresses.Entry { Address = "198.18.0.0/15", Description = "" },
                new AllowedTargetAddresses.Entry { Address = "  ", Description = "dropped" }
            });
            Assert.AreEqual("192.0.2.10 # PLCSIM  line 1\r\n198.18.0.0/15\r\n", text);

            var entries = AllowedTargetAddresses.ParseFile(text + "# comment only\n\n");
            CollectionAssert.AreEqual(new[] { "192.0.2.10", "198.18.0.0/15" }, entries.Select(e => e.Address).ToArray());
            CollectionAssert.AreEqual(new[] { "PLCSIM  line 1", "" }, entries.Select(e => e.Description).ToArray());
        }

        [TestMethod]
        public void OnlyTickedAddressesPassTheAllowList()
        {
            var before = AllowedTargetAddresses.Allowed.ToArray();
            var beforeWrite = AllowedTargetAddresses.AllowedWrite.ToArray();
            const AllowedTargetAddresses.OnlineAccess Read = AllowedTargetAddresses.OnlineAccess.Read;
            const AllowedTargetAddresses.OnlineAccess Write = AllowedTargetAddresses.OnlineAccess.Write;
            try
            {
                AllowedTargetAddresses.SetAllowed(Array.Empty<string>(), Array.Empty<string>());
                var none = Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(new[] { "192.0.2.10" }, "GoOnline", Read));
                Assert.AreEqual(McpErrorCodes.PermissionDenied, none.Code);
                StringAssert.Contains(none.Message, "allowed for read in this session: none");

                AllowedTargetAddresses.SetAllowed(new[] { "192.0.2.10", "198.18.0.0/16", "bogus", " " }, new[] { "192.0.2.10", "198.18.0.0/16" });
                CollectionAssert.AreEqual(new[] { "192.0.2.10", "198.18.0.0/16" }, AllowedTargetAddresses.Allowed.ToArray());
                AllowedTargetAddresses.Refuse(new[] { "192.0.2.10", " 198.18.2.3 " }, "Download", Write);
                AllowedTargetAddresses.Refuse(new[] { "192.0.2.10", "2" }, "GoOnline", Read); // PROFIBUS address of a DP interface

                var other = Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(new[] { "192.0.2.10", "192.0.2.11" }, "Download", Write));
                StringAssert.Contains(other.Message, "192.0.2.11 is not allowed for write access");
                Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(Array.Empty<string>(), "Online compare", Read));
                Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(new[] { "plc.local" }, "Upload", Read));
            }
            finally
            {
                AllowedTargetAddresses.SetAllowed(before, beforeWrite);
                AllowedTargetAddresses.DismissRequests();
            }
        }

        [TestMethod]
        public void TiaStatusSummaryNamesProjectAndState()
        {
            Assert.AreEqual("not attached", TiaBridgeService.BuildStatusSummary(new TiaStatusSnapshot { State = "notAttached" }));
            Assert.AreEqual("PumpLevel1515F · idle", TiaBridgeService.BuildStatusSummary(
                new TiaStatusSnapshot { State = "idle", Projects = new[] { "PumpLevel1515F" } }));
            Assert.AreEqual("2 projects · busy: tia.project.compile · 12 s", TiaBridgeService.BuildStatusSummary(
                new TiaStatusSnapshot { State = "busy", Projects = new[] { "A", "B" }, BusyOperation = "tia.project.compile", BusyElapsedMs = 12400 }));
            Assert.AreEqual("no project · released", TiaBridgeService.BuildStatusSummary(new TiaStatusSnapshot { State = "released" }));
        }

        [TestMethod]
        public void UnknownPropertyGuidanceFitsTheObject()
        {
            StringAssert.Contains(TiaOpennessHmiUnifiedOperations.UnknownPropertyGuidance(new TiaMcpXE.Tests.Fakes.HmiUnified.HmiAlarm.FakeAlarm()), "AlarmParameterTags");
            StringAssert.Contains(TiaOpennessHmiUnifiedOperations.UnknownPropertyGuidance(new TiaMcpXE.Tests.Fakes.HmiUnified.UI.FakeItem()), "itemGet");
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.UnknownPropertyGuidance(new object()).Contains("itemGet"));
        }

        [TestMethod]
        public void HelpAcceptsOperationSlashObjectKindTopic()
        {
            var args = new Dictionary<string, string> { ["operation"] = "help", ["topic"] = "create/analogAlarm" };
            Assert.IsTrue(McpToolRegistry.TryBuildHelp("TiaHmiUnified", args, out var help));
            var json = JsonSerializer.Serialize(help);
            StringAssert.Contains(json, "\"objectKind\":\"analogAlarm\"");
            Assert.IsFalse(json.Contains("\"objectKind\":\"discreteAlarm\""));

            var wrongKind = new Dictionary<string, string> { ["operation"] = "help", ["topic"] = "itemGet", ["objectKind"] = "analogAlarm" };
            var ex = Assert.ThrowsException<McpToolInvocationException>(() => McpToolRegistry.TryBuildHelp("TiaHmiUnified", wrongKind, out _));
            StringAssert.Contains(ex.Message, "exists for objectKind screen");
        }

        [TestMethod]
        public void UncompiledDependencyIsDetectedInCompileMessages()
        {
            // DocumentWrite compiled only the FB while the DBs it uses were still uncompiled.
            Assert.IsTrue(TiaOpennessPlcSoftwareOperations.MentionsUncompiledDependency(
                new object[] { new { path = "FB_PumpControl", description = "Block PumpHmi (DB1) has not been compiled." } }));
            Assert.IsTrue(TiaOpennessPlcSoftwareOperations.MentionsUncompiledDependency(
                new object[] { new { description = "Baustein PumpHmi wurde nicht übersetzt." } }));
            Assert.IsFalse(TiaOpennessPlcSoftwareOperations.MentionsUncompiledDependency(
                new object[] { new { description = "Tag #x not defined." } }));
        }

        [TestMethod]
        public void SdImportHintNamesTheSdBoxForNormAndScale()
        {
            // SD calls NORM_X Normalize (live V21 error text).
            var hint = TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Error: \"Not a Valid instruction: NORM_X. Error in Network: ..." });
            StringAssert.Contains(hint, "named Normalize");
            StringAssert.Contains(hint, "S7_Templates");
            StringAssert.Contains(TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Not a Valid instruction: FOO_X." }), "documentGet");
        }

        [TestMethod]
        public void SdImportHintExplainsTheBlockHeader()
        {
            StringAssert.Contains(
                TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Line number 2: Value 'SCL' for attribute 'S7_PreferredLanguage' is invalid." }),
                "S7_PreferredLanguage := \"LAD\"");
            Assert.IsFalse(TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Line 5: unknown token" }).Contains("header pragma"));
        }
    }
}

namespace TiaMcpXE.Tests.Fakes.HmiUnified.HmiAlarm
{
    public sealed class FakeAlarm
    {
    }
}

namespace TiaMcpXE.Tests.Fakes.HmiUnified.UI
{
    public sealed class FakeItem
    {
    }
}
