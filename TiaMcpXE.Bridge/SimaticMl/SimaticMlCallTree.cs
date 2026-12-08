// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One code block (OB, FB, FC) for <see cref="SimaticMlCallTree"/>: its parsed export or why it was not read.</summary>
    internal sealed class SimaticMlCallTreeBlock
    {
        public string Name;

        /// <summary>OB, FB, or FC.</summary>
        public string BlockType;
        public int? Number;
        public string GroupPath;

        /// <summary>True when the block belongs to the requested selection (roots and notCalled come only from these).</summary>
        public bool Selected;

        /// <summary>Parsed export; null when the block could not be read (see <see cref="NotRead"/>).</summary>
        public SimaticMlDocument Document;

        /// <summary>Reason code when the block was not read (e.g. KNOW_HOW_PROTECTED), otherwise null.</summary>
        public string NotRead;
    }

    /// <summary>
    /// Call structure of a PLC program from the <see cref="SimaticMlNetwork.Calls"/> of its blocks: every OB with the
    /// FBs / FCs it calls (recursively, with instance), and the selected FBs / FCs that no read block calls.
    /// </summary>
    internal sealed class SimaticMlCallTree
    {
        public List<Dictionary<string, object>> Obs = new List<Dictionary<string, object>>();
        public List<Dictionary<string, object>> NotCalled = new List<Dictionary<string, object>>();

        /// <summary>Distinct blocks called by at least one read block.</summary>
        public int CalledBlocks;

        private sealed class CallSite
        {
            public SimaticMlCall Call;
            public List<int> Networks = new List<int>();
        }

        private readonly Dictionary<string, SimaticMlCallTreeBlock> _blocks;
        private readonly Dictionary<string, List<CallSite>> _sites = new Dictionary<string, List<CallSite>>(StringComparer.OrdinalIgnoreCase);

        private SimaticMlCallTree(IEnumerable<SimaticMlCallTreeBlock> blocks)
        {
            _blocks = new Dictionary<string, SimaticMlCallTreeBlock>(StringComparer.OrdinalIgnoreCase);
            foreach (var block in blocks.Where(b => !string.IsNullOrEmpty(b.Name)))
            {
                _blocks[block.Name] = block;
            }
        }

        public static SimaticMlCallTree Build(IEnumerable<SimaticMlCallTreeBlock> blocks)
        {
            var tree = new SimaticMlCallTree(blocks);
            var called = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var block in tree._blocks.Values)
            {
                foreach (var site in tree.SitesOf(block.Name))
                {
                    called.Add(site.Call.Callee);
                }
            }

            tree.CalledBlocks = called.Count;
            foreach (var ob in tree._blocks.Values
                .Where(b => b.Selected && b.BlockType == "OB")
                .OrderBy(b => NumberOf(b) ?? int.MaxValue)
                .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase))
            {
                tree.Obs.Add(tree.Root(ob));
            }

            foreach (var block in tree._blocks.Values
                .Where(b => b.Selected && (b.BlockType == "FB" || b.BlockType == "FC") && !called.Contains(b.Name))
                .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase))
            {
                tree.NotCalled.Add(tree.Root(block));
            }

            return tree;
        }

        /// <summary>Callee names of one block's code (for loading callees outside the selection).</summary>
        public static IEnumerable<string> Callees(SimaticMlDocument document)
        {
            return document?.Block == null
                ? Enumerable.Empty<string>()
                : document.Block.Networks.SelectMany(n => n.Calls).Select(c => c.Callee).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static int? NumberOf(SimaticMlCallTreeBlock block)
        {
            return block.Document?.Block?.Number ?? block.Number;
        }

        private Dictionary<string, object> Root(SimaticMlCallTreeBlock block)
        {
            var node = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["block"] = block.Name,
                ["blockType"] = block.BlockType
            };
            var number = NumberOf(block);
            if (number.HasValue)
            {
                node["number"] = number.Value;
            }

            var secondaryType = block.Document?.Block?.SecondaryType;
            if (!string.IsNullOrEmpty(secondaryType))
            {
                node["secondaryType"] = secondaryType;
            }

            node["groupPath"] = block.GroupPath;
            if (block.NotRead != null)
            {
                node["notRead"] = block.NotRead;
            }

            var path = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { block.Name };
            var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { block.Name };
            var calls = Expand(block.Name, path, expanded);
            if (calls.Count > 0)
            {
                node["calls"] = calls;
            }

            return node;
        }

        /// <summary>
        /// Calls of <paramref name="caller"/> in program order; a callee already expanded in the same root is marked
        /// repeated, one on the current call path recursive.
        /// </summary>
        private List<Dictionary<string, object>> Expand(string caller, HashSet<string> path, HashSet<string> expanded)
        {
            var result = new List<Dictionary<string, object>>();
            foreach (var site in SitesOf(caller))
            {
                var call = site.Call;
                var node = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["block"] = call.Callee,
                    ["blockType"] = call.BlockType
                };
                _blocks.TryGetValue(call.Callee, out var target);
                var number = target == null ? null : NumberOf(target);
                if (number.HasValue)
                {
                    node["number"] = number.Value;
                }

                if (call.Instance != null)
                {
                    node["instance"] = call.Instance;
                    node["instanceKind"] = call.InstanceKind;
                }

                node["networks"] = site.Networks;
                if (target == null)
                {
                    node["notRead"] = McpErrorCodes.NotFound;
                }
                else if (target.NotRead != null)
                {
                    node["notRead"] = target.NotRead;
                }
                else if (path.Contains(call.Callee))
                {
                    node["recursive"] = true;
                }
                else if (SitesOf(call.Callee).Count > 0)
                {
                    if (!expanded.Add(call.Callee))
                    {
                        node["repeated"] = true;
                    }
                    else
                    {
                        path.Add(call.Callee);
                        node["calls"] = Expand(call.Callee, path, expanded);
                        path.Remove(call.Callee);
                    }
                }

                result.Add(node);
            }

            return result;
        }

        /// <summary>Calls of a block grouped by callee and instance, in order of their first network.</summary>
        private List<CallSite> SitesOf(string name)
        {
            if (_sites.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var sites = new List<CallSite>();
            if (_blocks.TryGetValue(name, out var block) && block.Document?.Block != null)
            {
                var byKey = new Dictionary<string, CallSite>(StringComparer.OrdinalIgnoreCase);
                foreach (var network in block.Document.Block.Networks)
                {
                    foreach (var call in network.Calls)
                    {
                        var key = call.Callee + "|" + call.Instance;
                        if (!byKey.TryGetValue(key, out var site))
                        {
                            site = new CallSite { Call = call };
                            byKey.Add(key, site);
                            sites.Add(site);
                        }

                        if (!site.Networks.Contains(network.Index))
                        {
                            site.Networks.Add(network.Index);
                        }
                    }
                }
            }

            _sites[name] = sites;
            return sites;
        }
    }
}
