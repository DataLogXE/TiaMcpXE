// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Memory use of PLC blocks: PlcBlock.LoadMemoryLength and WorkMemoryLength of every block, including the
    /// system blocks below PlcBlockSystemGroup.SystemBlockGroups (e.g. PID_Compact), with totals per block type like the
    /// "Program information" of TIA Portal. The Resources tab (totals against the CPU limits, retain, I/O) and the
    /// assignment list have no Openness API.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        /// <summary>Group path prefix of system blocks in results (they live outside the program block folders).</summary>
        internal const string SystemBlocksGroupPath = "System blocks";

        internal const string SystemTypesGroupPath = "System data types";

        public static object ListPlcBlockMemory(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string names,
            string groupPath,
            string nameFilter,
            bool includeSystemBlocks)
        {
            const string method = "tia.project.plc.block.memory_list";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            var start = ResolveGroupByPath(sw, groupPath, BlockKind);
            var all = CollectObjectRefs(start, NormalizeGroupPath(groupPath), BlockKind, true);
            var systemRefs = new HashSet<PlcObjectRef>();
            if (includeSystemBlocks && NormalizeGroupPath(groupPath).Length == 0)
            {
                foreach (var r in CollectSystemBlockRefs(sw))
                {
                    systemRefs.Add(r);
                    all.Add(r);
                }
            }

            var refs = SelectObjectRefs(all, names, nameFilter, out var missing);
            var items = new List<object>();
            var totals = new SortedDictionary<string, MemoryTotal>(StringComparer.Ordinal);
            for (var i = 0; i < refs.Count; i++)
            {
                var r = refs[i];
                TiaMcpCallContext.ReportProgress(i, refs.Count, r.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    break;
                }

                var load = ReadMemoryLength(r.Item, "LoadMemoryLength");
                var work = ReadMemoryLength(r.Item, "WorkMemoryLength");
                var reason = load.HasValue && work.HasValue ? null : MemoryUnavailableReason(r.Item);
                var category = BlockTypeCategory(r.ObjectType);
                if (!totals.TryGetValue(category, out var total))
                {
                    total = new MemoryTotal();
                    totals[category] = total;
                }

                total.Count++;
                total.LoadMemory += load ?? 0;
                total.WorkMemory += work ?? 0;
                total.UnavailableCount += reason == null ? 0 : 1;
                items.Add(new
                {
                    name = r.Name,
                    groupPath = r.GroupPath,
                    blockType = r.ObjectType,
                    number = TryGetProperty(r.Item, "Number"),
                    system = systemRefs.Contains(r) ? (bool?)true : null,
                    loadMemory = load,
                    workMemory = work,
                    unavailable = reason
                });
            }

            TiaMcpCallContext.ReportProgress(items.Count, refs.Count, null);
            var unavailable = totals.Values.Sum(t => t.UnavailableCount);
            return new
            {
                device = deviceName,
                unit = "bytes",
                count = items.Count,
                systemBlocksIncluded = systemRefs.Count > 0,
                totals = totals.Select(p => new
                {
                    blockType = p.Key,
                    count = p.Value.Count,
                    loadMemory = p.Value.LoadMemory,
                    workMemory = p.Value.WorkMemory,
                    unavailableCount = p.Value.UnavailableCount == 0 ? (int?)null : p.Value.UnavailableCount
                }).ToArray(),
                loadMemory = totals.Values.Sum(t => t.LoadMemory),
                workMemory = totals.Values.Sum(t => t.WorkMemory),
                items,
                missing = missing.Count == 0 ? null : missing,
                note = unavailable == 0
                    ? null
                    : unavailable + " block(s) report no memory length (unavailable: NOT_CONSISTENT = compile first, "
                        + "KNOW_HOW_PROTECTED = Openness hides it); the totals leave them out."
            };
        }

        /// <summary>
        /// The system blocks of the PLC (PlcBlockSystemGroup.SystemBlockGroups, groups of PlcSystemBlockGroup with Blocks and
        /// Groups), with group paths below <see cref="SystemBlocksGroupPath"/>.
        /// </summary>
        private static List<PlcObjectRef> CollectSystemBlockRefs(object plcSoftware)
        {
            var result = new List<PlcObjectRef>();
            if (GetProperty(GetProperty(plcSoftware, "BlockGroup"), "SystemBlockGroups") is IEnumerable groups)
            {
                foreach (var group in groups)
                {
                    if (group != null)
                    {
                        var groupName = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? "?";
                        CollectObjectRefs(group, SystemBlocksGroupPath + "/" + groupName, BlockKind, true, result);
                    }
                }
            }

            return result;
        }

        private static List<PlcObjectRef> CollectSystemTypeRefs(object plcSoftware)
        {
            var result = new List<PlcObjectRef>();
            if (GetProperty(GetProperty(plcSoftware, "TypeGroup"), "SystemTypeGroups") is IEnumerable groups)
            {
                foreach (var group in groups)
                {
                    if (group != null)
                    {
                        var groupName = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? "?";
                        CollectObjectRefs(group, SystemTypesGroupPath + "/" + groupName, TypeKind, true, result);
                    }
                }
            }

            return result;
        }

        /// <summary>A memory length in bytes, or null when Openness reports none (-1, missing, or an error).</summary>
        private static long? ReadMemoryLength(object block, string property)
        {
            object value;
            try
            {
                value = GetProperty(block, property);
            }
            catch (Exception ex)
            {
                TiaMcpCallContext.AddNotice(property + " could not be read: " + DescribeOpennessError(ex));
                return null;
            }

            if (value == null)
            {
                return null;
            }

            var length = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            return length < 0 ? (long?)null : length;
        }

        /// <summary>Why a block reports no memory length: know-how protected, not compiled, or unknown.</summary>
        internal static string MemoryUnavailableReason(object block)
        {
            if (TryGetNullableBool(block, "IsKnowHowProtected") == true)
            {
                return McpErrorCodes.KnowHowProtected;
            }

            return TryGetNullableBool(block, "IsConsistent") == false ? McpErrorCodes.NotConsistent : "NOT_AVAILABLE";
        }

        /// <summary>Block type as grouped by TIA's program information: global, instance and array DBs count as DB.</summary>
        internal static string BlockTypeCategory(string objectType)
        {
            switch (objectType)
            {
                case "GlobalDB":
                case "InstanceDB":
                case "ArrayDB":
                    return "DB";
                default:
                    return string.IsNullOrEmpty(objectType) ? "?" : objectType;
            }
        }

        private sealed class MemoryTotal
        {
            public int Count;
            public long LoadMemory;
            public long WorkMemory;
            public int UnavailableCount;
        }
    }
}
