// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Portal Test Suite Advanced through Openness (Siemens.Engineering.TestSuite, Project.GetService&lt;TestSuiteService&gt;):
    /// style guide rule sets (StyleGuideGroup.RuleSets), application test cases and, from V20 on, test sets
    /// (ApplicationTestGroup.TestCases, ApplicationTestSets) and system test cases (SystemTestGroup.SystemTestCases).
    /// Openness has no Create for any of them: they come from a file (LoadFromFile) or from a master copy (CreateFrom).
    /// V21 keeps the types in the separate assembly Siemens.Engineering.TestSuite.dll.
    /// </summary>
    public static class TiaOpennessTestSuiteOperations
    {
        public const string MethodPrefix = "tia.project.testsuite.";

        private const string Namespace = "Siemens.Engineering.TestSuite.";

        private const int MaxNameLength = 125;

        private static readonly char[] ForbiddenNameChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };

        /// <summary>The four object types with their composition, executor, load options and file extension.</summary>
        internal sealed class ObjectKind
        {
            public string Name { get; set; }

            public string Label { get; set; }

            public string GroupProperty { get; set; }

            public string CompositionProperty { get; set; }

            public string TypeName { get; set; }

            public string ExecutorTypeName { get; set; }

            public string LoadOptionsTypeName { get; set; }

            /// <summary>File extensions of the TIA Portal export; the first one is written.</summary>
            public string[] Extensions { get; set; }
        }

        internal static readonly ObjectKind[] Kinds =
        {
            new ObjectKind
            {
                Name = "ruleSet", Label = "Rule set", GroupProperty = "StyleGuideGroup", CompositionProperty = "RuleSets",
                TypeName = "StyleGuide.RuleSet", ExecutorTypeName = "StyleGuide.RuleSetExecutor",
                LoadOptionsTypeName = "StyleGuide.RSLoadOptions", Extensions = new[] { ".xml" }
            },
            new ObjectKind
            {
                Name = "testCase", Label = "Application test case", GroupProperty = "ApplicationTestGroup", CompositionProperty = "TestCases",
                TypeName = "ApplicationTest.TestCase", ExecutorTypeName = "ApplicationTest.TestCaseExecutor",
                LoadOptionsTypeName = "ApplicationTest.TCLoadOptions", Extensions = new[] { ".tat" }
            },
            new ObjectKind
            {
                Name = "testSet", Label = "Application test set", GroupProperty = "ApplicationTestGroup", CompositionProperty = "ApplicationTestSets",
                TypeName = "ApplicationTest.ApplicationTestSet", ExecutorTypeName = "ApplicationTest.TestCaseExecutor",
                LoadOptionsTypeName = "ApplicationTest.TSLoadOptions", Extensions = new[] { ".ttst" }
            },
            new ObjectKind
            {
                Name = "systemTest", Label = "System test case", GroupProperty = "SystemTestGroup", CompositionProperty = "SystemTestCases",
                TypeName = "SystemTest.SystemTestCase", ExecutorTypeName = "SystemTest.SystemTestCaseExecutor",
                LoadOptionsTypeName = "SystemTest.TCLoadOptions", Extensions = new[] { ".tst" }
            }
        };

        public static object Dispatch(string method, StringLookupArgs args, object portal, Type portalType)
        {
            try
            {
                return DispatchCore(method, args, portal, portalType);
            }
            catch (Exception ex) when (Translate(ex) is TiaMcpException translated)
            {
                throw translated;
            }
        }

        private static object DispatchCore(string method, StringLookupArgs args, object portal, Type portalType)
        {
            switch (method)
            {
                case "tia.project.testsuite.list":
                    return ListObjects(Service(portal, portalType, args.Get("path", null)), args.Get("objectType", null));
                case "tia.project.testsuite.get":
                    return GetObject(Service(portal, portalType, args.Get("path", null)), ParseKind(args.Get("objectType", null)),
                        Required(args.Get("name", null), "name"));
                case "tia.project.testsuite.export":
                    return ExportObjects(Service(portal, portalType, args.Get("path", null)), ParseKind(args.Get("objectType", null)),
                        ReadNames(args.Get("name", null), args.Get("names", null)), Required(args.Get("targetPath", null), "targetPath"),
                        args.AsBool("overwrite", false));
                case "tia.project.testsuite.import":
                    return ImportObjects(Service(portal, portalType, args.Get("path", null)), ParseKind(args.Get("objectType", null)),
                        args.Get("sourcePath", null), args.Get("content", null), args.Get("importMode", null), args.Get("loadOptions", null));
                case "tia.project.testsuite.rename":
                    return RenameObject(Service(portal, portalType, args.Get("path", null)), ParseKind(args.Get("objectType", null)),
                        Required(args.Get("name", null), "name"), Required(args.Get("newName", null), "newName"));
                case "tia.project.testsuite.delete":
                    return DeleteObjects(Service(portal, portalType, args.Get("path", null)), ParseKind(args.Get("objectType", null)),
                        ReadNames(args.Get("name", null), args.Get("names", null)));
                case "tia.project.testsuite.show":
                    return ShowInEditor(Service(portal, portalType, args.Get("path", null)), ParseKind(args.Get("objectType", null)),
                        Required(args.Get("name", null), "name"));
                case "tia.project.testsuite.scope.rule_set":
                    return SetRuleSetScope(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"),
                        args.Get("scope", null), args.Get("scopeMode", null), args.Get("copyFrom", null));
                case "tia.project.testsuite.scope.test_case":
                    return SetTestCaseScope(portal, portalType, args.Get("path", null),
                        ReadNames(args.Get("name", null), args.Get("names", null)), args.Get("device", null),
                        args.Get("instanceName", null), args.Get("executionMode", null));
                case "tia.project.testsuite.scope.system_test":
                    return SetSystemTestScope(Service(portal, portalType, args.Get("path", null)),
                        ReadNames(args.Get("name", null), args.Get("names", null)), Required(args.Get("serverAddress", null), "serverAddress"),
                        args.Get("interfaceType", null), args.Get("interfaceFolder", null));
                case "tia.project.testsuite.run":
                    return RunTests(portal, portalType, args.Get("path", null), ParseKind(args.Get("objectType", null)),
                        ReadNames(args.Get("name", null), args.Get("names", null)), args.AsBool("all", false), args.AsBool("problemsOnly", false),
                        args.AsBool("trustCertificate", false));
                case "tia.project.testsuite.master_copy.create":
                    return CreateMasterCopy(portal, portalType, args.Get("path", null), ParseKind(args.Get("objectType", null)),
                        Required(args.Get("name", null), "name"), args.Get("library", null), args.Get("targetFolder", null));
                case "tia.project.testsuite.master_copy.instantiate":
                    return CreateFromMasterCopy(portal, portalType, args.Get("path", null), ParseKind(args.Get("objectType", null)),
                        Required(args.Get("masterCopyName", null), "masterCopyName"), args.Get("library", null), args.Get("sourceFolder", null),
                        args.Get("newName", null));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown Test Suite method: " + method + ".");
            }
        }

        // ----- list, get, files -------------------------------------------------------------------------------------

        private static object ListObjects(object service, string objectType)
        {
            var kinds = string.IsNullOrWhiteSpace(objectType) ? Kinds : new[] { ParseKind(objectType) };
            var items = new List<object>();
            var unavailable = new List<string>();
            foreach (var kind in kinds)
            {
                if (!Supports(service, kind))
                {
                    if (kinds.Length == 1)
                    {
                        throw NoTestSets();
                    }

                    unavailable.Add(kind.Name);
                    continue;
                }

                items.AddRange(Enumerate(Composition(service, kind)).Select(o => Describe(o, kind)));
            }

            return new { count = items.Count, objects = items, notInThisVersion = unavailable.Count == 0 ? null : unavailable };
        }

        private static object GetObject(object service, ObjectKind kind, string name)
        {
            var item = Require(service, kind, name);
            if (kind.Name == "testSet")
            {
                return new
                {
                    @object = Describe(item, kind),
                    content = (string)null,
                    note = "Openness has no SaveToFile for test sets; export a test set in TIA Portal (context menu, Export)."
                };
            }

            return new { @object = Describe(item, kind), content = ReadContent(item, kind), note = (string)null };
        }

        /// <summary>The text SaveToFile writes for the object.</summary>
        private static string ReadContent(object item, ObjectKind kind)
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "testsuite", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var file = new FileInfo(Path.Combine(directory, "object" + kind.Extensions[0]));
                Save(item, kind, NameOf(item), file);
                return File.ReadAllText(file.FullName);
            }
            finally
            {
                DeleteDirectory(directory);
            }
        }

        private static object ExportObjects(object service, ObjectKind kind, IReadOnlyList<string> names, string targetPath, bool overwrite)
        {
            if (kind.Name == "testSet")
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness has no export (SaveToFile) for application test sets.",
                    "Export a test set in TIA Portal (context menu, Export). The test cases export with objectType testCase.");
            }

            var items = names.Count == 0
                ? Enumerate(Composition(service, kind)).ToList()
                : names.Select(n => Require(service, kind, n)).ToList();
            var target = Path.GetFullPath(targetPath.Trim());
            var isFile = kind.Extensions.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase) && !Directory.Exists(target);
            if (isFile && items.Count != 1)
            {
                throw new ArgumentException("targetPath is a file but " + items.Count + " objects are exported; pass a folder or one name.");
            }

            var files = items.Select(i => isFile ? target : Path.Combine(target, NameOf(i) + kind.Extensions[0])).ToList();
            var existing = files.Where(File.Exists).ToList();
            if (existing.Count > 0 && !overwrite)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file already exists: " + string.Join(", ", existing) + ".",
                    "Pass overwrite true to replace it, or another targetPath.");
            }

            Directory.CreateDirectory(isFile ? Path.GetDirectoryName(target) : target);
            var results = new List<object>();
            for (var i = 0; i < items.Count; i++)
            {
                TiaMcpCallContext.ThrowIfCancellationRequested();
                Export(items[i], kind, files[i]);
                results.Add(new { name = NameOf(items[i]), file = files[i] });
            }

            return new { exported = results.Count, files = results };
        }

        /// <summary>Exports to a temporary file first, so a failed export never costs the file that is replaced.</summary>
        private static void Export(object item, ObjectKind kind, string file)
        {
            var temporary = Path.Combine(Path.GetDirectoryName(file) ?? string.Empty, Guid.NewGuid().ToString("N") + kind.Extensions[0]);
            try
            {
                Save(item, kind, NameOf(item), new FileInfo(temporary));
                File.Copy(temporary, file, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        private static void Save(object item, ObjectKind kind, string name, FileInfo file)
        {
            var saved = Invoke(item, "SaveToFile", file);
            file.Refresh();
            if ((saved is bool ok && !ok) || !file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, kind.Label + " '" + name + "' could not be exported (SaveToFile returned false).");
            }
        }

        private static object ImportObjects(object service, ObjectKind kind, string sourcePath, string content, string importMode, string loadOptions)
        {
            RequireSupport(service, kind);
            if (string.IsNullOrWhiteSpace(sourcePath) == string.IsNullOrWhiteSpace(content))
            {
                throw new ArgumentException("Pass either sourcePath (file or folder) or content (the text of the file).");
            }

            var mode = ParseEnum(RequireType("Siemens.Engineering.ImportOptions"), importMode, "importMode", "None");
            var options = ParseEnum(RequireType(Namespace + kind.LoadOptionsTypeName), loadOptions, "loadOptions", "None");
            string temporary = null;
            try
            {
                List<string> files;
                if (!string.IsNullOrWhiteSpace(content))
                {
                    temporary = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "testsuite", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(temporary);
                    var file = Path.Combine(temporary, "import" + kind.Extensions[0]);
                    File.WriteAllText(file, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                    files = new List<string> { file };
                }
                else
                {
                    files = ImportFiles(sourcePath, kind);
                }

                var results = new List<object>();
                var failed = 0;
                for (var i = 0; i < files.Count; i++)
                {
                    TiaMcpCallContext.ThrowIfCancellationRequested();
                    var shown = temporary == null ? files[i] : "content";
                    try
                    {
                        var created = LoadFromFile(service, kind, new FileInfo(files[i]), mode, options, shown);
                        if (created.Count == 0)
                        {
                            throw new TiaMcpException(McpErrorCodes.ImportFailed, "TIA Portal imported no object from " + shown + ".",
                                "Compare the content with TiaTestSuite(get) of an existing object; tia-mcp://docs/test-suite shows the formats.");
                        }

                        results.Add(new { file = shown, imported = created.Select(o => Describe(o, KindOf(o) ?? kind)).ToList(), error = (string)null });
                    }
                    catch (Exception ex) when (files.Count > 1 && !(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                    {
                        failed++;
                        results.Add(new { file = shown, imported = (List<object>)null, error = TiaOpennessPlcSoftwareOperations.DescribeError(Translate(ex) ?? ex) });
                    }
                }

                return new { files = files.Count, failed, results };
            }
            finally
            {
                if (temporary != null)
                {
                    DeleteDirectory(temporary);
                }
            }
        }

        private static List<object> LoadFromFile(object service, ObjectKind kind, FileInfo file, object mode, object options, string shown)
        {
            // A test set file holds the set with its test cases, so its LoadFromFile belongs to the group.
            var owner = kind.Name == "testSet" ? Property(service, kind.GroupProperty) : Composition(service, kind);
            try
            {
                return Enumerate(Invoke(owner, "LoadFromFile", file, mode, options)).ToList();
            }
            catch (Exception ex) when (!(ex is TiaMcpException) && Translate(ex) == null && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                throw ImportError(TiaOpennessPlcSoftwareOperations.DescribeError(ex), shown);
            }
        }

        internal static TiaMcpException ImportError(string message, string shown)
        {
            return message.IndexOf("already contains", StringComparison.OrdinalIgnoreCase) >= 0
                ? new TiaMcpException(McpErrorCodes.AlreadyExists, "An object with the name in " + shown + " already exists. " + message,
                    "Pass importMode Override to replace it, or change the name in the file content.")
                : new TiaMcpException(McpErrorCodes.ImportFailed, "TIA Portal did not import " + shown + ". " + message,
                    "Compare the content with " + McpServerInstructions.TestSuiteResourceUri + " or with TiaTestSuite(get) of an existing object. "
                    + "If the name already exists pass importMode Override; loadOptions can skip invalid parts.");
        }

        private static List<string> ImportFiles(string sourcePath, ObjectKind kind)
        {
            var path = Path.GetFullPath(sourcePath.Trim());
            if (Directory.Exists(path))
            {
                var files = Directory.GetFiles(path)
                    .Where(f => kind.Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return files.Count > 0
                    ? files
                    : throw new TiaMcpException(McpErrorCodes.NotFound, "The folder " + path + " has no " + string.Join("/", kind.Extensions) + " file.",
                        "objectType " + kind.Name + " imports " + string.Join("/", kind.Extensions) + " files.");
            }

            if (!File.Exists(path))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Import file not found: " + path + ".", "Pass an existing file or folder as sourcePath, or the text as content.");
            }

            return new List<string> { path };
        }

        // ----- change -----------------------------------------------------------------------------------------------

        private static object RenameObject(object service, ObjectKind kind, string name, string newName)
        {
            var item = Require(service, kind, name);
            var checkedName = CheckName(newName);
            var other = Find(service, kind, checkedName);
            if (other != null && !string.Equals(NameOf(item), NameOf(other), StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, kind.Label + " '" + checkedName + "' already exists.");
            }

            var before = NameOf(item);
            RequireRename(item.GetType(), kind);
            SetProperty(item, "Name", checkedName);
            return new { renamed = true, before, @object = Describe(item, kind) };
        }

        /// <summary>
        /// Setting SystemTestCase.Name ends the TIA Portal V19 process, with every unsaved change. V19 is recognized by the
        /// missing SystemTestCase.Delete.
        /// </summary>
        internal static void RequireRename(Type itemType, ObjectKind kind)
        {
            if (kind.Name == "systemTest" && itemType.GetMethod("Delete", Type.EmptyTypes) == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    "System tests cannot be renamed through Openness in TIA Portal V19: setting the name ends the TIA Portal process.",
                    "Rename it in TIA Portal, or import its text from TiaTestSuite(get) with the new name in the TEST_CASE line; nothing was changed.");
            }
        }

        private static object DeleteObjects(object service, ObjectKind kind, IReadOnlyList<string> names)
        {
            RequireNames(names);
            var items = names.Select(n => Require(service, kind, n)).ToList();
            var deleted = new List<string>();
            foreach (var item in items)
            {
                var name = NameOf(item);
                Delete(item, kind, name);
                deleted.Add(name);
            }

            return new { deleted = deleted.Count, names = deleted };
        }

        private static void Delete(object item, ObjectKind kind, string name)
        {
            if (item.GetType().GetMethod("Delete", Type.EmptyTypes) != null)
            {
                Invoke(item, "Delete");
                return;
            }

            // Openness V19 has no SystemTestCase.Delete().
            throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, kind.Label + " '" + name + "' cannot be deleted: this Openness version has no Delete for it (V20 or newer).",
                "Delete it in TIA Portal, or replace its content with TiaTestSuite(import) and importMode Override.");
        }

        private static object ShowInEditor(object service, ObjectKind kind, string name)
        {
            if (kind.Name == "systemTest")
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness has no ShowInEditor for system test cases.",
                    "TiaTestSuite(get) returns the content of the system test case.");
            }

            var item = Require(service, kind, name);
            Invoke(item, "ShowInEditor");
            return new { shown = true, @object = Describe(item, kind) };
        }

        // ----- scope ------------------------------------------------------------------------------------------------

        private static object SetRuleSetScope(
            object portal, Type portalType, string projectKey, string name, string scope, string scopeMode, string copyFrom)
        {
            var service = Service(portal, portalType, projectKey);
            var kind = ParseKind("ruleSet");
            var ruleSet = Require(service, kind, name);
            if (string.IsNullOrWhiteSpace(scope) == string.IsNullOrWhiteSpace(copyFrom))
            {
                throw new ArgumentException("Pass either scope (JSON array of scope objects) or copyFrom (another rule set).");
            }

            if (!string.IsNullOrWhiteSpace(copyFrom))
            {
                // RuleSet.CopyScope writes the scope of the called rule set to the one passed.
                var source = Require(service, kind, copyFrom);
                EnsureTrue(Invoke(source, "CopyScope", ruleSet), "CopyScope", name);
                return new { updated = true, ruleSet = NameOf(ruleSet), copiedFrom = NameOf(source), mode = (string)null, scope = (List<string>)null };
            }

            var updateOptions = ParseEnum(RequireType(Namespace + "StyleGuide.UpdateOptions"), scopeMode, "scopeMode", "Override");
            var engineeringObject = RequireType("Siemens.Engineering.IEngineeringObject");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(engineeringObject));
            var labels = new List<string>();
            foreach (var entry in McpBulkArguments.ParseObjectList(scope, "scope"))
            {
                foreach (var scopeObject in ResolveScopeObjects(portal, portalType, projectKey, entry, labels))
                {
                    list.Add(scopeObject);
                }
            }

            EnsureTrue(Invoke(ruleSet, "SetScope", updateOptions, list), "SetScope", name);
            return new { updated = true, ruleSet = NameOf(ruleSet), copiedFrom = (string)null, mode = updateOptions.ToString(), scope = labels };
        }

        /// <summary>One scope entry of a rule set, e.g. {"kind":"blocks","device":"PLC_1","groupPath":"Drives"}.</summary>
        private static object[] ResolveScopeObjects(
            object portal, Type portalType, string projectKey, List<KeyValuePair<string, string>> entry, ICollection<string> labels)
        {
            CheckScopeKeys(entry);
            var kind = (McpBulkArguments.Get(entry, "kind") ?? string.Empty).Trim();
            var device = McpBulkArguments.Get(entry, "device");
            var groupPath = NormalizePath(McpBulkArguments.Get(entry, "groupPath"));
            var unitName = McpBulkArguments.Get(entry, "unit");
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            switch (kind.ToLowerInvariant())
            {
                case "project":
                    labels.Add("project");
                    return new[] { project };
                case "devicegroup":
                    if (!TiaOpennessDeviceOperations.TryFindDeviceUserGroupByPath(project, groupPath, out var group, out var hint))
                    {
                        throw new TiaMcpException(McpErrorCodes.NotFound, "Device group not found: " + groupPath + ". " + hint, "TiaDevice(groupList) lists the device groups.");
                    }

                    labels.Add("deviceGroup " + groupPath);
                    return new[] { group };
            }

            var software = PlcSoftware(portal, portalType, projectKey, device, out var softwareName);
            var owner = software;
            var label = softwareName;
            switch (kind.ToLowerInvariant())
            {
                case "device":
                    labels.Add("device " + softwareName);
                    return new[]
                    {
                        CpuItem(software) ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "No CPU device item found for PLC " + softwareName + ".")
                    };
                case "units":
                    labels.Add("units of " + softwareName);
                    return new[] { UnitGroup(software, softwareName) };
                case "unit":
                    labels.Add("unit " + softwareName + "/" + unitName);
                    // The help lists UnitGroup.Units[x], but SetScope refuses the unit itself; its three groups are accepted.
                    var unit = Unit(software, softwareName, unitName);
                    return new[] { Property(unit, "BlockGroup"), Property(unit, "TypeGroup"), Property(unit, "TagTableGroup") };
            }

            if (!string.IsNullOrWhiteSpace(unitName))
            {
                owner = Unit(software, softwareName, unitName);
                label += "/" + unitName.Trim();
            }

            string property;
            switch (kind.ToLowerInvariant())
            {
                case "blocks":
                    property = "BlockGroup";
                    break;
                case "types":
                    property = "TypeGroup";
                    break;
                case "tagtables":
                    property = "TagTableGroup";
                    break;
                default:
                    throw new ArgumentException("scope kind '" + kind + "' is unknown; use project, deviceGroup, device, blocks, types, tagTables, units or unit.");
            }

            var current = Property(owner, property);
            foreach (var segment in groupPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Enumerate(Property(current, "Groups")).FirstOrDefault(g => string.Equals(NameOf(g), segment, StringComparison.OrdinalIgnoreCase))
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Group '" + segment + "' of " + groupPath + " not found in " + kind + " of " + label + ".",
                        "TiaPlcSoftware(groupList) lists the groups of the PLC.");
            }

            labels.Add(kind + " " + label + (groupPath.Length == 0 ? string.Empty : "/" + groupPath));
            return new[] { current };
        }

        private static void CheckScopeKeys(IEnumerable<KeyValuePair<string, string>> entry)
        {
            var known = new[] { "kind", "device", "groupPath", "unit" };
            var unknown = entry.Select(p => p.Key).Where(k => !known.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
            if (unknown.Count > 0)
            {
                throw new ArgumentException("scope entry has unknown keys: " + string.Join(", ", unknown) + "; use kind, device, groupPath, unit.");
            }
        }

        private static object SetTestCaseScope(
            object portal, Type portalType, string projectKey, IReadOnlyList<string> names, string device, string instanceName, string executionMode)
        {
            RequireNames(names);
            var service = Service(portal, portalType, projectKey);
            var kind = ParseKind("testCase");
            var testCases = names.Select(n => Require(service, kind, n)).ToList();
            var software = PlcSoftware(portal, portalType, projectKey, device, out var softwareName);
            var external = ParseExecutionMode(executionMode, instanceName);
            foreach (var testCase in testCases)
            {
                object result;
                if (!external && string.IsNullOrWhiteSpace(executionMode))
                {
                    // Changes the PLC only; the test case keeps its execution mode and instance name.
                    result = Invoke(testCase, "SetScope", software);
                }
                else
                {
                    // SetScope refuses an empty instance name also for the system-managed mode, which does not use it.
                    var mode = Enum.Parse(RequireType(Namespace + "ApplicationTest.ExecutionMode"),
                        external ? "ExternallyManagedPLCSIMInstance" : "SystemManagedPLCSIMInstance");
                    result = Invoke(testCase, "SetScope", software, external ? instanceName.Trim() : softwareName, mode);
                }

                EnsureTrue(result, "SetScope", NameOf(testCase));
            }

            return new
            {
                updated = testCases.Count,
                device = softwareName,
                testCases = testCases.Select(t => DescribeWithMode(t, kind)).ToList()
            };
        }

        /// <summary>Openness has no property for the execution mode, so it comes from the exported text.</summary>
        private static object DescribeWithMode(object testCase, ObjectKind kind)
        {
            var entry = Describe(testCase, kind);
            var content = ReadContent(testCase, kind);
            var external = (FileProperty(content, "TEST_EXECUTION_MODE") ?? string.Empty).StartsWith("External", StringComparison.OrdinalIgnoreCase);
            entry["executionMode"] = external ? "external" : "systemManaged";
            if (external)
            {
                entry["instanceName"] = FileProperty(content, "PLCSIM_INSTANCE_NAME");
            }

            return entry;
        }

        /// <summary>A value of the PROPERTY section, e.g. SCOPE : "PLC_1"; null when missing or empty.</summary>
        internal static string FileProperty(string content, string name)
        {
            var match = Regex.Match(content ?? string.Empty, "^[ \\t]*" + Regex.Escape(name) + "[ \\t]*:[ \\t]*\"([^\"\\r\\n]*)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return match.Success ? NullIfEmpty(match.Groups[1].Value) : null;
        }

        /// <summary>True for an externally managed PLCSIM instance; an instance name without a mode means external.</summary>
        internal static bool ParseExecutionMode(string executionMode, string instanceName)
        {
            var hasInstance = !string.IsNullOrWhiteSpace(instanceName);
            bool external;
            switch ((executionMode ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "":
                    return hasInstance;
                case "external":
                case "externallymanagedplcsiminstance":
                    external = true;
                    break;
                case "systemmanaged":
                case "systemmanagedplcsiminstance":
                    external = false;
                    break;
                default:
                    throw new ArgumentException("executionMode must be systemManaged or external.");
            }

            if (external && !hasInstance)
            {
                throw new ArgumentException("executionMode external needs instanceName, the running S7-PLCSIM Advanced instance (TiaPlcSim(list)).");
            }

            if (!external && hasInstance)
            {
                throw new ArgumentException("instanceName belongs to executionMode external; systemManaged starts its own instance.");
            }

            return external;
        }

        private static object SetSystemTestScope(object service, IReadOnlyList<string> names, string serverAddress, string interfaceType, string interfaceFolder)
        {
            RequireNames(names);
            HostOf(serverAddress);
            var kind = ParseKind("systemTest");
            var testCases = names.Select(n => Require(service, kind, n)).ToList();
            var type = ParseEnum(RequireType(Namespace + "SystemTest.ServerInterfaces"), interfaceType, "interfaceType", "StandardSIMATIC");
            DirectoryInfo folder = null;
            if (!string.IsNullOrWhiteSpace(interfaceFolder))
            {
                folder = new DirectoryInfo(Path.GetFullPath(interfaceFolder.Trim()));
                if (!folder.Exists)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "interfaceFolder not found: " + folder.FullName + ".",
                        "Pass the folder with the exported OPC UA server interface files (.xml).");
                }
            }

            foreach (var testCase in testCases)
            {
                if (folder == null)
                {
                    Invoke(testCase, "SetScope", serverAddress.Trim(), type);
                    continue;
                }

                try
                {
                    Invoke(testCase, "SetScope", serverAddress.Trim(), type, folder);
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && Translate(ex) == null && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    throw new TiaMcpException(McpErrorCodes.OpennessError, TiaOpennessPlcSoftwareOperations.DescribeError(ex),
                        "interfaceFolder must hold the OPC UA server interface files (.xml) that fit interfaceType: "
                        + "TiaDeviceItem(featureExport) with exportKind opcUaNodeset for StandardSIMATIC, "
                        + "TiaPlcSoftware(opcUaInterfaceExport) with interfaceKind simatic for UserDefined.");
                }
            }

            return new { updated = testCases.Count, testCases = testCases.Select(t => Describe(t, kind)).ToList() };
        }

        // ----- run --------------------------------------------------------------------------------------------------

        private static object RunTests(
            object portal, Type portalType, string projectKey, ObjectKind kind, IReadOnlyList<string> names, bool all, bool problemsOnly,
            bool trustCertificate)
        {
            var service = Service(portal, portalType, projectKey);
            RequireSupport(service, kind);
            if (all == names.Count > 0)
            {
                throw new ArgumentException("Pass name or names, or all true for every " + kind.Name + ".");
            }

            var items = all
                ? Enumerate(Composition(service, kind)).ToList()
                : names.Select(n => Require(service, kind, n)).ToList();
            if (items.Count == 0)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "The project has no " + kind.Name + " to run.", "Import one with TiaTestSuite(import).");
            }

            if (kind.Name == "systemTest")
            {
                // A system test writes values to the OPC UA server, i.e. to a real CPU unless it is a simulation.
                foreach (var item in items)
                {
                    RefuseUnlessAllowed(NameOf(item), TryProperty(item, "OPCUAServerAddress")?.ToString());
                }
            }

            var group = Property(service, kind.GroupProperty);
            var executor = TiaOpennessDeviceOperations.InvokeGetServiceAny(group, RequireType(Namespace + kind.ExecutorTypeName))
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "TIA Portal offers no executor for " + kind.Name + ".",
                    "Check that Test Suite Advanced is installed and licensed for this TIA Portal version.");
            var started = DateTime.UtcNow;
            object results;
            var legitimation = new List<object>();
            var legitimationIssues = new List<string>();
            var scopes = new List<IDisposable>();
            try
            {
                if (kind.GroupProperty == "ApplicationTestGroup")
                {
                    // The cases of a test set are not readable, so a test set listens on the PLCs of all test cases.
                    var testCases = kind.Name == "testCase" ? items : Enumerate(Composition(service, ParseKind("testCase"))).ToList();
                    var plcNames = testCases.Select(t => TryInvoke(t, "GetScope")?.ToString()).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
                    scopes.AddRange(TiaOpennessPlcSoftwareOperations.AttachOnlineLegitimation(
                        portal, portalType, projectKey, plcNames, trustCertificate, legitimation, legitimationIssues));
                }

                results = Run(executor, kind, items);
            }
            finally
            {
                scopes.ForEach(s => s.Dispose());
            }

            var state = TryProperty(results, "State")?.ToString();
            var errors = TryProperty(results, "ErrorCount");
            var passed = Passed(kind.Name, state, errors as int?);
            return new
            {
                passed,
                state,
                errorCount = errors,
                warningCount = TryProperty(results, "WarningCount"),
                objects = items.Select(NameOf).ToList(),
                durationSeconds = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1),
                hint = passed ? null : RunHint(legitimationIssues, Descriptions(results)),
                // Every test case starts its own instance with its own certificate; one entry per PLC and answer is enough.
                legitimation = legitimation.Count == 0
                    ? null
                    : legitimation.GroupBy(l => TryProperty(l, "plcName") + "|" + TryProperty(l, "configuration") + "|" + TryProperty(l, "action"))
                        .Select(g => g.First()).ToList(),
                messages = Messages(results, problemsOnly, null)
            };
        }

        /// <summary>
        /// TIA Portal adds warnings to tests that passed, e.g. for a WAIT shorter than the publishing interval of the OPC UA server.
        /// In a style guide a warning is a violated rule, so there it does not count as passed.
        /// </summary>
        internal static bool Passed(string kindName, string state, int? errorCount)
        {
            return state == "Success" || state == "Information"
                || (state == "Warning" && errorCount == 0 && kindName != "ruleSet");
        }

        /// <summary>The way out for a run that did not start on S7-PLCSIM Advanced; null when the messages say enough.</summary>
        internal static string RunHint(IReadOnlyCollection<string> legitimationIssues, IEnumerable<string> descriptions)
        {
            if (legitimationIssues.Count > 0)
            {
                return "The S7-PLCSIM Advanced instance that TIA Portal started asked for a confirmation: "
                    + string.Join("; ", legitimationIssues.Distinct()) + ". legitimation shows the certificate; repeat the run with "
                    + "trustCertificate true.";
            }

            return descriptions.Any(d => d.IndexOf("Unable to communicate with PLCSIM Advanced", StringComparison.OrdinalIgnoreCase) >= 0)
                ? "The systemManaged mode needs the network mode Softbus: switch off all instances, then TiaPlcSim(configure) with networkMode Softbus. "
                    + "With TCP/IP use your own instance: TiaTestSuite(testCaseScopeSet) with instanceName."
                : null;
        }

        private static IEnumerable<string> Descriptions(object node)
        {
            foreach (var message in Enumerate(Property(node, "Messages")))
            {
                yield return TryProperty(message, "Description")?.ToString() ?? string.Empty;
                foreach (var nested in Descriptions(message))
                {
                    yield return nested;
                }
            }
        }

        private static object Run(object executor, ObjectKind kind, IReadOnlyList<object> items)
        {
            if (items.Count == 1)
            {
                return Invoke(executor, "Run", items[0]);
            }

            var typed = Array.CreateInstance(RequireType(Namespace + kind.TypeName), items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                typed.SetValue(items[i], i);
            }

            return Invoke(executor, "Run", typed);
        }

        /// <summary>The message tree without empty fields; a nested time appears only when it differs from its parent.</summary>
        private static List<object> Messages(object parent, bool problemsOnly, string parentTime)
        {
            var list = new List<object>();
            foreach (var message in Enumerate(TryProperty(parent, "Messages")))
            {
                var state = TryProperty(message, "State")?.ToString();
                var time = TryProperty(message, "DateTime") is DateTime value ? value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) : null;
                var nested = Messages(message, problemsOnly, time);
                if (problemsOnly && nested.Count == 0 && (state == "Success" || state == "Information"))
                {
                    continue;
                }

                var entry = new Dictionary<string, object> { ["state"] = state };
                AddText(entry, "path", TryProperty(message, "Path")?.ToString());
                AddText(entry, "description", TryProperty(message, "Description")?.ToString());
                AddText(entry, "timeUtc", time == parentTime ? null : time);
                if (nested.Count > 0)
                {
                    entry["errorCount"] = TryProperty(message, "ErrorCount");
                    entry["warningCount"] = TryProperty(message, "WarningCount");
                    entry["messages"] = nested;
                }

                list.Add(entry);
            }

            return list;
        }

        private static void AddText(IDictionary<string, object> entry, string key, string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                entry[key] = text;
            }
        }

        private static void RefuseUnlessAllowed(string name, string serverAddress)
        {
            if (string.IsNullOrWhiteSpace(serverAddress))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "System test case '" + name + "' has no OPC UA server address.",
                    "Set it with TiaTestSuite(systemTestScopeSet).");
            }

            var host = HostOf(serverAddress);
            string[] addresses;
            if (AllowedTargetAddresses.IsValidEntry(host))
            {
                addresses = new[] { host };
            }
            else
            {
                try
                {
                    // TIA Portal resolves the name itself, so every address the name has must be allowed.
                    addresses = Dns.GetHostAddresses(host).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToArray();
                }
                catch (Exception ex) when (ex is SocketException || ex is ArgumentException)
                {
                    throw new TiaMcpException(McpErrorCodes.PlcConnectionFailed, "The OPC UA server name '" + host + "' could not be resolved: " + ex.Message,
                        "Use the IPv4 address in TiaTestSuite(systemTestScopeSet), e.g. opc.tcp://192.168.0.1:4840.");
                }
            }

            AllowedTargetAddresses.Refuse(addresses, "TiaTestSuite(run, systemTest)", AllowedTargetAddresses.OnlineAccess.Write);
        }

        /// <summary>The host of opc.tcp://server:port/path.</summary>
        internal static string HostOf(string serverAddress)
        {
            if (Uri.TryCreate((serverAddress ?? string.Empty).Trim(), UriKind.Absolute, out var uri)
                && string.Equals(uri.Scheme, "opc.tcp", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(uri.Host))
            {
                return uri.Host;
            }

            throw new ArgumentException("serverAddress must look like opc.tcp://192.168.0.1:4840, got '" + serverAddress + "'.");
        }

        // ----- master copies ----------------------------------------------------------------------------------------

        private static object CreateMasterCopy(
            object portal, Type portalType, string projectKey, ObjectKind kind, string name, string library, string targetFolder)
        {
            if (kind.Name == "testSet")
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness has no master copies of application test sets.",
                    "Drag the test set into the library in TIA Portal, or keep its .ttst file and import it with TiaTestSuite(import).");
            }

            var item = Require(Service(portal, portalType, projectKey), kind, name);
            var root = MasterCopyRoot(portal, portalType, projectKey, library);
            var createdFolders = new List<string>();
            var folder = TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, targetFolder, create: true, createdFolders: createdFolders);
            var copy = Invoke(Property(folder, "MasterCopies"), "Create", item);
            return new
            {
                created = true,
                masterCopyName = NameOf(copy),
                targetFolder = NullIfEmpty(NormalizePath(targetFolder)),
                createdFolders = createdFolders.Count == 0 ? null : createdFolders
            };
        }

        private static object CreateFromMasterCopy(
            object portal, Type portalType, string projectKey, ObjectKind kind, string masterCopyName, string library, string sourceFolder, string newName)
        {
            var service = Service(portal, portalType, projectKey);
            var composition = Composition(service, kind);
            if (kind.Name == "testSet")
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness cannot create a " + kind.Name + " from a master copy.",
                    "Drag the master copy into the project in TIA Portal, or import the file with TiaTestSuite(import).");
            }

            var checkedName = string.IsNullOrWhiteSpace(newName) ? null : CheckName(newName);
            if (checkedName != null && Find(service, kind, checkedName) != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, kind.Label + " '" + checkedName + "' already exists.");
            }

            if (checkedName != null && kind.Name == "systemTest")
            {
                RequireRename(RequireType(Namespace + "SystemTest.SystemTestCase"), kind);
            }

            var root = MasterCopyRoot(portal, portalType, projectKey, library);
            var folder = TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, sourceFolder, create: false)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy folder not found: " + sourceFolder + ".", ListMasterCopiesHint);
            var copy = Enumerate(Property(folder, "MasterCopies"))
                .FirstOrDefault(c => string.Equals(NameOf(c), masterCopyName.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy '" + masterCopyName.Trim() + "' not found in "
                    + (string.IsNullOrWhiteSpace(sourceFolder) ? "the root folder" : sourceFolder.Trim()) + ".", ListMasterCopiesHint);
            object created;
            try
            {
                created = Invoke(composition, "CreateFrom", copy);
            }
            catch (Exception ex) when (!(ex is TiaMcpException) && Translate(ex) == null && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, TiaOpennessPlcSoftwareOperations.DescribeError(ex),
                    "Check that the master copy '" + NameOf(copy) + "' holds a " + kind.Name + "; objectType must match its content.");
            }

            if (checkedName != null)
            {
                SetProperty(created, "Name", checkedName);
            }

            return new { created = true, @object = Describe(created, kind) };
        }

        internal const string ListMasterCopiesHint =
            "TiaProjectLibrary(masterCopiesList) and TiaLibraryContent(masterCopiesList) list the master copies with their folder.";

        internal static object MasterCopyRoot(object portal, Type portalType, string projectKey, string library)
        {
            var owner = string.IsNullOrWhiteSpace(library)
                ? TiaOpennessProjectLibraryOperations.GetProjectLibraryObject(portal, portalType, projectKey)
                : TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(portal, portalType, library, out _);
            return Property(owner, "MasterCopyFolder");
        }

        // ----- resolve ----------------------------------------------------------------------------------------------

        private static object Service(object portal, Type portalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var type = FindType(Namespace + "TestSuiteService")
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "This TIA Portal version has no Test Suite Openness API.",
                    "TiaTestSuite needs TIA Portal V19 or newer with TIA Portal Test Suite Advanced.");
            return TiaOpennessDeviceOperations.InvokeGetServiceAny(project, type)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no TestSuiteService.",
                    "Install TIA Portal Test Suite Advanced for this TIA Portal version.");
        }

        internal static ObjectKind ParseKind(string objectType)
        {
            return Kinds.FirstOrDefault(k => string.Equals(k.Name, (objectType ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("objectType must be ruleSet, testCase, testSet or systemTest" + (string.IsNullOrWhiteSpace(objectType) ? "." : ", got '" + objectType.Trim() + "'."));
        }

        private static ObjectKind KindOf(object item)
        {
            return Kinds.FirstOrDefault(k => string.Equals(item.GetType().FullName, Namespace + k.TypeName, StringComparison.Ordinal));
        }

        private static bool Supports(object service, ObjectKind kind)
        {
            return Property(service, kind.GroupProperty)?.GetType().GetProperty(kind.CompositionProperty) != null;
        }

        private static void RequireSupport(object service, ObjectKind kind)
        {
            if (!Supports(service, kind))
            {
                throw NoTestSets();
            }
        }

        private static TiaMcpException NoTestSets()
        {
            return new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "Application test sets need TIA Portal V20 or newer.",
                "In V19 run several test cases in one call: TiaTestSuite(run) with objectType testCase and names.");
        }

        private static object Composition(object service, ObjectKind kind)
        {
            return Property(Property(service, kind.GroupProperty), kind.CompositionProperty);
        }

        private static object Find(object service, ObjectKind kind, string name)
        {
            return Enumerate(Composition(service, kind)).FirstOrDefault(o => string.Equals(NameOf(o), name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static object Require(object service, ObjectKind kind, string name)
        {
            RequireSupport(service, kind);
            var item = Find(service, kind, name);
            if (item != null)
            {
                return item;
            }

            var available = Enumerate(Composition(service, kind)).Select(NameOf).Take(30).ToList();
            throw new TiaMcpException(McpErrorCodes.NotFound,
                kind.Label + " not found: " + name.Trim() + ". Available: " + (available.Count == 0 ? "(none)" : string.Join(", ", available)) + ".",
                "TiaTestSuite(list) lists the objects.");
        }

        private static Dictionary<string, object> Describe(object item, ObjectKind kind)
        {
            var entry = new Dictionary<string, object> { ["objectType"] = kind.Name, ["name"] = NameOf(item) };
            if (kind.Name == "testCase")
            {
                entry["scope"] = NullIfEmpty(TryInvoke(item, "GetScope")?.ToString());
            }

            if (kind.Name == "systemTest")
            {
                entry["serverAddress"] = NullIfEmpty(TryProperty(item, "OPCUAServerAddress")?.ToString());
                entry["interfaceType"] = TryProperty(item, "OPCUAServerInterfaceType")?.ToString();
                entry["interfaceFolder"] = (TryProperty(item, "OPCUAServerInterfaceFolderPath") as DirectoryInfo)?.FullName;
            }

            return entry;
        }

        private static object PlcSoftware(object portal, Type portalType, string projectKey, string device, out string softwareName)
        {
            return TiaOpennessPlcSoftwareOperations.ResolvePlcObjectForService(
                portal, portalType, projectKey, device, "plcSoftware", null, null, MethodPrefix + "scope", out softwareName);
        }

        private static object CpuItem(object software)
        {
            var current = TryProperty(software, "Parent");
            for (var depth = 0; current != null && depth < 4; depth++)
            {
                if (current.GetType().Name.StartsWith("DeviceItem", StringComparison.Ordinal))
                {
                    return current;
                }

                current = TryProperty(current, "Parent");
            }

            return null;
        }

        private static object UnitGroup(object software, string softwareName)
        {
            var providerType = FindType("Siemens.Engineering.SW.Units.PlcUnitProvider");
            var provider = providerType == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(software, providerType);
            return provider == null
                ? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PLC " + softwareName + " does not support software units.")
                : Property(provider, "UnitGroup");
        }

        private static object Unit(object software, string softwareName, string unitName)
        {
            if (string.IsNullOrWhiteSpace(unitName))
            {
                throw new ArgumentException("scope kind unit needs unit, the name of the software unit.");
            }

            var group = UnitGroup(software, softwareName);
            return Enumerate(Property(group, "Units")).Concat(Enumerate(TryProperty(group, "SafetyUnits")))
                .FirstOrDefault(u => string.Equals(NameOf(u), unitName.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Software unit not found: " + unitName.Trim() + " in " + softwareName + ".",
                    "TiaPlcSoftware(unitList) lists the software units.");
        }

        // ----- arguments --------------------------------------------------------------------------------------------

        internal static IReadOnlyList<string> ReadNames(string name, string names)
        {
            var hasName = !string.IsNullOrWhiteSpace(name);
            var hasNames = !string.IsNullOrWhiteSpace(names);
            if (hasName && hasNames)
            {
                throw new ArgumentException("Pass name or names, not both.");
            }

            return hasName
                ? new List<string> { name.Trim() }
                : HmiUnifiedXmlFormat.ParseStringList(names).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void RequireNames(IReadOnlyList<string> names)
        {
            if (names.Count == 0)
            {
                throw new ArgumentException("args.name or args.names is required.");
            }
        }

        /// <summary>Name rules of the Test Suite help: at most 125 characters, no leading blank, none of &lt; &gt; : " / \ | ? *.</summary>
        internal static string CheckName(string name)
        {
            var text = (name ?? string.Empty).Trim();
            if (text.Length == 0 || text.Length > MaxNameLength || text.IndexOfAny(ForbiddenNameChars) >= 0)
            {
                throw new ArgumentException("newName must have 1 to " + MaxNameLength + " characters without " + string.Join(" ", ForbiddenNameChars) + ".");
            }

            return text;
        }

        internal static object ParseEnum(Type enumType, string text, string argument, string @default)
        {
            var parts = (string.IsNullOrWhiteSpace(text) ? @default : text).Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            var names = Enum.GetNames(enumType);
            var matched = parts.Select(p => names.FirstOrDefault(n => string.Equals(n, p, StringComparison.OrdinalIgnoreCase))).ToList();
            var isFlags = enumType.IsDefined(typeof(FlagsAttribute), false);
            if (matched.Count == 0 || matched.Contains(null) || (matched.Count > 1 && !isFlags))
            {
                throw new ArgumentException(argument + " must be " + (isFlags ? "one or several of " : "one of ") + string.Join(", ", names) + ", got '" + text + "'.");
            }

            return Enum.Parse(enumType, string.Join(", ", matched));
        }

        // ----- errors -----------------------------------------------------------------------------------------------

        /// <summary>The Test Suite exceptions with a hint that says what to do; null for every other exception.</summary>
        internal static TiaMcpException Translate(Exception exception)
        {
            var ex = TiaOpennessExceptionClassifier.Unwrap(exception) ?? exception;
            switch (ex?.GetType().Name)
            {
                case "LicenseNotFoundException":
                    return new TiaMcpException(McpErrorCodes.OperationNotSupported, "Test Suite Advanced has no license: " + ex.Message,
                        "The user has to install the license, or start the trial license in the TIA Portal dialog that opens when a test object is first used there.");
                case "SupportSimulationNotEnabledException":
                    return new TiaMcpException(McpErrorCodes.OperationNotSupported, ex.Message,
                        "Enable simulation with TiaDevice(plcSimulationSet) enabled true, compile the PLC with TiaPlcSoftware(compile), then run again.");
                case "OPCUAServerAddressNotValidException":
                    return new TiaMcpException(McpErrorCodes.InvalidArgument, ex.Message, "serverAddress must look like opc.tcp://192.168.0.1:4840.");
                default:
                    return MissingPlcSim(ex);
            }
        }

        /// <summary>System-managed runs need exactly the S7-PLCSIM Advanced version of the TIA Portal version; the message names it in the UI language.</summary>
        private static TiaMcpException MissingPlcSim(Exception ex)
        {
            var version = Regex.Match(ex?.Message ?? string.Empty, "S7-PLCSIM Advanced (V[0-9]+)", RegexOptions.IgnoreCase);
            return version.Success
                ? new TiaMcpException(McpErrorCodes.OperationNotSupported, ex.Message,
                    "The systemManaged mode needs S7-PLCSIM Advanced " + version.Groups[1].Value + " with this TIA Portal version. With another version (V4.0 or later) installed, "
                    + "run the test cases in your own instance: TiaTestSuite(testCaseScopeSet) with instanceName; steps in tia-mcp://docs/test-suite.")
                : null;
        }

        private static void EnsureTrue(object result, string method, string name)
        {
            if (result is bool ok && !ok)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, method + " returned false for '" + name + "': TIA Portal did not take the scope over.",
                    "Check that the scope objects belong to this project and are supported (S7-1200/1500 PLC, no software controller for application tests).");
            }
        }

        // ----- reflection -------------------------------------------------------------------------------------------

        private static readonly Lazy<Func<string, Type>> TypeResolver = new Lazy<Func<string, Type>>(TiaVersionCapabilities.LoadedOpennessTypeResolver);

        internal static Type FindType(string fullName)
        {
            return TypeResolver.Value(fullName);
        }

        internal static Type RequireType(string fullName)
        {
            return FindType(fullName)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, fullName + " does not exist in this Openness version.");
        }

        internal static string NameOf(object item)
        {
            return TiaOpennessProjectOperations.GetStringProperty(item, "Name");
        }

        internal static string NullIfEmpty(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        internal static string NormalizePath(string path)
        {
            return (path ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        }

        internal static string Required(string value, string key)
        {
            return string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("args." + key + " is required.") : value;
        }

        private static void DeleteDirectory(string directory)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("Temporary folder " + directory + " was not deleted: " + ex.Message);
            }
        }

        internal static IEnumerable<object> Enumerate(object composition)
        {
            return composition is IEnumerable items ? items.Cast<object>().Where(i => i != null) : Enumerable.Empty<object>();
        }

        internal static object Property(object target, string name)
        {
            var property = target?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    (target?.GetType().Name ?? "null") + " has no property " + name + " in this Openness version.");
            try
            {
                return property.GetValue(target);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        internal static object TryProperty(object target, string name)
        {
            try
            {
                return target?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(target);
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        internal static void SetProperty(object target, string name, object value)
        {
            try
            {
                target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public).SetValue(target, value);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static object TryInvoke(object target, string name)
        {
            try
            {
                return Invoke(target, name);
            }
            catch (Exception ex) when (!TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                return null;
            }
        }

        internal static object Invoke(object target, string name, params object[] arguments)
        {
            var method = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == name && !m.IsGenericMethod && m.GetParameters().Length == arguments.Length)
                .FirstOrDefault(m => m.GetParameters().Select((p, i) => p.ParameterType.IsInstanceOfType(arguments[i])).All(ok => ok))
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    target.GetType().Name + "." + name + " is not available for these arguments in this Openness version.");
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }
    }
}
