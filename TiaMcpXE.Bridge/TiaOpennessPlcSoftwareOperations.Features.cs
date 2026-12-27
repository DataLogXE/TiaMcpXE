// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// PLC software services reached through <c>GetService&lt;T&gt;</c> on PlcSoftware, PlcUnit, the project or a DB:
    /// alarm instance texts and alarm text lists as XLSX (<c>PlcAlarmTextProvider</c>, <c>PlcAlarmTextListProvider</c>),
    /// common alarm classes (<c>AlarmClassDataProvider</c>), ProDiag supervisions (<c>SupervisionProvider</c>,
    /// <c>SupervisionSettingsProvider</c>), OPC UA server interfaces (<c>OpcUaProvider</c>), DB snapshots
    /// (<c>ValueService</c>, <c>InterfaceSnapshot</c>), loadable files (<c>LoadableProvider</c>) and software unit relations.
    /// All bridge methods start with <c>tia.project.plc.feature.</c> and are dispatched by <see cref="DispatchPlcFeature"/>.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        public const string PlcFeatureMethodPrefix = "tia.project.plc.feature.";
        private const int FeatureLogMaxChars = 4000;

        /// <summary>
        /// Properties of OPC UA interfaces that are read and written. Reading ReferenceNamespace.GenerateNodes and
        /// UseStringNodeIds crashed TIA Portal V21 (twice, right after ReferenceNamespaceComposition.Create), so those,
        /// GeneratedInterfaceName and Comment stay out.
        /// </summary>
        private static readonly string[] OpcUaInterfaceProperties = { "Name", "Enabled", "Author", "CreationTime", "LastModified" };

        private static readonly Dictionary<string, string> OpcUaInterfaceCompositions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["server"] = "ServerInterfaces",
            ["reference"] = "ReferenceNamespaces",
            ["simatic"] = "SimaticInterfaces"
        };

        /// <summary>Entry point for every <c>tia.project.plc.feature.*</c> bridge method.</summary>
        public static object DispatchPlcFeature(string method, StringLookupArgs args, object portal, Type portalType)
        {
            // Each case reads its own arguments so the drift tests attribute them to the right operation.
            switch (method)
            {
                case "tia.project.plc.feature.alarm_text.export":
                    return AlarmTextExport(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("unit", null),
                        FeatureRequired(args.Get("targetPath", null), "targetPath"),
                        args.Get("cultures", null),
                        args.Get("include", null));
                case "tia.project.plc.feature.alarm_text.import":
                    return AlarmTextImport(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("unit", null),
                        FeatureRequired(args.Get("sourcePath", null), "sourcePath"),
                        args.Get("cultures", null));
                case "tia.project.plc.feature.alarm_text.write":
                    return AlarmTextWrite(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("unit", null),
                        FeatureRequired(args.Get("alarms", null), "alarms"),
                        args.Get("culture", null));
                case "tia.project.plc.feature.alarm_text_list.export":
                    return AlarmTextListExport(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("unit", null),
                        FeatureRequired(args.Get("targetPath", null), "targetPath"),
                        args.Get("textLists", null),
                        args.Get("cultures", null));
                case "tia.project.plc.feature.alarm_text_list.import":
                    return AlarmTextListImport(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("unit", null),
                        FeatureRequired(args.Get("sourcePath", null), "sourcePath"),
                        args.Get("importMode", null));
                case "tia.project.plc.feature.alarm_text_list.write":
                    return AlarmTextListWrite(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("unit", null),
                        FeatureRequired(args.Get("textLists", null), "textLists"),
                        args.Get("culture", null),
                        args.Get("importMode", null));
                case "tia.project.plc.feature.alarm_class.export":
                    return AlarmClassTransfer(portal, portalType, args.Get("path", null), FeatureRequired(args.Get("targetPath", null), "targetPath"), import: false);
                case "tia.project.plc.feature.alarm_class.import":
                    return AlarmClassTransfer(portal, portalType, args.Get("path", null), FeatureRequired(args.Get("sourcePath", null), "sourcePath"), import: true);
                case "tia.project.plc.feature.supervision.export":
                    return SupervisionExport(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("targetPath", null), "targetPath"),
                        args.Get("content", null));
                case "tia.project.plc.feature.supervision.import":
                    return SupervisionImport(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("sourcePath", null), "sourcePath"),
                        args.Get("content", null),
                        args.Get("importMode", null));
                case "tia.project.plc.feature.supervision.write":
                    return SupervisionWrite(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("supervisions", null), "supervisions"),
                        args.Get("culture", null),
                        args.Get("importMode", null));
                case "tia.project.plc.feature.opc_ua.list":
                    return OpcUaInterfaceList(portal, portalType, args.Get("path", null), args.Get("device", null));
                case "tia.project.plc.feature.opc_ua.create":
                    return OpcUaInterfaceCreate(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("interfaceKind", null), "interfaceKind"),
                        FeatureRequired(args.Get("name", null), "name"),
                        args.Get("sourcePath", null));
                case "tia.project.plc.feature.opc_ua.set":
                    return OpcUaInterfaceSet(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("interfaceKind", null), "interfaceKind"),
                        FeatureRequired(args.Get("name", null), "name"),
                        FeatureRequired(args.Get("propertiesJson", null), "propertiesJson"));
                case "tia.project.plc.feature.opc_ua.delete":
                    return OpcUaInterfaceDelete(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("interfaceKind", null), "interfaceKind"),
                        FeatureRequired(args.Get("name", null), "name"));
                case "tia.project.plc.feature.opc_ua.export":
                    return OpcUaInterfaceTransfer(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("interfaceKind", null), "interfaceKind"),
                        FeatureRequired(args.Get("name", null), "name"),
                        FeatureRequired(args.Get("targetPath", null), "targetPath"),
                        import: false);
                case "tia.project.plc.feature.opc_ua.import":
                    return OpcUaInterfaceTransfer(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("interfaceKind", null), "interfaceKind"),
                        FeatureRequired(args.Get("name", null), "name"),
                        FeatureRequired(args.Get("sourcePath", null), "sourcePath"),
                        import: true);
                case "tia.project.plc.feature.snapshot.create":
                    return DataBlockValueAction(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("name", null), "name"), args.Get("groupPath", null), "CreateSnapshot");
                case "tia.project.plc.feature.snapshot.load":
                    return DataBlockValueAction(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("name", null), "name"), args.Get("groupPath", null), "LoadSnapshotAsActualValues");
                case "tia.project.plc.feature.start_values.load":
                    return DataBlockValueAction(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("name", null), "name"), args.Get("groupPath", null), "LoadStartValuesAsActualValues");
                case "tia.project.plc.feature.live.read":
                    return LiveReadDataBlocks(portal, portalType, args.Get("path", null), args.Get("device", null),
                        args.Get("name", null), args.Get("names", null), args.Get("groupPath", null), args.Get("members", null));
                case "tia.project.plc.feature.snapshot.export":
                    return SnapshotExport(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("name", null), "name"), args.Get("groupPath", null),
                        FeatureRequired(args.Get("targetPath", null), "targetPath"),
                        args.Get("exportMode", null));
                case "tia.project.plc.feature.loadable.generate":
                    return LoadableGenerate(portal, portalType, args.Get("path", null), args.Get("device", null),
                        args.Get("names", null),
                        args.Get("units", null),
                        FeatureRequired(args.Get("targetPath", null), "targetPath"),
                        args.Get("target", null));
                case "tia.project.plc.feature.unit_relation.create":
                    return UnitRelationCreate(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("name", null), "name"),
                        FeatureRequired(args.Get("relatedObject", null), "relatedObject"),
                        args.Get("relationType", null));
                case "tia.project.plc.feature.unit_relation.delete":
                    return UnitRelationDelete(portal, portalType, args.Get("path", null), args.Get("device", null),
                        FeatureRequired(args.Get("name", null), "name"),
                        FeatureRequired(args.Get("relatedObject", null), "relatedObject"));
                case "tia.project.plc.feature.program.update":
                    return ProgramUpdate(portal, portalType, args.Get("path", null), args.Get("device", null));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown PLC feature method: " + method + ".");
            }
        }

        private static string FeatureRequired(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required.");
            }

            return value.Trim();
        }

        // ----- service, file and argument helpers ------------------------------------------------------------------

        /// <summary><c>GetService&lt;T&gt;</c> on <paramref name="owner"/> by full type name, or by the registered service types.</summary>
        private static object TryGetPlcService(object owner, string typeFullName)
        {
            if (owner == null)
            {
                return null;
            }

            var type = FindEngineeringType(owner, typeFullName);
            var service = type == null ? null : GetGenericService(owner, type);
            return service ?? TiaOpennessEngineeringServiceInfos.TryGetServiceByRegisteredType(
                owner, t => string.Equals(t.FullName, typeFullName, StringComparison.Ordinal));
        }

        private static object RequirePlcService(object owner, string typeFullName, string ownerLabel)
        {
            return TryGetPlcService(owner, typeFullName)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    ownerLabel + " offers no " + typeFullName.Substring(typeFullName.LastIndexOf('.') + 1)
                    + "; the CPU type, firmware or project does not support this function.");
        }

        private static Type FindEngineeringType(object context, string typeFullName)
        {
            var t = context?.GetType().Assembly.GetType(typeFullName, false, false);
            if (t != null)
            {
                return t;
            }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var name = asm.GetName().Name;
                if (name == null || !name.StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                {
                    continue;
                }

                t = asm.GetType(typeFullName, false, false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        /// <summary>PlcSoftware, or the software unit <paramref name="unitName"/> of it when given.</summary>
        private static object ResolvePlcFeatureOwner(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string method, out string deviceName, out string ownerLabel)
        {
            if (string.IsNullOrWhiteSpace(unitName))
            {
                var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out deviceName);
                ownerLabel = "PLC '" + deviceName + "'";
                return sw;
            }

            var unit = RequirePlcUnit(portal, portalType, projectKey, deviceKey, unitName, method, out deviceName);
            ownerLabel = "Software unit '" + unitName.Trim() + "'";
            return unit;
        }

        private static object RequirePlcUnit(object portal, Type portalType, string projectKey, string deviceKey, string unitName, string method, out string deviceName)
        {
            return FindUnit(ResolveUnitGroup(portal, portalType, projectKey, deviceKey, method, out deviceName), unitName);
        }

        private static FileInfo PrepareFeatureExportFile(string targetPath)
        {
            var file = new FileInfo(Path.GetFullPath(targetPath));
            if (file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file already exists: " + file.FullName + ".", "Choose a new targetPath; existing files are not overwritten.");
            }

            file.Directory?.Create();
            return file;
        }

        private static FileInfo RequireFeatureImportFile(string sourcePath)
        {
            var file = new FileInfo(Path.GetFullPath(sourcePath));
            if (!file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Source file not found: " + file.FullName + ".");
            }

            return file;
        }

        private static MethodInfo RequireMethod(object target, string name, int parameterCount, Func<ParameterInfo[], bool> match = null)
        {
            return target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameterCount && (match == null || match(m.GetParameters())))
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, target.GetType().Name + "." + name + " (" + parameterCount + " parameters) is not available.");
        }

        /// <summary>Typed <c>List&lt;T&gt;</c> for an <c>IEnumerable&lt;T&gt;</c> parameter; null for an empty selection.</summary>
        private static object BuildTypedList(Type enumerableParameterType, IEnumerable<object> items)
        {
            var list = items?.ToList();
            if (list == null || list.Count == 0)
            {
                return null;
            }

            var elementType = enumerableParameterType.IsGenericType ? enumerableParameterType.GetGenericArguments()[0] : typeof(object);
            var typed = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));
            foreach (var item in list)
            {
                typed.Add(item);
            }

            return typed;
        }

        /// <summary>Active project languages matching the comma separated cultures (e.g. de-DE,en-US); empty selects none.</summary>
        private static List<object> ResolveProjectLanguages(object project, string cultures)
        {
            var wanted = PlcObjectSelection.ParseList(cultures);
            var result = new List<object>();
            if (wanted.Count == 0)
            {
                return result;
            }

            var settings = GetProperty(project, "LanguageSettings");
            var available = new List<object>();
            if (GetProperty(settings, "ActiveLanguages") is IEnumerable active)
            {
                available.AddRange(active.Cast<object>());
            }

            foreach (var culture in wanted)
            {
                var language = available.FirstOrDefault(l =>
                    string.Equals((GetProperty(l, "Culture") as CultureInfo)?.Name, culture, StringComparison.OrdinalIgnoreCase));
                if (language == null)
                {
                    throw new ArgumentException(
                        "Culture '" + culture + "' is not an active project language; active: "
                        + string.Join(", ", available.Select(l => (GetProperty(l, "Culture") as CultureInfo)?.Name)) + ".");
                }

                result.Add(language);
            }

            return result;
        }

        /// <summary>State, log file and the beginning of the log of an XLSX or DAT transfer result.</summary>
        private static Dictionary<string, object> DescribeTransferResult(object result, FileInfo file, bool import)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["import"] = import,
                ["file"] = file.FullName
            };
            if (result == null)
            {
                return map;
            }

            var state = TryGetProperty(result, "State")?.ToString();
            map["state"] = state;
            map["ok"] = state == null || state == "OK" || state == "Success" || state == "Warning";
            if (TryGetProperty(result, "ErrorCount") is int errors)
            {
                map["errorCount"] = errors;
            }

            if (TryGetProperty(result, "WarningCount") is int warnings)
            {
                map["warningCount"] = warnings;
            }

            var messages = ResultMessages(result);
            if (messages.Length > 0)
            {
                map["messages"] = messages;
            }

            if (TryGetProperty(result, "LogFilePath") is FileInfo log)
            {
                map["logFilePath"] = log.FullName;
                if (log.Exists)
                {
                    if (import && state == "Warning")
                    {
                        map["warning"] = "TIA imported with warnings and may have skipped rows: read log.";
                    }

                    var text = File.ReadAllText(log.FullName);
                    map["log"] = text.Length > FeatureLogMaxChars ? text.Substring(0, FeatureLogMaxChars) + " ..." : text;
                }
            }

            return map;
        }

        // ----- alarm texts, alarm text lists and alarm classes -----------------------------------------------------

        private static object AlarmTextExport(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string targetPath, string cultures, string include)
        {
            const string method = PlcFeatureMethodPrefix + "alarm_text.export";
            var owner = ResolvePlcFeatureOwner(portal, portalType, projectKey, deviceKey, unitName, method, out var deviceName, out var label);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var provider = RequirePlcService(owner, "Siemens.Engineering.SW.Alarm.PlcAlarmTextProvider", label);
            var file = PrepareFeatureExportFile(targetPath);
            var m = RequireMethod(provider, "ExportInstanceTextsToXlsx", 3);
            var option = ParseFeatureEnum(m.GetParameters()[2].ParameterType, string.IsNullOrWhiteSpace(include) ? "All" : include);
            var languages = BuildTypedList(m.GetParameters()[1].ParameterType, ResolveProjectLanguages(project, cultures));
            var result = InvokeUnwrapped(m, provider, new[] { file, languages, option });
            var map = DescribeTransferResult(result, file, import: false);
            map["device"] = deviceName;
            return map;
        }

        private static object AlarmTextImport(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string sourcePath, string cultures)
        {
            const string method = PlcFeatureMethodPrefix + "alarm_text.import";
            var owner = ResolvePlcFeatureOwner(portal, portalType, projectKey, deviceKey, unitName, method, out var deviceName, out var label);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var provider = RequirePlcService(owner, "Siemens.Engineering.SW.Alarm.PlcAlarmTextProvider", label);
            var file = RequireFeatureImportFile(sourcePath);
            var m = RequireMethod(provider, "ImportInstanceTextsFromXlsx", 2);
            var languages = BuildTypedList(m.GetParameters()[1].ParameterType, ResolveProjectLanguages(project, cultures));
            var result = InvokeUnwrapped(m, provider, new[] { file, languages });
            var map = DescribeTransferResult(result, file, import: true);
            map["device"] = deviceName;
            return map;
        }

        private static object AlarmTextListExport(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string targetPath, string textLists, string cultures)
        {
            const string method = PlcFeatureMethodPrefix + "alarm_text_list.export";
            var owner = ResolvePlcFeatureOwner(portal, portalType, projectKey, deviceKey, unitName, method, out var deviceName, out var label);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var provider = RequirePlcService(owner, "Siemens.Engineering.SW.Alarm.PlcAlarmTextListProvider", label);
            var file = PrepareFeatureExportFile(targetPath);
            var ids = PlcObjectSelection.ParseList(textLists);
            var languages = ResolveProjectLanguages(project, cultures);
            object result;
            try
            {
                if (ids.Count == 0 && languages.Count == 0)
                {
                    result = InvokeUnwrapped(RequireMethod(provider, "ExportToXlsx", 1), provider, new object[] { file });
                }
                else
                {
                    var m = RequireMethod(provider, "ExportToXlsx", 3);
                    result = InvokeUnwrapped(m, provider, new[]
                    {
                        file,
                        ids.Count == 0 ? null : ids.ToArray(),
                        BuildTypedList(m.GetParameters()[2].ParameterType, languages)
                    });
                }
            }
            catch (Exception ex) when (ex.GetType().Name == "TextListNotFoundException")
            {
                // TIA raises this when the PLC (or unit) has no user text list at all.
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    label + " has no user text lists to export.",
                    "Alarm text lists are user text lists of the PLC (PLC alarm text lists in TIA Portal); create one there or "
                    + "import an XLSX with TiaPlcSoftware(alarmTextListImport) first.");
            }

            var map = DescribeTransferResult(result, file, import: false);
            map["device"] = deviceName;
            return map;
        }

        private static object AlarmTextListImport(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string sourcePath, string importMode)
        {
            const string method = PlcFeatureMethodPrefix + "alarm_text_list.import";
            var owner = ResolvePlcFeatureOwner(portal, portalType, projectKey, deviceKey, unitName, method, out var deviceName, out var label);
            var provider = RequirePlcService(owner, "Siemens.Engineering.SW.Alarm.PlcAlarmTextListProvider", label);
            var file = RequireFeatureImportFile(sourcePath);
            var m = RequireMethod(provider, "ImportFromXlsx", 2);
            var result = InvokeUnwrapped(m, provider, new[] { file, ResolveImportOptionsValue(portalType, provider, importMode) });
            var map = DescribeTransferResult(result, file, import: true);
            map["device"] = deviceName;
            return map;
        }

        /// <summary>
        /// Creates or replaces PLC alarm text lists from JSON: writes the XLSX layout of ExportToXlsx to a temporary file and
        /// imports it with ImportFromXlsx, so no template file and no existing text list are needed.
        /// </summary>
        private static object AlarmTextListWrite(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string textListsJson, string culture, string importMode)
        {
            var lists = PlcAlarmTextListWorkbook.Parse(textListsJson);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var cultureName = string.IsNullOrWhiteSpace(culture) ? ReferenceCultureName(project) : culture.Trim();
            if (string.IsNullOrWhiteSpace(culture))
            {
                TiaMcpCallContext.RecordDefault("culture", cultureName);
            }

            var file = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "generated", "alarmTextLists_" + Guid.NewGuid().ToString("N") + ".xlsx");
            PlcAlarmTextListWorkbook.Write(file, lists, cultureName);
            var result = AlarmTextListImport(portal, portalType, projectKey, deviceKey, unitName, file, importMode);
            if (result is Dictionary<string, object> map)
            {
                map["textLists"] = lists.Select(l => new { name = l.Name, listRange = l.ListRange, entryCount = l.Entries.Count }).ToArray();
                map["culture"] = cultureName;
                map["generatedFile"] = file;
            }

            return result;
        }

        /// <summary>
        /// Changes alarm instance texts from JSON: exports the instance texts, changes the named cells and imports the copy, so
        /// rows and languages the JSON does not name stay as they are.
        /// </summary>
        private static object AlarmTextWrite(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string alarmsJson, string culture)
        {
            var items = PlcXlsxPatches.ParseItems(alarmsJson, "alarms");
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var cultureName = DefaultFeatureCulture(project, culture);
            var folder = GeneratedFeatureFolder();
            var exported = Path.Combine(folder, "alarmTexts_export_" + Guid.NewGuid().ToString("N") + ".xlsx");
            RequireTransferOk(AlarmTextExport(portal, portalType, projectKey, deviceKey, unitName, exported, null, "All"), "Exporting the alarm texts");

            var rows = PlcXlsxSheet.Read(exported, PlcXlsxPatches.InstanceAlarmSheet);
            var changes = PlcXlsxPatches.ApplyAlarmTexts(rows, items, cultureName);
            var generated = Path.Combine(folder, "alarmTexts_" + Guid.NewGuid().ToString("N") + ".xlsx");
            PlcXlsxSheet.WriteCopy(exported, generated, PlcXlsxPatches.InstanceAlarmSheet, rows);
            var result = AlarmTextImport(portal, portalType, projectKey, deviceKey, unitName, generated, null);
            RequireAlarmTextsTaken(result, () =>
            {
                var check = Path.Combine(folder, "alarmTexts_check_" + Guid.NewGuid().ToString("N") + ".xlsx");
                RequireTransferOk(AlarmTextExport(portal, portalType, projectKey, deviceKey, unitName, check, null, "All"), "Exporting the alarm texts for the check");
                return PlcXlsxPatches.NotTaken(PlcXlsxSheet.Read(check, PlcXlsxPatches.InstanceAlarmSheet), changes);
            });
            return DescribeWrite(result, changes, cultureName, exported, generated);
        }

        /// <summary>
        /// TIA skips rows it does not accept and reports only the state Warning. With any other state than OK the texts are
        /// exported once more, and texts that did not arrive are an error.
        /// </summary>
        private static void RequireAlarmTextsTaken(object result, Func<List<string>> readMissing)
        {
            var map = result as Dictionary<string, object>;
            if (map == null || !map.TryGetValue("state", out var state) || state as string == "OK" || state as string == "Success")
            {
                return;
            }

            var missing = readMissing();
            if (missing.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "TIA did not take these alarm texts: " + string.Join("; ", missing) + ".",
                    map.TryGetValue("log", out var log) ? "TIA log: " + log : null);
            }
        }

        /// <summary>
        /// Changes or adds ProDiag supervisions from JSON: exports the supervisions, changes or appends rows and imports the
        /// copy.
        /// </summary>
        private static object SupervisionWrite(
            object portal, Type portalType, string projectKey, string deviceKey, string supervisionsJson, string culture, string importMode)
        {
            var items = PlcXlsxPatches.ParseItems(supervisionsJson, "supervisions");
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var cultureName = DefaultFeatureCulture(project, culture);
            var folder = GeneratedFeatureFolder();
            var exported = Path.Combine(folder, "supervisions_export_" + Guid.NewGuid().ToString("N") + ".xlsx");
            RequireTransferOk(SupervisionExport(portal, portalType, projectKey, deviceKey, exported, null), "Exporting the ProDiag supervisions");

            var rows = PlcXlsxSheet.Read(exported, PlcXlsxPatches.SupervisionSheet);
            var changes = PlcXlsxPatches.ApplySupervisions(rows, items, cultureName);
            var generated = Path.Combine(folder, "supervisions_" + Guid.NewGuid().ToString("N") + ".xlsx");
            PlcXlsxSheet.WriteCopy(exported, generated, PlcXlsxPatches.SupervisionSheet, rows);
            var result = SupervisionImport(portal, portalType, projectKey, deviceKey, generated, null, importMode);
            return DescribeWrite(result, changes, cultureName, exported, generated);
        }

        private static string DefaultFeatureCulture(object project, string culture)
        {
            if (!string.IsNullOrWhiteSpace(culture))
            {
                return culture.Trim();
            }

            var name = ReferenceCultureName(project);
            TiaMcpCallContext.RecordDefault("culture", name);
            return name;
        }

        private static string GeneratedFeatureFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "generated");
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static void RequireTransferOk(object result, string step)
        {
            if (result is Dictionary<string, object> map && map.TryGetValue("ok", out var ok) && ok is bool b && !b)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    step + " failed (state " + (map.TryGetValue("state", out var state) ? state : "?") + ").",
                    map.TryGetValue("logFilePath", out var log) ? "See the TIA log " + log + "." : null);
            }
        }

        private static object DescribeWrite(object result, List<PlcXlsxRowChange> changes, string culture, string exported, string generated)
        {
            if (result is Dictionary<string, object> map)
            {
                map["changes"] = changes.Select(c => new { key = c.Key, action = c.Action, columns = c.Columns }).ToArray();
                map["culture"] = culture;
                map["exportedFile"] = exported;
                map["generatedFile"] = generated;
            }

            return result;
        }

        /// <summary>Culture name of the project reference language (LanguageSettings.ReferenceLanguage.Culture), default en-US.</summary>
        private static string ReferenceCultureName(object project)
        {
            object Get(object o, string name) => o?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);
            try
            {
                return (Get(Get(Get(project, "LanguageSettings"), "ReferenceLanguage"), "Culture") as CultureInfo)?.Name ?? "en-US";
            }
            catch (TargetInvocationException ex)
            {
                TiaMcpCallContext.AddNotice("The reference language could not be read (" + (ex.InnerException?.Message ?? ex.Message) + "); en-US is used.");
                return "en-US";
            }
        }

        private static object AlarmClassTransfer(object portal, Type portalType, string projectKey, string filePath, bool import)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var provider = RequirePlcService(project, "Siemens.Engineering.SW.Alarm.AlarmClassDataProvider", "The project");
            var file = import ? RequireFeatureImportFile(filePath) : PrepareFeatureExportFile(filePath);
            var result = InvokeMethod(provider, import ? "Import" : "Export", new object[] { file });
            return DescribeTransferResult(result, file, import);
        }

        // ----- ProDiag supervisions --------------------------------------------------------------------------------

        private static object SupervisionExport(object portal, Type portalType, string projectKey, string deviceKey, string targetPath, string content)
        {
            const string method = PlcFeatureMethodPrefix + "supervision.export";
            var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out var deviceName);
            var file = PrepareFeatureExportFile(targetPath);
            object result;
            switch (NormalizeSupervisionContent(content, allowXlsxSettings: false))
            {
                case "settings":
                    var settings = RequireSupervisionSettings(portal, portalType, projectKey, sw);
                    result = InvokeMethod(settings, "Export", new object[] { file });
                    break;
                default:
                    var provider = RequirePlcService(sw, "Siemens.Engineering.SW.Supervision.SupervisionProvider", "PLC '" + deviceName + "'");
                    result = InvokeMethod(provider, "ExportSupervisionsToXlsx", new object[] { file });
                    break;
            }

            var map = DescribeTransferResult(result, file, import: false);
            map["device"] = deviceName;
            return map;
        }

        private static object SupervisionImport(
            object portal, Type portalType, string projectKey, string deviceKey, string sourcePath, string content, string importMode)
        {
            const string method = PlcFeatureMethodPrefix + "supervision.import";
            var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out var deviceName);
            var file = RequireFeatureImportFile(sourcePath);
            object result;
            switch (NormalizeSupervisionContent(content, allowXlsxSettings: true))
            {
                case "settings":
                    var settings = RequireSupervisionSettings(portal, portalType, projectKey, sw);
                    result = InvokeMethod(settings, "Import", new object[] { file });
                    break;
                case "settingsXlsx":
                    var xlsxProvider = RequirePlcService(sw, "Siemens.Engineering.SW.Supervision.SupervisionProvider", "PLC '" + deviceName + "'");
                    result = InvokeMethod(xlsxProvider, "ImportSupervisionSettingsFromXlsx", new[] { file, ResolveImportOptionsValue(portalType, xlsxProvider, importMode) });
                    break;
                default:
                    var provider = RequirePlcService(sw, "Siemens.Engineering.SW.Supervision.SupervisionProvider", "PLC '" + deviceName + "'");
                    result = InvokeMethod(provider, "ImportSupervisionsFromXlsx", new[] { file, ResolveImportOptionsValue(portalType, provider, importMode) });
                    break;
            }

            var map = DescribeTransferResult(result, file, import: true);
            map["device"] = deviceName;
            return map;
        }

        /// <summary>SupervisionSettingsProvider of the PLC software or, as offered by TIA V21, of the project.</summary>
        private static object RequireSupervisionSettings(object portal, Type portalType, string projectKey, object plcSoftware)
        {
            const string typeName = "Siemens.Engineering.SW.Supervision.SupervisionSettingsProvider";
            return TryGetPlcService(plcSoftware, typeName)
                ?? RequirePlcService(TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _), typeName, "The project");
        }

        internal static string NormalizeSupervisionContent(string content, bool allowXlsxSettings)
        {
            var c = string.IsNullOrWhiteSpace(content) ? "supervisions" : content.Trim();
            if (string.Equals(c, "supervisions", StringComparison.OrdinalIgnoreCase))
            {
                return "supervisions";
            }

            if (string.Equals(c, "settings", StringComparison.OrdinalIgnoreCase))
            {
                return "settings";
            }

            if (allowXlsxSettings && string.Equals(c, "settingsXlsx", StringComparison.OrdinalIgnoreCase))
            {
                return "settingsXlsx";
            }

            throw new ArgumentException("content must be supervisions or settings" + (allowXlsxSettings ? " or settingsXlsx" : string.Empty) + "; got '" + c + "'.");
        }

        // ----- OPC UA server interfaces ----------------------------------------------------------------------------

        private static object OpcUaInterfaceGroup(object portal, Type portalType, string projectKey, string deviceKey, string method, out string deviceName)
        {
            var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out deviceName);
            var provider = RequirePlcService(sw, "Siemens.Engineering.SW.OpcUa.OpcUaProvider", "PLC '" + deviceName + "'");
            var group = GetProperty(GetProperty(provider, "CommunicationGroup"), "ServerInterfaceGroup");
            return group ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "OpcUaProvider of PLC '" + deviceName + "' has no ServerInterfaceGroup.");
        }

        internal static string OpcUaCompositionName(string interfaceKind)
        {
            if (interfaceKind != null && OpcUaInterfaceCompositions.TryGetValue(interfaceKind.Trim(), out var composition))
            {
                return composition;
            }

            throw new ArgumentException("interfaceKind must be server, reference or simatic; got '" + interfaceKind + "'.");
        }

        private static object RequireOpcUaInterface(object group, string interfaceKind, string name)
        {
            var composition = GetProperty(group, OpcUaCompositionName(interfaceKind)) as IEnumerable;
            var names = new List<string>();
            foreach (var item in composition?.Cast<object>() ?? Enumerable.Empty<object>())
            {
                var itemName = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
                if (string.Equals(itemName, name, StringComparison.Ordinal))
                {
                    return item;
                }

                names.Add(itemName);
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "OPC UA " + interfaceKind + " interface not found: " + name + ". Available: " + (names.Count == 0 ? "(none)" : string.Join(", ", names)) + ".");
        }

        private static object DescribeOpcUaInterface(object item, string kind)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal) { ["interfaceKind"] = kind };
            foreach (var name in OpcUaInterfaceProperties)
            {
                var p = item.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                if (p == null)
                {
                    continue;
                }

                try
                {
                    map[char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1)] = ToJsonFriendly(p.GetValue(item, null));
                }
                catch (TargetInvocationException ex)
                {
                    map[char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1)] = "(error: " + (ex.InnerException?.Message ?? ex.Message) + ")";
                }
            }

            return map;
        }

        private static object OpcUaInterfaceList(object portal, Type portalType, string projectKey, string deviceKey)
        {
            var group = OpcUaInterfaceGroup(portal, portalType, projectKey, deviceKey, PlcFeatureMethodPrefix + "opc_ua.list", out var deviceName);
            var items = new List<object>();
            foreach (var pair in OpcUaInterfaceCompositions)
            {
                if (GetProperty(group, pair.Value) is IEnumerable composition)
                {
                    items.AddRange(composition.Cast<object>().Select(i => DescribeOpcUaInterface(i, pair.Key)));
                }
            }

            return new { device = deviceName, count = items.Count, items = items.ToArray() };
        }

        private static object OpcUaInterfaceCreate(
            object portal, Type portalType, string projectKey, string deviceKey, string interfaceKind, string name, string sourcePath)
        {
            var group = OpcUaInterfaceGroup(portal, portalType, projectKey, deviceKey, PlcFeatureMethodPrefix + "opc_ua.create", out var deviceName);
            var compositionName = OpcUaCompositionName(interfaceKind);
            var composition = GetProperty(group, compositionName)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "ServerInterfaceGroup has no " + compositionName + ".");
            object created;
            if (compositionName == "ReferenceNamespaces")
            {
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    throw new ArgumentException("args.sourcePath (OPC UA nodeset XML) is required for interfaceKind reference.");
                }

                created = InvokeMethod(composition, "Create", new object[] { name, RequireFeatureImportFile(sourcePath) });
            }
            else
            {
                created = InvokeMethod(composition, "Create", new object[] { name });
            }

            return new { created = true, device = deviceName, item = DescribeOpcUaInterface(created, interfaceKind.Trim().ToLowerInvariant()) };
        }

        private static object OpcUaInterfaceSet(
            object portal, Type portalType, string projectKey, string deviceKey, string interfaceKind, string name, string propertiesJson)
        {
            var group = OpcUaInterfaceGroup(portal, portalType, projectKey, deviceKey, PlcFeatureMethodPrefix + "opc_ua.set", out var deviceName);
            var item = RequireOpcUaInterface(group, interfaceKind, name);
            JsonObject properties;
            try
            {
                properties = JsonNode.Parse(propertiesJson) as JsonObject;
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("propertiesJson is not valid JSON: " + ex.Message, ex);
            }

            if (properties == null)
            {
                throw new ArgumentException("propertiesJson must be a JSON object.");
            }

            var results = new List<object>();
            foreach (var pair in properties)
            {
                var p = OpcUaInterfaceProperties.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)
                    ? item.GetType().GetProperty(pair.Key, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase)
                    : null;
                if (p == null || !p.CanWrite)
                {
                    results.Add(new
                    {
                        property = pair.Key,
                        status = "error",
                        message = p == null ? "not supported; writable: Name (reference and simatic), Enabled, Author" : "read-only"
                    });
                    continue;
                }

                var before = ToJsonFriendly(p.GetValue(item, null));
                try
                {
                    var raw = pair.Value is JsonValue v && v.TryGetValue(out string s) ? s : pair.Value?.ToJsonString().Trim('"');
                    p.SetValue(item, ConvertForOpenness(raw, p.PropertyType), null);
                    results.Add(new { property = p.Name, status = "set", before, after = ToJsonFriendly(p.GetValue(item, null)) });
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    results.Add(new { property = p.Name, status = "error", before, message = DescribeOpennessError(ex) });
                }
            }

            return new { device = deviceName, name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"), results = results.ToArray() };
        }

        private static object OpcUaInterfaceDelete(object portal, Type portalType, string projectKey, string deviceKey, string interfaceKind, string name)
        {
            var group = OpcUaInterfaceGroup(portal, portalType, projectKey, deviceKey, PlcFeatureMethodPrefix + "opc_ua.delete", out var deviceName);
            var item = RequireOpcUaInterface(group, interfaceKind, name);
            InvokeMethod(item, "Delete", new object[0]);
            return new { deleted = true, device = deviceName, interfaceKind = interfaceKind.Trim(), name };
        }

        private static object OpcUaInterfaceTransfer(
            object portal, Type portalType, string projectKey, string deviceKey, string interfaceKind, string name, string filePath, bool import)
        {
            var method = PlcFeatureMethodPrefix + (import ? "opc_ua.import" : "opc_ua.export");
            var group = OpcUaInterfaceGroup(portal, portalType, projectKey, deviceKey, method, out var deviceName);
            var item = RequireOpcUaInterface(group, interfaceKind, name);
            var file = import ? RequireFeatureImportFile(filePath) : PrepareFeatureExportFile(filePath);
            InvokeMethod(item, import ? "Import" : "Export", new object[] { file });
            if (import)
            {
                NoteLostOpcUaNodes(item, file);
            }

            return new { device = deviceName, interfaceKind = interfaceKind.Trim(), name, import, file = file.FullName };
        }

        /// <summary>
        /// Import(FileInfo) returns nothing, and TIA drops nodes it cannot use without an error. So the interface is exported
        /// once more and the nodes of the file that are missing there are reported.
        /// </summary>
        private static void NoteLostOpcUaNodes(object item, FileInfo source)
        {
            var check = new FileInfo(Path.Combine(GeneratedFeatureFolder(), "opcua_check_" + Guid.NewGuid().ToString("N") + ".xml"));
            List<string> lost;
            try
            {
                InvokeMethod(item, "Export", new object[] { check });
                lost = LostOpcUaNodes(File.ReadAllText(source.FullName), File.ReadAllText(check.FullName));
            }
            catch (Exception ex) when (!TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                TiaMcpCallContext.AddNotice("The imported nodes could not be checked (" + (ex.InnerException?.Message ?? ex.Message) + ").");
                return;
            }

            if (lost.Count > 0)
            {
                TiaMcpCallContext.AddNotice(
                    "TIA did not take " + lost.Count + " node(s) of the nodeset and reported no error: "
                    + string.Join(", ", lost.Take(20)) + (lost.Count > 20 ? ", ..." : string.Empty) + ".");
            }
        }

        /// <summary>BrowseNames of the UA nodes in <paramref name="source"/> that <paramref name="imported"/> does not contain.</summary>
        internal static List<string> LostOpcUaNodes(string source, string imported)
        {
            List<string> Names(string xml)
            {
                using (var reader = System.Xml.XmlReader.Create(new StringReader(xml)))
                {
                    return System.Xml.Linq.XDocument.Load(reader).Descendants()
                        .Where(e => e.Name.LocalName.StartsWith("UA", StringComparison.Ordinal) && e.Attribute("NodeId") != null)
                        .Select(e => ((string)e.Attribute("BrowseName") ?? string.Empty).Split(':').Last())
                        .ToList();
                }
            }

            var present = Names(imported);
            return Names(source).Where(n => !present.Remove(n)).ToList();
        }

        // ----- DB snapshots and start values -----------------------------------------------------------------------

        private static object RequireDataBlockService(object block, string blockName, string typeFullName)
        {
            return TryGetPlcService(block, typeFullName)
                ?? TryGetPlcService(TryGetProperty(block, "Interface"), typeFullName)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Block '" + blockName + "' offers no " + typeFullName.Substring(typeFullName.LastIndexOf('.') + 1) + "; only data blocks support snapshots.");
        }

        private static object DataBlockValueAction(
            object portal, Type portalType, string projectKey, string deviceKey, string name, string groupPath, string action)
        {
            var method = PlcFeatureMethodPrefix + "snapshot." + action;
            var block = ResolveKindItem(portal, portalType, projectKey, deviceKey, BlockKind, name, groupPath, method, out var deviceName, out var foundGroupPath);
            // CreateSnapshot reads the actual values of the online CPU; the two Load actions write values into it.
            var access = string.Equals(action, "CreateSnapshot", StringComparison.Ordinal)
                ? AllowedTargetAddresses.OnlineAccess.Read
                : AllowedTargetAddresses.OnlineAccess.Write;
            RefuseNotAllowedCpu(ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out _), portalType, "Online " + action, access);
            var service = RequireDataBlockService(block, name, "Siemens.Engineering.SW.Blocks.Interface.ValueService");
            InvokeMethod(service, action, new object[0]);
            return new { done = true, action, device = deviceName, name, groupPath = foundGroupPath };
        }

        private static object SnapshotExport(
            object portal, Type portalType, string projectKey, string deviceKey, string name, string groupPath, string targetPath, string exportMode)
        {
            var method = PlcFeatureMethodPrefix + "snapshot.export";
            var block = ResolveKindItem(portal, portalType, projectKey, deviceKey, BlockKind, name, groupPath, method, out var deviceName, out _);
            var snapshot = RequireDataBlockService(block, name, "Siemens.Engineering.SW.Blocks.InterfaceSnapshot");
            var file = PrepareFeatureExportFile(targetPath);
            // The snapshot values are read-only attributes, so WithDefaults would write an empty document.
            var mode = string.IsNullOrWhiteSpace(exportMode) ? "WithReadOnly" : exportMode;
            InvokeMethod(snapshot, "Export", new[] { file, ResolveExportOptionsValue(portalType, snapshot, mode) });
            return new { exported = true, device = deviceName, name, file = file.FullName, size = new FileInfo(file.FullName).Exists ? new FileInfo(file.FullName).Length : 0 };
        }

        /// <summary>
        /// Actual values of data blocks in the online CPU: ValueService.CreateSnapshot reads them from the CPU (symbolic, also
        /// for optimized DBs, no PUT/GET), InterfaceSnapshot.Export writes them as SnapshotValues/Value (Path, Type, text) to a
        /// temporary file that is parsed and deleted. The snapshot stays stored in the offline DB, as after the TIA command
        /// "Snapshot of the actual values".
        /// </summary>
        private static object LiveReadDataBlocks(
            object portal, Type portalType, string projectKey, string deviceKey, string name, string names, string groupPath, string members)
        {
            var method = PlcFeatureMethodPrefix + "live.read";
            var requested = PlcObjectSelection.ParseList(names).ToList();
            if (!string.IsNullOrWhiteSpace(name))
            {
                requested.Insert(0, name.Trim());
            }

            if (requested.Count == 0)
            {
                throw new ArgumentException("args.name or args.names (data blocks) is required for " + method + ".");
            }

            var memberFilter = PlcObjectSelection.ParseList(members);
            var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out var deviceName);
            RefuseNotAllowedCpu(sw, portalType, "Online read", AllowedTargetAddresses.OnlineAccess.Read);
            var blocks = new List<object>();
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "live");
            Directory.CreateDirectory(directory);
            var distinct = requested.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            for (var i = 0; i < distinct.Count; i++)
            {
                var blockName = distinct[i];
                TiaMcpCallContext.ReportProgress(i, distinct.Count, blockName);
                var block = ResolveKindItem(portal, portalType, projectKey, deviceKey, BlockKind, blockName, groupPath, method, out _, out var foundGroupPath);
                var valueService = RequireDataBlockService(block, blockName, "Siemens.Engineering.SW.Blocks.Interface.ValueService");
                try
                {
                    InvokeMethod(valueService, "CreateSnapshot", new object[0]);
                }
                catch (Exception ex)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OpennessError,
                        "Reading the actual values of '" + blockName + "' from the CPU failed: " + DescribeOpennessError(ex),
                        "The CPU must be reachable and the DB downloaded: connect with TiaDevice(goOnline) first, and download "
                            + "the program (TiaDevice(download)) when the online DB differs from the project.",
                        ex);
                }

                var snapshot = RequireDataBlockService(block, blockName, "Siemens.Engineering.SW.Blocks.InterfaceSnapshot");
                var file = new FileInfo(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".xml"));
                try
                {
                    InvokeMethod(snapshot, "Export", new[] { file, ResolveExportOptionsValue(portalType, snapshot, "WithReadOnly") });
                    var values = ParseSnapshotValues(File.ReadAllText(file.FullName), memberFilter);
                    blocks.Add(new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(block, "Name") ?? blockName,
                        groupPath = foundGroupPath,
                        readAt = DateTime.UtcNow.ToString("o"),
                        valueCount = values.Count,
                        values = values.Select(v => new { path = v.Path, type = v.Type, value = v.Value }).ToArray()
                    });
                }
                finally
                {
                    try
                    {
                        file.Refresh();
                        if (file.Exists)
                        {
                            file.Delete();
                        }
                    }
                    catch (IOException ex)
                    {
                        TiaMcpCallContext.AddNotice("Temporary snapshot file not deleted: " + file.FullName + " (" + ex.Message + ").");
                    }
                }
            }

            TiaMcpCallContext.ReportProgress(distinct.Count, distinct.Count, null);
            return new { device = deviceName, source = "online CPU (DB snapshot)", count = blocks.Count, blocks };
        }

        /// <summary>
        /// Values of a SnapshotValues document (SW.Interface.Snapshot.xsd: Value elements with Path and Type), optionally
        /// limited to members whose path equals or starts with one of <paramref name="memberFilter"/> (dotted, case-insensitive).
        /// </summary>
        internal static List<LiveValue> ParseSnapshotValues(string xml, IReadOnlyCollection<string> memberFilter)
        {
            var document = System.Xml.Linq.XDocument.Parse(xml);
            var values = new List<LiveValue>();
            foreach (var element in document.Descendants().Where(e => e.Name.LocalName == "Value"))
            {
                var path = (string)element.Attribute("Path");
                if (path == null)
                {
                    continue;
                }

                if (memberFilter != null && memberFilter.Count > 0 && !memberFilter.Any(f => MemberPathMatches(path, f)))
                {
                    continue;
                }

                // TIA writes digit groups in integers (-2_147_483_648); clients expect plain numbers.
                var text = element.Value;
                if (System.Text.RegularExpressions.Regex.IsMatch(text, "^[+-]?[0-9][0-9_]*$"))
                {
                    text = text.Replace("_", string.Empty);
                }

                values.Add(new LiveValue(path, (string)element.Attribute("Type"), text));
            }

            return values;
        }

        private static bool MemberPathMatches(string path, string filter)
        {
            var f = filter.Trim().Trim('"');
            return path.Equals(f, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(f + ".", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(f + "[", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>One actual value of a DB member.</summary>
        internal sealed class LiveValue
        {
            public LiveValue(string path, string type, string value)
            {
                Path = path;
                Type = type;
                Value = value;
            }

            public string Path { get; }

            public string Type { get; }

            public string Value { get; }
        }

        // ----- program update --------------------------------------------------------------------------------------

        /// <summary>PlcSoftware.UpdateProgram() (manual "Updating PLC program"): every instruction gets its latest version.</summary>
        private static object ProgramUpdate(object portal, Type portalType, string projectKey, string deviceKey)
        {
            var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, PlcFeatureMethodPrefix + "program.update", out var deviceName);
            EnsurePlcOffline(sw, portalType, deviceName);
            var update = sw.GetType().GetMethod("UpdateProgram", Type.EmptyTypes)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "PlcSoftware.UpdateProgram() is not available in this Openness version.");
            InvokeUnwrapped(update, sw, new object[0]);
            return new { updated = true, device = deviceName };
        }

        // ----- loadable files --------------------------------------------------------------------------------------

        private static object LoadableGenerate(
            object portal, Type portalType, string projectKey, string deviceKey, string names, string units, string targetPath, string target)
        {
            const string method = PlcFeatureMethodPrefix + "loadable.generate";
            var blockNames = PlcObjectSelection.ParseList(names);
            var unitNames = PlcObjectSelection.ParseList(units);
            if ((blockNames.Count == 0) == (unitNames.Count == 0))
            {
                throw new ArgumentException("Pass either names (blocks outside software units) or units (software units), not both.");
            }

            var sw = ResolvePlcSoftware(portal, portalType, projectKey, deviceKey, method, out var deviceName);
            const string providerType = "Siemens.Engineering.SW.Loader.LoadableProvider";
            var owners = new[] { sw, GetProperty(sw, "BlockGroup"), TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _) };
            var provider = owners.Select(o => TryGetPlcService(o, providerType)).FirstOrDefault(p => p != null)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "PLC '" + deviceName + "' offers no LoadableProvider; Openness generates loadable files only for an "
                    + "S7-1500 CPU 1518 (or a 1518 variant) with firmware V2.8 or higher.");
            var forUnits = unitNames.Count > 0;
            var m = RequireMethod(provider, "GenerateLoadable", 3, ps => ps[1].ParameterType.IsGenericType
                && ps[1].ParameterType.GetGenericArguments()[0].Name == (forUnits ? "PlcUnit" : "PlcBlock"));
            var selection = new List<object>();
            if (forUnits)
            {
                selection.AddRange(unitNames.Select(u => RequirePlcUnit(portal, portalType, projectKey, deviceKey, u, method, out _)));
                if (selection.Any(u => u.GetType().Name == "PlcSafetyUnit"))
                {
                    throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "TIA generates no loadable file for the safety unit; only standard software units are allowed.");
                }
            }
            else
            {
                var root = ResolveGroupByPath(sw, null, BlockKind);
                foreach (var blockName in blockNames)
                {
                    selection.Add(FindItemRecursive(root, blockName, BlockKind, out _, string.Empty)
                        ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Block not found: " + blockName + "."));
                }
            }

            var file = PrepareFeatureExportFile(targetPath);
            var targetOption = ParseFeatureEnum(m.GetParameters()[2].ParameterType, string.IsNullOrWhiteSpace(target) ? "Plc" : target);
            InvokeUnwrapped(m, provider, new[] { file, BuildTypedList(m.GetParameters()[1].ParameterType, selection), targetOption });
            file.Refresh();
            return new
            {
                generated = file.Exists,
                device = deviceName,
                file = file.FullName,
                size = file.Exists ? file.Length : 0,
                target = targetOption.ToString(),
                blocks = forUnits ? null : blockNames.ToArray(),
                units = forUnits ? unitNames.ToArray() : null
            };
        }

        // ----- software unit relations -----------------------------------------------------------------------------

        private static object UnitRelationCreate(
            object portal, Type portalType, string projectKey, string deviceKey, string unitName, string relatedObject, string relationType)
        {
            const string method = PlcFeatureMethodPrefix + "unit_relation.create";
            var unit = RequirePlcUnit(portal, portalType, projectKey, deviceKey, unitName, method, out var deviceName);
            var relations = GetProperty(unit, "Relations") ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcUnit.Relations not found.");
            var m = RequireMethod(relations, "Create", 2);
            var type = ParseFeatureEnum(m.GetParameters()[1].ParameterType, string.IsNullOrWhiteSpace(relationType) ? "SoftwareUnit" : relationType);
            var relation = InvokeUnwrapped(m, relations, new[] { relatedObject, type });
            return new
            {
                created = true,
                device = deviceName,
                unit = unitName,
                relatedObject = TryGetProperty(relation, "RelatedObject")?.ToString(),
                relationType = TryGetProperty(relation, "RelationType")?.ToString()
            };
        }

        private static object UnitRelationDelete(object portal, Type portalType, string projectKey, string deviceKey, string unitName, string relatedObject)
        {
            const string method = PlcFeatureMethodPrefix + "unit_relation.delete";
            var unit = RequirePlcUnit(portal, portalType, projectKey, deviceKey, unitName, method, out var deviceName);
            var relations = GetProperty(unit, "Relations") ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcUnit.Relations not found.");
            var relation = InvokeMethod(relations, "Find", new object[] { relatedObject })
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Unit '" + unitName + "' has no relation to '" + relatedObject + "'.", "TiaPlcSoftware(unitList) lists the relations.");
            InvokeMethod(relation, "Delete", new object[0]);
            return new { deleted = true, device = deviceName, unit = unitName, relatedObject };
        }

        private static object ParseFeatureEnum(Type enumType, string text)
        {
            try
            {
                return Enum.Parse(enumType, text.Replace('|', ','), ignoreCase: true);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException("'" + text + "' is not a valid " + enumType.Name + "; allowed: " + string.Join(", ", Enum.GetNames(enumType)) + ".");
            }
        }
    }
}
