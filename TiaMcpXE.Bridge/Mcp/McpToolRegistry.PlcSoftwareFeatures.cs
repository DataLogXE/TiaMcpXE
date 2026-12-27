// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaPlcSoftware services of the PLC program (objectKind block): alarm texts and alarm text lists
    /// as XLSX, common alarm classes, ProDiag supervisions, OPC UA server interfaces, DB snapshots, loadable files and
    /// software unit relations.
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PUnit = "Optional software or safety unit; default: program outside units.";
        private const string PCultures = "Optional project languages (JSON array or comma separated, e.g. de-DE,en-US); default all languages.";
        private const string PNewFile = "Absolute path of the new file; existing files are not overwritten.";
        private const string POpcUaKind = "server (companion specification interface), reference (reference namespace) or simatic (interface with own nodes, type Interface in TIA Portal).";

        private static IEnumerable<McpToolOperation> BuildPlcFeatureOperations()
        {
            const string feature = TiaOpennessPlcSoftwareOperations.PlcFeatureMethodPrefix;

            yield return KindOp(
                "alarmTextExport", "block", feature + "alarm_text.export", "export alarm texts",
                "Export the alarm instance texts of the PLC (or one software unit) to an Excel file via "
                + "PlcAlarmTextProvider.ExportInstanceTextsToXlsx. include picks the extra columns. Returns: state, file, logFilePath, log.",
                Req("targetPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("unit", PUnit),
                    Param("targetPath", PNewFile + " Extension .xlsx."),
                    Param("cultures", PCultures),
                    Param("include", "Optional PlcAlarmTextXlsxExportOption: None, IncludeInfoText, IncludeAdditionalTexts, IncludeAlarmClass or All (default).")
                },
                readOnly: true);

            yield return KindOp(
                "alarmTextImport", "block", feature + "alarm_text.import", "import alarm texts",
                "Import alarm instance texts from an Excel file (layout of TiaPlcSoftware(alarmTextExport): sheet Instance alarms, "
                + "custom property FileContent Alarm instances, columns Location, Alarm name, Alarm class, then per field "
                + "\"Alarm text\" - <language> / [<culture>] / Event text and FieldInfo / \"Alarm text\" / Event text, likewise Info text "
                + "and Additional text 1..9) via PlcAlarmTextProvider.ImportInstanceTextsFromXlsx; existing texts are replaced. "
                + "Export first and edit the copy. Returns: state, logFilePath, log.",
                Req("sourcePath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("unit", PUnit),
                    Param("sourcePath", "Absolute path of the .xlsx file."),
                    Param("cultures", PCultures)
                },
                destructive: true);

            yield return KindOp(
                "alarmTextWrite", "block", feature + "alarm_text.write", "write alarm texts",
                "Change alarm instance texts from JSON without editing an Excel file: exports the instance texts "
                + "(alarmTextExport), sets the named cells and imports the copy (alarmTextImport), so alarms, fields and languages "
                + "the JSON does not name keep their values, inherited ones included. alarms "
                + "[{location, alarm, culture, alarmClass, alarmText, infoText, additionalText1..9}]: location and alarm as in "
                + "the Location and Alarm name columns of the export (e.g. the instance DB and Alarm_1). An inherited text needs one "
                + "item per project language. "
                + "Returns: state, changes[].key, changes[].columns, culture, exportedFile, generatedFile, log.",
                Req("alarms"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("unit", PUnit),
                    Param("alarms", "JSON array, e.g. [{\"location\":\"FB_Alarm_DB\",\"alarm\":\"Alarm_1\",\"alarmText\":\"Pump overload\",\"infoText\":\"Check the motor protection\"}]."),
                    Param("culture", "Optional culture of the texts, e.g. en-US; default the project reference language; an item's culture overrides it.")
                },
                destructive: true);

            yield return KindOp(
                "alarmTextListExport", "block", feature + "alarm_text_list.export", "export alarm text lists",
                "Export the PLC alarm text lists to an Excel file via PlcAlarmTextListProvider.ExportToXlsx; TIA refuses when the "
                + "PLC has no text list. Returns: state, file, logFilePath, log.",
                Req("targetPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("unit", PUnit),
                    Param("targetPath", PNewFile + " Extension .xlsx."),
                    Param("textLists", "Optional text list IDs (JSON array or comma separated); default all."),
                    Param("cultures", PCultures)
                },
                readOnly: true);

            yield return KindOp(
                "alarmTextListImport", "block", feature + "alarm_text_list.import", "import alarm text lists",
                "Import PLC alarm text lists from an Excel file via PlcAlarmTextListProvider.ImportFromXlsx. Returns: state, logFilePath, log.",
                Req("sourcePath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("unit", PUnit),
                    Param("sourcePath", "Absolute path of the .xlsx file."),
                    Param("importMode", "Optional ImportOptions: Override (default) or None.")
                },
                destructive: true);

            yield return KindOp(
                "alarmTextListWrite", "block", feature + "alarm_text_list.write", "write alarm text lists",
                "Create or replace PLC alarm text lists from JSON without a template: textLists "
                + "[{name, listRange, comment, entries:[{from, to, text}]}] is written to the XLSX layout of alarmTextListExport "
                + "(sheets TextList: Name, ListRange, Comment [culture]; TextListEntry: Parent, From, To, Text [culture]) and imported "
                + "with PlcAlarmTextListProvider.ImportFromXlsx. Works on a PLC without any text list. listRange as TIA exports it "
                + "(default Decimal); to defaults to from. Returns: state, textLists[], culture, generatedFile, log.",
                Req("textLists"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("unit", PUnit),
                    Param("textLists", "JSON array, e.g. [{\"name\":\"TL_Motor\",\"entries\":[{\"from\":\"0\",\"text\":\"Off\"},{\"from\":\"1\",\"text\":\"On\"}]}]."),
                    Param("culture", "Optional culture of comment and texts, e.g. en-US; default the project reference language."),
                    Param("importMode", "Optional ImportOptions: Override (default) or None.")
                },
                destructive: true);

            yield return KindOp(
                "alarmClassExport", "block", feature + "alarm_class.export", "export common alarm classes",
                "Export the project-wide common alarm classes via AlarmClassDataProvider.Export(FileInfo). device is not used. "
                + "Returns: state, errorCount, warningCount, messages.",
                Req("targetPath"),
                new[] { Param("path", PProject), Param("targetPath", PNewFile + " Extension .dat (TIA rejects others).") },
                readOnly: true);

            yield return KindOp(
                "alarmClassImport", "block", feature + "alarm_class.import", "import common alarm classes",
                "Import common alarm classes into the project via AlarmClassDataProvider.Import(FileInfo), using a file from "
                + "TiaPlcSoftware(alarmClassExport). Returns: state, errorCount, warningCount, messages.",
                Req("sourcePath"),
                new[] { Param("path", PProject), Param("sourcePath", "Absolute path of the exported .dat file.") },
                destructive: true);

            yield return KindOp(
                "supervisionExport", "block", feature + "supervision.export", "export ProDiag supervisions",
                "Export ProDiag data of the PLC: content supervisions (default) writes the global supervisions as .xlsx via "
                + "SupervisionProvider.ExportSupervisionsToXlsx, settings writes the supervision settings as .dat via "
                + "SupervisionSettingsProvider.Export. Returns: state, file, logFilePath.",
                Req("targetPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("targetPath", PNewFile),
                    Param("content", "Optional supervisions (default) or settings.")
                },
                readOnly: true);

            yield return KindOp(
                "supervisionImport", "block", feature + "supervision.import", "import ProDiag supervisions",
                "Import ProDiag data: content supervisions (default, .xlsx via SupervisionProvider.ImportSupervisionsFromXlsx; layout "
                + "of supervisionExport: sheets ProDiag Supervisions and ProDiag Settings, columns ProDiag FB Namespace, ProDiag FB Name, "
                + "ID, Supervised tag, Name, Label of Instance, Trigger, Type of supervision, Category (number 1-8), Subcategory 1/2, "
                + "Delay time, Condition 1-3 with C1-C3 trigger, the text field columns, Tag 1-3, BelongsToUnit; trigger empty for the "
                + "default), "
                + "settings (.dat via SupervisionSettingsProvider.Import) or settingsXlsx (SupervisionProvider.ImportSupervisionSettingsFromXlsx). "
                + "Returns: state, logFilePath, messages.",
                Req("sourcePath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("sourcePath", "Absolute path of the .xlsx or .dat file."),
                    Param("content", "Optional supervisions (default), settings or settingsXlsx."),
                    Param("importMode", "Optional ImportOptions for .xlsx imports: Override (default) or None.")
                },
                destructive: true);

            yield return KindOp(
                "supervisionWrite", "block", feature + "supervision.write", "write ProDiag supervisions",
                "Change or add ProDiag supervisions from JSON without editing an Excel file: exports the supervisions "
                + "(supervisionExport), changes or appends rows and imports the copy (supervisionImport). An item with fb and id (or "
                + "fb and name) that exists is changed; otherwise a supervision is added (supervisedTag and type needed, id defaults to "
                + "the next free one of the FB, trigger and condition triggers False, delayTime T#0ms). Keys: fb, id, name, "
                + "supervisedTag (as exported, e.g. \"\\\"Tag_Bool_1\\\"\"), type (Type of supervision as exported, e.g. O), category "
                + "(1-8), subcategory1/2, delayTime, trigger, condition1..3 and condition1..3Trigger, instanceLabel, fbNamespace, "
                + "belongsToUnit, tag1..3, text (Specific text field in culture) and columns {\"<export header>\": value}. "
                + "Returns: state, changes[].key, changes[].action, changes[].columns, culture, exportedFile, generatedFile, messages.",
                Req("supervisions"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("supervisions", "JSON array, e.g. [{\"fb\":\"ProDiag_FB\",\"supervisedTag\":\"\\\"Tag_Bool_1\\\"\",\"name\":\"Sup_1\",\"type\":\"O\",\"category\":\"1\",\"text\":\"Pump not running\"}]."),
                    Param("culture", "Optional culture of text, e.g. en-US; default the project reference language; an item's culture overrides it."),
                    Param("importMode", "Optional ImportOptions: Override (default) or None.")
                },
                destructive: true);

            yield return KindOp(
                "opcUaInterfaceList", "block", feature + "opc_ua.list", "list OPC UA interfaces",
                "List the OPC UA server interfaces, reference namespaces and SIMATIC server interfaces of the PLC "
                + "(OpcUaProvider.CommunicationGroup.ServerInterfaceGroup) with Name, Enabled, Author and timestamps. "
                + "Returns: count, items[].interfaceKind, items[].name, items[].enabled.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice) });

            yield return KindOp(
                "opcUaInterfaceCreate", "block", feature + "opc_ua.create", "create OPC UA interface",
                "Create an OPC UA server interface (ServerInterfaceComposition.Create), SIMATIC server interface or reference namespace "
                + "(ReferenceNamespaceComposition.Create(name, nodeset XML)). The CPU must support the OPC UA server. Returns: created, item.",
                Req("interfaceKind", "name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("interfaceKind", POpcUaKind),
                    Param("name", "Name of the new interface."),
                    Param("sourcePath", "reference only: absolute path of the OPC UA nodeset XML.")
                });

            yield return KindOp(
                "opcUaInterfaceSet", "block", feature + "opc_ua.set", "change OPC UA interface",
                "Set writable properties of one OPC UA interface, e.g. {\"Enabled\": false, \"Author\": \"me\"}; reference namespaces "
                + "and SIMATIC interfaces also take Name. GenerateNodes and UseStringNodeIds are not offered: reading them crashed TIA "
                + "Portal V21. Returns: results[].property, results[].after.",
                Req("interfaceKind", "name", "propertiesJson"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("interfaceKind", POpcUaKind),
                    Param("name", "Interface name from TiaPlcSoftware(opcUaInterfaceList)."),
                    Param("propertiesJson", "JSON object of property name to new value.")
                });

            yield return KindOp(
                "opcUaInterfaceDelete", "block", feature + "opc_ua.delete", "delete OPC UA interface",
                "Delete one OPC UA server interface, SIMATIC server interface or reference namespace. Returns: deleted, name.",
                Req("interfaceKind", "name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("interfaceKind", POpcUaKind),
                    Param("name", "Interface name.")
                },
                destructive: true);

            yield return KindOp(
                "opcUaInterfaceExport", "block", feature + "opc_ua.export", "export OPC UA interface",
                "Export one OPC UA interface as OPC UA nodeset XML via Export(FileInfo). Returns: file.",
                Req("interfaceKind", "name", "targetPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("interfaceKind", POpcUaKind),
                    Param("name", "Interface name."),
                    Param("targetPath", PNewFile + " Extension .xml.")
                },
                readOnly: true);

            yield return KindOp(
                "opcUaInterfaceImport", "block", feature + "opc_ua.import", "import OPC UA interface",
                "Replace the content of an existing server interface or reference namespace with an OPC UA nodeset XML via "
                + "Import(FileInfo); SIMATIC server interfaces have no import. Returns: file.",
                Req("interfaceKind", "name", "sourcePath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("interfaceKind", "server or reference."),
                    Param("name", "Interface name."),
                    Param("sourcePath", "Absolute path of the nodeset XML.")
                },
                destructive: true);

            yield return KindOp(
                "snapshotCreate", "block", feature + "snapshot.create", "snapshot DB actual values",
                "Create a snapshot of the actual values of a data block via ValueService.CreateSnapshot(); TIA reads the values "
                + "from the online CPU, so the CPU must be online (TiaDevice(goOnline)). Returns: done.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Data block name."), Param("groupPath", PGroupPath) });

            yield return KindOp(
                "liveRead", "block", feature + "live.read", "read DB values from CPU",
                "Read the actual values of data blocks from the online CPU: ValueService.CreateSnapshot() per DB, the snapshot "
                + "values (path, type, value) returned as JSON. Symbolic, also for optimized DBs and without PUT/GET; works with a "
                + "real CPU and with PLCSIM Advanced. Connect first with TiaDevice(goOnline) (after TiaDevice(download) when the "
                + "online program differs). The snapshot stays stored in the offline DB as with the TIA command. Use it to test "
                + "logic: download, set inputs or DB values, wait, read the result. Returns: blocks[].values[] (path, type, value), "
                + "blocks[].readAt.",
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Data block name (global or instance DB)."),
                    Param("names", PNames),
                    Param("groupPath", PGroupPath),
                    Param("members", "Optional member paths (with their sub-members), e.g. Level,Pump; default all.")
                });

            yield return KindOp(
                "snapshotLoad", "block", feature + "snapshot.load", "load snapshot to CPU",
                "Write the stored snapshot of a data block as actual values into the online CPU via "
                + "ValueService.LoadSnapshotAsActualValues(); changes running process values. Returns: done.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Data block name."), Param("groupPath", PGroupPath) },
                destructive: true);

            yield return KindOp(
                "startValuesLoad", "block", feature + "start_values.load", "load start values to CPU",
                "Write the start values of a data block as actual values into the online CPU via "
                + "ValueService.LoadStartValuesAsActualValues(); changes running process values. Returns: done.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Data block name."), Param("groupPath", PGroupPath) },
                destructive: true);

            yield return KindOp(
                "snapshotExport", "block", feature + "snapshot.export", "export DB snapshot",
                "Export the snapshot values of a data block (Snapshot/SnapshotValues with path, type and value, SnapshotDate) as SimaticML "
                + "via InterfaceSnapshot.Export(FileInfo, ExportOptions); create the snapshot first with TiaPlcSoftware(snapshotCreate). Returns: file, size.",
                Req("name", "targetPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Data block name."),
                    Param("groupPath", PGroupPath),
                    Param("targetPath", PNewFile + " Extension .xml."),
                    Param("exportMode", "Optional ExportOptions: WithReadOnly (default; the snapshot values are read-only attributes), WithDefaults or None.")
                },
                readOnly: true);

            yield return KindOp(
                "programUpdate", "block", feature + "program.update", "update instruction versions",
                "Update every instruction of the PLC program to its latest version via PlcSoftware.UpdateProgram(), like the TIA command "
                + "\"Update program\"; save the project first and compile afterwards. Returns: updated.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice) },
                destructive: true);

            yield return KindOp(
                "loadableGenerate", "block", feature + "loadable.generate", "generate loadable file",
                "Generate a loadable file (for download without TIA, e.g. via SIMATIC Automation Tool) via "
                + "LoadableProvider.GenerateLoadable for blocks outside software units (names) or for software units (units). "
                + "Only CPU 1518 (and 1518 variants) with firmware V2.8 or higher; compile first, PlcSim needs blocks compiled with "
                + "simulation support. Returns: generated, file, size.",
                Req("targetPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("names", "Block names outside software units (JSON array or comma separated)."),
                    Param("units", "Software unit names (JSON array or comma separated); alternative to names."),
                    Param("targetPath", PNewFile),
                    Param("target", "Optional TargetOption: Plc (default, real CPU) or PlcSim (simulated CPU).")
                },
                readOnly: true);

            yield return KindOp(
                "unitRelationCreate", "block", feature + "unit_relation.create", "add software unit relation",
                "Allow a software unit to access another unit, a global DB outside units or a technology object DB via "
                + "PlcUnitRelationComposition.Create(relatedObject, UnitRelationType). Returns: created, relatedObject, relationType.",
                Req("name", "relatedObject"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Software unit that gets the relation."),
                    Param("relatedObject", "Name of the related unit, DB or technology object."),
                    Param("relationType", "Optional UnitRelationType: SoftwareUnit (default), NonUnitDB or TODB.")
                });

            yield return KindOp(
                "unitRelationDelete", "block", feature + "unit_relation.delete", "remove software unit relation",
                "Remove a relation of a software unit via PlcUnitRelation.Delete(). Returns: deleted, relatedObject.",
                Req("name", "relatedObject"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Software unit."),
                    Param("relatedObject", "Name of the related object from TiaPlcSoftware(unitList).")
                },
                destructive: true);
        }
    }
}
