// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// <c>codeSearch</c>: where an operand is read, written, or called in the code of many blocks (cross reference from
    /// the parsed SimaticML networks; same cache as <c>get</c> and <c>textSearch</c>).
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        /// <summary>Openness block types that contain networks; data blocks have none and are not scanned.</summary>
        private static readonly HashSet<string> CodeBlockTypes = new HashSet<string>(StringComparer.Ordinal) { "OB", "FB", "FC" };

        public static object SearchPlcCode(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string operand,
            string pattern,
            bool ignoreCase,
            string access,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            int? maxHits)
        {
            const string method = "tia.project.plc.block.code.search";
            if (string.IsNullOrWhiteSpace(operand) && string.IsNullOrEmpty(pattern))
            {
                throw new ArgumentException("args.operand or args.pattern is required (e.g. operand \"Data_DB\".run).");
            }

            var regex = string.IsNullOrEmpty(pattern) ? null : BuildSearchRegex(pattern, ignoreCase);
            var accessFilter = SimaticMlCodeIndex.NormalizeAccessFilter(access);
            var hitLimit = maxHits.HasValue && maxHits.Value > 0 ? maxHits.Value : DefaultMaxHits;

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName, out var projectName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var startGroup = ResolveGroupByPath(sw, groupPath, BlockKind);
            var refs = SelectObjectRefs(CollectObjectRefs(startGroup, NormalizeGroupPath(groupPath), BlockKind, recursive), names, nameFilter, out var missing);
            var skipped = missing.Select(n => (object)new { name = n, reason = McpErrorCodes.NotFound }).ToList();
            var named = PlcObjectSelection.ParseList(names).Count > 0;
            skipped.AddRange(refs.Where(r => named && !CodeBlockTypes.Contains(r.ObjectType)).Select(r => (object)new { name = r.Name, reason = "noCode" }));
            refs = refs.Where(r => CodeBlockTypes.Contains(r.ObjectType)).ToList();

            var results = new List<object>();
            var accessCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var writers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            int hitCount = 0, cacheHits = 0, cacheMisses = 0, scanned = 0;
            var truncated = false;
            for (var i = 0; i < refs.Count && !truncated; i++)
            {
                var r = refs[i];
                TiaMcpCallContext.ReportProgress(i, refs.Count, r.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    skipped.AddRange(refs.Skip(i).Select(x => (object)new { name = x.Name, reason = McpErrorCodes.Cancelled }));
                    break;
                }

                var skipReason = FullContentSkipReason(r.Item);
                if (skipReason != null)
                {
                    skipped.Add(new { name = r.Name, reason = skipReason });
                    continue;
                }

                LoadedDocument source;
                try
                {
                    source = LoadDocument(tiaPortalType, r.Item, projectName, deviceName, BlockKind, refresh: false);
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex);
                    if (error.Code == McpErrorCodes.OnlineMode || error.Code == McpErrorCodes.SessionLost)
                    {
                        throw;
                    }

                    skipped.Add(new { name = r.Name, reason = error.Code, message = error.Message });
                    continue;
                }

                scanned++;
                if (source.CacheHit)
                {
                    cacheHits++;
                }
                else
                {
                    cacheMisses++;
                }

                var hits = new List<object>();
                foreach (var occurrence in SimaticMlCodeIndex.Enumerate(source.Document))
                {
                    if (!SimaticMlCodeIndex.MatchesAccess(occurrence.Access, accessFilter)
                        || (regex != null && MatchText(regex, occurrence.Operand) == null))
                    {
                        continue;
                    }

                    var enclosing = false;
                    if (!string.IsNullOrWhiteSpace(operand) && !SimaticMlCodeIndex.MatchesOperand(occurrence.Operand, operand))
                    {
                        // A whole-structure access (e.g. MOVE of "DB".kow) also reads or writes the searched member.
                        enclosing = occurrence.Access != SimaticMlOperandUse.Call && SimaticMlCodeIndex.EnclosesOperand(occurrence.Operand, operand);
                        if (!enclosing)
                        {
                            continue;
                        }
                    }

                    if (hitCount >= hitLimit)
                    {
                        truncated = true;
                        break;
                    }

                    hitCount++;
                    accessCounts[occurrence.Access] = accessCounts.TryGetValue(occurrence.Access, out var n) ? n + 1 : 1;
                    if (occurrence.Access == SimaticMlOperandUse.Write || occurrence.Access == SimaticMlOperandUse.ReadWrite)
                    {
                        writers.Add(r.Name);
                    }

                    hits.Add(CodeHit(occurrence, enclosing));
                }

                if (hits.Count > 0)
                {
                    results.Add(new { @object = r.Name, objectType = r.ObjectType, groupPath = r.GroupPath, hits });
                }
            }

            TiaMcpCallContext.ReportProgress(refs.Count, refs.Count, null);
            return new
            {
                kind = BlockKind.Kind,
                device = deviceName,
                operand = string.IsNullOrWhiteSpace(operand) ? null : operand,
                pattern = string.IsNullOrEmpty(pattern) ? null : pattern,
                access = accessFilter,
                scanned,
                matchedObjects = results.Count,
                hitCount,
                truncated,
                accessCounts,
                writers = writers.ToArray(),
                cache = new { hits = cacheHits, misses = cacheMisses },
                skipped,
                results
            };
        }

        private static object CodeHit(SimaticMlCodeOccurrence occurrence, bool enclosing)
        {
            var hit = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["network"] = occurrence.Network
            };
            if (occurrence.Line.HasValue)
            {
                hit["line"] = occurrence.Line.Value;
            }

            hit["access"] = occurrence.Access;
            hit["operand"] = occurrence.Operand;
            if (enclosing)
            {
                hit["via"] = "enclosing";
            }

            if (!string.IsNullOrEmpty(occurrence.Code))
            {
                hit["code"] = occurrence.Code;
            }

            return hit;
        }
    }
}
