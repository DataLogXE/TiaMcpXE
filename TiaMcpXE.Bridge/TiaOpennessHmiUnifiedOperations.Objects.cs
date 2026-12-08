// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Further WinCC Unified object families on <c>HmiSoftware</c>: data logs, alarm logs and audit trails
    /// (<c>HmiLogging</c>), logging tags (<c>HmiTag.LoggingTags</c>), text and graphic lists, global script modules
    /// (<c>HmiSoftware.Scripts</c>), system tags, OPC UA alarm types, tag table groups, and compiling the HMI software.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        /// <summary>One HmiSoftware composition handled by the generic list/get/create/delete/set operations.</summary>
        internal sealed class HmiObjectFamily
        {
            /// <summary>Bridge method segment, e.g. data_log.</summary>
            public string Segment;

            /// <summary>HmiSoftware property holding the composition, e.g. DataLogs.</summary>
            public string Composition;

            public string Label;

            /// <summary>Composition offers Create(string name).</summary>
            public bool CanCreate;

            /// <summary>Items offer Delete.</summary>
            public bool CanDelete;

            /// <summary>Only names are read (list); get is not offered.</summary>
            public bool NamesOnly;

            /// <summary>Notice for a list without any object (how such an object comes into being).</summary>
            public string EmptyHint;
        }

        internal static readonly IReadOnlyDictionary<string, HmiObjectFamily> HmiObjectFamilies =
            new[]
            {
                new HmiObjectFamily { Segment = "data_log", Composition = "DataLogs", Label = "Data log", CanCreate = true, CanDelete = true },
                new HmiObjectFamily { Segment = "alarm_log", Composition = "AlarmLogs", Label = "Alarm log", CanCreate = true, CanDelete = true },
                new HmiObjectFamily
                {
                    Segment = "audit_trail",
                    Composition = "AuditTrails",
                    Label = "Audit trail",
                    // Openness V21 offers no Create for AuditTrails; TIA creates the single audit trail itself.
                    EmptyHint = "This HMI device has no audit trail. Openness V21 cannot create one: TIA creates the single audit trail of "
                        + "a device when \"Configuration conforms to GMP\" is selected (TiaHmiUnified(set, runtimeSetting) with GMPEnabled "
                        + "true, Unified PC) and the Audit Trail tab of the device's Logs editor is opened in TIA Portal."
                },
                new HmiObjectFamily { Segment = "text_list", Composition = "HmiTextLists", Label = "Text list", CanDelete = true },
                new HmiObjectFamily { Segment = "graphic_list", Composition = "HmiGraphicLists", Label = "Graphic list", CanDelete = true },
                new HmiObjectFamily { Segment = "system_text_list", Composition = "HmiSystemTextLists", Label = "System text list" },
                new HmiObjectFamily { Segment = "script_module", Composition = "Scripts", Label = "Script module" },
                new HmiObjectFamily { Segment = "system_tag", Composition = "SystemTags", Label = "System tag" },
                new HmiObjectFamily { Segment = "opc_ua_alarm_type", Composition = "OpcUaAlarmTypes", Label = "OPC UA alarm type", CanDelete = true },
                // Names only (list): reading other HmiAlarmAuditClass properties ended the TIA Portal V21 process.
                new HmiObjectFamily { Segment = "alarm_audit_class", Composition = "HmiAlarmAuditClass", Label = "Alarm audit class", NamesOnly = true }
            }.ToDictionary(f => f.Segment, StringComparer.Ordinal);

        /// <summary>HmiSoftware compositions counted by TiaHmiUnified(get, software).</summary>
        private static readonly string[] SoftwareSummaryCompositions =
        {
            "Screens", "ScreenGroups", "Tags", "TagTables", "TagTableGroups", "SystemTags", "Connections", "AlarmClasses",
            "DiscreteAlarms", "AnalogAlarms", "OpcUaAlarmTypes", "DataLogs", "AlarmLogs", "AuditTrails", "HmiTextLists",
            "HmiGraphicLists", "HmiSystemTextLists", "Scripts", "HmiAlarmAuditClass", "PlantObjectTags"
        };

        // ------------------------------------------------------------------
        // Generic HmiSoftware compositions
        // ------------------------------------------------------------------

        public static object ListObjects(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string nameFilter)
        {
            var f = ResolveFamily(family);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, FamilyMethod(f, "list"));
            var composition = FamilyComposition(hmi, f);
            if (f.EmptyHint != null && !EnumerateComposition(composition).Cast<object>().Any())
            {
                TiaMcpCallContext.AddNotice(f.EmptyHint);
            }

            return ListNamedComposition(composition, nameFilter, o => new { name = ObjectName(o) });
        }

        /// <summary>
        /// One object (<paramref name="name"/>) or many (<paramref name="names"/> / <paramref name="nameFilter"/>) with all
        /// Openness attributes and the public properties outside GetAttributeInfos (e.g. LoggingBase.Settings).
        /// </summary>
        public static object GetObjects(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string name,
            string names,
            string nameFilter)
        {
            var f = ResolveFamily(family);
            if (f.NamesOnly)
            {
                throw new NotSupportedException(f.Label + "s offer names only; use TiaHmiUnified(list).");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, FamilyMethod(f, "get"));
            var composition = FamilyComposition(hmi, f);
            var reader = new HmiAttributeReader();
            if (!string.IsNullOrWhiteSpace(name))
            {
                return ReadEngineeringObject(FindInFamily(composition, f, name), reader, 0);
            }

            var all = EnumerateComposition(composition).Cast<object>().ToList();
            var selected = SelectByName(all, ObjectName, names, nameFilter, out var missing);
            return ReadMany(selected, ObjectName, o => ReadEngineeringObject(o, reader, 0), missing, null);
        }

        public static object CreateObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string name)
        {
            var f = ResolveFamily(family);
            var method = FamilyMethod(f, "create");
            RequireName(name, method);
            if (!f.CanCreate)
            {
                throw new InvalidOperationException(f.Label + "s cannot be created through Openness (" + f.Composition + " has no Create).");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var created = InvokeCreate(FamilyComposition(hmi, f), name.Trim());
            return new { created = true, name = ObjectName(created).Length > 0 ? ObjectName(created) : name.Trim() };
        }

        public static object DeleteObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string name)
        {
            var f = ResolveFamily(family);
            var method = FamilyMethod(f, "delete");
            RequireName(name, method);
            if (!f.CanDelete)
            {
                throw new InvalidOperationException(f.Label + "s cannot be deleted through Openness.");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var target = FindInFamily(FamilyComposition(hmi, f), f, name);
            InvokeDelete(target, f.Label + " '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        /// <summary>
        /// Sets one attribute; a dotted <paramref name="attribute"/> (e.g. Settings.LogMaxSize,
        /// Segment.SegmentTimePeriod.Hours) walks nested engineering objects first.
        /// </summary>
        public static object SetObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string name,
            string attribute,
            string value)
        {
            var f = ResolveFamily(family);
            var method = FamilyMethod(f, "set");
            RequireName(name, method);
            RequireName(attribute, method);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var target = FindInFamily(FamilyComposition(hmi, f), f, name);
            string attr;
            if (f.Segment == "opc_ua_alarm_type"
                && (string.Equals(attribute.Trim(), "NodeId", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(attribute.Trim(), "Connection", StringComparison.OrdinalIgnoreCase)))
            {
                // NodeId and Connection are read-only properties; Openness changes them together.
                var nodeIdAttribute = string.Equals(attribute.Trim(), "NodeId", StringComparison.OrdinalIgnoreCase);
                var nodeId = nodeIdAttribute ? (value ?? string.Empty).Trim() : TiaOpennessProjectOperations.GetStringProperty(target, "NodeId");
                var connection = nodeIdAttribute ? TiaOpennessProjectOperations.GetStringProperty(target, "Connection") : (value ?? string.Empty).Trim();
                var setBoth = target.GetType().GetMethod("SetNodeIdAndConnection", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string), typeof(string) }, null)
                    ?? throw new InvalidOperationException("SetNodeIdAndConnection(string, string) not found on " + target.GetType().Name + ".");
                setBoth.Invoke(target, new object[] { nodeId, connection });
                attr = nodeIdAttribute ? "NodeId" : "Connection";
            }
            else
            {
                attr = SetAttributePath(target, attribute, value);
            }

            return new { updated = true, name = ObjectName(target).Length > 0 ? ObjectName(target) : name.Trim(), attribute = attr, value };
        }

        /// <summary>Creates an OPC UA alarm type via HmiOpcUaAlarmTypeComposition.Create(nodeId, connection, name).</summary>
        public static object CreateOpcUaAlarmType(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string nodeId,
            string connection)
        {
            const string method = "tia.project.hmi_unified.opc_ua_alarm_type.create";
            RequireName(name, method);
            if (string.IsNullOrWhiteSpace(nodeId) || string.IsNullOrWhiteSpace(connection))
            {
                throw new ArgumentException("args.nodeId and args.connection are required for " + method + ".");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var composition = GetProperty(hmi, "OpcUaAlarmTypes")
                ?? throw new InvalidOperationException("HmiSoftware.OpcUaAlarmTypes is not available in this Openness version.");
            var create = composition.GetType().GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(string), typeof(string) },
                null)
                ?? throw new InvalidOperationException("Create(string, string, string) not found on " + composition.GetType().Name);
            var created = create.Invoke(composition, new object[] { nodeId.Trim(), connection.Trim(), name.Trim() });
            return new { created = true, name = ObjectName(created).Length > 0 ? ObjectName(created) : name.Trim(), nodeId = nodeId.Trim(), connection = connection.Trim() };
        }

        // ------------------------------------------------------------------
        // Export / import (text lists, graphic lists, script modules)
        // ------------------------------------------------------------------

        /// <summary>
        /// Text and graphic lists: composition Export(DirectoryInfo, fileName) writes all lists to one file. Script modules:
        /// HmiScriptModule.Export(DirectoryInfo) for <paramref name="name"/>, otherwise composition Export(DirectoryInfo).
        /// </summary>
        public static object ExportObjects(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string exportDir,
            string name)
        {
            var f = ResolveFamily(family);
            var method = FamilyMethod(f, "export");
            RequireDirectory(exportDir, "exportDir", method);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var composition = FamilyComposition(hmi, f);
            var dir = new DirectoryInfo(exportDir.Trim());
            if (!dir.Exists)
            {
                dir.Create();
            }

            if (f.Segment == "script_module")
            {
                var result = string.IsNullOrWhiteSpace(name)
                    ? InvokeExportOneArg(composition, dir)
                    : InvokeExportOneArg(FindInFamily(composition, f, name), dir);
                return new { exported = true, exportDir = dir.FullName, files = DescribeExportFiles(result) };
            }

            // Export(DirectoryInfo, fileName) returns nothing and writes <fileName>.hmi.yml (no file for an empty composition).
            var fileName = string.IsNullOrWhiteSpace(name) ? f.Composition : name.Trim();
            var baseName = fileName.EndsWith(".hmi.yml", StringComparison.OrdinalIgnoreCase)
                ? fileName.Substring(0, fileName.Length - ".hmi.yml".Length)
                : fileName;
            var exportedCount = GetCompositionCount(composition);
            InvokeExportTwoArg(composition, dir, fileName);
            dir.Refresh();
            var files = dir.GetFiles(baseName + ".hmi.yml").Select(fi => fi.FullName).ToArray();
            return new
            {
                exported = files.Length > 0,
                exportDir = dir.FullName,
                files,
                count = exportedCount,
                note = files.Length == 0 ? "No file written: the device has no " + f.Label.ToLowerInvariant() + "s to export." : null
            };
        }

        /// <summary>
        /// Text and graphic lists: composition Import(DirectoryInfo, fileName). Script modules: Import(DirectoryInfo, name)
        /// or Import(DirectoryInfo) for every module in the directory. Existing objects with the same name are replaced.
        /// </summary>
        public static object ImportObjects(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string family,
            string importDir,
            string name)
        {
            var f = ResolveFamily(family);
            var method = FamilyMethod(f, "import");
            RequireDirectory(importDir, "importDir", method);
            var dir = new DirectoryInfo(importDir.Trim());
            if (!dir.Exists)
            {
                throw new DirectoryNotFoundException("importDir not found: " + dir.FullName);
            }

            if (f.Segment != "script_module" && string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name (file name inside importDir) is required for " + method + ".");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var composition = FamilyComposition(hmi, f);
            var listFile = f.Segment == "text_list" || f.Segment == "graphic_list"
                ? ResolveListImportFile(dir, name.Trim())
                : null;
            var ok = string.IsNullOrWhiteSpace(name)
                ? InvokeImportOneArg(composition, dir)
                : InvokeImportTwoArg(composition, dir, name.Trim());
            if (listFile == null)
            {
                return new { imported = ok, importDir = dir.FullName, name = name?.Trim() };
            }

            // The import drops entries it cannot use without an error (live V21: entries without Value, range entries);
            // compare the entry counts of the file with what an export reads back.
            var check = CompareListEntries(composition, f, HmiTextListYaml.CountEntries(File.ReadAllText(listFile)));
            return new
            {
                imported = ok,
                importDir = dir.FullName,
                name = name.Trim(),
                lists = check.Lists,
                warnings = check.Warnings.Count > 0 ? check.Warnings : null
            };
        }

        /// <summary>
        /// Creates or replaces one text list with value entries: writes the .hmi.yml file HmiTextListComposition.Import
        /// needs (Openness V21 has no Create for text lists) and reads the entry count back by export.
        /// </summary>
        public static object CreateTextList(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string entriesJson,
            bool replace)
        {
            const string method = "tia.project.hmi_unified.text_list.create";
            RequireName(name, method);
            if (string.IsNullOrWhiteSpace(entriesJson))
            {
                throw new ArgumentException("args.entries is required for " + method + ", e.g. [{\"value\":0,\"text\":\"Stopped\"}].");
            }

            // TIA lists the entries by value; the texts are matched to Text_list_entry_1..n in that order.
            var entries = ParseTextListEntries(entriesJson).OrderBy(e => e.Value).ToList();
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var cultures = TiaOpennessProjectLanguageOperations.ProjectCultures(project);
            var unknown = entries.SelectMany(e => e.Texts).Select(t => t.Key)
                .Where(k => k.Length > 0 && !cultures.Active.Contains(k, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (unknown.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Language " + string.Join(", ", unknown) + " is not an active project language (active: " + string.Join(", ", cultures.Active)
                    + "). Nothing was changed.",
                    "TiaProject(languageSet, add) adds a project language.");
            }

            var f = ResolveFamily("text_list");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var composition = FamilyComposition(hmi, f);
            var exists = EnumerateComposition(composition).Cast<object>()
                .Any(o => string.Equals(ObjectName(o), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exists && !replace)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Text list '" + name.Trim() + "' exists already. Nothing was changed.",
                    "Pass replace true to replace it with the given entries.");
            }

            var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "TiaMcpXE", "textlists", Guid.NewGuid().ToString("N")));
            dir.Create();
            try
            {
                const string fileName = "TextList";
                File.WriteAllText(Path.Combine(dir.FullName, fileName + ".hmi.yml"), HmiTextListYaml.BuildTextList(name.Trim(), entries));
                InvokeImportTwoArg(composition, dir, fileName);
            }
            finally
            {
                TryDeleteDirectory(dir);
            }

            var check = CompareListEntries(composition, f, new Dictionary<string, int> { [name.Trim()] = entries.Count });

            // The import keeps the entries but not their texts (live V21: both languages empty in the TIA editor); the
            // texts are project texts, written through ExportProjectTexts/ImportProjectTexts.
            var texts = WriteTextListTexts(project, cultures, ObjectName(hmi), name.Trim(), entries, check.Warnings);
            return new
            {
                created = !exists,
                replaced = exists,
                name = name.Trim(),
                entries = entries.Count,
                lists = check.Lists,
                texts,
                warnings = check.Warnings.Count > 0 ? check.Warnings : null
            };
        }

        /// <summary>Separator TIA writes between the global definition area and the functions of a script module file.</summary>
        internal const string ScriptModuleHeader =
            "\r\n/*<auto-generated>\r\n***End of Global definition area***\r\n"
            + "Changes to this comment may cause incorrect behavior during document based import.\r\n</auto-generated>*/\r\n";

        /// <summary>
        /// The two files of one global script module as HmiScriptModuleComposition.Import(dir, name) reads them (learned
        /// from a module created in TIA): name.hmi.yml points to name.hmi.js, which holds the global
        /// definitions, the auto-generated separator and the functions.
        /// </summary>
        internal static (string Yaml, string Script) BuildScriptModuleFiles(string name, string code, string globalDefinitions)
        {
            var yaml = "#Version: 2.0\r\n\r\nScriptModules:\r\n  " + name + ":\r\n    ScriptFile: " + name + ".hmi.js\r\n";
            var body = (code ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "\r\n");
            var script = body.Contains("***End of Global definition area***")
                ? body
                : ((globalDefinitions ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "\r\n").TrimEnd() + ScriptModuleHeader + body.TrimStart('\r', '\n'));
            return (yaml, script);
        }

        /// <summary>
        /// Creates or replaces one global script module from JavaScript text: Openness V21 has no Create for script modules,
        /// so the server writes the two import files and imports them, then exports the module to read the code back.
        /// </summary>
        public static object CreateScriptModule(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string code,
            string globalDefinitions,
            bool replace)
        {
            const string method = "tia.project.hmi_unified.script_module.create";
            RequireName(name, method);
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new ArgumentException("args.code is required for " + method + ", e.g. export function Add(a, b) { return a + b; }");
            }

            if (name.Trim().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim().Contains(" "))
            {
                throw new ArgumentException("args.name '" + name + "' must be a plain module name without spaces or path characters.");
            }

            var f = ResolveFamily("script_module");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var composition = FamilyComposition(hmi, f);
            var exists = EnumerateComposition(composition).Cast<object>()
                .Any(o => string.Equals(ObjectName(o), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exists && !replace)
            {
                throw new TiaMcpException(
                    McpErrorCodes.AlreadyExists,
                    "Script module '" + name.Trim() + "' exists already. Nothing was changed.",
                    "Pass replace true to replace its code.");
            }

            var files = BuildScriptModuleFiles(name.Trim(), code, globalDefinitions);
            var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "TiaMcpXE", "scriptmodules", Guid.NewGuid().ToString("N")));
            dir.Create();
            string readBack = null;
            bool imported;
            try
            {
                File.WriteAllText(Path.Combine(dir.FullName, name.Trim() + ".hmi.yml"), files.Yaml, new System.Text.UTF8Encoding(true));
                File.WriteAllText(Path.Combine(dir.FullName, name.Trim() + ".hmi.js"), files.Script, new System.Text.UTF8Encoding(true));
                imported = InvokeImportTwoArg(composition, dir, name.Trim());

                // The composition read before the import does not list the new module (live V21); read it again.
                var module = EnumerateComposition(FamilyComposition(hmi, f)).Cast<object>()
                    .FirstOrDefault(o => string.Equals(ObjectName(o), name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (module != null)
                {
                    var exportDir = dir.CreateSubdirectory("readback");
                    InvokeExportOneArg(module, exportDir);
                    var js = exportDir.GetFiles("*.hmi.js").FirstOrDefault();
                    readBack = js == null ? null : File.ReadAllText(js.FullName).TrimStart('\uFEFF');
                }
            }
            finally
            {
                TryDeleteDirectory(dir);
            }

            if (!imported || readBack == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.ImportFailed,
                    "TIA did not import script module '" + name.Trim() + "' (Import returned " + imported + ").",
                    "Check the JavaScript (export function ...); TiaHmiUnified(compile, software) reports script errors.");
            }

            return new
            {
                created = !exists,
                replaced = exists,
                name = name.Trim(),
                code = readBack
            };
        }

        /// <summary>
        /// Writes the entry texts of one text list through the project texts (one export/import per target language) and
        /// reads them back. Returns per entry the value and the texts per culture as TIA holds them afterwards.
        /// </summary>
        private static List<object> WriteTextListTexts(
            object project,
            (string Reference, string Editing, List<string> Active) cultures,
            string hmiName,
            string listName,
            IReadOnlyList<HmiTextListEntry> entries,
            List<string> warnings)
        {
            string TextOf(HmiTextListEntry entry, string culture)
            {
                var match = entry.Texts.FirstOrDefault(t => string.Equals(t.Key.Length == 0 ? cultures.Editing : t.Key, culture, StringComparison.OrdinalIgnoreCase));
                return match.Key == null ? null : match.Value;
            }

            var source = cultures.Reference ?? cultures.Editing;
            var targets = entries.SelectMany(e => e.Texts)
                .Select(t => t.Key.Length == 0 ? cultures.Editing : t.Key)
                .Where(c => !string.Equals(c, source, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (targets.Count == 0)
            {
                targets.Add(source);
            }

            var marker = "\\" + hmiName + "\\Text and graphic lists\\" + listName + "\\Text_list_entry_";
            var readBack = entries.Select(e => new Dictionary<string, string>(StringComparer.Ordinal)).ToList();
            var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "TiaMcpXE", "textlists", Guid.NewGuid().ToString("N")));
            dir.Create();
            try
            {
                for (var t = 0; t < targets.Count; t++)
                {
                    var target = targets[t];
                    var sourceHeader = source + "*";
                    var exportFile = new FileInfo(Path.Combine(dir.FullName, "export" + t + ".xlsx"));
                    TiaOpennessProjectLanguageOperations.ExportProjectTextsFile(project, source, target, exportFile);
                    var rows = EntryRows(ProjectTextsWorkbook.Read(exportFile.FullName, out _), marker);
                    if (rows.Count != entries.Count)
                    {
                        warnings.Add("The project texts list " + rows.Count + " entries of text list '" + listName + "' instead of " + entries.Count
                            + "; texts were not written for " + target + ".");
                        continue;
                    }

                    var texts = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var cells = new Dictionary<string, string>(StringComparer.Ordinal);
                        var sourceText = TextOf(entries[i], source);
                        if (sourceText != null)
                        {
                            cells[sourceHeader] = sourceText;
                        }

                        var targetText = TextOf(entries[i], target);
                        if (targetText != null && !string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
                        {
                            cells[target] = targetText;
                        }
                        else if (sourceText != null && string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
                        {
                            cells[target] = sourceText;
                        }

                        if (cells.Count > 0)
                        {
                            texts[rows[i].ViewPath] = cells;
                        }
                    }

                    var importFile = new FileInfo(Path.Combine(dir.FullName, "import" + t + ".xlsx"));
                    ProjectTextsWorkbook.WriteSubset(exportFile.FullName, importFile.FullName, texts);
                    var (state, log) = TiaOpennessProjectLanguageOperations.ImportProjectTextsFile(project, importFile, updateSourceLanguage: true);
                    if (!string.Equals(state, "Info", StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add("Project text import for " + target + " ended with state " + state + " (log: " + log + ").");
                    }

                    var checkFile = new FileInfo(Path.Combine(dir.FullName, "check" + t + ".xlsx"));
                    TiaOpennessProjectLanguageOperations.ExportProjectTextsFile(project, source, target, checkFile);
                    var checkRows = EntryRows(ProjectTextsWorkbook.Read(checkFile.FullName, out _), marker);
                    for (var i = 0; i < checkRows.Count && i < readBack.Count; i++)
                    {
                        readBack[i][source] = checkRows[i].Cells.TryGetValue(sourceHeader, out var s) ? s : null;
                        if (!string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
                        {
                            readBack[i][target] = checkRows[i].Cells.TryGetValue(target, out var g) ? g : null;
                        }
                    }
                }
            }
            finally
            {
                TryDeleteDirectory(dir);
            }

            for (var i = 0; i < entries.Count; i++)
            {
                foreach (var text in entries[i].Texts)
                {
                    var culture = text.Key.Length == 0 ? cultures.Editing : text.Key;
                    if (!readBack[i].TryGetValue(culture, out var actual) || !string.Equals(actual, text.Value, StringComparison.Ordinal))
                    {
                        warnings.Add("Entry " + entries[i].Value + " (" + culture + ") reads back as '" + actual + "' instead of '" + text.Value + "'.");
                    }
                }
            }

            return entries.Select((e, i) => (object)new { value = e.Value, texts = readBack[i] }).ToList();
        }

        /// <summary>Rows of one text list in a project text export, ordered by the entry number in the ViewPath.</summary>
        internal static List<ProjectTextRow> EntryRows(IEnumerable<ProjectTextRow> rows, string marker)
        {
            int Number(ProjectTextRow row)
            {
                var start = row.ViewPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase) + marker.Length;
                var end = row.ViewPath.IndexOf('\\', start);
                return int.TryParse(end < 0 ? row.ViewPath.Substring(start) : row.ViewPath.Substring(start, end - start), out var n) ? n : int.MaxValue;
            }

            return rows.Where(r => r.ViewPath != null && r.ViewPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0
                    && r.ViewPath.EndsWith("\\Text", StringComparison.OrdinalIgnoreCase))
                .OrderBy(Number)
                .ToList();
        }

        internal static List<HmiTextListEntry> ParseTextListEntries(string entriesJson)
        {
            var entries = new List<HmiTextListEntry>();
            var rows = McpBulkArguments.ParseObjectList(entriesJson, "entries");
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var unknown = row.Select(p => p.Key)
                    .Where(k => !string.Equals(k, "value", StringComparison.OrdinalIgnoreCase) && !string.Equals(k, "text", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (unknown.Count > 0)
                {
                    throw new ArgumentException(
                        "entries[" + i + "] has unknown keys " + string.Join(", ", unknown) + "; an entry is {\"value\": <integer>, \"text\": "
                        + "\"...\" or {\"en-US\": \"...\"}}. Range and bit entries are not offered: the Openness import drops them.");
                }

                var valueText = McpBulkArguments.Get(row, "value");
                if (!long.TryParse(valueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                {
                    throw new ArgumentException("entries[" + i + "].value must be an integer, got '" + valueText + "'.");
                }

                if (entries.Any(e => e.Value == value))
                {
                    throw new ArgumentException("entries[" + i + "].value " + value + " is used twice.");
                }

                var entry = new HmiTextListEntry { Value = value };
                var text = McpBulkArguments.Get(row, "text");
                if (text != null && text.TrimStart().StartsWith("{", StringComparison.Ordinal))
                {
                    foreach (var pair in McpBulkArguments.ParseObject(text, "entries[" + i + "].text"))
                    {
                        CultureInfo culture;
                        try
                        {
                            culture = CultureInfo.GetCultureInfo(pair.Key);
                        }
                        catch (CultureNotFoundException)
                        {
                            throw new ArgumentException("entries[" + i + "].text: '" + pair.Key + "' is no culture name such as en-US.");
                        }

                        entry.Texts.Add(new KeyValuePair<string, string>(culture.Name, pair.Value ?? string.Empty));
                    }
                }
                else
                {
                    entry.Texts.Add(new KeyValuePair<string, string>(string.Empty, text ?? string.Empty));
                }

                entries.Add(entry);
            }

            return entries;
        }

        private sealed class ListEntryCheck
        {
            public List<object> Lists { get; } = new List<object>();

            public List<string> Warnings { get; } = new List<string>();
        }

        private static ListEntryCheck CompareListEntries(object composition, HmiObjectFamily f, IDictionary<string, int> expected)
        {
            var check = new ListEntryCheck();
            var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "TiaMcpXE", "textlists", Guid.NewGuid().ToString("N")));
            dir.Create();
            Dictionary<string, int> actual;
            try
            {
                InvokeExportTwoArg(composition, dir, f.Composition);
                var file = Path.Combine(dir.FullName, f.Composition + ".hmi.yml");
                actual = File.Exists(file) ? HmiTextListYaml.CountEntries(File.ReadAllText(file)) : new Dictionary<string, int>();
            }
            finally
            {
                TryDeleteDirectory(dir);
            }

            foreach (var pair in expected)
            {
                var found = actual.TryGetValue(pair.Key, out var count);
                check.Lists.Add(new { name = pair.Key, entriesInFile = pair.Value, entriesImported = found ? (int?)count : null });
                if (!found)
                {
                    check.Warnings.Add(f.Label + " '" + pair.Key + "' is missing after the import.");
                }
                else if (count < pair.Value)
                {
                    check.Warnings.Add(f.Label + " '" + pair.Key + "': " + (pair.Value - count) + " of " + pair.Value
                        + " entries were dropped by TIA (each entry needs Value with FromValue and ToValue equal to it; range "
                        + "entries are not imported).");
                }
            }

            return check;
        }

        private static string ResolveListImportFile(DirectoryInfo dir, string name)
        {
            var path = Path.Combine(dir.FullName, name);
            if (File.Exists(path))
            {
                return path;
            }

            path = Path.Combine(dir.FullName, name + ".hmi.yml");
            return File.Exists(path) ? path : null;
        }

        private static void TryDeleteDirectory(DirectoryInfo dir)
        {
            try
            {
                dir.Delete(true);
            }
            catch (IOException ex)
            {
                TiaMcpCallContext.AddNotice("Temporary folder " + dir.FullName + " was not removed: " + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                TiaMcpCallContext.AddNotice("Temporary folder " + dir.FullName + " was not removed: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // Logging tags (HmiTag.LoggingTags)
        // ------------------------------------------------------------------

        /// <summary>One logging tag with the HMI tag that owns it.</summary>
        private sealed class HmiLoggingTagRef
        {
            public object LoggingTag;
            public string Name;
            public string TagName;
        }

        public static object ListLoggingTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string nameFilter)
        {
            const string method = "tia.project.hmi_unified.logging_tag.list";
            var refs = CollectLoggingTags(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, method);
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = refs
                .Where(r => filter.Length == 0 || r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(r => (object)new { name = r.Name, tagName = r.TagName })
                .ToList();
            return new { count = items.Count, items };
        }

        public static object GetLoggingTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string name,
            string names,
            string nameFilter)
        {
            const string method = "tia.project.hmi_unified.logging_tag.get";
            var reader = new HmiAttributeReader();
            if (!string.IsNullOrWhiteSpace(name))
            {
                var single = ResolveLoggingTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, name, method);
                return ReadLoggingTag(single, reader);
            }

            var all = CollectLoggingTags(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, method);
            var selected = SelectByName(all, r => r.Name, names, nameFilter, out var missing);
            return ReadMany(selected, r => r.Name, r => ReadLoggingTag(r, reader), missing, null);
        }

        public static object CreateLoggingTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string name)
        {
            const string method = "tia.project.hmi_unified.logging_tag.create";
            RequireName(name, method);
            RequireTagName(tagName, method);
            var tag = ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, method);
            var created = InvokeCreate(LoggingTagsOf(tag), name.Trim());
            return new { created = true, name = ObjectName(created).Length > 0 ? ObjectName(created) : name.Trim(), tagName = tagName.Trim() };
        }

        public static object DeleteLoggingTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string name)
        {
            const string method = "tia.project.hmi_unified.logging_tag.delete";
            RequireName(name, method);
            var target = ResolveLoggingTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, name, method);
            InvokeDelete(target.LoggingTag, "Logging tag '" + name.Trim() + "' not found.");
            return new { deleted = true, name = target.Name, tagName = target.TagName };
        }

        public static object SetLoggingTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string name,
            string attribute,
            string value)
        {
            const string method = "tia.project.hmi_unified.logging_tag.set";
            RequireName(name, method);
            RequireName(attribute, method);
            var target = ResolveLoggingTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, name, method);
            var attr = SetAttributePath(target.LoggingTag, attribute, value);
            return new { updated = true, name = ObjectName(target.LoggingTag), tagName = target.TagName, attribute = attr, value };
        }

        /// <summary>Logging tags of one HMI tag (<paramref name="tagName"/>) or of every HMI tag on the device.</summary>
        private static List<HmiLoggingTagRef> CollectLoggingTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string method)
        {
            List<object> tags;
            if (!string.IsNullOrWhiteSpace(tagName))
            {
                tags = new List<object> { ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, method) };
            }
            else
            {
                var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
                var composition = GetProperty(hmi, "Tags");
                if (!string.IsNullOrWhiteSpace(tagTable))
                {
                    var table = FindTagTable(hmi, tagTable)
                        ?? throw new InvalidOperationException("Tag table not found: " + tagTable.Trim());
                    composition = GetProperty(table, "Tags");
                }

                tags = EnumerateComposition(composition).Cast<object>().ToList();
            }

            var result = new List<HmiLoggingTagRef>();
            for (var i = 0; i < tags.Count; i++)
            {
                if (TiaMcpCallContext.StopRequested())
                {
                    throw new OperationCanceledException("Logging tag scan cancelled after " + i + " of " + tags.Count + " HMI tags.");
                }

                TiaMcpCallContext.ReportProgress(i, tags.Count, ObjectName(tags[i]));
                var owner = ObjectName(tags[i]);
                foreach (var loggingTag in EnumerateComposition(LoggingTagsOf(tags[i])))
                {
                    result.Add(new HmiLoggingTagRef { LoggingTag = loggingTag, Name = ObjectName(loggingTag), TagName = owner });
                }
            }

            return result;
        }

        private static HmiLoggingTagRef ResolveLoggingTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagName,
            string tagTable,
            string name,
            string method)
        {
            if (!string.IsNullOrWhiteSpace(tagName))
            {
                var tag = ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, method);
                var found = InvokeFind(LoggingTagsOf(tag), name.Trim())
                    ?? throw new InvalidOperationException("Logging tag not found on HMI tag " + tagName.Trim() + ": " + name.Trim());
                return new HmiLoggingTagRef { LoggingTag = found, Name = ObjectName(found), TagName = ObjectName(tag) };
            }

            var matches = CollectLoggingTags(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null, tagTable, method)
                .Where(r => string.Equals(r.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 0)
            {
                throw new InvalidOperationException("Logging tag not found: " + name.Trim() + ". Use TiaHmiUnified(list, loggingTag).");
            }

            if (matches.Count > 1)
            {
                throw new InvalidOperationException(
                    "Logging tag name " + name.Trim() + " exists on several HMI tags (" + string.Join(", ", matches.Select(m => m.TagName))
                    + "); pass tagName.");
            }

            return matches[0];
        }

        private static object LoggingTagsOf(object tag)
        {
            return GetProperty(tag, "LoggingTags")
                ?? throw new InvalidOperationException("HmiTag.LoggingTags is not available in this Openness version.");
        }

        private static Dictionary<string, object> ReadLoggingTag(HmiLoggingTagRef loggingTag, HmiAttributeReader reader)
        {
            var result = ReadEngineeringObject(loggingTag.LoggingTag, reader, 0);
            result["tagName"] = loggingTag.TagName;
            return result;
        }

        private static void RequireTagName(string tagName, string forMethod)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                throw new ArgumentException("args.tagName is required for " + forMethod + ".");
            }
        }

        // ------------------------------------------------------------------
        // Tag table groups (HmiSoftware.TagTableGroups, HmiTagTableGroup.Groups)
        // ------------------------------------------------------------------

        public static object ListTagTableGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag_table_group.list");
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = new List<object>();

            void Walk(object composition, string parentPath)
            {
                foreach (var group in EnumerateComposition(composition))
                {
                    var path = parentPath.Length == 0 ? GroupName(group) : parentPath + "/" + GroupName(group);
                    if (filter.Length == 0 || GroupName(group).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var tables = EnumerateComposition(GetProperty(group, "TagTables")).Cast<object>().Select(ObjectName).ToList();
                        items.Add(new { name = GroupName(group), path, tagTables = tables });
                    }

                    Walk(GetProperty(group, "Groups"), path);
                }
            }

            Walk(GetProperty(hmi, "TagTableGroups"), string.Empty);
            return new { count = items.Count, items };
        }

        public static object CreateTagTableGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            const string method = "tia.project.hmi_unified.tag_table_group.create";
            RequireName(name, method);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var parent = string.IsNullOrWhiteSpace(groupPath)
                ? GetProperty(hmi, "TagTableGroups")
                : GetProperty(ResolveTagTableGroup(hmi, groupPath), "Groups");
            var created = InvokeCreate(parent, name.Trim());
            var parentPath = NormalizeScreenGroupPath(groupPath);
            var createdName = ObjectName(created).Length > 0 ? ObjectName(created) : name.Trim();
            return new { created = true, name = createdName, path = parentPath.Length == 0 ? createdName : parentPath + "/" + createdName };
        }

        public static object DeleteTagTableGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            const string method = "tia.project.hmi_unified.tag_table_group.delete";
            RequireName(name, method);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            InvokeDelete(ResolveTagTableGroup(hmi, name), "Tag table group '" + name.Trim() + "' not found.");
            return new { deleted = true, name = NormalizeScreenGroupPath(name) };
        }

        /// <summary>
        /// One tag table with the composition that holds it and the slash-separated path of its tag table group (empty
        /// at root level).
        /// </summary>
        internal sealed class HmiTagTableRef
        {
            public object Table;
            public object Composition;
            public string GroupPath;
        }

        /// <summary>Tag tables of HmiSoftware.TagTables followed by those of every tag table group (depth first).</summary>
        private static List<HmiTagTableRef> EnumerateTagTables(object hmi)
        {
            var rootTables = GetProperty(hmi, "TagTables");
            var result = EnumerateComposition(rootTables).Cast<object>()
                .Select(t => new HmiTagTableRef { Table = t, Composition = rootTables, GroupPath = string.Empty })
                .ToList();

            void Walk(object groups, string parentPath)
            {
                foreach (var group in EnumerateComposition(groups))
                {
                    var path = parentPath.Length == 0 ? GroupName(group) : parentPath + "/" + GroupName(group);
                    var groupTables = GetProperty(group, "TagTables");
                    result.AddRange(EnumerateComposition(groupTables).Cast<object>()
                        .Select(t => new HmiTagTableRef { Table = t, Composition = groupTables, GroupPath = path }));
                    Walk(GetProperty(group, "Groups"), path);
                }
            }

            Walk(GetProperty(hmi, "TagTableGroups"), string.Empty);
            return result;
        }

        /// <summary>
        /// Tag table by name: HmiSoftware.TagTables.Find first, then the tag tables of all tag table groups
        /// (case-insensitive); null when missing. Tag table names are unique per HMI software.
        /// </summary>
        internal static object FindTagTable(object hmi, string name)
        {
            var trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            return InvokeFind(GetProperty(hmi, "TagTables"), trimmed)
                ?? EnumerateTagTables(hmi)
                    .Where(t => t.GroupPath.Length > 0)
                    .Select(t => t.Table)
                    .FirstOrDefault(t => string.Equals(ObjectName(t), trimmed, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Tag table group by slash-separated path below HmiSoftware.TagTableGroups (case-insensitive names).</summary>
        private static object ResolveTagTableGroup(object hmi, string groupPath)
        {
            var path = NormalizeScreenGroupPath(groupPath);
            object current = null;
            var composition = GetProperty(hmi, "TagTableGroups");
            foreach (var segment in path.Split('/'))
            {
                current = InvokeFind(composition, segment)
                    ?? EnumerateComposition(composition).Cast<object>()
                        .FirstOrDefault(g => string.Equals(GroupName(g), segment, StringComparison.OrdinalIgnoreCase));
                if (current == null)
                {
                    throw new InvalidOperationException(
                        "Tag table group not found: " + path + ". Use TiaHmiUnified(list, tagTableGroup) for the available paths.");
                }

                composition = GetProperty(current, "Groups");
            }

            return current;
        }

        // ------------------------------------------------------------------
        // HMI software (summary, compile)
        // ------------------------------------------------------------------

        public static object GetSoftwareSummary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.software.get");
            var counts = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var composition in SoftwareSummaryCompositions)
            {
                var value = GetProperty(hmi, composition);
                if (value != null)
                {
                    counts[composition] = GetCompositionCount(value);
                }
            }

            return new { name = ObjectName(hmi), counts };
        }

        /// <summary>
        /// Compiles the HMI software: ICompilable from the nearest service provider among HmiSoftware and its parents
        /// (software container, HMI device item, device).
        /// </summary>
        public static object CompileSoftware(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            const string method = "tia.project.hmi_unified.software.compile";
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var compilableType = TiaOpennessProjectOperations.ResolveCompilableType(engineeringAssembly);
            object service = null;
            object owner = null;
            for (var current = hmi; current != null && service == null; current = GetProperty(current, "Parent"))
            {
                service = TiaOpennessProjectOperations.GetCompilableService(current, compilableType);
                owner = current;
            }

            if (service == null)
            {
                throw new InvalidOperationException(
                    "No ICompilable service on HmiSoftware or its parents of device '" + deviceKey.Trim()
                    + "'. Use TiaProject(compile) to compile the whole project.");
            }

            var result = TiaOpennessProjectOperations.CompileViaICompilable(service);
            return new
            {
                compiledObject = ObjectName(owner).Length > 0 ? ObjectName(owner) : owner.GetType().Name,
                compiledObjectType = owner.GetType().Name,
                state = result.State,
                errorCount = result.ErrorCount,
                warningCount = result.WarningCount,
                messages = result.Messages,
                diagnoses = result.Diagnoses,
                hint = result.Hint
            };
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static HmiObjectFamily ResolveFamily(string family)
        {
            if (family != null && HmiObjectFamilies.TryGetValue(family, out var f))
            {
                return f;
            }

            throw new ArgumentException("Unknown HMI object family: " + family);
        }

        private static string FamilyMethod(HmiObjectFamily family, string operation)
        {
            return "tia.project.hmi_unified." + family.Segment + "." + operation;
        }

        private static object FamilyComposition(object hmi, HmiObjectFamily family)
        {
            return GetProperty(hmi, family.Composition)
                ?? throw new InvalidOperationException(
                    "HmiSoftware." + family.Composition + " is not available in this Openness version.");
        }

        /// <summary>Find(name), then a case-insensitive scan (compositions without Find, e.g. Scripts and AuditTrails).</summary>
        private static object FindInFamily(object composition, HmiObjectFamily family, string name)
        {
            var trimmed = name.Trim();
            return InvokeFind(composition, trimmed)
                ?? EnumerateComposition(composition).Cast<object>()
                    .FirstOrDefault(o => string.Equals(ObjectName(o), trimmed, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(
                    family.Label + " not found: " + trimmed + ". Use TiaHmiUnified(list) with the same objectKind.");
        }

        /// <summary>Splits a dotted attribute path (Settings.LogTimePeriod.Days) into trimmed segments.</summary>
        internal static string[] SplitAttributePath(string attribute)
        {
            var segments = (attribute ?? string.Empty).Split('.').Select(s => s.Trim()).ToArray();
            if (segments.Length == 0 || segments.Any(s => s.Length == 0))
            {
                throw new ArgumentException("attribute must be a name or a dotted path such as Settings.LogMaxSize: '" + attribute + "'.");
            }

            return segments;
        }

        /// <summary>Walks the nested engineering objects of a dotted path and sets its last segment; returns the path.</summary>
        private static string SetAttributePath(object target, string attribute, string value)
        {
            var segments = SplitAttributePath(attribute);
            var owner = target;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                owner = GetRawEngineeringMember(owner, segments[i]);
                if (owner == null || owner is string || owner.GetType().IsPrimitive)
                {
                    throw new InvalidOperationException(
                        "'" + string.Join(".", segments.Take(i + 1)) + "' is not a nested object on " + target.GetType().Name + ".");
                }
            }

            SetObjectAttributeOrProperty(owner, segments[segments.Length - 1], value);
            return string.Join(".", segments);
        }

        /// <summary>
        /// All Openness attributes (one GetAttributes call) plus public properties outside GetAttributeInfos, such as
        /// LoggingBase.Settings / Segment / Backup; nested engineering objects are expanded up to
        /// <see cref="MaxAttributeDepth"/>. Parent, compositions and lists are left out.
        /// </summary>
        private static Dictionary<string, object> ReadEngineeringObject(object obj, HmiAttributeReader reader, int depth)
        {
            var result = reader.Read(obj, depth);
            foreach (var property in obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (result.ContainsKey(property.Name)
                    || !property.CanRead
                    || property.GetIndexParameters().Length > 0
                    || string.Equals(property.Name, "Parent", StringComparison.Ordinal)
                    || property.PropertyType.Name.EndsWith("Composition", StringComparison.Ordinal)
                    || (property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType)))
                {
                    continue;
                }

                object value;
                try
                {
                    value = property.GetValue(obj, null);
                }
                catch (TargetInvocationException)
                {
                    // Property not readable for this object (e.g. not valid for the configured mode).
                    continue;
                }

                if (value == null)
                {
                    continue;
                }

                if (value is DateTime dateTime)
                {
                    // ISO 8601 (e.g. 2026-10-18T06:00:00) is accepted again by set.
                    result[property.Name] = dateTime.ToString("s", CultureInfo.InvariantCulture);
                }
                else if (value is TimeSpan)
                {
                    result[property.Name] = Convert.ToString(value, CultureInfo.InvariantCulture);
                }
                else if (IsEngineeringObjectValue(value))
                {
                    if (depth + 1 < MaxAttributeDepth)
                    {
                        result[property.Name] = ReadEngineeringObject(value, reader, depth + 1);
                    }
                }
                else
                {
                    var json = HmiAttributeReader.ToJsonValue(value, depth, reader);
                    if (json != null && !(json is string s && s.Length == 0))
                    {
                        result[property.Name] = json;
                    }
                }
            }

            return result;
        }

        /// <summary>Openness object (Siemens.Engineering.* class that is not an enum), e.g. LogSettings or LogDuration.</summary>
        private static bool IsEngineeringObjectValue(object value)
        {
            var type = value.GetType();
            return type.IsClass
                && type != typeof(string)
                && (type.Namespace ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal)
                && !IsMultilingualTextValue(value)
                && !IsHmiTagReference(value)
                && !IsColorValue(value);
        }
    }
}
