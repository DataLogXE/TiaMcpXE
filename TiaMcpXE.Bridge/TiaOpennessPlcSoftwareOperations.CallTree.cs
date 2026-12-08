// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// <c>callTree</c>: which OBs run and which FBs / FCs they call with which instances (from the parsed SimaticML
    /// networks; same cache as <c>get</c> and <c>codeSearch</c>).
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        public static object GetPlcCallTree(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive)
        {
            const string method = "tia.project.plc.block.call.tree";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName, out var projectName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var allRefs = CollectObjectRefs(ResolveGroupByPath(sw, null, BlockKind), string.Empty, BlockKind, recursive: true);
            var scope = string.IsNullOrWhiteSpace(groupPath) && recursive
                ? allRefs
                : CollectObjectRefs(ResolveGroupByPath(sw, groupPath, BlockKind), NormalizeGroupPath(groupPath), BlockKind, recursive);
            var refs = SelectObjectRefs(scope, names, nameFilter, out var missing);
            var skipped = missing.Select(n => (object)new { name = n, reason = McpErrorCodes.NotFound }).ToList();
            var named = PlcObjectSelection.ParseList(names).Count > 0;
            skipped.AddRange(refs.Where(r => named && !CodeBlockTypes.Contains(r.ObjectType)).Select(r => (object)new { name = r.Name, reason = "noCode" }));

            // Callees outside the selection are read as well, so a tree is complete below every selected block.
            var codeRefs = allRefs.Where(r => CodeBlockTypes.Contains(r.ObjectType))
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var selected = new HashSet<string>(refs.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
            var queue = refs.Where(r => CodeBlockTypes.Contains(r.ObjectType)).ToList();
            var queued = new HashSet<string>(queue.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);

            var blocks = new List<SimaticMlCallTreeBlock>();
            int cacheHits = 0, cacheMisses = 0, scanned = 0;
            for (var i = 0; i < queue.Count; i++)
            {
                var r = queue[i];
                TiaMcpCallContext.ReportProgress(i, queue.Count, r.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    skipped.AddRange(queue.Skip(i).Select(x => (object)new { name = x.Name, reason = McpErrorCodes.Cancelled }));
                    blocks.AddRange(queue.Skip(i).Select(x => new SimaticMlCallTreeBlock
                    {
                        Name = x.Name,
                        BlockType = x.ObjectType,
                        GroupPath = x.GroupPath,
                        Selected = selected.Contains(x.Name),
                        NotRead = McpErrorCodes.Cancelled
                    }));
                    break;
                }

                var block = new SimaticMlCallTreeBlock
                {
                    Name = r.Name,
                    BlockType = r.ObjectType,
                    Number = TryGetProperty(r.Item, "Number") as int?,
                    GroupPath = r.GroupPath,
                    Selected = selected.Contains(r.Name)
                };
                blocks.Add(block);
                block.NotRead = FullContentSkipReason(r.Item);
                if (block.NotRead != null)
                {
                    skipped.Add(new { name = r.Name, reason = block.NotRead });
                    continue;
                }

                try
                {
                    var source = LoadDocument(tiaPortalType, r.Item, projectName, deviceName, BlockKind, refresh: false);
                    block.Document = source.Document;
                    if (source.CacheHit)
                    {
                        cacheHits++;
                    }
                    else
                    {
                        cacheMisses++;
                    }
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex);
                    if (error.Code == McpErrorCodes.OnlineMode || error.Code == McpErrorCodes.SessionLost)
                    {
                        throw;
                    }

                    block.NotRead = error.Code;
                    skipped.Add(new { name = r.Name, reason = error.Code, message = error.Message });
                    continue;
                }

                scanned++;
                foreach (var callee in SimaticMlCallTree.Callees(block.Document))
                {
                    if (codeRefs.TryGetValue(callee, out var calleeRef) && queued.Add(calleeRef.Name))
                    {
                        queue.Add(calleeRef);
                    }
                }
            }

            TiaMcpCallContext.ReportProgress(queue.Count, queue.Count, null);
            var tree = SimaticMlCallTree.Build(blocks);
            return new
            {
                kind = BlockKind.Kind,
                device = deviceName,
                scanned,
                obCount = tree.Obs.Count,
                calledBlocks = tree.CalledBlocks,
                notCalledCount = tree.NotCalled.Count,
                cache = new { hits = cacheHits, misses = cacheMisses },
                skipped,
                obs = tree.Obs,
                notCalled = tree.NotCalled
            };
        }
    }
}
