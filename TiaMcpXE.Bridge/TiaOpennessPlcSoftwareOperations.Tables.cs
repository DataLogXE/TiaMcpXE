// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Watch and force tables (PlcSoftware.WatchAndForceTableGroup), technology objects
    /// (PlcSoftware.TechnologicalObjectGroup, TechnologicalInstanceDBComposition.Create) and software units (PlcUnitProvider).
    /// List, export, import, delete and folders reuse the generic object kind implementation.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private static readonly PlcObjectKindInfo WatchTableKind = new PlcObjectKindInfo
        {
            Kind = "watchTable",
            RootGroupProperty = "WatchAndForceTableGroup",
            ItemsProperty = "WatchTables",
            BridgeMethodPrefix = "tia.project.plc.watch_table"
        };

        private static readonly PlcObjectKindInfo TechnologyObjectKind = new PlcObjectKindInfo
        {
            Kind = "technologyObject",
            RootGroupProperty = "TechnologicalObjectGroup",
            ItemsProperty = "TechnologicalObjects",
            BridgeMethodPrefix = "tia.project.plc.technology_object"
        };

        // ------------------------------------------------------------------
        // Generic kind entry points (list / export / import / delete / folders) for any objectKind
        // ------------------------------------------------------------------

        public static object ListPlcKind(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string groupPath, string nameFilter)
        {
            return ListPlcObjects(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, KindByName(objectKind));
        }

        public static object ExportPlcKind(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string names, string groupPath,
            string nameFilter, bool recursive, string targetPath, bool overwrite, string exportMode)
        {
            return ExportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, names, groupPath, nameFilter, recursive, targetPath, overwrite, exportMode,
                KindByName(objectKind));
        }

        public static object ImportPlcKind(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string groupPath, string sourcePath, string importMode)
        {
            return ImportPlcObjects(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, sourcePath, importMode, KindByName(objectKind));
        }

        public static object DeletePlcKind(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string groupPath)
        {
            return DeletePlcObject(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, KindByName(objectKind));
        }

        public static object ListPlcKindGroups(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string groupPath, string nameFilter)
        {
            return ListPlcGroups(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, KindByName(objectKind));
        }

        public static object CreatePlcKindGroup(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string parentGroupPath)
        {
            return CreatePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, parentGroupPath, KindByName(objectKind));
        }

        public static object DeletePlcKindGroup(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string groupPath)
        {
            return DeletePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, KindByName(objectKind));
        }

        public static object RenamePlcKindGroup(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string groupPath, string newName)
        {
            return RenamePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, newName, KindByName(objectKind));
        }

        // ------------------------------------------------------------------
        // Watch and force tables
        // ------------------------------------------------------------------

        public static object CreatePlcWatchTable(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath)
        {
            var method = WatchTableKind.BridgeMethodPrefix + ".create";
            RequireArg(name, "name", method);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            var group = ResolveGroupByPath(sw, groupPath, WatchTableKind);
            var tables = GetProperty(group, "WatchTables") ?? throw new InvalidOperationException("WatchTables composition not found.");
            if (InvokeMethod(tables, "Find", new object[] { name.Trim() }) != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Watch table already exists: " + name.Trim() + ".");
            }

            var table = InvokeMethod(tables, "Create", new object[] { name.Trim() });
            return new { created = true, device = deviceName, name = TiaOpennessProjectOperations.GetStringProperty(table, "Name"), groupPath = NormalizeGroupPath(groupPath) };
        }

        /// <summary>Entries of one watch table, or of one force table (searched in the root folder when no watch table matches).</summary>
        public static object GetPlcWatchTable(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath)
        {
            var table = ResolveWatchOrForceTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, WatchTableKind.BridgeMethodPrefix + ".get", out var deviceName, out var isForce);
            var entries = ProjectTableEntries(table);
            AddCommentRowTexts(tiaPortalType, table, entries);
            return new
            {
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(table, "Name"),
                tableType = isForce ? "force" : "watch",
                contentHash = isForce ? null : TryContentHash(null, table, WatchTableKind),
                isConsistent = TryGetNullableBool(table, "IsConsistent"),
                entryCount = entries.Count,
                entries = entries.ToArray()
            };
        }

        /// <summary>
        /// Adds one entry. Openness entries offer no writable attributes (Entries.Create only adds comment rows), so the
        /// table is exported, the entry is added to the SimaticML (PlcWatchTableEntry / PlcForceTableEntry / comment row) and
        /// the table is imported again with Override.
        /// </summary>
        public static object AddPlcWatchTableEntry(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string entryJson)
        {
            var method = WatchTableKind.BridgeMethodPrefix + ".entry.add";
            RequireArg(entryJson, "entry", method);
            JsonObject fields;
            try
            {
                fields = JsonNode.Parse(entryJson) as JsonObject ?? throw new ArgumentException("entry must be a JSON object.");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("entry must be a JSON object: " + ex.Message);
            }

            var table = ResolveWatchOrForceTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, method, out var deviceName, out var isForce);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var values = fields.ToDictionary(
                p => char.ToUpperInvariant(p.Key[0]) + p.Key.Substring(1),
                p => p.Value is JsonValue v && v.TryGetValue(out string s) ? s : p.Value?.ToJsonString().Trim('"'),
                StringComparer.Ordinal);
            var ignored = new List<string>();
            RewriteTableXml(tiaPortalType, table, isForce, (objectList, nextId) =>
            {
                XElement entry;
                if (values.TryGetValue("Comment", out var comment) && !values.ContainsKey("Name") && !values.ContainsKey("Address"))
                {
                    entry = new XElement("SW.WatchAndForceTables.PlcTableCommentEntry", new XAttribute("ID", nextId()), new XAttribute("CompositionName", "Entries"),
                        new XElement("ObjectList", MultilingualTextXml("Comment", PlcMultilingualText.EditingCulture(project), comment, nextId)));
                }
                else
                {
                    var attributes = new XElement("AttributeList");
                    foreach (var pair in values.Where(p => p.Key != "Comment").OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        if (pair.Key == "ModifyIntention" || pair.Key == "ForceIntention" || pair.Key == "Address")
                        {
                            // Read-only in SimaticML: TIA derives the address from the symbol; intentions are set online.
                            ignored.Add(pair.Key);
                            continue;
                        }

                        attributes.Add(new XElement(pair.Key, pair.Value ?? string.Empty));
                    }

                    entry = new XElement(isForce ? "SW.WatchAndForceTables.PlcForceTableEntry" : "SW.WatchAndForceTables.PlcWatchTableEntry",
                        new XAttribute("ID", nextId()), new XAttribute("CompositionName", "Entries"), attributes);
                }

                objectList.Add(entry);
            });

            if (ignored.Count > 0)
            {
                TiaMcpCallContext.AddNotice("Read-only entry fields ignored: " + string.Join(", ", ignored) + ".");
            }

            var all = ProjectTableEntries(ResolveWatchOrForceTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, method, out _, out _));
            return new { added = true, device = deviceName, table = name.Trim(), index = all.Count, entry = all.LastOrDefault() };
        }

        /// <summary>Deletes one entry (1-based index or name / address) through the same SimaticML round trip.</summary>
        public static object DeletePlcWatchTableEntry(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string index, string entryName)
        {
            var method = WatchTableKind.BridgeMethodPrefix + ".entry.delete";
            var table = ResolveWatchOrForceTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, method, out var deviceName, out var isForce);
            var list = (GetProperty(table, "Entries") as IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
            int position;
            if (!string.IsNullOrWhiteSpace(index))
            {
                position = int.Parse(index.Trim());
                if (position < 1 || position > list.Count)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Entry index " + position + " outside 1.." + list.Count + ".");
                }
            }
            else
            {
                RequireArg(entryName, "entryName (or index)", method);
                var target = list.FirstOrDefault(e => string.Equals(SafeAttribute(e, "Name"), entryName.Trim(), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(SafeAttribute(e, "Address"), entryName.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Entry not found: " + entryName.Trim() + ".");
                position = list.IndexOf(target) + 1;
            }

            var before = ProjectEntry(list[position - 1], position);
            RewriteTableXml(tiaPortalType, table, isForce, (objectList, nextId) =>
            {
                var entries = objectList.Elements().Where(e => (string)e.Attribute("CompositionName") == "Entries").ToList();
                entries[position - 1].Remove();
            });
            return new { deleted = true, device = deviceName, table = name.Trim(), entry = before };
        }

        /// <summary>Exports a watch / force table, lets <paramref name="edit"/> change its ObjectList and imports it with Override.</summary>
        private static void RewriteTableXml(Type tiaPortalType, object table, bool isForce, Action<XElement, Func<string>> edit)
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "tables", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var file = Path.Combine(directory, "table.xml");
                ExportItemToFile(table, file, ResolveExportOptionsValue(tiaPortalType, table, null));
                var doc = XDocument.Load(file);
                var root = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.WatchAndForceTables.", StringComparison.Ordinal))
                    ?? throw new InvalidOperationException("Exported table XML has no SW.WatchAndForceTables element.");
                var objectList = root.Element("ObjectList");
                if (objectList == null)
                {
                    objectList = new XElement("ObjectList");
                    root.Add(objectList);
                }

                var maxId = doc.Descendants().Select(e => int.TryParse((string)e.Attribute("ID"), out var id) ? id : 0).DefaultIfEmpty(0).Max();
                edit(objectList, () => (++maxId).ToString(System.Globalization.CultureInfo.InvariantCulture));
                doc.Save(file);
                var composition = GetProperty(GetProperty(table, "Parent"), isForce ? "ForceTables" : "WatchTables")
                    ?? throw new InvalidOperationException("Table composition not found on the parent folder.");
                var importM = composition.GetType().GetMethods().First(m => m.Name == "Import" && m.GetParameters().Length == 2);
                InvokeUnwrapped(importM, composition, new[] { new FileInfo(file), ResolveImportOptionsValue(tiaPortalType, composition, "Override") });
            }
            finally
            {
                TryDeleteDirectory(directory);
            }
        }

        /// <summary>
        /// Comment rows expose no attributes in Openness; their text exists only in the SimaticML export, so it is read
        /// from there (in entry order) and added as <c>comment</c> (culture to text).
        /// </summary>
        private static void AddCommentRowTexts(Type tiaPortalType, object table, List<object> entries)
        {
            var commentRows = entries.OfType<SortedDictionary<string, object>>()
                .Where(e => e.TryGetValue("entryType", out var t) && (t as string) == "PlcTableCommentEntry")
                .ToList();
            if (commentRows.Count == 0)
            {
                return;
            }

            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "tables", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var file = Path.Combine(directory, "table.xml");
                ExportItemToFile(table, file, ResolveExportOptionsValue(tiaPortalType, table, null));
                var texts = XDocument.Load(file).Descendants("SW.WatchAndForceTables.PlcTableCommentEntry")
                    .Select(e => e.Descendants("MultilingualTextItem")
                        .Select(i => new { culture = (string)i.Element("AttributeList")?.Element("Culture"), text = (string)i.Element("AttributeList")?.Element("Text") })
                        .Where(i => !string.IsNullOrEmpty(i.culture))
                        .GroupBy(i => i.culture)
                        .ToDictionary(g => g.Key, g => g.First().text ?? string.Empty))
                    .ToList();
                for (var i = 0; i < commentRows.Count && i < texts.Count; i++)
                {
                    commentRows[i]["comment"] = texts[i];
                }
            }
            finally
            {
                TryDeleteDirectory(directory);
            }
        }

        private static XElement MultilingualTextXml(string compositionName, string culture, string text, Func<string> nextId)
        {
            return new XElement("MultilingualText", new XAttribute("ID", nextId()), new XAttribute("CompositionName", compositionName),
                new XElement("ObjectList",
                    new XElement("MultilingualTextItem", new XAttribute("ID", nextId()), new XAttribute("CompositionName", "Items"),
                        new XElement("AttributeList", new XElement("Culture", culture), new XElement("Text", text ?? string.Empty)))));
        }

        private static object ResolveWatchOrForceTable(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string method, out string deviceName, out bool isForce)
        {
            RequireArg(name, "name", method);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out deviceName);
            var start = ResolveGroupByPath(sw, groupPath, WatchTableKind);
            var table = FindItemRecursive(start, name.Trim(), WatchTableKind, out _, NormalizeGroupPath(groupPath));
            isForce = false;
            if (table == null && GetProperty(start, "ForceTables") is object force)
            {
                table = InvokeMethod(force, "Find", new object[] { name.Trim() });
                isForce = table != null;
            }

            return table ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Watch or force table not found: " + name.Trim() + ". Watch tables: " + DescribeAvailableItemNames(start, WatchTableKind) + ".");
        }

        private static List<object> ProjectTableEntries(object table)
        {
            var result = new List<object>();
            if (GetProperty(table, "Entries") is IEnumerable seq)
            {
                foreach (var e in seq)
                {
                    result.Add(ProjectEntry(e, result.Count + 1));
                }
            }

            return result;
        }

        private static object ProjectEntry(object entry, int index)
        {
            var values = new SortedDictionary<string, object>(StringComparer.Ordinal) { ["index"] = index, ["entryType"] = entry.GetType().Name };
            foreach (var info in GetAttributeInfoList(entry))
            {
                var attr = TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                if (string.IsNullOrEmpty(attr))
                {
                    continue;
                }

                try
                {
                    var value = ToJsonFriendly(InvokeMethod(entry, "GetAttribute", new object[] { attr }));
                    if (value != null && !(value is string s && s.Length == 0))
                    {
                        values[char.ToLowerInvariant(attr[0]) + attr.Substring(1)] = value;
                    }
                }
                catch (Exception ex)
                {
                    values[char.ToLowerInvariant(attr[0]) + attr.Substring(1)] = new { error = DescribeOpennessError(ex) };
                }
            }

            return values;
        }

        private static string SafeAttribute(object o, string attribute)
        {
            try
            {
                return InvokeMethod(o, "GetAttribute", new object[] { attribute })?.ToString();
            }
            catch (Exception)
            {
                return null; // entry types without that attribute (e.g. comment rows) never match
            }
        }

        // ------------------------------------------------------------------
        // Technology objects
        // ------------------------------------------------------------------

        public static object CreatePlcTechnologyObject(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string toType, string toVersion)
        {
            var method = TechnologyObjectKind.BridgeMethodPrefix + ".create";
            RequireArg(name, "name", method);
            RequireArg(toType, "toType", method);
            RequireArg(toVersion, "toVersion", method);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var group = ResolveGroupByPath(sw, groupPath, TechnologyObjectKind);
            var composition = GetProperty(group, "TechnologicalObjects") ?? throw new InvalidOperationException("TechnologicalObjects composition not found.");
            if (!Version.TryParse(toVersion.Trim(), out var version))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "toVersion '" + toVersion + "' is no version such as 9.0.");
            }

            object created;
            try
            {
                created = InvokeMethodNamed(composition, "Create", new object[] { name.Trim(), toType.Trim(), version });
            }
            catch (Exception ex) when (!(ex is TiaMcpException))
            {
                // Openness V21 has no list of installed technology object versions: find them by trying.
                var installed = ProbeTechnologyObjectVersions(composition, toType.Trim(), version);
                if (installed.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "TIA could not create technology object type '" + toType.Trim() + "' in any version on " + deviceName + ": "
                        + DescribeOpennessError(ex),
                        "Check toType (e.g. TO_PositioningAxis, TO_SpeedAxis, PID_Compact, High_Speed_Counter) and whether the CPU "
                        + "supports this technology; the manual table 'Overview of technology objects and versions' lists the types.",
                        ex);
                }

                if (installed.Contains(version))
                {
                    throw;
                }

                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Technology object " + toType.Trim() + " has no version " + toVersion.Trim() + " on " + deviceName
                    + ". Versions TIA can create here: " + string.Join(", ", installed.Select(v => v.ToString(2))) + ".",
                    "Pass one of them as toVersion. Whether the CPU firmware supports a version shows only when compiling "
                    + "(\"not supported on this CPU\").",
                    ex);
            }

            return new
            {
                created = true,
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name"),
                number = TryGetProperty(created, "Number"),
                toType = TryGetProperty(created, "OfSystemLibElement")?.ToString(),
                toVersion = TryGetProperty(created, "OfSystemLibVersion")?.ToString(),
                groupPath = NormalizeGroupPath(groupPath)
            };
        }

        /// <summary>
        /// Versions of a technology object type that TIA creates on this PLC: tries the majors 1.0 to 12.0 and the minor
        /// versions the manual lists, then the minors of every major that worked, each with a scratch object that is deleted
        /// right away.
        /// </summary>
        private static List<Version> ProbeTechnologyObjectVersions(object composition, string toType, Version requested)
        {
            var tried = new HashSet<Version>();
            var installed = new List<Version>();
            var probeName = "McpProbe_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            bool TryVersion(Version candidate)
            {
                if (!tried.Add(candidate))
                {
                    return false;
                }

                try
                {
                    var probe = InvokeMethodNamed(composition, "Create", new object[] { probeName, toType, candidate });
                    InvokeMethodNamed(probe, "Delete", new object[0]);
                    installed.Add(candidate);
                    return true;
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException) && !(ex is OperationCanceledException))
                {
                    // TIA refuses versions that are not installed; that is the answer the probe looks for.
                    return false;
                }
            }

            var first = Enumerable.Range(1, 12).Select(m => new Version(m, 0))
                .Concat(new[] { new Version(1, 1), new Version(1, 2), new Version(1, 8), new Version(2, 3), new Version(2, 4),
                    new Version(3, 1), new Version(4, 1) });
            foreach (var candidate in first)
            {
                TryVersion(candidate);
            }

            foreach (var major in installed.Select(v => v.Major).Distinct().ToList())
            {
                for (var minor = 1; minor <= 5; minor++)
                {
                    TryVersion(new Version(major, minor));
                }
            }

            installed.Sort();
            return installed;
        }

        /// <summary>Header and TechnologicalParameter values (Name / Value) of one technology object, filtered by parameterFilter.</summary>
        public static object GetPlcTechnologyObject(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string parameterFilter, int maxParameters)
        {
            var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TechnologyObjectKind, name, groupPath, TechnologyObjectKind.BridgeMethodPrefix + ".get", out var deviceName, out var foundGroupPath);
            var filter = (parameterFilter ?? string.Empty).Trim();
            var limit = maxParameters <= 0 ? 500 : maxParameters;
            var parameters = new List<object>();
            var total = 0;
            if (GetProperty(item, "Parameters") is IEnumerable seq)
            {
                foreach (var p in seq)
                {
                    var pName = TiaOpennessProjectOperations.GetStringProperty(p, "Name") ?? string.Empty;
                    if (filter.Length > 0 && pName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    total++;
                    if (parameters.Count < limit)
                    {
                        object value;
                        try
                        {
                            value = ToJsonFriendly(GetProperty(p, "Value"));
                        }
                        catch (Exception ex)
                        {
                            value = new { error = DescribeOpennessError(ex) };
                        }

                        parameters.Add(new { name = pName, value });
                    }
                }
            }

            return new
            {
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                groupPath = foundGroupPath,
                number = TryGetProperty(item, "Number"),
                toType = TryGetProperty(item, "OfSystemLibElement")?.ToString(),
                toVersion = TryGetProperty(item, "OfSystemLibVersion")?.ToString(),
                isConsistent = TryGetNullableBool(item, "IsConsistent"),
                parameterCount = total,
                truncated = total > parameters.Count,
                parameters = parameters.ToArray()
            };
        }

        /// <summary>Sets TechnologicalParameter.Value for each entry of a JSON object {"Actor.Type": 1, ...}.</summary>
        public static object SetPlcTechnologyObjectParameters(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string parametersJson)
        {
            var method = TechnologyObjectKind.BridgeMethodPrefix + ".parameter.set";
            RequireArg(parametersJson, "parameters", method);
            JsonObject values;
            try
            {
                values = JsonNode.Parse(parametersJson) as JsonObject ?? throw new ArgumentException("parameters must be a JSON object.");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("parameters must be a JSON object: " + ex.Message);
            }

            var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TechnologyObjectKind, name, groupPath, method, out var deviceName, out _);
            var composition = GetProperty(item, "Parameters") ?? throw new InvalidOperationException("Parameters composition not found.");
            var results = new List<object>();
            foreach (var pair in values)
            {
                var parameter = InvokeMethod(composition, "Find", new object[] { pair.Key });
                if (parameter == null)
                {
                    results.Add(new { parameter = pair.Key, status = "error", reason = McpErrorCodes.NotFound });
                    continue;
                }

                var before = ToJsonFriendly(GetProperty(parameter, "Value"));
                try
                {
                    var raw = pair.Value is JsonValue v && v.TryGetValue(out string s) ? s : pair.Value?.ToJsonString().Trim('"');
                    var current = GetProperty(parameter, "Value");
                    var converted = ConvertForOpenness(raw, current?.GetType());
                    parameter.GetType().GetProperty("Value").SetValue(parameter, converted, null);
                    results.Add(new { parameter = pair.Key, status = "set", before, after = ToJsonFriendly(GetProperty(parameter, "Value")) });
                }
                catch (Exception ex)
                {
                    results.Add(new { parameter = pair.Key, status = "error", before, message = DescribeOpennessError(ex) });
                }
            }

            return new { device = deviceName, name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"), results = results.ToArray() };
        }

        // ------------------------------------------------------------------
        // Software units
        // ------------------------------------------------------------------

        public static object ListPlcUnits(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var units = ResolveUnitGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind.BridgeMethodPrefix + ".unit.list", out var deviceName);
            var items = new List<object>();
            foreach (var prop in new[] { "Units", "SafetyUnits" })
            {
                if (!(GetProperty(units, prop) is IEnumerable seq))
                {
                    continue;
                }

                foreach (var u in seq)
                {
                    var relations = new List<object>();
                    if (GetProperty(u, "Relations") is IEnumerable rel)
                    {
                        foreach (var r in rel)
                        {
                            relations.Add(new { relatedObject = TryGetProperty(r, "RelatedObject")?.ToString(), relationType = TryGetProperty(r, "RelationType")?.ToString() });
                        }
                    }

                    items.Add(new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(u, "Name"),
                        safety = prop == "SafetyUnits",
                        author = TryGetProperty(u, "Author")?.ToString(),
                        namespacePreset = TryGetProperty(u, "NamespacePreset")?.ToString(),
                        blockCount = TryGetCompositionCount(GetProperty(u, "BlockGroup"), "Blocks"),
                        relations = relations.ToArray()
                    });
                }
            }

            return new { device = deviceName, count = items.Count, items = items.ToArray() };
        }

        public static object CreatePlcUnit(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name)
        {
            var method = BlockKind.BridgeMethodPrefix + ".unit.create";
            RequireArg(name, "name", method);
            var units = ResolveUnitGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            var composition = GetProperty(units, "Units") ?? throw new InvalidOperationException("Units composition not found.");
            var unit = InvokeMethod(composition, "Create", new object[] { name.Trim() });
            return new { created = true, device = deviceName, name = TiaOpennessProjectOperations.GetStringProperty(unit, "Name") };
        }

        public static object DeletePlcUnit(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name)
        {
            var method = BlockKind.BridgeMethodPrefix + ".unit.delete";
            RequireArg(name, "name", method);
            var units = ResolveUnitGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            var composition = GetProperty(units, "Units") ?? throw new InvalidOperationException("Units composition not found.");
            var unit = InvokeMethod(composition, "Find", new object[] { name.Trim() })
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Software unit not found: " + name.Trim() + ".");
            InvokeMethod(unit, "Delete", new object[0]);
            return new { deleted = true, device = deviceName, name = name.Trim() };
        }

        private static object ResolveUnitGroup(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string method, out string deviceName)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out deviceName);
            var providerType = sw.GetType().Assembly.GetType("Siemens.Engineering.SW.Units.PlcUnitProvider", false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcUnitProvider not found.");
            var provider = GetGenericService(sw, providerType)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "PLC '" + deviceName + "' offers no PlcUnitProvider: this CPU does not support software units.");
            return GetProperty(provider, "UnitGroup") ?? throw new InvalidOperationException("PlcUnitProvider.UnitGroup not found.");
        }
    }
}
