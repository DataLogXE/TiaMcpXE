// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// SimaticML export of one or many PLC objects in a single call: one PlcSoftware resolution, one traversal,
    /// per-item status (exported / skipped / error), overwrite of existing XML files, default target directory.
    /// Files exported with default options are also parsed into the model cache used by get / codeSearch.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        /// <summary>One PLC object found by a traversal of a block / tag table / type group tree.</summary>
        private sealed class PlcObjectRef
        {
            public object Item;
            public string Name;
            public string GroupPath;
            public string ObjectType;
        }

        private static string KindFolder(PlcObjectKindInfo kind)
        {
            return ReferenceEquals(kind, BlockKind) ? "blocks"
                : ReferenceEquals(kind, TagTableKind) ? "tagTables"
                : ReferenceEquals(kind, TypeKind) ? "types"
                : kind.Kind + "s";
        }

        /// <summary>
        /// Exports a single object (<paramref name="name"/>) or a selection (<paramref name="names"/>, or everything below
        /// <paramref name="groupPath"/> filtered by <paramref name="nameFilter"/>).
        /// </summary>
        private static object ExportPlcObjects(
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
            string exportMode,
            PlcObjectKindInfo kind)
        {
            var method = kind.BridgeMethodPrefix + ".export";
            var nameList = PlcObjectSelection.ParseList(names);
            var single = !string.IsNullOrWhiteSpace(name) && nameList.Count == 0;
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName, out var projectName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var startPath = NormalizeGroupPath(groupPath);
            var target = PlcExportTargetResolver.Resolve(
                targetPath,
                multipleObjects: !single,
                PlcExportTargetResolver.DefaultDirectory(projectName, deviceName, KindFolder(kind)));

            if (single)
            {
                return ExportSingle(tiaPortalType, startGroup, startPath, name.Trim(), target, overwrite, exportMode, kind, projectName, deviceName);
            }

            var refs = CollectObjectRefs(startGroup, startPath, kind, recursive);
            var selected = new List<PlcObjectRef>();
            var items = new List<object>();
            if (nameList.Count > 0)
            {
                var byName = refs.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                foreach (var requested in nameList)
                {
                    if (byName.TryGetValue(requested, out var found))
                    {
                        selected.Add(found);
                    }
                    else
                    {
                        items.Add(new { name = requested, status = "error", reason = McpErrorCodes.NotFound });
                    }
                }
            }
            else
            {
                var filter = (nameFilter ?? string.Empty).Trim();
                selected.AddRange(refs.Where(r => filter.Length == 0 || r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            // Resolved once before the loop: an invalid exportMode fails the call instead of every item.
            object exportOptionsValue = selected.Count > 0 ? ResolveExportOptionsValue(tiaPortalType, selected[0].Item, exportMode) : null;
            Directory.CreateDirectory(target.Directory);
            bool? cacheable = null;
            var cachedCount = 0;
            var interfaceOnlyCount = 0;
            var cacheFailures = new List<string>();
            var abortReason = (string)null;
            for (var i = 0; i < selected.Count; i++)
            {
                var r = selected[i];
                TiaMcpCallContext.ReportProgress(i, selected.Count, r.Name);
                if (abortReason == null && TiaMcpCallContext.StopRequested())
                {
                    abortReason = McpErrorCodes.Cancelled;
                }

                if (abortReason != null)
                {
                    items.Add(Skipped(r, abortReason));
                    continue;
                }

                var skipReason = ExportSkipReason(r.Item);
                if (skipReason != null)
                {
                    items.Add(Skipped(r, skipReason));
                    continue;
                }

                var file = Path.Combine(target.Directory, PlcExportTargetResolver.FileNameFor(r.Name));
                if (File.Exists(file) && !overwrite)
                {
                    items.Add(Skipped(r, "exists"));
                    continue;
                }

                var watch = Stopwatch.StartNew();
                try
                {
                    cacheable = cacheable ?? IsDefaultExportOptions(tiaPortalType, r.Item, exportOptionsValue);
                    ExportItemToFile(r.Item, file, exportOptionsValue);
                    var exportMs = watch.ElapsedMilliseconds;
                    if (cacheable == true)
                    {
                        var cacheError = CacheExportedFile(r.Item, file, projectName, deviceName, kind);
                        if (cacheError == null)
                        {
                            cachedCount++;
                        }
                        else
                        {
                            cacheFailures.Add(r.Name + ": " + cacheError);
                        }
                    }

                    var interfaceOnly = IsInterfaceOnly(r.Item);
                    interfaceOnlyCount += interfaceOnly ? 1 : 0;
                    items.Add(new { name = r.Name, groupPath = r.GroupPath, objectType = r.ObjectType, status = "exported", path = file, knowHowProtected = interfaceOnly, durationMs = exportMs });
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex);
                    items.Add(new { name = r.Name, groupPath = r.GroupPath, objectType = r.ObjectType, status = "error", reason = error.Code, message = error.Message, durationMs = watch.ElapsedMilliseconds });
                    if (error.Code == McpErrorCodes.OnlineMode || error.Code == McpErrorCodes.SessionLost)
                    {
                        // Every further export fails the same way; stop instead of repeating the error per item.
                        abortReason = error.Code;
                    }
                }
            }

            TiaMcpCallContext.ReportProgress(selected.Count, selected.Count, null);
            var statuses = items.Select(o => (string)o.GetType().GetProperty("status").GetValue(o)).ToList();
            if (abortReason == McpErrorCodes.OnlineMode)
            {
                TiaMcpCallContext.AddNotice("Export stopped: the PLC is connected online in TIA Portal; go offline and repeat the export.");
            }

            AddInterfaceOnlyNotice(interfaceOnlyCount);
            if (cacheFailures.Count > 0)
            {
                TiaMcpCallContext.AddNotice(cacheFailures.Count + " exported file(s) were not cached for get/codeSearch (they are "
                    + "exported again on demand): " + string.Join("; ", cacheFailures.Take(3)) + ".");
            }

            return new
            {
                kind = kind.Kind,
                device = deviceName,
                groupPath = startPath,
                targetDirectory = target.Directory,
                exportMode = exportOptionsValue?.ToString() ?? exportMode,
                overwrite,
                requested = nameList.Count > 0 ? nameList.Count : selected.Count,
                exportedCount = statuses.Count(s => s == "exported"),
                cachedCount,
                skippedCount = statuses.Count(s => s == "skipped"),
                errorCount = statuses.Count(s => s == "error"),
                items = items.ToArray()
            };
        }

        private static object ExportSingle(
            Type tiaPortalType,
            object startGroup,
            string startPath,
            string name,
            PlcExportTargetResolver.Target target,
            bool overwrite,
            string exportMode,
            PlcObjectKindInfo kind,
            string projectName,
            string deviceName)
        {
            var item = FindItemRecursive(startGroup, name, kind, out var foundGroupPath, startPath);
            if (item == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    kind.Kind + " not found: " + name
                    + (string.IsNullOrEmpty(startPath) ? string.Empty : " (searched below group '" + startPath + "')")
                    + ". Available: " + DescribeAvailableItemNames(startGroup, kind) + ".",
                    "TiaPlcSoftware(list) shows the names.");
            }

            EnsureExportable(item, name, kind);
            var file = target.File ?? Path.Combine(target.Directory, PlcExportTargetResolver.FileNameFor(name));
            if (File.Exists(file) && !overwrite)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file exists: " + file, "Pass overwrite true or another targetPath.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var exportOptionsValue = ResolveExportOptionsValue(tiaPortalType, item, exportMode);
            ExportItemToFile(item, file, exportOptionsValue);
            var cacheError = IsDefaultExportOptions(tiaPortalType, item, exportOptionsValue)
                ? CacheExportedFile(item, file, projectName, deviceName, kind)
                : "exportMode is not WithDefaults";
            var interfaceOnly = IsInterfaceOnly(item);
            AddInterfaceOnlyNotice(interfaceOnly ? 1 : 0);
            return new
            {
                exported = true,
                cached = cacheError == null,
                kind = kind.Kind,
                name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? name,
                objectType = item.GetType().Name,
                groupPath = foundGroupPath,
                path = file,
                exportMode = exportOptionsValue?.ToString(),
                knowHowProtected = interfaceOnly,
                interfaceOnly
            };
        }

        /// <summary>Only exports with the options get uses (WithDefaults) may feed the model cache.</summary>
        private static bool IsDefaultExportOptions(Type tiaPortalType, object item, object exportOptionsValue)
        {
            return string.Equals(
                exportOptionsValue?.ToString(),
                ResolveExportOptionsValue(tiaPortalType, item, null)?.ToString(),
                StringComparison.Ordinal);
        }

        /// <summary>Openness Export(FileInfo, ExportOptions); an existing file is replaced (Openness refuses to overwrite).</summary>
        private static void ExportItemToFile(object item, string file, object exportOptionsValue)
        {
            var exportM = item.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    m => m.Name == "Export"
                        && m.GetParameters().Length == 2
                        && m.GetParameters()[0].ParameterType == typeof(FileInfo));
            if (exportM == null)
            {
                throw new InvalidOperationException(item.GetType().Name + ".Export(FileInfo, ExportOptions) not found.");
            }

            if (File.Exists(file))
            {
                File.Delete(file);
            }

            exportM.Invoke(item, new[] { new FileInfo(file), exportOptionsValue });
        }

        /// <summary>
        /// Reason code when an object cannot be exported (not compiled), otherwise null. Know-how protected objects are
        /// exported: without unlocking the file contains only the public interface (see <see cref="IsInterfaceOnly"/>).
        /// </summary>
        private static string ExportSkipReason(object item)
        {
            return TryGetNullableBool(item, "IsConsistent") == false ? McpErrorCodes.NotConsistent : null;
        }

        /// <summary>
        /// Reason code when the code or the complete content of an object is needed (codeSearch, callTree, textEdit):
        /// know-how protected objects export only their interface, so they are skipped like inconsistent ones.
        /// </summary>
        private static string FullContentSkipReason(object item)
        {
            return IsInterfaceOnly(item) ? McpErrorCodes.KnowHowProtected : ExportSkipReason(item);
        }

        /// <summary>True for know-how protected objects, whose SimaticML export holds only the public interface.</summary>
        private static bool IsInterfaceOnly(object item)
        {
            return TryGetNullableBool(item, "IsKnowHowProtected") == true;
        }

        private static void AddInterfaceOnlyNotice(int count)
        {
            if (count > 0)
            {
                TiaMcpCallContext.AddNotice(count + " know-how protected object(s) were read without unlocking: Openness exports only "
                    + "their public interface (no networks or code); they are marked knowHowProtected.");
            }
        }

        private static object Skipped(PlcObjectRef r, string reason)
        {
            return new { name = r.Name, groupPath = r.GroupPath, objectType = r.ObjectType, status = "skipped", reason };
        }

        private static List<PlcObjectRef> CollectObjectRefs(object group, string currentPath, PlcObjectKindInfo kind, bool recursive)
        {
            var result = new List<PlcObjectRef>();
            CollectObjectRefs(group, currentPath, kind, recursive, result);
            return result;
        }

        private static void CollectObjectRefs(object group, string currentPath, PlcObjectKindInfo kind, bool recursive, List<PlcObjectRef> result)
        {
            if (GetProperty(group, kind.ItemsProperty) is IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    result.Add(new PlcObjectRef
                    {
                        Item = item,
                        Name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? string.Empty,
                        GroupPath = currentPath,
                        ObjectType = item.GetType().Name
                    });
                }
            }

            if (!recursive || !(GetProperty(group, "Groups") is IEnumerable groups))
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
                CollectObjectRefs(sub, string.IsNullOrEmpty(currentPath) ? subName : currentPath + "/" + subName, kind, recursive, result);
            }
        }
    }
}
