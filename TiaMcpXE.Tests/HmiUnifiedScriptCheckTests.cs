// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Live test (pump): event scripts with bare system function calls compiled without a message and failed
    /// in runtime. The check names them; systemFunction writes the qualified call.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedScriptCheckTests
    {
        [TestMethod]
        public void BareSystemFunctionCallIsReportedWithTheQualifiedName()
        {
            var warnings = HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings("ChangeScreen(\"Screen_2\", \"~\");");
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "Line 1");
            StringAssert.Contains(warnings[0], "HMIRuntime.UI.SysFct.ChangeScreen");
        }

        [TestMethod]
        public void TagFunctionsPointToTheTagsObject()
        {
            var warnings = HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings(
                "let a = 1;\nInvertBitInTag(\"Status\", 0);");
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "Line 2");
            StringAssert.Contains(warnings[0], "HMIRuntime.Tags.SysFct.InvertBitInTag");
        }

        [TestMethod]
        public void QualifiedCallsAndAliasesAreAccepted()
        {
            Assert.AreEqual(0, HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings(
                "HMIRuntime.UI.SysFct.ChangeScreen(\"Screen_2\", \"~\");\r\n"
                + "UI.SysFct.OpenScreenInPopup(\"P\", \"S\", true, \"C\", 0, 0, false);\r\n"
                + "HMIRuntime.Tags.SysFct.SetTagValue(\"Mode\", 2);\r\n"
                + "Tags.SysFct.InvertBitInTag(\"Status\", 0);\r\n"
                + "Tags(\"Level\").Write(Tags(\"Level\").Read() + 1);").Count);
        }

        [TestMethod]
        public void SystemFunctionOnTheWrongObjectIsReported()
        {
            var warnings = HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings("HMIRuntime.UI.SysFct.SetTagValue(\"Mode\", 2);");
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "wrong object");
            StringAssert.Contains(warnings[0], "HMIRuntime.Tags.SysFct.SetTagValue");
        }

        [TestMethod]
        public void CloseScreenInPopupIsNamedAsNonexistent()
        {
            var warnings = HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings("HMIRuntime.UI.SysFct.CloseScreenInPopup(\"P\");");
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "ClosePopup");
        }

        [TestMethod]
        public void CommentsDeclarationsAndOtherObjectsAreIgnored()
        {
            Assert.AreEqual(0, HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings(
                "// ChangeScreen(\"Screen_2\", \"~\");\n"
                + "function SetTagValue(tag, value) { return 0; }\n"
                + "faceplate.Properties.ChangeScreen(1);\n"
                + "let url = \"http://host/ChangeScreen(\";").Count);
        }

        [TestMethod]
        public void SystemFunctionScriptIsWrittenWithLiteralArguments()
        {
            Assert.AreEqual(
                "HMIRuntime.UI.SysFct.ChangeScreen(\"Screen_2\", \"~\");",
                HmiUnifiedScriptCheck.BuildSystemFunctionScript("changescreen", "[\"Screen_2\", \"~\"]"));
            Assert.AreEqual(
                "HMIRuntime.Tags.SysFct.InvertBitInTag(\"Status\", 0);",
                HmiUnifiedScriptCheck.BuildSystemFunctionScript("InvertBitInTag", "[\"Status\", 0]"));
            Assert.AreEqual(
                "HMIRuntime.UI.SysFct.OpenScreenInPopup(\"P\", \"S\", true, \"C\", 10, 20, false);",
                HmiUnifiedScriptCheck.BuildSystemFunctionScript("OpenScreenInPopup", "[\"P\",\"S\",true,\"C\",10,20,false]"));
            Assert.AreEqual(
                "HMIRuntime.UI.SysFct.ClearScreenHistory();",
                HmiUnifiedScriptCheck.BuildSystemFunctionScript("ClearScreenHistory", null));
        }

        [TestMethod]
        public void UnknownSystemFunctionNamesTheRealOne()
        {
            var error = Assert.ThrowsException<ArgumentException>(
                () => HmiUnifiedScriptCheck.BuildSystemFunctionScript("CloseScreenInPopup", "[\"./P\"]"));
            StringAssert.Contains(error.Message, "ClosePopup");
            StringAssert.Contains(error.Message, "ChangeScreen");
        }

        [TestMethod]
        public void SystemFunctionArgumentsMustBeAJsonArrayOfScalars()
        {
            Assert.ThrowsException<ArgumentException>(() => HmiUnifiedScriptCheck.BuildSystemFunctionScript("ChangeScreen", "Screen_2"));
            Assert.ThrowsException<ArgumentException>(() => HmiUnifiedScriptCheck.BuildSystemFunctionScript("ChangeScreen", "{\"a\":1}"));
            Assert.ThrowsException<ArgumentException>(() => HmiUnifiedScriptCheck.BuildSystemFunctionScript("ChangeScreen", "[[1]]"));
        }

        [TestMethod]
        public void HmiGuideCarriesTheCheatSheet()
        {
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "HMIRuntime.UI.SysFct.ChangeScreen");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "HMIRuntime.Tags.SysFct.InvertBitInTag");
            StringAssert.Contains(McpServerInstructions.HmiUnifiedGuideMarkdown, "ClosePopup");
        }
    }
}
