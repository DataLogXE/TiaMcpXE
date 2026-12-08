// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Text list .hmi.yml written for TiaHmiUnified(create, textList) and the entry check after an import.</summary>
    [TestClass]
    public sealed class HmiTextListYamlTests
    {
        // Shape of an export read live (entry 0 of TL_MotorState without Value, TL_Range without entries).
        private const string Exported =
            "#Version: 2.0\r\n\r\nTextListContainers:\r\n  DeviceTextList:\r\n    ResourceListType: TextList\r\n    ResourceLists:\r\n"
            + "      TL_MotorState:\r\n        Entries:\r\n          Text_list_entry_0:\r\n            Text: MyTextLibrary.Text_0\r\n"
            + "          Text_list_entry_1:\r\n            Value: 1\r\n            FromValue: 1\r\n            ToValue: 1\r\n"
            + "            Text: MyTextLibrary.Text_1\r\n      TL_Range: \r\n      TL_Lang:\r\n        Entries:\r\n"
            + "          Text_list_entry_0:\r\n            Value: 1\r\n            FromValue: 1\r\n            ToValue: 1\r\n"
            + "            Text: MyTextLibrary.Text_3\r\n";

        [TestMethod]
        public void EntriesAreCountedPerList()
        {
            var counts = HmiTextListYaml.CountEntries(Exported);
            Assert.AreEqual(3, counts.Count);
            Assert.AreEqual(2, counts["TL_MotorState"]);
            Assert.AreEqual(0, counts["TL_Range"]);
            Assert.AreEqual(1, counts["TL_Lang"]);
        }

        [TestMethod]
        public void BuiltListCarriesValueAndTextsAndCountsBack()
        {
            var entries = TiaOpennessHmiUnifiedOperations.ParseTextListEntries(
                "[{\"value\":0,\"text\":\"Mode: \\\"auto\\\" #1\"},{\"value\":-5,\"text\":{\"en-US\":\"Minus five\",\"de-DE\":\"Minus fuenf\"}}]");
            var yaml = HmiTextListYaml.BuildTextList("TL_Quoted", entries);

            StringAssert.Contains(yaml, "      TL_Quoted:\r\n        Entries:\r\n");
            StringAssert.Contains(yaml, "            Value: -5\r\n            FromValue: -5\r\n            ToValue: -5\r\n");
            StringAssert.Contains(yaml, "            Text: \"Mode: \\\"auto\\\" #1\"\r\n");
            StringAssert.Contains(yaml, "              en-US: \"Minus five\"\r\n              de-DE: \"Minus fuenf\"\r\n");
            Assert.AreEqual(2, HmiTextListYaml.CountEntries(yaml)["TL_Quoted"]);
        }

        [TestMethod]
        public void ListNameWithSpacesIsQuotedAndCountedUnderItsName()
        {
            var entries = TiaOpennessHmiUnifiedOperations.ParseTextListEntries("[{\"value\":1,\"text\":\"On\"}]");
            var yaml = HmiTextListYaml.BuildTextList("Motor state", entries);
            StringAssert.Contains(yaml, "      \"Motor state\":\r\n");
            Assert.AreEqual(1, HmiTextListYaml.CountEntries(yaml)["Motor state"]);
        }

        [DataTestMethod]
        [DataRow("[{\"from\":0,\"to\":9,\"text\":\"Low\"}]", "unknown keys from, to")]
        [DataRow("[{\"value\":\"x\",\"text\":\"Low\"}]", "must be an integer")]
        [DataRow("[{\"value\":1,\"text\":\"A\"},{\"value\":1,\"text\":\"B\"}]", "used twice")]
        [DataRow("[{\"value\":1,\"text\":{\"English\":\"A\"}}]", "no culture name")]
        public void InvalidEntriesAreRejected(string json, string message)
        {
            var ex = Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.ParseTextListEntries(json));
            StringAssert.Contains(ex.Message, message);
        }
    }
}
