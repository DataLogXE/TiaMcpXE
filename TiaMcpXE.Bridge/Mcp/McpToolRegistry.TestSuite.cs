// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaTestSuite (TIA Portal Test Suite Advanced: style guide, application test, system test).</summary>
    public static partial class McpToolRegistry
    {
        private const string TestSuitePrefix = "tia.project.testsuite.";

        private const string PTestObjectType = "ruleSet (style guide), testCase or testSet (application test; testSet from V20) or systemTest.";

        private const string PTestName = "Object name from list.";

        private const string PTestNames = "Several object names (JSON array or comma separated) instead of name.";

        private const string PTestLibrary = "Optional open global library (name, .al* path or index); default the project library.";

        private static McpToolDefinition BuildTiaTestSuiteTool()
        {
            return new McpToolDefinition(
                "TiaTestSuite",
                "TIA Portal Test Suite Advanced: check PLC programs against style guide rule sets, run application tests on "
                + "S7-PLCSIM Advanced and system tests over OPC UA. Needs the Test Suite installed and licensed. Test objects are "
                + "created by importing a file or its text (Openness has no other way). Formats, scopes and test syntax: "
                + McpServerInstructions.TestSuiteResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        TestSuitePrefix + "list",
                        "list test objects",
                        "List rule sets, test cases, test sets and system tests with their scope (test case: PLC; system test: OPC UA "
                        + "server). Returns: objects[] (objectType, name, scope, serverAddress, interfaceType, interfaceFolder), "
                        + "notInThisVersion.",
                        Req(),
                        Param("path", PProject),
                        Param("objectType", "Optional: " + PTestObjectType)),
                    Op(
                        "get",
                        TestSuitePrefix + "get",
                        "read test object text",
                        "Read one object with the text of its export file (RuleSet XML, test case code), which import takes back as "
                        + "content. Test sets have no export in Openness. Returns: object, content, note.",
                        Req("objectType", "name"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName)),
                    ReadOnlyOp(
                        "export",
                        TestSuitePrefix + "export",
                        "export to files",
                        "Write objects to files via SaveToFile (.xml, .tat, .tst); without name and names every object of the type. Not "
                        + "for testSet. Returns: exported, files[] (name, file).",
                        Req("objectType", "targetPath"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName),
                        Param("names", PTestNames),
                        Param("targetPath", "Target folder (created when missing), or a file for one object."),
                        Param("overwrite", "Optional true replaces existing files; default false refuses.")),
                    Op(
                        "import",
                        TestSuitePrefix + "import",
                        "create from file or text",
                        "Create test objects via LoadFromFile from a file, every matching file of a folder, or content. The name comes "
                        + "from the file content. testSet files (.ttst) also bring their test cases. Returns: files, failed, results[] "
                        + "(file, imported[], error).",
                        Req("objectType"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("sourcePath", "File or folder (.xml, .tat, .ttst, .tst)."),
                        Param("content", "Text of the file instead of sourcePath, as get returns it."),
                        Param("importMode", "Optional: None (default, fails when the name exists) or Override (replaces the object)."),
                        Param("loadOptions", "Optional, default None. ruleSet: IgnorePropertyErrors, IgnoreMissingAttributes, "
                            + "SkipInvalidObjects; others: IgnoreInvalidObject.")),
                    Op(
                        "rename",
                        TestSuitePrefix + "rename",
                        "rename test object",
                        "Rename an object. Returns: renamed, before, object.",
                        Req("objectType", "name", "newName"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName),
                        Param("newName", "New name, at most 125 characters.")),
                    DestructiveOp(
                        "delete",
                        TestSuitePrefix + "delete",
                        "delete test objects",
                        "Delete one or several objects. Nothing is deleted when one name is missing. Returns: deleted, names[].",
                        Req("objectType"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName),
                        Param("names", PTestNames)),
                    Op(
                        "showInEditor",
                        TestSuitePrefix + "show",
                        "open in TIA editor",
                        "Open an object in the TIA Portal editor (needs an instance with user interface; not for systemTest). Returns: "
                        + "shown, object.",
                        Req("objectType", "name"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName)),
                    Op(
                        "ruleSetScopeSet",
                        TestSuitePrefix + "scope.rule_set",
                        "set rule set scope",
                        "Set which project objects a rule set checks (RuleSet.SetScope), or copy the scope of another rule set. Openness "
                        + "cannot read the scope back. Returns: updated, ruleSet, copiedFrom, mode, scope[].",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", "Rule set name."),
                        Param("scope", "JSON array of objects with kind project, deviceGroup (groupPath), device, blocks, types, tagTables "
                            + "(each device, optional unit and groupPath), units (device) or unit (device, unit), e.g. "
                            + "[{\"kind\":\"blocks\",\"device\":\"PLC_1\",\"groupPath\":\"Drives\"}]."),
                        Param("scopeMode", "Optional: Override (default) or Add."),
                        Param("copyFrom", "Rule set whose scope is copied, instead of scope.")),
                    Op(
                        "testCaseScopeSet",
                        TestSuitePrefix + "scope.test_case",
                        "assign PLC to test cases",
                        "Assign the PLC and the S7-PLCSIM Advanced mode to application test cases (TestCase.SetScope); no software "
                        + "controllers. Returns: updated, device, testCases[] (name, scope, executionMode, instanceName).",
                        Req(),
                        Param("path", PProject),
                        Param("name", PTestName),
                        Param("names", PTestNames),
                        Param("device", PPlcDevice),
                        Param("executionMode", "Optional: systemManaged (TIA Portal starts its own instance) or external (your running "
                            + "instance, needs instanceName); default keeps the mode, new test cases are systemManaged."),
                        Param("instanceName", "Name of the running S7-PLCSIM Advanced instance; implies external.")),
                    Op(
                        "systemTestScopeSet",
                        TestSuitePrefix + "scope.system_test",
                        "assign OPC UA server",
                        "Assign the OPC UA server to system test cases (SystemTestCase.SetScope). Returns: updated, testCases[].",
                        Req("serverAddress"),
                        Param("path", PProject),
                        Param("name", PTestName),
                        Param("names", PTestNames),
                        Param("serverAddress", "e.g. opc.tcp://192.168.0.1:4840."),
                        Param("interfaceType", "Optional: StandardSIMATIC (default), UserDefined or SiOMECompanionSpecification."),
                        Param("interfaceFolder", "Optional folder with the exported server interface files (.xml) that fit interfaceType.")),
                    Op(
                        "run",
                        TestSuitePrefix + "run",
                        "run checks or tests",
                        "Run rule sets, test cases, test sets or system tests and return the result; a failed check is a result, not a "
                        + "tool error. Application tests compile and simulate the PLC and can take minutes. A system test writes to its "
                        + "OPC UA server, so the address needs the Write tick under Online access in the TiaMcpXE window. Returns: "
                        + "passed, state (Success, Information, Warning, Error), errorCount, warningCount, objects[], hint, legitimation[], messages[] (state, "
                        + "path, description, messages[]).",
                        Req("objectType"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName),
                        Param("names", PTestNames),
                        Param("all", "Optional true runs every object of the type instead of name or names."),
                        Param("problemsOnly", "Optional true leaves out messages without warning or error."),
                        Param("trustCertificate", "Application tests: true trusts the self-signed TLS certificate of the S7-PLCSIM "
                            + "Advanced instance; needed unless the project trusts it already. Default false refuses.")),
                    Op(
                        "masterCopyCreate",
                        TestSuitePrefix + "master_copy.create",
                        "store as master copy",
                        "Store an object as master copy in the project library or an open global library; not for testSet. Returns: created, "
                        + "masterCopyName, targetFolder, createdFolders.",
                        Req("objectType", "name"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("name", PTestName),
                        Param("library", PTestLibrary),
                        Param("targetFolder", "Optional master copy folder, created when missing.")),
                    Op(
                        "createFromMasterCopy",
                        TestSuitePrefix + "master_copy.instantiate",
                        "create from master copy",
                        "Create an object from a master copy (CreateFrom); not for testSet. A test case has no PLC afterwards: testCaseScopeSet. "
                        + "Returns: created, object.",
                        Req("objectType", "masterCopyName"),
                        Param("path", PProject),
                        Param("objectType", PTestObjectType),
                        Param("masterCopyName", "Master copy name."),
                        Param("library", PTestLibrary),
                        Param("sourceFolder", "Optional folder of the master copy; default the root folder."),
                        Param("newName", "Optional name of the new object."))
                });
        }
    }
}
