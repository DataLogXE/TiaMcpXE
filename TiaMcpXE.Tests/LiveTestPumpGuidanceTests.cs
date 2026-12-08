// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Guidance added after the live test with the pump project .</summary>
    [TestClass]
    public sealed class LiveTestPumpGuidanceTests
    {
        private static readonly string[] UnifiedTypes = { "HmiButton", "HmiCircle", "HmiIOField", "HmiLine", "HmiTextBox", "HmiToggleSwitch" };

        [TestMethod]
        public void SuggestedActionNamesTheAttachCallWithProcessId()
        {
            var free = TiaSessionRouter.DescribeSuggestedAction(4711, mine: false, free: true, usedByOthers: false);
            StringAssert.Contains(free, "TiaInstance(attach) with processId=4711");
            StringAssert.Contains(free, "TiaInstance(acquire) (no processId)");

            var shared = TiaSessionRouter.DescribeSuggestedAction(4711, mine: false, free: false, usedByOthers: true);
            StringAssert.Contains(shared, "only to share it");
            Assert.AreEqual("bound to this client", TiaSessionRouter.DescribeSuggestedAction(4711, true, false, false));
        }

        [TestMethod]
        public void AcquireWithProcessIdPointsToAttach()
        {
            var args = new Dictionary<string, string> { [McpToolRegistry.OperationKey] = "acquire" };
            Assert.IsTrue(McpToolRegistry.TryResolveOperation("TiaInstance", args, out _, out var op, out var resolveError), resolveError);
            var error = McpArgumentValidator.CheckUnknownArguments("TiaInstance", op, new[] { "processId" });
            Assert.IsNotNull(error);
            StringAssert.Contains(error.Message, "TiaInstance(attach) with processId");
        }

        [TestMethod]
        public void UnknownScreenItemTypeSuggestsTheOpennessType()
        {
            Assert.AreEqual("HmiTextBox", HmiScreenItemTypeNames.Suggest("TextField", UnifiedTypes));
            Assert.AreEqual("HmiIOField", HmiScreenItemTypeNames.Suggest("InputField", UnifiedTypes));
            Assert.AreEqual("HmiButton", HmiScreenItemTypeNames.Suggest("Button", UnifiedTypes));
            // The names the live test model used.
            Assert.AreEqual("HmiCircle", HmiScreenItemTypeNames.Suggest("HmiLamp", UnifiedTypes));
            Assert.AreEqual("HmiTextBox", HmiScreenItemTypeNames.Suggest("HmiTextField", UnifiedTypes));
            Assert.AreEqual("HmiCircle", HmiScreenItemTypeNames.Suggest("Siemens.Engineering.HmiUnified.UI.Shapes.Lamp", UnifiedTypes));

            var error = HmiScreenItemTypeNames.UnknownType("TextField", UnifiedTypes);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
            StringAssert.Contains(error.Message, "Did you mean 'HmiTextBox'?");
            StringAssert.Contains(error.Hint, "HmiToggleSwitch");
        }

        [TestMethod]
        public void NewUnifiedComfortPanelInV21NamesTheTransferPassword()
        {
            // Live test: the MTP1000 came back with securityPrerequisites null.
            var prerequisites = TiaOpennessDeviceOperations.DescribeUnifiedPanelSecurityPrerequisites(
                "HmiSoftware", "OrderNumber:6AV2 128-3KB06-0AXx/21.0.1.0", 21, "HMI_1");
            Assert.IsNotNull(prerequisites);
            StringAssert.Contains(string.Join(" ", (IEnumerable<string>)prerequisites["missing"]), "transfer password");

            Assert.IsNull(TiaOpennessDeviceOperations.DescribeUnifiedPanelSecurityPrerequisites(
                "HmiSoftware", "OrderNumber:6AV2 128-3KB06-0AXx/20.0.0.0", 20, "HMI_1"), "Not claimed for older versions.");
            Assert.IsNull(TiaOpennessDeviceOperations.DescribeUnifiedPanelSecurityPrerequisites(
                "HmiTarget", "OrderNumber:6AV2 124-0GC01-0AX0/17.0.0.0", 21, "HMI_1"), "Classic panels have no such setting.");
            Assert.IsNull(TiaOpennessDeviceOperations.DescribeUnifiedPanelSecurityPrerequisites(
                "PlcSoftware", "OrderNumber:6ES7 515-2AM02-0AB0/V2.9", 21, "PLC_1"));
        }

        [TestMethod]
        public void HmiLabelIsCreatedAsHmiText()
        {
            // Live test: Create of HmiLabel answers "Not supported" in Openness V21.
            Assert.AreEqual("HmiText", HmiScreenItemTypeNames.ReplaceNotCreatable("HmiLabel", out var notice));
            StringAssert.Contains(notice, "HmiText");
            Assert.AreEqual("HmiText", HmiScreenItemTypeNames.ReplaceNotCreatable("Label", out _));
            Assert.AreEqual("HmiText", HmiScreenItemTypeNames.ReplaceNotCreatable("Siemens.Engineering.HmiUnified.UI.Shapes.HmiLabel", out _));
            Assert.AreEqual("HmiButton", HmiScreenItemTypeNames.ReplaceNotCreatable("HmiButton", out var none));
            Assert.IsNull(none);
            Assert.AreEqual("HmiText", HmiScreenItemTypeNames.Suggest("TextLabel", new[] { "HmiButton", "HmiText" }));
            Assert.IsFalse(HmiScreenItemTypeNames.CommonTypesDescription.Contains("HmiLabel"));
        }

        [TestMethod]
        public void UnknownScreenItemTypeWithoutAssemblyListsTheCommonTypes()
        {
            var error = HmiScreenItemTypeNames.UnknownType("Gizmo", new string[0]);
            StringAssert.Contains(error.Hint, HmiScreenItemTypeNames.CommonTypesDescription);
            Assert.AreEqual(0, HmiScreenItemTypeNames.FromAssembly(null).Count);
        }

        [TestMethod]
        public void LiveTestArgumentNamesGetSynonyms()
        {
            Assert.AreEqual("targetPath", McpArgumentValidator.Suggest("exportDir", new[] { "path", "targetPath" }));
            Assert.AreEqual("name", McpArgumentValidator.Suggest("tagTable", new[] { "name", "tagName", "dataType" }));
            Assert.AreEqual("targetPath", McpArgumentValidator.Suggest("targetDir", new[] { "targetPath" }));
        }

        [TestMethod]
        public void ObjectKindIsNamedWhenAnArgumentEqualsAKind()
        {
            var candidates = new[]
            {
                new McpToolOperation("set", "screen", "x.set", "set", "set", new string[0], new McpToolParameter[0], false),
                new McpToolOperation("set", "runtimeSetting", "x.set", "set", "set", new string[0], new McpToolParameter[0], false)
            };
            var text = McpToolRegistry.DescribeObjectKindFromArguments(
                candidates, new Dictionary<string, string> { ["runtimeSetting"] = "x" });
            StringAssert.Contains(text, "objectKind=runtimeSetting");
            Assert.AreEqual(string.Empty, McpToolRegistry.DescribeObjectKindFromArguments(
                candidates, new Dictionary<string, string> { ["name"] = "x" }));
        }
    }
}
