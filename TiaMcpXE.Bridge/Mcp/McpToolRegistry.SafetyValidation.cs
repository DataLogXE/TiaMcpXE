// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaSafetyValidation (Safety Validation Assistant: safety activation tests).</summary>
    public static partial class McpToolRegistry
    {
        private const string SafetyValidationPrefix = "tia.project.safety_validation.";

        private const string PActivationTest = "Activation test name.";

        private const string PActivationGroup = "Optional group path, e.g. Line1/Press; default the root.";

        private const string PSafetyFunction = "Safety function: name or testName from get.";

        private const string PConditionValue = "true, false, NotRelevant or a number.";

        private static McpToolDefinition BuildTiaSafetyValidationTool()
        {
            return new McpToolDefinition(
                "TiaSafetyValidation",
                "Safety Validation Assistant (TIA Portal V21): prepare, check, report, export and import safety activation tests. A test "
                + "has an evaluation device (usually the F-CPU) and safety functions; a safety function has conditions (signals with expected values) and "
                + "a trace. Openness cannot execute the tests; run them in TIA Portal.",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        SafetyValidationPrefix + "list",
                        "list activation tests",
                        "List the activation tests and groups. Returns: tests[] (name, groupPath, author, evaluationDevice, overallState, "
                        + "safetyFunctionCount), groups[].",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "get",
                        SafetyValidationPrefix + "get",
                        "read activation test",
                        "Read one test with its safety functions. Returns: test, safetyFunctions[] (name, testName, description, testState, "
                        + "conditions[] with index, trace).",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup)),
                    Op(
                        "devicesList",
                        SafetyValidationPrefix + "devices",
                        "list usable devices",
                        "List the devices that can evaluate a test, or with name the devices for the conditions of that test. Returns: devices[].",
                        Req(),
                        Param("path", PProject),
                        Param("name", "Optional activation test name."),
                        Param("groupPath", PActivationGroup)),
                    Op(
                        "testCreate",
                        SafetyValidationPrefix + "test.create",
                        "create activation test",
                        "Create a test for an evaluation device, or duplicate one without its results (copyFrom). Test names are unique in the "
                        + "project, also across groups. A new test already has one empty safety function. Returns: test.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", "Name of the new test."),
                        Param("groupPath", PActivationGroup),
                        Param("device", "Evaluation device from devicesList; not with copyFrom."),
                        Param("copyFrom", "Test to duplicate, with its group path, instead of device."),
                        Param("author", "Optional author.")),
                    Op(
                        "testSet",
                        SafetyValidationPrefix + "test.set",
                        "change activation test",
                        "Change name, author or evaluation device of a test. Returns: test.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("newName", "Optional new name."),
                        Param("author", "Optional author."),
                        Param("device", "Optional new evaluation device from devicesList.")),
                    DestructiveOp(
                        "testDelete",
                        SafetyValidationPrefix + "test.delete",
                        "delete activation test",
                        "Delete a test with its safety functions and results. Returns: deleted, test.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup)),
                    Op(
                        "groupCreate",
                        SafetyValidationPrefix + "group.create",
                        "create test group",
                        "Create a group with its missing parent groups. Returns: groupPath, createdGroups[].",
                        Req("groupPath"),
                        Param("path", PProject),
                        Param("groupPath", "Group path, e.g. Line1/Press.")),
                    Op(
                        "groupSet",
                        SafetyValidationPrefix + "group.set",
                        "rename test group",
                        "Rename a group. Returns: before, name.",
                        Req("groupPath", "newName"),
                        Param("path", PProject),
                        Param("groupPath", "Group path."),
                        Param("newName", "New name.")),
                    DestructiveOp(
                        "groupDelete",
                        SafetyValidationPrefix + "group.delete",
                        "delete test group",
                        "Delete a group with every test in it. Returns: deleted, deletedTests.",
                        Req("groupPath"),
                        Param("path", PProject),
                        Param("groupPath", "Group path.")),
                    Op(
                        "validityCheck",
                        SafetyValidationPrefix + "validity",
                        "check test validity",
                        "Check a test, its safety functions, conditions and traces (TestValidity.CheckValidity). Returns: valid, validity (state, "
                        + "errorCount, messages[]), safetyFunctions[].",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup)),
                    ReadOnlyOp(
                        "reportCreate",
                        SafetyValidationPrefix + "report",
                        "write Excel report",
                        "Write the report of a test as .xlsx file. Returns: file, size.",
                        Req("name", "targetPath"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("targetPath", "New .xlsx file.")),
                    ReadOnlyOp(
                        "export",
                        SafetyValidationPrefix + "export",
                        "export to XML",
                        "Export a test, or one of its safety functions, as XML file. Returns: file, size.",
                        Req("name", "targetPath"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", "Optional safety function to export alone."),
                        Param("targetPath", "New .xml file."),
                        Param("exportMode", "Optional ExportOptions: None (default), WithDefaults, WithReadOnly.")),
                    Op(
                        "import",
                        SafetyValidationPrefix + "import",
                        "import from XML",
                        "Import activation tests, or with name safety functions into that test. A test that exists in any group "
                        + "needs importMode Override or Rename. Returns: imported, tests[] or safetyFunctions[].",
                        Req("sourcePath"),
                        Param("path", PProject),
                        Param("sourcePath", "XML file of export."),
                        Param("name", "Activation test that takes the safety functions of the file; leave out for a file of a test."),
                        Param("groupPath", PActivationGroup),
                        Param("importMode", "Optional: None (default), Override, SkipInactiveCultures, ActivateInactiveCultures; for tests also Rename.")),
                    Op(
                        "functionCreate",
                        SafetyValidationPrefix + "function.create",
                        "add safety function",
                        "Add a safety function, or duplicate one of the test without its results (copyFrom). TIA Portal gives the name. Returns: "
                        + "safetyFunction.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("testName", "Optional test name of the safety function."),
                        Param("description", "Optional description."),
                        Param("copyFrom", "Optional safety function to duplicate.")),
                    Op(
                        "functionSet",
                        SafetyValidationPrefix + "function.set",
                        "change safety function",
                        "Change test name or description of a safety function. One with a test result can only be changed after resetResult true, "
                        + "which deletes the result. Returns: safetyFunction.",
                        Req("name", "safetyFunction"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", PSafetyFunction),
                        Param("testName", "Optional new test name."),
                        Param("description", "Optional new description."),
                        Param("resetResult", "Optional true deletes the test result first.")),
                    DestructiveOp(
                        "functionDelete",
                        SafetyValidationPrefix + "function.delete",
                        "delete safety function",
                        "Delete a safety function. Returns: deleted, safetyFunction.",
                        Req("name", "safetyFunction"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", PSafetyFunction)),
                    Op(
                        "traceSet",
                        SafetyValidationPrefix + "trace.set",
                        "configure trace",
                        "Configure the trace of a safety function. Returns: trace.",
                        Req("name", "safetyFunction"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", PSafetyFunction),
                        Param("enabled", "Optional true or false."),
                        Param("pretriggerTime", "Optional pretrigger time in ms."),
                        Param("recordingDuration", "Optional recording duration in ms."),
                        Param("signals", "Optional additional signals (JSON array or comma separated); replaces the list.")),
                    Op(
                        "conditionCreate",
                        SafetyValidationPrefix + "condition.create",
                        "add condition",
                        "Add a signal to a safety function. OperatingMode takes executedInput, InputCondition initialInput and executedInput, "
                        + "Response takes response. Returns: condition.",
                        Req("name", "safetyFunction", "signalUsage", "signal"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", PSafetyFunction),
                        Param("device", "Optional device from devicesList with name; default the evaluation device."),
                        Param("signalUsage", "OperatingMode, InputCondition or Response."),
                        Param("signal", "Tag or data block member."),
                        Param("initialInput", "Optional value before the test: " + PConditionValue),
                        Param("executedInput", "Optional value during the test: " + PConditionValue),
                        Param("response", "Optional expected value: " + PConditionValue),
                        Param("comment", "Optional comment.")),
                    Op(
                        "conditionSet",
                        SafetyValidationPrefix + "condition.set",
                        "change condition",
                        "Change a condition. Returns: condition.",
                        Req("name", "safetyFunction", "index"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", PSafetyFunction),
                        Param("index", "Condition index from get."),
                        Param("device", "Optional device."),
                        Param("signalUsage", "Optional usage."),
                        Param("signal", "Optional signal."),
                        Param("initialInput", "Optional: " + PConditionValue),
                        Param("executedInput", "Optional: " + PConditionValue),
                        Param("response", "Optional: " + PConditionValue),
                        Param("comment", "Optional comment.")),
                    DestructiveOp(
                        "conditionDelete",
                        SafetyValidationPrefix + "condition.delete",
                        "delete condition",
                        "Delete a condition. Returns: deleted, condition.",
                        Req("name", "safetyFunction", "index"),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("safetyFunction", PSafetyFunction),
                        Param("index", "Condition index from get.")),
                    Op(
                        "masterCopyCreate",
                        SafetyValidationPrefix + "master_copy.create",
                        "store as master copy",
                        "Store a test, or without name a group, as master copy. Returns: masterCopyName, targetFolder.",
                        Req(),
                        Param("path", PProject),
                        Param("name", PActivationTest),
                        Param("groupPath", PActivationGroup),
                        Param("library", PTestLibrary),
                        Param("targetFolder", "Optional master copy folder, created when missing.")),
                    Op(
                        "createFromMasterCopy",
                        SafetyValidationPrefix + "master_copy.instantiate",
                        "create from master copy",
                        "Create a test or a group from a master copy; TIA Portal renames a test whose name exists. Returns: groupPath, test.",
                        Req("masterCopyName"),
                        Param("path", PProject),
                        Param("masterCopyName", "Master copy name."),
                        Param("library", PTestLibrary),
                        Param("sourceFolder", "Optional folder of the master copy; default the root folder."),
                        Param("groupPath", PActivationGroup))
                });
        }
    }
}
