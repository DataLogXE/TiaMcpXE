// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Cross references of STEP 7 objects ("Getting Cross References for Step7", Openness V21): GetService&lt;CrossReferenceService&gt;
    /// on OB, FB, FC, global/instance/array DBs, PLC data types and PLC tags. One object returns its full Sources/References/Locations
    /// tree; without a name every object of the kind (or every tag of a tag table) is checked and summarized, e.g. to find
    /// unused blocks or tags.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        /// <summary>Cap on objects checked by one bulk crossReferenceList call.</summary>
        internal const int MaxCrossReferenceObjects = 1000;

        public static object CrossReferenceListPlc(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string name,
            string groupPath,
            string tagName,
            string filter,
            string nameFilter,
            string tagNames = null,
            bool withPartners = false)
        {
            var kind = KindByName(objectKind);
            var method = kind.BridgeMethodPrefix + ".cross_reference_list";
            var filterName = TiaOpennessCrossReferences.NormalizeFilter(filter);
            if (ReferenceEquals(kind, TagTableKind))
            {
                return CrossReferenceListTags(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, groupPath, tagName, tagNames, filterName, nameFilter, method, withPartners);
            }

            if (!ReferenceEquals(kind, BlockKind) && !ReferenceEquals(kind, TypeKind))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Openness offers cross references for blocks, PLC data types and PLC tags only, not for " + kind.Kind + ".");
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind, name, groupPath, method, out var deviceName, out _);
                var single = TiaOpennessCrossReferences.List(item, TiaOpennessProjectOperations.GetStringProperty(item, "Name"), filterName);
                single["device"] = deviceName;
                return single;
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var swDeviceName);
            var start = ResolveGroupByPath(sw, groupPath, kind);
            var refs = SelectObjectRefs(CollectObjectRefs(start, NormalizeGroupPath(groupPath), kind, true), null, nameFilter, out _);
            return SummarizeCrossReferences(
                swDeviceName,
                filterName,
                refs.Select(r => new KeyValuePair<string, object>(r.Name, r.Item)).ToList(),
                withPartners);
        }

        private static object CrossReferenceListTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tableName,
            string groupPath,
            string tagName,
            string tagNames,
            string filterName,
            string nameFilter,
            string method,
            bool withPartners)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            var start = ResolveGroupByPath(sw, groupPath, TagTableKind);
            List<object> tables;
            if (!string.IsNullOrWhiteSpace(tableName))
            {
                tables = new List<object>
                {
                    FindItemRecursive(start, tableName.Trim(), TagTableKind, out _, NormalizeGroupPath(groupPath))
                        ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Tag table not found: " + tableName.Trim() + ". Available: " + DescribeAvailableItemNames(start, TagTableKind) + ".")
                };
            }
            else
            {
                tables = CollectObjectRefs(start, NormalizeGroupPath(groupPath), TagTableKind, true).Select(r => r.Item).ToList();
            }

            var tags = new List<KeyValuePair<string, object>>();
            foreach (var table in tables)
            {
                if (GetProperty(table, "Tags") is IEnumerable composition)
                {
                    foreach (var tag in composition)
                    {
                        var tagLabel = TiaOpennessProjectOperations.GetStringProperty(tag, "Name");
                        if (tag != null && !string.IsNullOrEmpty(tagLabel))
                        {
                            tags.Add(new KeyValuePair<string, object>(tagLabel, tag));
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(tagName))
            {
                var match = tags.FirstOrDefault(t => string.Equals(t.Key, tagName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match.Value == null)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "PLC tag not found: " + tagName.Trim() + (string.IsNullOrWhiteSpace(tableName) ? " (searched all tag tables)." : " in tag table " + tableName.Trim() + "."));
                }

                var single = TiaOpennessCrossReferences.List(match.Value, match.Key, filterName);
                single["device"] = deviceName;
                return single;
            }

            var requested = PlcObjectSelection.ParseList(tagNames);
            if (requested.Count > 0)
            {
                return ListTagCrossReferences(deviceName, filterName, tags, requested);
            }

            if (!string.IsNullOrWhiteSpace(nameFilter))
            {
                tags = tags.Where(t => t.Key.IndexOf(nameFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            }

            return SummarizeCrossReferences(deviceName, filterName, tags, withPartners);
        }

        /// <summary>
        /// The full cross-reference tree of each tag in <paramref name="requested"/> (order kept, first match over all tag tables);
        /// names without a tag go to missing, Openness failures of one tag to errors (one call per tag took ~35 s).
        /// </summary>
        private static object ListTagCrossReferences(
            string deviceName,
            string filterName,
            List<KeyValuePair<string, object>> tags,
            IReadOnlyList<string> requested)
        {
            var byName = new Dictionary<string, KeyValuePair<string, object>>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in tags)
            {
                if (!byName.ContainsKey(tag.Key))
                {
                    byName[tag.Key] = tag;
                }
            }

            var missing = requested.Where(n => !byName.ContainsKey(n)).ToList();
            var selected = requested.Where(byName.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).Select(n => byName[n]).ToList();
            var items = new List<object>();
            var errors = new List<object>();
            for (var i = 0; i < selected.Count; i++)
            {
                TiaMcpCallContext.ReportProgress(i, selected.Count, selected[i].Key);
                if (TiaMcpCallContext.StopRequested())
                {
                    break;
                }

                try
                {
                    items.Add(TiaOpennessCrossReferences.List(selected[i].Value, selected[i].Key, filterName));
                }
                catch (Exception ex)
                {
                    errors.Add(new { name = selected[i].Key, message = DescribeOpennessError(ex) });
                }
            }

            TiaMcpCallContext.ReportProgress(items.Count + errors.Count, selected.Count, null);
            return new
            {
                device = deviceName,
                filter = filterName,
                count = items.Count,
                tags = items,
                missing = missing.Count == 0 ? null : missing,
                errors = errors.Count == 0 ? null : errors
            };
        }

        /// <summary>
        /// Runs GetCrossReferences(filter) on every object and keeps those the filter returns a source for, with the number of
        /// referencing objects and locations; the full tree is available per object.
        /// </summary>
        private static object SummarizeCrossReferences(
            string deviceName,
            string filterName,
            List<KeyValuePair<string, object>> objects,
            bool withPartners)
        {
            var items = new List<object>();
            var checkedCount = 0;
            var errors = new List<object>();
            var truncated = objects.Count > MaxCrossReferenceObjects;
            var selected = objects.Take(MaxCrossReferenceObjects).ToList();
            for (var i = 0; i < selected.Count; i++)
            {
                TiaMcpCallContext.ReportProgress(i, selected.Count, selected[i].Key);
                if (TiaMcpCallContext.StopRequested())
                {
                    break;
                }

                checkedCount++;
                Dictionary<string, object> result;
                try
                {
                    result = TiaOpennessCrossReferences.List(selected[i].Value, selected[i].Key, filterName);
                }
                catch (Exception ex)
                {
                    errors.Add(new { name = selected[i].Key, message = DescribeOpennessError(ex) });
                    continue;
                }

                if (!(result.TryGetValue("items", out var sources) && sources is IList list) || list.Count == 0)
                {
                    continue;
                }

                string typeName = null;
                var usedBy = 0;
                var uses = 0;
                var members = 0;
                var otherTypes = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var usedByNames = withPartners ? new SortedSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                var usesNames = withPartners ? new SortedSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                foreach (var source in list.OfType<Dictionary<string, object>>())
                {
                    typeName = typeName ?? (source.TryGetValue("typeName", out var t) ? t as string : null);
                    CountLocations(source, ref usedBy, ref uses, otherTypes);
                    if (withPartners)
                    {
                        CollectPartnerNames(source, usedByNames, usesNames);
                    }

                    members += source.TryGetValue("children", out var children) && children is IList childList ? childList.Count : 0;
                }

                items.Add(new
                {
                    name = selected[i].Key,
                    typeName,
                    usedByCount = usedBy,
                    usesCount = uses,
                    usedBy = usedByNames?.ToArray(),
                    uses = usesNames?.ToArray(),
                    otherReferenceCounts = otherTypes.Count == 0 ? null : otherTypes,
                    memberCount = members == 0 ? (int?)null : members
                });
            }

            return new
            {
                device = deviceName,
                filter = filterName,
                note = filterName == "UnusedObjects"
                    ? "TIA returns an object when it or one of its members is unused: usedByCount 0 means the object itself is "
                        + "not referenced (OBs are called by the operating system), memberCount counts its unused members."
                    : null,
                checkedCount,
                count = items.Count,
                truncated,
                items,
                errors = errors.Count == 0 ? null : errors
            };
        }

        /// <summary>
        /// Names of the referencing objects of a described source by the ReferenceType of their locations: UsedBy (they use
        /// it) and Uses (it uses them), like the partner list of the dependency structure.
        /// </summary>
        internal static void CollectPartnerNames(Dictionary<string, object> source, ISet<string> usedBy, ISet<string> uses)
        {
            if (!(source.TryGetValue("references", out var refs) && refs is IList refList))
            {
                return;
            }

            foreach (var reference in refList.OfType<Dictionary<string, object>>())
            {
                var partner = reference.TryGetValue("name", out var n) ? n as string : null;
                if (string.IsNullOrEmpty(partner) || !(reference.TryGetValue("locations", out var l) && l is IList locations))
                {
                    continue;
                }

                foreach (var location in locations.OfType<Dictionary<string, object>>())
                {
                    var type = location.TryGetValue("referenceType", out var t) ? Convert.ToString(t, System.Globalization.CultureInfo.InvariantCulture) : null;
                    if (string.Equals(type, "UsedBy", StringComparison.Ordinal))
                    {
                        usedBy.Add(partner);
                    }
                    else if (string.Equals(type, "Uses", StringComparison.Ordinal))
                    {
                        uses.Add(partner);
                    }
                }
            }
        }

        /// <summary>
        /// Counts the locations of a described source by CrossReference.ReferenceType: UsedBy (others use it) and Uses (it
        /// uses others). Every other type (TypeInstance, InstanceType, Defines, DefinedBy, OverlapsWith, Scope, ...) is no use
        /// and goes to <paramref name="otherTypes"/> when given.
        /// </summary>
        internal static void CountLocations(Dictionary<string, object> source, ref int usedBy, ref int uses, IDictionary<string, int> otherTypes = null)
        {
            if (!(source.TryGetValue("references", out var refs) && refs is IList refList))
            {
                return;
            }

            foreach (var reference in refList.OfType<Dictionary<string, object>>())
            {
                if (!(reference.TryGetValue("locations", out var l) && l is IList locations))
                {
                    continue;
                }

                foreach (var location in locations.OfType<Dictionary<string, object>>())
                {
                    var type = location.TryGetValue("referenceType", out var t) ? Convert.ToString(t, System.Globalization.CultureInfo.InvariantCulture) : null;
                    if (string.Equals(type, "UsedBy", StringComparison.Ordinal))
                    {
                        usedBy++;
                    }
                    else if (string.Equals(type, "Uses", StringComparison.Ordinal))
                    {
                        uses++;
                    }
                    else if (otherTypes != null)
                    {
                        var key = string.IsNullOrEmpty(type) ? "Unknown" : type;
                        otherTypes[key] = otherTypes.TryGetValue(key, out var n) ? n + 1 : 1;
                    }
                }
            }
        }
    }
}
