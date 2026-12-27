// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// PLC software content operations (blocks, tag tables, PLC data types): list, SimaticML XML export/import,
    /// delete, and user-group CRUD under BlockGroup / TagTableGroup / TypeGroup.
    /// Bridge methods: <c>tia.project.plc.block.*</c>, <c>tia.project.plc.tag_table.*</c>, <c>tia.project.plc.type.*</c>
    /// (including <c>*.group.*</c>).
    /// All Openness access is reflection based (no compile-time Siemens reference), same pattern as the other
    /// <c>TiaOpenness*Operations</c> classes.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private sealed class PlcObjectKindInfo
        {
            public string Kind;
            public string RootGroupProperty;
            public string ItemsProperty;
            public string BridgeMethodPrefix;
        }

        private static readonly PlcObjectKindInfo BlockKind = new PlcObjectKindInfo
        {
            Kind = "block",
            RootGroupProperty = "BlockGroup",
            ItemsProperty = "Blocks",
            BridgeMethodPrefix = "tia.project.plc.block"
        };

        private static readonly PlcObjectKindInfo TagTableKind = new PlcObjectKindInfo
        {
            Kind = "tagTable",
            RootGroupProperty = "TagTableGroup",
            ItemsProperty = "TagTables",
            BridgeMethodPrefix = "tia.project.plc.tag_table"
        };

        private static readonly PlcObjectKindInfo TypeKind = new PlcObjectKindInfo
        {
            Kind = "type",
            RootGroupProperty = "TypeGroup",
            ItemsProperty = "Types",
            BridgeMethodPrefix = "tia.project.plc.type"
        };

        // ------------------------------------------------------------------
        // Public entry points: blocks
        // ------------------------------------------------------------------

        public static object ListPlcBlocks(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter,
            bool includeSystemBlocks = false)
        {
            return ListPlcObjects(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, BlockKind, includeSystemBlocks);
        }

        public static object ExportPlcBlock(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            string targetPath,
            bool overwrite,
            string exportMode)
        {
            return ExportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, names, groupPath, nameFilter, recursive,
                targetPath, overwrite, exportMode, BlockKind);
        }

        public static object ImportPlcBlocks(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string sourcePath,
            string importMode)
        {
            return ImportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, sourcePath, importMode, BlockKind);
        }

        // ------------------------------------------------------------------
        // Public entry points: tag tables
        // ------------------------------------------------------------------

        public static object ListPlcTagTables(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter)
        {
            return ListPlcObjects(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, TagTableKind);
        }

        public static object ExportPlcTagTable(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            string targetPath,
            bool overwrite,
            string exportMode)
        {
            return ExportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, names, groupPath, nameFilter, recursive,
                targetPath, overwrite, exportMode, TagTableKind);
        }

        public static object ImportPlcTagTables(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string sourcePath,
            string importMode)
        {
            return ImportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, sourcePath, importMode, TagTableKind);
        }

        // ------------------------------------------------------------------
        // Public entry points: PLC data types (UDTs)
        // ------------------------------------------------------------------

        public static object ListPlcTypes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter,
            bool includeSystemTypes = false)
        {
            return ListPlcObjects(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, TypeKind, includeSystemTypes);
        }

        public static object ExportPlcType(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            string targetPath,
            bool overwrite,
            string exportMode)
        {
            return ExportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, names, groupPath, nameFilter, recursive,
                targetPath, overwrite, exportMode, TypeKind);
        }

        public static object ImportPlcTypes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string sourcePath,
            string importMode)
        {
            return ImportPlcObjects(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, sourcePath, importMode, TypeKind);
        }

        public static object DeletePlcBlock(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            return DeletePlcObject(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, BlockKind);
        }

        public static object DeletePlcTagTable(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            return DeletePlcObject(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, TagTableKind);
        }

        public static object DeletePlcType(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            return DeletePlcObject(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, TypeKind);
        }

        public static object ListPlcBlockGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter)
        {
            return ListPlcGroups(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, BlockKind);
        }

        public static object CreatePlcBlockGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string parentGroupPath)
        {
            return CreatePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, parentGroupPath, BlockKind);
        }

        public static object DeletePlcBlockGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath)
        {
            return DeletePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, BlockKind);
        }

        public static object RenamePlcBlockGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string newName)
        {
            return RenamePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, newName, BlockKind);
        }

        public static object ListPlcTagTableGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter)
        {
            return ListPlcGroups(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, TagTableKind);
        }

        public static object CreatePlcTagTableGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string parentGroupPath)
        {
            return CreatePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, parentGroupPath, TagTableKind);
        }

        public static object DeletePlcTagTableGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath)
        {
            return DeletePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, TagTableKind);
        }

        public static object RenamePlcTagTableGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string newName)
        {
            return RenamePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, newName, TagTableKind);
        }

        public static object ListPlcTypeGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter)
        {
            return ListPlcGroups(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, nameFilter, TypeKind);
        }

        public static object CreatePlcTypeGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string parentGroupPath)
        {
            return CreatePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, parentGroupPath, TypeKind);
        }

        public static object DeletePlcTypeGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath)
        {
            return DeletePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, TypeKind);
        }

        public static object RenamePlcTypeGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string newName)
        {
            return RenamePlcGroup(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, newName, TypeKind);
        }

        // ------------------------------------------------------------------
        // Core operations
        // ------------------------------------------------------------------

        private static object ListPlcObjects(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter,
            PlcObjectKindInfo kind,
            bool includeSystem = false)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind.BridgeMethodPrefix + ".list", out var deviceName);
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var startPath = NormalizeGroupPath(groupPath);
            var filter = (nameFilter ?? string.Empty).Trim();

            var items = new List<object>();
            CollectItemsRecursive(startGroup, startPath, filter, kind, items);

            // System blocks are not below the program block folders (totals did not match without them).
            object[] systemBlocks = null;
            if (includeSystem && ReferenceEquals(kind, BlockKind))
            {
                systemBlocks = CollectSystemBlockRefs(sw)
                    .Where(r => filter.Length == 0 || r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(r => ProjectItem(r.Item, r.Name, r.GroupPath, kind))
                    .ToArray();
            }

            // System data types (manual "Accessing PLC system data types": TypeGroup.SystemTypeGroups) are generated by
            // TIA, e.g. for technology objects and instructions, and are not below the user type folders.
            object[] systemTypes = null;
            if (includeSystem && ReferenceEquals(kind, TypeKind))
            {
                systemTypes = CollectSystemTypeRefs(sw)
                    .Where(r => filter.Length == 0 || r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(r => (object)new { name = r.Name, groupPath = r.GroupPath })
                    .ToArray();
            }

            var documents = ReferenceEquals(kind, TypeKind) ? CollectTypeDocuments(startGroup, startPath, filter) : null;
            return new
            {
                device = deviceName,
                kind = kind.Kind,
                groupPath = startPath,
                nameFilter = string.IsNullOrEmpty(filter) ? null : filter,
                count = items.Count,
                items = items.ToArray(),
                documents,
                systemBlockCount = systemBlocks?.Length,
                systemBlocks,
                systemTypeCount = systemTypes?.Length,
                systemTypes
            };
        }

        private static object ImportPlcObjects(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string sourcePath,
            string importMode,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".import";
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("args.sourcePath (or importPath) is required for " + method + ".");
            }

            var file = new FileInfo(Path.GetFullPath(sourcePath.Trim()));
            if (!file.Exists)
            {
                throw new InvalidOperationException("Source file not found: " + file.FullName);
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var importDevice);
            EnsurePlcOffline(sw, tiaPortalType, importDevice);
            var targetGroup = ResolveGroupByPath(sw, groupPath, kind);
            var composition = GetProperty(targetGroup, kind.ItemsProperty);
            if (composition == null)
            {
                throw new InvalidOperationException(
                    "Composition '" + kind.ItemsProperty + "' not found on group " + targetGroup.GetType().Name + ".");
            }

            var importOptionsValue = ResolveImportOptionsValue(tiaPortalType, composition, importMode);
            var importM = composition.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    m => m.Name == "Import"
                        && m.GetParameters().Length == 2
                        && m.GetParameters()[0].ParameterType == typeof(FileInfo));
            if (importM == null)
            {
                throw new InvalidOperationException(
                    composition.GetType().Name + ".Import(FileInfo, ImportOptions) not found.");
            }

            object importResult;
            try
            {
                importResult = importM.Invoke(composition, new[] { file, importOptionsValue });
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                var inner = TiaOpennessExceptionClassifier.Unwrap(tie.InnerException);
                var code = McpErrorMapper.MapMessage(inner.Message);
                if (code != McpErrorCodes.OnlineMode && code != McpErrorCodes.KnowHowProtected)
                {
                    code = McpErrorCodes.ImportFailed;
                }

                throw new TiaMcpException(
                    code,
                    "Import failed: " + inner.Message,
                    BuildSimaticMlImportHint(inner.Message, kind),
                    inner);
            }

            var imported = new List<object>();
            if (importResult is IEnumerable seq && !(importResult is string))
            {
                foreach (var o in seq)
                {
                    if (o == null)
                    {
                        continue;
                    }

                    imported.Add(new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(o, "Name"),
                        objectType = o.GetType().Name
                    });
                }
            }

            return new
            {
                imported = true,
                kind = kind.Kind,
                sourcePath = file.FullName,
                groupPath = NormalizeGroupPath(groupPath),
                importMode = importOptionsValue?.ToString(),
                count = imported.Count,
                items = imported.ToArray()
            };
        }

        private static object DeletePlcObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".delete";
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for " + method + ".");
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var trimmedName = name.Trim();
            var item = FindItemRecursive(startGroup, trimmedName, kind, out var foundGroupPath, NormalizeGroupPath(groupPath));
            if (item == null)
            {
                throw new InvalidOperationException(
                    kind.Kind + " not found: " + trimmedName
                    + (string.IsNullOrEmpty(NormalizeGroupPath(groupPath)) ? string.Empty : " (searched below group '" + NormalizeGroupPath(groupPath) + "')")
                    + ". Available: " + DescribeAvailableItemNames(startGroup, kind) + ".");
            }

            var resolvedName = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? trimmedName;
            var objectType = item.GetType().Name;
            if (!TiaOpennessProjectOperations.TryDeleteObject(item, out var deleteHint))
            {
                throw new InvalidOperationException(
                    kind.Kind + " '" + resolvedName + "' delete not supported via Openness (" + deleteHint
                    + "). System or protected objects may not be deletable.");
            }

            return new
            {
                deleted = true,
                kind = kind.Kind,
                name = resolvedName,
                objectType,
                groupPath = foundGroupPath,
                deleteMethod = deleteHint
            };
        }

        private static object ListPlcGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".group.list";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var startPath = NormalizeGroupPath(groupPath);
            var filter = (nameFilter ?? string.Empty).Trim();

            var items = new List<object>();
            CollectPlcGroupsRecursive(startGroup, startPath, filter, kind, items, includeStartGroup: false);

            return new
            {
                device = (deviceKey ?? string.Empty).Trim(),
                kind = kind.Kind,
                rootGroupProperty = kind.RootGroupProperty,
                groupPath = startPath,
                nameFilter = string.IsNullOrEmpty(filter) ? null : filter,
                count = items.Count,
                items = items.ToArray()
            };
        }

        private static object CreatePlcGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string parentGroupPath,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".group.create";
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for " + method + ".");
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var parent = ResolveGroupByPath(sw, parentGroupPath, kind);
            var groupsComposition = GetProperty(parent, "Groups");
            if (groupsComposition == null)
            {
                throw new InvalidOperationException(
                    "Parent group has no Groups composition (" + parent.GetType().Name + ").");
            }

            var trimmed = name.Trim();
            if (!TiaOpennessProjectOperations.TryCreateGroupInComposition(groupsComposition, trimmed, out var created, out var hint))
            {
                throw new InvalidOperationException("Create user group failed. " + hint);
            }

            var parentPath = NormalizeGroupPath(parentGroupPath);
            var createdName = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? trimmed;
            var createdPath = string.IsNullOrEmpty(parentPath) ? createdName : parentPath + "/" + createdName;
            return new
            {
                created = true,
                kind = kind.Kind,
                parentGroupPath = parentPath,
                name = createdName,
                groupPath = createdPath,
                createMethod = hint
            };
        }

        private static object DeletePlcGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".group.delete";
            if (string.IsNullOrWhiteSpace(groupPath))
            {
                throw new ArgumentException(
                    "args.groupPath (or group) is required for " + method + "; the root "
                    + kind.RootGroupProperty + " cannot be deleted.");
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var group = ResolveGroupByPath(sw, groupPath, kind);
            var normalized = NormalizeGroupPath(groupPath);
            var resolvedName = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? normalized;

            if (!TiaOpennessProjectOperations.TryDeleteObject(group, out var deleteHint))
            {
                throw new InvalidOperationException(
                    "Delete user group '" + normalized + "' failed (" + deleteHint
                    + "). Non-empty groups or Openness-protected folders may not be deletable.");
            }

            return new
            {
                deleted = true,
                kind = kind.Kind,
                groupPath = normalized,
                name = resolvedName,
                deleteMethod = deleteHint
            };
        }

        private static object RenamePlcGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string newName,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".group.rename";
            if (string.IsNullOrWhiteSpace(groupPath))
            {
                throw new ArgumentException(
                    "args.groupPath (or group) is required for " + method + "; the root "
                    + kind.RootGroupProperty + " cannot be renamed.");
            }

            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("args.newName is required for " + method + ".");
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var group = ResolveGroupByPath(sw, groupPath, kind);
            var normalized = NormalizeGroupPath(groupPath);
            var oldResolved = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? normalized;
            var trimmed = newName.Trim();

            if (!TiaOpennessProjectOperations.TryRenameEngineeringObject(group, trimmed, out var renameErr))
            {
                throw new InvalidOperationException(
                    "Rename user group '" + normalized + "' failed: " + renameErr);
            }

            var parentPath = normalized.Contains("/")
                ? normalized.Substring(0, normalized.LastIndexOf('/'))
                : string.Empty;
            var newPath = string.IsNullOrEmpty(parentPath) ? trimmed : parentPath + "/" + trimmed;
            return new
            {
                renamed = true,
                kind = kind.Kind,
                oldName = oldResolved,
                newName = trimmed,
                oldGroupPath = normalized,
                groupPath = newPath
            };
        }

        private static void CollectPlcGroupsRecursive(
            object group,
            string currentPath,
            string nameFilter,
            PlcObjectKindInfo kind,
            List<object> results,
            bool includeStartGroup)
        {
            if (includeStartGroup && !string.IsNullOrEmpty(currentPath))
            {
                MaybeAddPlcGroupEntry(group, currentPath, nameFilter, kind, results);
            }

            if (!(GetProperty(group, "Groups") is IEnumerable groups))
            {
                return;
            }

            foreach (var sub in groups)
            {
                if (sub == null)
                {
                    continue;
                }

                var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name") ?? "?";
                var subPath = string.IsNullOrEmpty(currentPath) ? subName : currentPath + "/" + subName;
                MaybeAddPlcGroupEntry(sub, subPath, nameFilter, kind, results);
                CollectPlcGroupsRecursive(sub, subPath, nameFilter, kind, results, includeStartGroup: false);
            }
        }

        private static void MaybeAddPlcGroupEntry(
            object group,
            string groupPath,
            string nameFilter,
            PlcObjectKindInfo kind,
            List<object> results)
        {
            var name = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? string.Empty;
            if (!string.IsNullOrEmpty(nameFilter)
                && name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }

            results.Add(new
            {
                name,
                groupPath,
                itemCount = CountCompositionItems(GetProperty(group, kind.ItemsProperty)),
                childGroupCount = CountCompositionItems(GetProperty(group, "Groups"))
            });
        }

        private static int CountCompositionItems(object composition)
        {
            if (composition == null)
            {
                return 0;
            }

            var countProp = composition.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
            if (countProp != null && countProp.GetValue(composition, null) is int c)
            {
                return c;
            }

            if (composition is IEnumerable seq)
            {
                var n = 0;
                foreach (var _ in seq)
                {
                    n++;
                }

                return n;
            }

            return 0;
        }

        // ------------------------------------------------------------------
        // PlcSoftware / group resolution
        // ------------------------------------------------------------------

        private static object ResolveGroupByPath(object plcSw, string groupPath, PlcObjectKindInfo kind)
        {
            var root = GetProperty(plcSw, kind.RootGroupProperty);
            if (root == null)
            {
                throw new InvalidOperationException(
                    "PlcSoftware." + kind.RootGroupProperty + " not found (unexpected Openness object model).");
            }

            var normalized = NormalizeGroupPath(groupPath);
            if (string.IsNullOrEmpty(normalized))
            {
                return root;
            }

            var current = root;
            foreach (var segment in normalized.Split('/'))
            {
                var next = FindChildGroup(current, segment);
                if (next == null)
                {
                    throw new InvalidOperationException(
                        "Group not found: '" + segment + "' (in groupPath '" + normalized + "'). Available groups: "
                        + DescribeChildGroupNames(current) + ".");
                }

                current = next;
            }

            return current;
        }

        private static object FindChildGroup(object group, string name)
        {
            if (!(GetProperty(group, "Groups") is object groups))
            {
                return null;
            }

            var find = groups.GetType().GetMethod(
                "Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            var found = find?.Invoke(groups, new object[] { name });
            if (found != null)
            {
                return found;
            }

            if (groups is IEnumerable seq)
            {
                foreach (var g in seq)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(g, "Name");
                    if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return g;
                    }
                }
            }

            return null;
        }

        private static string DescribeChildGroupNames(object group)
        {
            var names = new List<string>();
            if (GetProperty(group, "Groups") is IEnumerable seq)
            {
                foreach (var g in seq)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(g, "Name");
                    if (!string.IsNullOrEmpty(n))
                    {
                        names.Add(n);
                    }

                    if (names.Count >= 25)
                    {
                        break;
                    }
                }
            }

            return names.Count == 0 ? "(none)" : string.Join(", ", names);
        }

        private static string DescribeAvailableItemNames(object startGroup, PlcObjectKindInfo kind)
        {
            var names = new List<string>();
            CollectItemNamesRecursive(startGroup, kind, names);
            return names.Count == 0 ? "(none)" : string.Join(", ", names.Take(25));
        }

        private static void CollectItemNamesRecursive(object group, PlcObjectKindInfo kind, List<string> names)
        {
            if (names.Count >= 25)
            {
                return;
            }

            if (GetProperty(group, kind.ItemsProperty) is IEnumerable items)
            {
                foreach (var item in items)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
                    if (!string.IsNullOrEmpty(n))
                    {
                        names.Add(n);
                    }

                    if (names.Count >= 25)
                    {
                        return;
                    }
                }
            }

            if (GetProperty(group, "Groups") is IEnumerable groups)
            {
                foreach (var sub in groups)
                {
                    CollectItemNamesRecursive(sub, kind, names);
                }
            }
        }

        private static string NormalizeGroupPath(string groupPath)
        {
            return (groupPath ?? string.Empty).Trim().Trim('/').Trim();
        }

        // ------------------------------------------------------------------
        // Listing
        // ------------------------------------------------------------------

        private static void CollectItemsRecursive(
            object group,
            string currentPath,
            string nameFilter,
            PlcObjectKindInfo kind,
            List<object> results)
        {
            if (GetProperty(group, kind.ItemsProperty) is IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    var name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? string.Empty;
                    if (!string.IsNullOrEmpty(nameFilter)
                        && name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    results.Add(ProjectItem(item, name, currentPath, kind));
                }
            }

            if (GetProperty(group, "Groups") is IEnumerable groups)
            {
                foreach (var sub in groups)
                {
                    if (sub == null)
                    {
                        continue;
                    }

                    var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name") ?? "?";
                    var subPath = string.IsNullOrEmpty(currentPath) ? subName : currentPath + "/" + subName;
                    CollectItemsRecursive(sub, subPath, nameFilter, kind, results);
                }
            }
        }

        private static object ProjectItem(object item, string name, string groupPath, PlcObjectKindInfo kind)
        {
            if (ReferenceEquals(kind, BlockKind))
            {
                return new
                {
                    name,
                    groupPath,
                    blockType = item.GetType().Name,
                    number = TryGetProperty(item, "Number"),
                    programmingLanguage = GetProperty(item, "ProgrammingLanguage")?.ToString(),
                    isConsistent = TryGetNullableBool(item, "IsConsistent"),
                    isKnowHowProtected = TryGetNullableBool(item, "IsKnowHowProtected")
                };
            }

            if (ReferenceEquals(kind, TagTableKind))
            {
                return new
                {
                    name,
                    groupPath,
                    isDefault = TryGetNullableBool(item, "IsDefault"),
                    tagCount = TryGetCompositionCount(item, "Tags"),
                    userConstantCount = TryGetCompositionCount(item, "UserConstants")
                };
            }

            return new
            {
                name,
                groupPath,
                objectType = item.GetType().Name,
                isConsistent = TryGetNullableBool(item, "IsConsistent"),
                isKnowHowProtected = TryGetNullableBool(item, "IsKnowHowProtected")
            };
        }

        private static int? TryGetCompositionCount(object item, string compositionProperty)
        {
            var comp = GetProperty(item, compositionProperty);
            if (comp == null)
            {
                return null;
            }

            var countProp = comp.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
            if (countProp != null && countProp.GetValue(comp, null) is int c)
            {
                return c;
            }

            if (comp is IEnumerable seq)
            {
                var n = 0;
                foreach (var _ in seq)
                {
                    n++;
                }

                return n;
            }

            return null;
        }

        // ------------------------------------------------------------------
        // Export helpers
        // ------------------------------------------------------------------

        private static object FindItemRecursive(
            object group,
            string name,
            PlcObjectKindInfo kind,
            out string foundGroupPath,
            string currentPath)
        {
            foundGroupPath = null;
            if (GetProperty(group, kind.ItemsProperty) is object comp)
            {
                var find = comp.GetType().GetMethod(
                    "Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
                var found = find?.Invoke(comp, new object[] { name });
                if (found == null && comp is IEnumerable seq)
                {
                    foreach (var item in seq)
                    {
                        var n = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
                        if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                        {
                            found = item;
                            break;
                        }
                    }
                }

                if (found != null)
                {
                    foundGroupPath = currentPath;
                    return found;
                }
            }

            if (GetProperty(group, "Groups") is IEnumerable groups)
            {
                foreach (var sub in groups)
                {
                    if (sub == null)
                    {
                        continue;
                    }

                    var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name") ?? "?";
                    var subPath = string.IsNullOrEmpty(currentPath) ? subName : currentPath + "/" + subName;
                    var found = FindItemRecursive(sub, name, kind, out foundGroupPath, subPath);
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Refuses inconsistent objects. Know-how protected objects pass: exported without unlocking, their SimaticML
        /// contains only the public interface (V21 manual, "Exporting blocks with know-how protection").
        /// </summary>
        private static void EnsureExportable(object item, string name, PlcObjectKindInfo kind)
        {
            if (TryGetNullableBool(item, "IsConsistent") == false)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotConsistent,
                    kind.Kind + " '" + name + "' is not consistent (not compiled). Compile first (TiaProject(compile)), then export.");
            }
        }

        /// <summary>
        /// Siemens.Engineering.ExportOptions (flags None, WithDefaults, WithReadOnly) from <paramref name="exportMode"/>;
        /// default WithDefaults. An unknown value is an argument error, never a silent fallback.
        /// </summary>
        private static object ResolveExportOptionsValue(Type tiaPortalType, object anyOpennessObject, string exportMode)
        {
            var exEnum = ResolveSiemensEngineeringType("Siemens.Engineering.ExportOptions", tiaPortalType, anyOpennessObject);
            if (exEnum == null || !exEnum.IsEnum)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Siemens.Engineering.ExportOptions was not found in the loaded Openness assemblies.");
            }

            return ParseOpennessOptions(exEnum, exportMode, "exportMode", "WithDefaults");
        }

        /// <summary>
        /// Siemens.Engineering.ImportOptions (flags None, Override, SkipInactiveCultures, ActivateInactiveCultures) from
        /// <paramref name="importMode"/>; default Override. An unknown value is an argument error: a silent fallback to
        /// Override would replace existing objects the caller asked to keep.
        /// </summary>
        private static object ResolveImportOptionsValue(Type tiaPortalType, object anyOpennessObject, string importMode)
        {
            var imEnum = ResolveSiemensEngineeringType("Siemens.Engineering.ImportOptions", tiaPortalType, anyOpennessObject);
            if (imEnum == null || !imEnum.IsEnum)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Siemens.Engineering.ImportOptions was not found in the loaded Openness assemblies.");
            }

            return ParseOpennessOptions(imEnum, importMode, "importMode", "Override");
        }

        /// <summary>
        /// Parses an Openness options enum by member name (case-insensitive). Flags enums accept several names separated
        /// by ',', '|' or '+'; <c>WithDefaultsAndReadOnly</c> (the name the manual lists for ExportOptions) means
        /// WithDefaults and WithReadOnly. Blank selects <paramref name="defaultName"/>. Numbers and unknown names throw
        /// <see cref="ArgumentException"/> (INVALID_ARGUMENT) listing the valid names.
        /// </summary>
        internal static object ParseOpennessOptions(Type enumType, string value, string argumentName, string defaultName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return Enum.Parse(enumType, defaultName);
            }

            var names = Enum.GetNames(enumType);
            var isFlags = enumType.GetCustomAttributes(typeof(FlagsAttribute), false).Length > 0;
            var tokens = value.Split(new[] { ',', '|', '+' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => t.Length > 0)
                .SelectMany(t => string.Equals(t, "WithDefaultsAndReadOnly", StringComparison.OrdinalIgnoreCase)
                    && names.Contains("WithDefaults") && names.Contains("WithReadOnly")
                    ? new[] { "WithDefaults", "WithReadOnly" }
                    : new[] { t })
                .ToList();
            var unknown = tokens.Where(t => !names.Any(n => string.Equals(n, t, StringComparison.OrdinalIgnoreCase))).ToList();
            if (tokens.Count == 0 || unknown.Count > 0 || (!isFlags && tokens.Count > 1))
            {
                throw new ArgumentException(
                    "Invalid " + argumentName + " '" + value.Trim() + "'"
                    + (unknown.Count > 0 ? " (unknown: " + string.Join(", ", unknown) + ")" : string.Empty)
                    + ". Valid " + enumType.FullName + " values: " + string.Join(", ", names)
                    + (isFlags ? "; combine flags with a comma (e.g. '" + string.Join(", ", names.Where(n => n != "None").Take(2)) + "')" : string.Empty)
                    + "; omit it for the default " + defaultName + ".");
            }

            long combined = 0;
            foreach (var token in tokens)
            {
                var name = names.First(n => string.Equals(n, token, StringComparison.OrdinalIgnoreCase));
                combined |= Convert.ToInt64(Enum.Parse(enumType, name), System.Globalization.CultureInfo.InvariantCulture);
            }

            return Enum.ToObject(enumType, combined);
        }

        // ------------------------------------------------------------------
        // Generic reflection helpers (same patterns as sibling operations classes)
        // ------------------------------------------------------------------

        private static Type ResolveSiemensEngineeringType(string fullName, Type tiaPortalType, object anyOpennessObject)
        {
            var t = tiaPortalType?.Assembly.GetType(fullName, false, false);
            if (t != null)
            {
                return t;
            }

            if (anyOpennessObject != null)
            {
                t = anyOpennessObject.GetType().Assembly.GetType(fullName, false, false);
            }

            return t;
        }

        private static object GetProperty(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            return o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);
        }

        private static object TryGetProperty(object o, string name)
        {
            try
            {
                return GetProperty(o, name);
            }
            catch
            {
                return null;
            }
        }

        private static bool? TryGetNullableBool(object o, string name)
        {
            try
            {
                return GetProperty(o, name) is bool b ? b : (bool?)null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// TIA V21+ often loads <c>Siemens.Engineering.Base.dll</c> as primary Openness assembly; SW types live in
        /// sibling assemblies (e.g. <c>Siemens.Engineering.Step7.dll</c>). Resolve via the primary assembly first,
        /// then the referenced-assembly graph of the live device object, then all loaded Siemens.Engineering.* assemblies.
        /// </summary>
        /// <summary>The PlcSoftware type for other operation classes; see <see cref="ResolvePlcSoftwareType"/>.</summary>
        internal static Type FindPlcSoftwareType(Assembly primaryAssembly, object contextObject)
        {
            return ResolvePlcSoftwareType(primaryAssembly, contextObject);
        }

        private static Type ResolvePlcSoftwareType(Assembly primaryAssembly, object contextObject)
        {
            const string fullTypeName = "Siemens.Engineering.SW.PlcSoftware";

            var t = primaryAssembly?.GetType(fullTypeName, false, false);
            if (t != null)
            {
                return t;
            }

            if (contextObject != null)
            {
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var queue = new Queue<Assembly>();
                queue.Enqueue(contextObject.GetType().Assembly);
                while (queue.Count > 0)
                {
                    var asm = queue.Dequeue();
                    var marker = asm.FullName ?? asm.GetName().Name ?? string.Empty;
                    if (marker.Length == 0 || !visited.Add(marker))
                    {
                        continue;
                    }

                    try
                    {
                        t = asm.GetType(fullTypeName, false, false);
                    }
                    catch
                    {
                        t = null;
                    }

                    if (t != null)
                    {
                        return t;
                    }

                    AssemblyName[] refs;
                    try
                    {
                        refs = asm.GetReferencedAssemblies();
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (var an in refs)
                    {
                        try
                        {
                            queue.Enqueue(Assembly.Load(an));
                        }
                        catch
                        {
                            // ignored - optional Openness satellites
                        }
                    }
                }
            }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var name = asm.GetName().Name;
                    if (string.IsNullOrEmpty(name)
                        || !name.StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    t = asm.GetType(fullTypeName, false, false);
                    if (t != null)
                    {
                        return t;
                    }
                }
                catch
                {
                    // ignored
                }
            }

            return null;
        }

        private static object GetGenericService(object serviceProvider, Type typeArg)
        {
            if (serviceProvider == null || typeArg == null)
            {
                return null;
            }

            foreach (var m in serviceProvider.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(x => x.IsGenericMethodDefinition && x.Name == "GetService" && x.GetParameters().Length == 0))
            {
                try
                {
                    return m.MakeGenericMethod(new[] { typeArg }).Invoke(serviceProvider, null);
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is ArgumentException || ex is NotSupportedException)
                {
                    // This provider does not offer the service type; try the next GetService overload.
                }
            }

            return null;
        }

        private static object WalkDeviceItemTree(object start, Func<object, object> tryGet)
        {
            var t = tryGet(start);
            if (t != null)
            {
                return t;
            }

            if (!(GetProperty(start, "DeviceItems") is IEnumerable children))
            {
                return null;
            }

            foreach (var c in children)
            {
                if (c == null)
                {
                    continue;
                }

                t = tryGet(c) ?? WalkDeviceItemTree(c, tryGet);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        private const string PlcSoftwareDocUri = "tia-mcp://docs/plc-software";

        /// <summary>Maps known Openness SimaticML import errors to actionable hints for agents.</summary>
        private static string BuildSimaticMlImportHint(string innerMessage, PlcObjectKindInfo kind)
        {
            if (string.IsNullOrEmpty(innerMessage))
            {
                return "Use consistent SimaticML XML exported from the same TIA version. Guide: " + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("Missing 'Namespace' identifier", StringComparison.OrdinalIgnoreCase) >= 0
                || innerMessage.IndexOf("Missing ''Namespace'' identifier", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Placeholder or hand-authored XML is invalid; export a template via TiaPlcSoftware(export) first. Guide: "
                    + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("'ConstantType' is not supported", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SCL StructuredText: use TypedConstant (bool#true, real#12.5), not LiteralConstant with ConstantType. "
                    + "Base XML on TiaPlcSoftware(export, block). Guide: " + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("The token is not supported", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SCL StructuredText: do not use Token TRUE/FALSE; use TypedConstant with bool#true or bool#false. "
                    + "Do not hand-write FC calls as Token elements (use Access Scope=\"Call\" + CallInfo + Instance). "
                    + "Guide: " + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("Section 'Static' is not valid for this block", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "FC blocks cannot have a Static interface section; use global helper tags or convert to FB. Guide: "
                    + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("multiple compilation units", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SCL blocks allow only one CompileUnit; merge logic into a single network or use LAD/FBD. Guide: "
                    + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("invalid child element", StringComparison.OrdinalIgnoreCase) >= 0
                && innerMessage.IndexOf("'Call'", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SCL FC/FB calls must use Access Scope=\"Call\" wrapping CallInfo; do not place Call directly under "
                    + "StructuredText. Guide: " + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("'UId' attribute is missing", StringComparison.OrdinalIgnoreCase) >= 0
                && innerMessage.IndexOf("ConstantValue", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "SCL StructuredText: ConstantValue elements need a UId attribute. Base XML on export. Guide: "
                    + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Object name collision; use importMode Override or delete the existing object first. Guide: "
                    + PlcSoftwareDocUri + ".";
            }

            if (innerMessage.IndexOf("invalid child element", StringComparison.OrdinalIgnoreCase) >= 0
                && innerMessage.IndexOf("BooleanAttribute", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Invalid SCL StructuredText structure; copy NetworkSource layout from TiaPlcSoftware(export, block). "
                    + "Guide: " + PlcSoftwareDocUri + ".";
            }

            if (string.Equals(kind?.Kind, "tagTable", StringComparison.OrdinalIgnoreCase)
                && innerMessage.IndexOf("LogicalAddress", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Set LogicalAddress on every PlcTag (e.g. %M0.0, %MD4). Guide: " + PlcSoftwareDocUri + ".";
            }

            return "The file must be consistent SimaticML XML exported from a compatible TIA version. Guide: "
                + PlcSoftwareDocUri + ".";
        }
    }
}
