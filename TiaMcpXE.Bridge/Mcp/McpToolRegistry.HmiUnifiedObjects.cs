// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaHmiUnified object kinds for logging (data logs, alarm logs, audit trails, logging tags), text
    /// and graphic lists, global script modules, system tags, OPC UA alarm types, tag table groups, and the HMI software.
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PHmiObjectAttribute =
            "Attribute name, or a dotted path into nested objects (e.g. Settings.LogMaxSize, "
            + "Segment.SegmentTimePeriod.Hours, Backup.BackupMode); one attribute per call. Names as returned by get.";

        private const string PLoggingTagOwner =
            "HMI tag that owns the logging tag (HmiTag.LoggingTags).";

        /// <summary>objectKind → (bridge segment, label) for the kinds built by <see cref="BuildHmiUnifiedObjectKindOperations"/>.</summary>
        private static readonly HmiUnifiedKind[] HmiUnifiedObjectKinds =
        {
            new HmiUnifiedKind { Kind = "dataLog", BridgeSegment = "data_log", Label = "data log" },
            new HmiUnifiedKind { Kind = "alarmLog", BridgeSegment = "alarm_log", Label = "alarm log" },
            new HmiUnifiedKind { Kind = "auditTrail", BridgeSegment = "audit_trail", Label = "audit trail" },
            new HmiUnifiedKind { Kind = "loggingTag", BridgeSegment = "logging_tag", Label = "logging tag" },
            new HmiUnifiedKind { Kind = "textList", BridgeSegment = "text_list", Label = "text list" },
            new HmiUnifiedKind { Kind = "graphicList", BridgeSegment = "graphic_list", Label = "graphic list" },
            new HmiUnifiedKind { Kind = "systemTextList", BridgeSegment = "system_text_list", Label = "system text list" },
            new HmiUnifiedKind { Kind = "scriptModule", BridgeSegment = "script_module", Label = "global script module" },
            new HmiUnifiedKind { Kind = "systemTag", BridgeSegment = "system_tag", Label = "system tag" },
            new HmiUnifiedKind { Kind = "opcUaAlarmType", BridgeSegment = "opc_ua_alarm_type", Label = "OPC UA alarm type" },
            new HmiUnifiedKind { Kind = "tagTableGroup", BridgeSegment = "tag_table_group", Label = "tag table group" },
            new HmiUnifiedKind { Kind = "alarmAuditClass", BridgeSegment = "alarm_audit_class", Label = "alarm audit class" },
            new HmiUnifiedKind { Kind = "plantView", BridgeSegment = "plant_view", Label = "plant view" },
            new HmiUnifiedKind { Kind = "plantViewNode", BridgeSegment = "plant_view_node", Label = "plant view node" },
            new HmiUnifiedKind { Kind = "plantObjectTag", BridgeSegment = "plant_object_tag", Label = "plant object tag" },
            new HmiUnifiedKind { Kind = "software", BridgeSegment = "software", Label = "HMI software" }
        };

        private const string PPlantView =
            "Optional plant view name (TiaHmiUnified(list, plantView)); default the only plant view of the project.";

        private const string PPlantViewNodePath =
            "Plant view node path below the plant view, slash-separated as in TiaHmiUnified(list, plantViewNode), e.g. Mixing/Motor.";

        private static IEnumerable<McpToolOperation> BuildHmiUnifiedObjectKindOperations(HmiUnifiedKind kind)
        {
            var prefix = "tia.project.hmi_unified." + kind.BridgeSegment + ".";
            var pathDev = new[] { Param("path", PProject), Param("device", PDevice) };

            if (kind.Kind == "software")
            {
                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "count HMI objects",
                    "Read the HmiSoftware name and the number of objects in each of its compositions (screens, tags, "
                    + "logs, lists, script modules, ...). Returns: name, counts.",
                    Req("device"),
                    pathDev);

                yield return KindOp(
                    "compile",
                    kind.Kind,
                    prefix + "compile",
                    "compile HMI software",
                    "Compile the WinCC Unified software of one device via ICompilable.Compile(), taken from the first "
                    + "service provider among HmiSoftware and its parents (software container, HMI device item, device). "
                    + "Long runs return jobId (TiaJob). Returns: compiledObject, state, errorCount, warningCount, messages[].",
                    Req("device"),
                    pathDev);

                yield return KindOp(
                    "downloadInfo",
                    kind.Kind,
                    prefix + "download_info",
                    "probe download targets",
                    "Read-only download probe for the HMI station: lists every device item that returns a DownloadProvider "
                    + "(GetService) with its connection modes and PC interfaces. No download is started; Openness V21 "
                    + "documents download only for PLCs and PC stations. Returns: device, downloadable, targets[], note.",
                    Req("device"),
                    pathDev,
                    readOnly: true);

                yield return KindOp(
                    "download",
                    kind.Kind,
                    prefix + "download",
                    "download HMI software",
                    "Download the HMI device via DownloadProvider.Download(target interface, target address, pre/post "
                    + "delegates, options). The target is always the local WinCC Unified simulation runtime: targetAddress "
                    + "must be 127.0.0.1/localhost; network targets are refused. dryRun (default true) only resolves mode, PC "
                    + "interface and target interface. Download configurations are answered automatically (checks on, "
                    + "consistent download, overwrite, start after download; passwords are never sent) and logged. "
                    + "Live V21 (local PC runtime, 127.0.0.1): fails with 'Connect to module ... failed' on non-loopback adapters; "
                    + "not live verified. A PC station with WinCC Unified PC RT offers no connection mode in Openness V21 and is "
                    + "refused with OPERATION_NOT_SUPPORTED (download it by hand in TIA Portal). Long runs return jobId (TiaJob). Returns: dryRun, planned, state, errorCount, warningCount, messages[], "
                    + "configurations[].",
                    Req("device", "targetAddress"),
                    pathDev.Concat(new[]
                    {
                        Param("targetAddress", "Target IP address of the HMI runtime; 127.0.0.1 for the local simulation runtime."),
                        Param("mode", "Optional connection mode from downloadInfo; default PN/IE."),
                        Param("pcInterface", "Optional PC interface name from downloadInfo; default only an adapter named Loopback; otherwise required (never a LAN or PLCSIM adapter)."),
                        Param("targetInterface", "Optional target interface name; default the first of the PC interface."),
                        Param("downloadOptions", "Optional Software (default), Hardware,Software or SoftwareOnlyChanges."),
                        Param("dryRun", "Optional; default true only plans the download. Set false to download.")
                    }).ToArray(),
                    destructive: true);
                yield break;
            }

            if (kind.Kind == "tagTableGroup")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list tag table groups",
                    "List user tag table groups including nested ones (HmiSoftware.TagTableGroups, HmiTagTableGroup.Groups) "
                    + "with the tag tables in each group. Returns: count, items[].name, items[].path, items[].tagTables.",
                    Req("device"),
                    pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create tag table group",
                    "Create a tag table group via HmiTagTableGroupComposition.Create(name), at root level or below groupPath. "
                    + "Returns: created, name, path.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New tag table group name."),
                        Param("groupPath", "Optional parent group path, slash-separated as in list; default root level.")
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete tag table group",
                    "Delete a tag table group with its subgroups and tag tables via HmiTagTableGroup.Delete().",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "Tag table group path to delete (slash-separated, as in list).") }).ToArray(),
                    destructive: true);
                yield break;
            }

            if (kind.Kind == "plantView" || kind.Kind == "plantViewNode" || kind.Kind == "plantObjectTag")
            {
                foreach (var operation in BuildPlantModelOperations(kind, prefix))
                {
                    yield return operation;
                }

                yield break;
            }

            if (kind.Kind == "loggingTag")
            {
                var owner = new[] { Param("tagName", PLoggingTagOwner), Param("tagTable", PTagTable) };

                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list logging tags",
                    "List logging tags (HmiTag.LoggingTags) of one HMI tag, or of every HMI tag (optionally of one tag "
                    + "table) when tagName is omitted. Returns: count, items[].name, items[].tagName.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("tagName", "Optional HMI tag; default all HMI tags."),
                        Param("tagTable", PTagTable),
                        Param("nameFilter", PNameFilter)
                    }).ToArray());

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read logging tags as JSON",
                    "Read one logging tag (name) or many (names, or all matching nameFilter) with all attributes: DataLog, "
                    + "LoggingMode, Cycle, CycleFactor, TriggerMode, TriggerTag, Smoothing*, LimitScope, High/LowLimit, "
                    + "AggregationMode. Without tagName every HMI tag is scanned. Returns single: the attributes and tagName; "
                    + "bulk: count, objects[], skipped.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("tagName", "Optional HMI tag that owns the logging tag; default all HMI tags."),
                        Param("tagTable", PTagTable),
                        Param("name", "Single logging tag name; omit to read several."),
                        Param("names", PNames),
                        Param("nameFilter", PNameFilter)
                    }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create logging tag",
                    "Create a logging tag on one HMI tag via HmiTag.LoggingTags.Create(name); then assign DataLog, "
                    + "LoggingMode and Cycle with TiaHmiUnified(set, loggingTag). Returns: created, name, tagName.",
                    Req("device", "tagName", "name"),
                    pathDev.Concat(owner).Concat(new[] { Param("name", "New logging tag name.") }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete logging tag",
                    "Delete one logging tag via HmiLoggingTag.Delete(). tagName is needed when the name exists on several "
                    + "HMI tags. Returns: deleted, name, tagName.",
                    Req("device", "name"),
                    pathDev.Concat(owner).Concat(new[] { Param("name", "Logging tag name to delete.") }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set logging tag property",
                    "Set one logging tag property (attribute + value), e.g. DataLog (data log name), LoggingMode, Cycle "
                    + "(cycle name such as 1 s), TriggerTag, SmoothingMode, LimitScope, AggregationDelay (TimeSpan "
                    + "hh:mm:ss). Returns: updated, name, tagName, attribute, value.",
                    Req("device", "name", "attribute", "value"),
                    pathDev.Concat(owner).Concat(new[]
                    {
                        Param("name", "Logging tag name."),
                        Param("attribute", PHmiObjectAttribute),
                        Param("value", PValue)
                    }).ToArray());
                yield break;
            }

            var family = TiaOpennessHmiUnifiedOperations.HmiObjectFamilies[kind.BridgeSegment];

            if (kind.Kind == "alarmAuditClass")
            {
                // Reading any HmiAlarmAuditClass property besides Name ended the TIA Portal V21 process (twice, live), so
                // only the names are offered.
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list alarm audit class names",
                    "List the names of the alarm audit classes of a WinCC Unified device (HmiSoftware.HmiAlarmAuditClass), "
                    + "e.g. to set the AuditClass of a discrete or analog alarm. The classes are system-generated when GMP is "
                    + "enabled (runtimeSetting GMPEnabled, Unified PC) and cannot be created, changed or deleted; their other "
                    + "properties are not read because that crashed TIA Portal V21. Returns: count, items[].name.",
                    Req("device"),
                    pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray(),
                    readOnly: true);
                yield break;
            }

            yield return KindOp(
                "list",
                kind.Kind,
                prefix + "list",
                "enumerate " + kind.Label + "s",
                "List the " + kind.Label + "s of a WinCC Unified device via HmiSoftware." + family.Composition
                + (kind.Kind == "auditTrail"
                    ? ". Openness cannot create an audit trail; TIA creates the single one of a device for a GMP configuration "
                      + "(runtimeSetting GMPEnabled), and an empty list explains that in notices"
                    : string.Empty)
                + ". Returns: count, items[].name.",
                Req("device"),
                pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

            yield return KindOp(
                "get",
                kind.Kind,
                prefix + "get",
                "read " + kind.Label + "s",
                "Read one " + kind.Label + " (name) or many (names, or all matching nameFilter) with all Openness "
                + "attributes and nested settings" + DescribeObjectKindGetExtras(kind.Kind) + ". Returns single: the "
                + "attributes; bulk: count, objects[], skipped.",
                Req("device"),
                pathDev.Concat(new[]
                {
                    Param("name", "Single object name; omit to read several."),
                    Param("names", PNames),
                    Param("nameFilter", PNameFilter)
                }).ToArray());

            if (kind.Kind == "opcUaAlarmType")
            {
                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create OPC UA alarm type",
                    "Create an OPC UA alarm type via HmiOpcUaAlarmTypeComposition.Create(nodeId, connection, name). "
                    + "Returns: created, name, nodeId, connection.",
                    Req("device", "name", "nodeId", "connection"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New OPC UA alarm type name."),
                        Param("nodeId", "OPC UA node ID of the condition type on the server, e.g. ns=3;s=MyAlarmType."),
                        Param("connection", "Name of the OPC UA connection (TiaHmiUnified(list, connection)).")
                    }).ToArray());
            }
            else if (kind.Kind == "textList")
            {
                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create text list",
                    "Create (or with replace, replace) one text list with value entries in one call. Openness V21 has no "
                    + "Create for text lists; the server writes the .hmi.yml file of HmiTextLists.Import itself (entries) and "
                    + "sets the texts through the project texts (ExportProjectTexts/ImportProjectTexts, one round per "
                    + "language; the list import alone leaves them empty), then reads entries and texts back. Range and bit "
                    + "entries are not offered: the import drops them. Returns: created, replaced, name, entries, lists[] "
                    + "(entriesInFile, entriesImported), texts[] (value, texts per culture as read back), warnings.",
                    Req("device", "name", "entries"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Text list name."),
                        Param("entries", "JSON array of entries {\"value\": <integer>, \"text\": \"...\"}; text in the editing "
                            + "language, or an object of culture to text, e.g. {\"en-US\":\"Stopped\",\"de-DE\":\"Gestoppt\"} "
                            + "(cultures: TiaProject(languageGet)). Example: [{\"value\":0,\"text\":\"Stopped\"},{\"value\":1,"
                            + "\"text\":\"Running\"}]."),
                        Param("replace", "Optional true replaces an existing text list of that name; default false refuses it.")
                    }).ToArray(),
                    destructive: true);
            }
            else if (kind.Kind == "scriptModule")
            {
                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create script module from JS",
                    "Create (or with replace, replace) one global script module from JavaScript text. Openness V21 has no "
                    + "Create for script modules; the server writes the two import files (name.hmi.yml pointing to "
                    + "name.hmi.js) and imports them, then exports the module and returns the code TIA holds. Functions other "
                    + "scripts call are exported (export function ...). Returns: created, replaced, name, code.",
                    Req("device", "name", "code"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Module name without spaces, e.g. Utils."),
                        Param("code", "JavaScript functions, e.g. export function Add(a, b) { return a + b; }. Code that "
                            + "already contains TIA's \"End of Global definition area\" comment (from export) is taken as is."),
                        Param("globalDefinitions", "Optional global definition area (imports, constants) placed before the functions."),
                        Param("replace", "Optional true replaces the code of an existing module; default false refuses it.")
                    }).ToArray(),
                    destructive: true);
            }
            else if (family.CanCreate)
            {
                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create " + kind.Label,
                    "Create a " + kind.Label + " via HmiSoftware." + family.Composition + ".Create(name) with default "
                    + "settings; adjust them with set. Returns: created, name.",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "New " + kind.Label + " name.") }).ToArray());
            }

            if (family.CanDelete)
            {
                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete " + kind.Label,
                    "Delete one " + kind.Label + " via Delete(). Objects that reference it by name (e.g. logging tags of "
                    + "a data log, alarm classes of an alarm log) are not updated. Returns: deleted, name.",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", kind.Label.Substring(0, 1).ToUpperInvariant() + kind.Label.Substring(1) + " name to delete.") }).ToArray(),
                    destructive: true);
            }

            // Text and graphic lists have no writable attribute in Openness V21 (only a read-only Name); they change via import.
            if (kind.Kind == "dataLog" || kind.Kind == "alarmLog" || kind.Kind == "auditTrail" || kind.Kind == "opcUaAlarmType")
            {
                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set " + kind.Label + " property",
                    "Set one " + kind.Label + " attribute (attribute + value)"
                    + (kind.Kind == "dataLog" || kind.Kind == "alarmLog" || kind.Kind == "auditTrail"
                        ? "; nested log settings by dotted path, e.g. Settings.LogMaxSize, Settings.StorageFolder, "
                            + "Settings.LogTimePeriod.Days, Segment.SegmentMaxSize, Backup.BackupMode"
                        : kind.Kind == "opcUaAlarmType"
                            ? "; NodeId and Connection go through SetNodeIdAndConnection (the other value is kept)"
                            : string.Empty)
                    + ". Returns: updated, name, attribute, value.",
                    Req("device", "name", "attribute", "value"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Object name."),
                        Param("attribute", PHmiObjectAttribute),
                        Param("value", PValue)
                    }).ToArray());
            }

            if (kind.Kind == "textList" || kind.Kind == "graphicList" || kind.Kind == "systemTextList" || kind.Kind == "scriptModule")
            {
                var scripts = kind.Kind == "scriptModule";
                var systemLists = kind.Kind == "systemTextList";
                yield return KindOp(
                    "export",
                    kind.Kind,
                    prefix + "export",
                    "export " + kind.Label + "s",
                    scripts
                        ? "Export global script modules to exportDir via HmiScriptModule.Export(DirectoryInfo) for one "
                            + "module (name) or HmiScriptModuleComposition.Export(DirectoryInfo) for all. Returns: exported, "
                            + "exportDir, files[]."
                        : "Export all " + kind.Label + "s of the device with their entries to one YAML file "
                            + "(<fileName>.hmi.yml) via HmiSoftware." + family.Composition + ".Export(DirectoryInfo, fileName). "
                            + (systemLists ? "Use the file with TiaHmiUnified(import) to change system texts. " : "Use the file with TiaHmiUnified(import) to create or change lists. ")
                            + "Returns: exported, exportDir, files[].",
                    Req("device", "exportDir"),
                    pathDev.Concat(new[]
                    {
                        Param("exportDir", "Target directory; created if missing."),
                        Param("name", scripts
                            ? "Optional script module name; default all modules."
                            : "Optional export file name; default " + family.Composition + ".")
                    }).ToArray(),
                    readOnly: true);

                yield return KindOp(
                    "import",
                    kind.Kind,
                    prefix + "import",
                    "import " + kind.Label + "s",
                    scripts
                        ? "Import global script modules from importDir via HmiScriptModuleComposition.Import(DirectoryInfo"
                            + "[, name]); modules with the same name are replaced. Returns: imported, importDir, name."
                        : "Import " + kind.Label + "s from one YAML file in importDir via HmiSoftware." + family.Composition
                            + ".Import(DirectoryInfo, fileName); "
                            + (systemLists
                                ? "the system text lists in the file are updated"
                                : kind.Kind == "textList"
                                    ? "TiaHmiUnified(create, textList) writes such a file from entries"
                                    : "this is the only way to create " + kind.Label + "s")
                            + ", and lists with the same name are replaced. "
                            + (systemLists
                                ? "Returns: imported, importDir, name."
                                : "TIA drops entries it cannot use without an error, so the entry count of every list in the file "
                                    + "is compared with an export. Returns: imported, importDir, name, lists[] (entriesInFile, "
                                    + "entriesImported), warnings."),
                    Req(scripts ? new[] { "device", "importDir" } : new[] { "device", "importDir", "name" }),
                    pathDev.Concat(new[]
                    {
                        Param("importDir", "Directory containing the file(s) to import."),
                        Param("name", scripts
                            ? "Optional script module name to import; default all modules in importDir."
                            : "File name inside importDir (as written by export).")
                    }).ToArray(),
                    destructive: true);
            }
        }

        /// <summary>Plant model of the project: plant views, plant view nodes / CPM object instances, plant object tags.</summary>
        private static IEnumerable<McpToolOperation> BuildPlantModelOperations(HmiUnifiedKind kind, string prefix)
        {
            var project = new[] { Param("path", PProject) };
            var viewAndNode = new[] { Param("plantView", PPlantView), Param("nodePath", PPlantViewNodePath) };

            if (kind.Kind == "plantView")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list plant views",
                    "List the plant views of the project (PlantViewsProvider.PlantViews from V21, Project.PlantViews in V19 and V20; Openness "
                    + "allows one per project); no device needed. Returns: count, items[].name, items[].assignedHmiDevice, "
                    + "items[].nodeCount.",
                    Req(),
                    project.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read plant view",
                    "Read one plant view (default the only one) with Name, AssignedHmiDevice and the whole node tree: "
                    + "nodes[].name, path, plantObjectType (CPM object instances only), nodes. Returns the attributes and nodes.",
                    Req(),
                    project.Concat(new[] { Param("name", "Optional plant view name; default the only plant view.") }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create plant view",
                    "Create the plant view of the project via PlantViewComposition.Create(name) (one per project) and assign "
                    + "it to an HMI software when assignedHmiDevice is given (Unified PC; TIA rejects Comfort panels, then the "
                    + "view stays unassigned and assignmentError says why). Returns: created, name, assignedHmiDevice, assignmentError.",
                    Req("name"),
                    project.Concat(new[]
                    {
                        Param("name", "New plant view name."),
                        Param("assignedHmiDevice", "Optional HMI software name to assign, e.g. HMI_RT_1 (TiaHmiUnified(get, software) name).")
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete plant view",
                    "Delete a plant view with all its nodes and CPM object instances via PlantView.Delete(). Returns: deleted, name.",
                    Req("name"),
                    project.Concat(new[] { Param("name", "Plant view name to delete.") }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set plant view property",
                    "Set Name or AssignedHmiDevice (HMI software name, e.g. HMI_RT_1; empty value removes the assignment) of "
                    + "a plant view. Returns: updated, name, attribute, value.",
                    Req("attribute", "value"),
                    project.Concat(new[]
                    {
                        Param("name", "Optional plant view name; default the only plant view."),
                        Param("attribute", "Name or AssignedHmiDevice."),
                        Param("value", PValue)
                    }).ToArray());
                yield break;
            }

            if (kind.Kind == "plantViewNode")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list plant view nodes",
                    "List all plant view nodes of a plant view, nested ones included. Returns: plantView, count, items[].name, "
                    + "items[].path, items[].plantObjectType (CPM object instances only).",
                    Req(),
                    project.Concat(new[] { Param("plantView", PPlantView), Param("nameFilter", PNameFilter) }).ToArray());

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read plant view node",
                    "Read one plant view node: Name, PlantView, ViewPath, child node names and, for a CPM object instance, "
                    + "plantObjectType and interfaceTags[] (PlcTag, Connection, DataType, AcquisitionMode, Comment) with "
                    + "members[] (InitialValue, ranges, substitute value) and their loggingTags[]. Returns the attributes.",
                    Req("nodePath"),
                    project.Concat(viewAndNode).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create plant view node",
                    "Create a plant view node below the plant view or below parentPath via PlantViewNodeComposition.Create(name); "
                    + "with plantObjectType a CPM object instance of that plant object type from the project library is "
                    + "created (Create(name, plantObjectType)). Returns: created, name, path, plantObjectType.",
                    Req("name"),
                    project.Concat(new[]
                    {
                        Param("plantView", PPlantView),
                        Param("parentPath", "Optional parent node path (slash-separated); default directly below the plant view."),
                        Param("name", "New node name."),
                        Param("plantObjectType", "Optional plant object type name for a CPM object instance, e.g. Mixer.")
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete plant view node",
                    "Delete a plant view node or CPM object instance with everything below it via PlantViewNode.Delete(). "
                    + "Returns: deleted, path.",
                    Req("nodePath"),
                    project.Concat(viewAndNode).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set plant view node property",
                    "Set a plant view node attribute; Name (rename) is the writable one in V21. Returns: updated, name, attribute, value.",
                    Req("nodePath", "attribute", "value"),
                    project.Concat(viewAndNode).Concat(new[]
                    {
                        Param("attribute", "Attribute name, e.g. Name."),
                        Param("value", PValue)
                    }).ToArray());
                yield break;
            }

            var tagScope = new[]
            {
                Param("path", PProject),
                Param("device", "Unified station for HmiSoftware.PlantObjectTags; omit when nodePath selects one CPM object instance."),
                Param("plantView", PPlantView),
                Param("nodePath", "Optional CPM object instance node path; reads its PlantObject.PlantObjectInterfaces instead of the device tags.")
            };

            yield return KindOp(
                "list",
                kind.Kind,
                prefix + "list",
                "list plant object tags",
                "List plant object interface tags of a Unified device (HmiSoftware.PlantObjectTags) or of one CPM object "
                + "instance (nodePath). Returns: count, items[].name, dataType, plcTag, connection.",
                Req(),
                tagScope.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

            yield return KindOp(
                "get",
                kind.Kind,
                prefix + "get",
                "read plant object tags",
                "Read one interface tag (name) or many (names, or all matching nameFilter) with all attributes (PlcTag, "
                + "PlcName, Connection, DataType, HmiDataType, AccessMode, AcquisitionMode, AcquisitionCycle, Persistent, "
                + "Comment) and members[] with nested members and read-only loggingTags[]. Returns single: the attributes; "
                + "bulk: count, objects[], skipped.",
                Req(),
                tagScope.Concat(new[]
                {
                    Param("name", "Single interface tag name; omit to read several."),
                    Param("names", PNames),
                    Param("nameFilter", PNameFilter)
                }).ToArray());

            yield return KindOp(
                "set",
                kind.Kind,
                prefix + "set",
                "set plant object tag property",
                "Set one interface tag attribute (PlcTag, Connection, AcquisitionMode, AcquisitionCycle e.g. T1s, Name, "
                + "Comment) or, with member, one member tag attribute (InitialValue, InitialMinValue.Value, "
                + "InitialMaxValue.ValueType, Comment). PlcTag and Connection need the plant view assigned to an HMI device; "
                + "logging tags of CPM instances are read-only. Returns: updated, name, member, attribute, value.",
                Req("name", "attribute", "value"),
                tagScope.Concat(new[]
                {
                    Param("name", "Interface tag name."),
                    Param("member", "Optional member tag path inside the interface tag, slash-separated for nested members."),
                    Param("attribute", PHmiObjectAttribute),
                    Param("value", PValue),
                    Param("language", PLanguage)
                }).ToArray());
        }

        private static string DescribeObjectKindGetExtras(string kind)
        {
            switch (kind)
            {
                case "dataLog":
                case "alarmLog":
                case "auditTrail":
                    return " (Settings: LogMaxSize, LogTimePeriod, StorageDevice, StorageFolder; Segment: SegmentMaxSize, "
                        + "SegmentStartTime, SegmentTimePeriod; Backup: BackupMode, PrimaryPath)";
                case "textList":
                case "graphicList":
                case "systemTextList":
                    return " (Openness exposes only the name; export writes the entries, whose texts are text library references)";
                case "scriptModule":
                    return " (module name and attributes; export for the script source)";
                case "opcUaAlarmType":
                    return " (AlarmClass, Area, ConditionTypeId, Connection, NodeId)";
                default:
                    return string.Empty;
            }
        }
    }
}
