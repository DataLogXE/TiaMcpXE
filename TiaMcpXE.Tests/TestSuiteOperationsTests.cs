// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Argument handling, errors and guide of TiaTestSuite that need no TIA Portal.</summary>
    [TestClass]
    public sealed class TestSuiteOperationsTests
    {
        private sealed class LicenseNotFoundException : Exception
        {
        }

        private sealed class SupportSimulationNotEnabledException : Exception
        {
        }

        [TestMethod]
        public void ObjectTypesAreFoundWithoutCaseAndUnknownOnesNameTheChoice()
        {
            foreach (var kind in TiaOpennessTestSuiteOperations.Kinds)
            {
                Assert.AreSame(kind, TiaOpennessTestSuiteOperations.ParseKind(" " + kind.Name.ToUpperInvariant() + " "));
            }

            StringAssert.Contains(Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseKind("rules")).Message, "ruleSet, testCase, testSet or systemTest");
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseKind(null));
        }

        [TestMethod]
        public void ExecutionModeFollowsTheInstanceName()
        {
            Assert.IsFalse(TiaOpennessTestSuiteOperations.ParseExecutionMode(null, null));
            Assert.IsTrue(TiaOpennessTestSuiteOperations.ParseExecutionMode(null, "Sim1"));
            Assert.IsTrue(TiaOpennessTestSuiteOperations.ParseExecutionMode("External", "Sim1"));
            Assert.IsTrue(TiaOpennessTestSuiteOperations.ParseExecutionMode("ExternallyManagedPLCSIMInstance", "Sim1"));
            Assert.IsFalse(TiaOpennessTestSuiteOperations.ParseExecutionMode("systemManaged", " "));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseExecutionMode("external", null));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseExecutionMode("systemManaged", "Sim1"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseExecutionMode("auto", null));
        }

        [TestMethod]
        public void ServerAddressMustBeAnOpcTcpAddress()
        {
            Assert.AreEqual("192.168.0.1", TiaOpennessTestSuiteOperations.HostOf(" opc.tcp://192.168.0.1:4840 "));
            Assert.AreEqual("plc-1", TiaOpennessTestSuiteOperations.HostOf("OPC.TCP://plc-1:4840/server"));
            foreach (var address in new[] { null, "", "192.168.0.1", "http://192.168.0.1:4840", "opc.tcp://" })
            {
                Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.HostOf(address), address ?? "null");
            }
        }

        [TestMethod]
        public void NamesComeFromOneArgumentWithoutRepetition()
        {
            CollectionAssert.AreEqual(new[] { "A" }, TiaOpennessTestSuiteOperations.ReadNames(" A ", null).ToArray());
            CollectionAssert.AreEqual(new[] { "A", "B" }, TiaOpennessTestSuiteOperations.ReadNames(null, "[\"A\",\"B\",\"a\"]").ToArray());
            CollectionAssert.AreEqual(new[] { "A", "B" }, TiaOpennessTestSuiteOperations.ReadNames("", "A, B").ToArray());
            Assert.AreEqual(0, TiaOpennessTestSuiteOperations.ReadNames(null, null).Count);
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ReadNames("A", "B"));
        }

        [TestMethod]
        public void NewNamesFollowTheRulesOfTheTestSuite()
        {
            Assert.AreEqual("Motor set", TiaOpennessTestSuiteOperations.CheckName(" Motor set "));
            Assert.AreEqual(125, TiaOpennessTestSuiteOperations.CheckName(new string('a', 125)).Length);
            foreach (var name in new[] { null, " ", new string('a', 126), "a/b", "a\"b", "a*", "a:b" })
            {
                Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.CheckName(name), name ?? "null");
            }
        }

        [TestMethod]
        public void OptionsAcceptSeveralValuesOnlyForFlags()
        {
            Assert.AreEqual(StringSplitOptions.None, TiaOpennessTestSuiteOperations.ParseEnum(typeof(StringSplitOptions), null, "loadOptions", "None"));
            Assert.AreEqual(ConsoleModifiers.Alt | ConsoleModifiers.Shift, TiaOpennessTestSuiteOperations.ParseEnum(typeof(ConsoleModifiers), "alt, SHIFT", "loadOptions", "Alt"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseEnum(typeof(DayOfWeek), "Monday,Friday", "importMode", "Monday"));
            StringAssert.Contains(
                Assert.ThrowsException<ArgumentException>(() => TiaOpennessTestSuiteOperations.ParseEnum(typeof(DayOfWeek), "1", "importMode", "Monday")).Message,
                "importMode must be one of Sunday");
        }

        [TestMethod]
        public void FilePropertiesAreReadFromThePropertySection()
        {
            const string Text = "TEST_CASE \"A\"\r\nPROPERTY\r\nSCOPE : \"PLC_1\"\r\nPLCSIM_INSTANCE_NAME : \"\"\r\n"
                + "TEST_EXECUTION_MODE : \"ExternallyManagedPlcSimAdvInstance\"\r\nEND_PROPERTY\r\n";
            Assert.AreEqual("PLC_1", TiaOpennessTestSuiteOperations.FileProperty(Text, "SCOPE"));
            Assert.AreEqual("ExternallyManagedPlcSimAdvInstance", TiaOpennessTestSuiteOperations.FileProperty(Text, "TEST_EXECUTION_MODE"));
            Assert.IsNull(TiaOpennessTestSuiteOperations.FileProperty(Text, "PLCSIM_INSTANCE_NAME"));
            Assert.IsNull(TiaOpennessTestSuiteOperations.FileProperty(null, "SCOPE"));
        }

        [TestMethod]
        public void RunHintNamesTheCertificateOrTheNetworkMode()
        {
            StringAssert.Contains(TiaOpennessTestSuiteOperations.RunHint(new[] { "not trusted" }, new string[0]), "trustCertificate true");
            StringAssert.Contains(TiaOpennessTestSuiteOperations.RunHint(new string[0], new[] { "", "Unable to communicate with PLCSIM Advanced." }), "Softbus");
            Assert.IsNull(TiaOpennessTestSuiteOperations.RunHint(new string[0], new[] { "Actual: 42, Expected: 43" }));
        }

        [TestMethod]
        public void RenamingASystemTestIsRefusedWithoutDelete()
        {
            var systemTest = TiaOpennessTestSuiteOperations.ParseKind("systemTest");
            Assert.AreEqual(McpErrorCodes.NotSupportedInVersion,
                Assert.ThrowsException<TiaMcpException>(() => TiaOpennessTestSuiteOperations.RequireRename(typeof(object), systemTest)).Code);
            TiaOpennessTestSuiteOperations.RequireRename(typeof(WithDelete), systemTest);
            TiaOpennessTestSuiteOperations.RequireRename(typeof(object), TiaOpennessTestSuiteOperations.ParseKind("ruleSet"));
        }

        private sealed class WithDelete
        {
            public void Delete()
            {
            }
        }

        [TestMethod]
        public void WarningsFailARuleSetButNotATest()
        {
            Assert.IsTrue(TiaOpennessTestSuiteOperations.Passed("systemTest", "Warning", 0));
            Assert.IsTrue(TiaOpennessTestSuiteOperations.Passed("testCase", "Success", 0));
            Assert.IsFalse(TiaOpennessTestSuiteOperations.Passed("systemTest", "Warning", null));
            Assert.IsFalse(TiaOpennessTestSuiteOperations.Passed("systemTest", "Error", 1));
            Assert.IsFalse(TiaOpennessTestSuiteOperations.Passed("ruleSet", "Warning", 0));
        }

        [TestMethod]
        public void ErrorsSayWhatToDo()
        {
            Assert.AreEqual(McpErrorCodes.AlreadyExists, TiaOpennessTestSuiteOperations.ImportError("The composition already contains an object with the same name.", "content").Code);
            Assert.AreEqual(McpErrorCodes.ImportFailed, TiaOpennessTestSuiteOperations.ImportError("Invalid file.", "content").Code);
            StringAssert.Contains(TiaOpennessTestSuiteOperations.Translate(new LicenseNotFoundException()).Hint, "license");
            StringAssert.Contains(TiaOpennessTestSuiteOperations.Translate(new SupportSimulationNotEnabledException()).Hint, "plcSimulationSet");
            StringAssert.Contains(TiaOpennessTestSuiteOperations.Translate(new InvalidOperationException("Please install S7-PLCSIM Advanced V7 to start the test case execution")).Hint, "S7-PLCSIM Advanced V7 with");
            Assert.IsNull(TiaOpennessTestSuiteOperations.Translate(new InvalidOperationException()));
        }

        [TestMethod]
        public void GuideShowsAnImportableRuleSetAndNamesEveryObjectType()
        {
            var guide = McpServerInstructions.TestSuiteGuideMarkdown;
            var xml = Regex.Match(guide, "```xml\r\n(.*?)```", RegexOptions.Singleline).Groups[1].Value;
            Assert.AreEqual("RuleSets", XDocument.Parse(xml).Root.Name.LocalName);
            foreach (var kind in TiaOpennessTestSuiteOperations.Kinds)
            {
                StringAssert.Contains(guide, kind.Name);
                StringAssert.Contains(guide, kind.Extensions[0]);
            }
        }
    }
}
