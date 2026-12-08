// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Hardware catalog access for <see cref="TiaOpennessDeviceOperations"/>: best-effort lookup of
    /// device types by order number / type identifier through the various TIA Openness catalog roots
    /// (<c>DeviceTypes</c>, <c>HardwareCatalog</c>, <c>DeviceTypeCatalog</c>, …) on either Project or
    /// TiaPortal. Used by <c>tia.project.hardware_type.search</c> and by <c>tia.project.device.create</c>.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        /// <summary>True if <paramref name="typeId"/> is usable as <c>CreateWithItem</c> first arg (incl. firmware segment for OrderNumber types).</summary>
        internal static bool IsOrderNumberTypeIdCompleteForCreate(string typeId)
        {
            if (string.IsNullOrWhiteSpace(typeId))
            {
                return false;
            }

            var t = typeId.Trim();
            if (t.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("System:", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!t.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var sub = t.Substring("OrderNumber:".Length);
            return sub.IndexOf('/') >= 0;
        }

        private static string TryGetFirmwareLikeProperty(object deviceType)
        {
            if (deviceType == null)
            {
                return null;
            }

            foreach (var n in new[] { "FirmwareVersion", "HardwareFirmwareVersion", "Version", "Firmware" })
            {
                var s = TiaOpennessProjectOperations.GetStringProperty(deviceType, n);
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return s.Trim();
                }
            }

            return null;
        }

        private static object BuildHardwareSearchResultItem(object deviceType, string findHint)
        {
            var typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(deviceType, "TypeIdentifier")
                ?? string.Empty;
            var name = TiaOpennessProjectOperations.GetStringProperty(deviceType, "Name")
                ?? TiaOpennessProjectOperations.GetStringProperty(deviceType, "Identifier");
            var orderNumber = TiaOpennessProjectOperations.GetStringProperty(deviceType, "OrderNumber");
            var firmwareVersion = TryGetFirmwareLikeProperty(deviceType);
            var complete = IsOrderNumberTypeIdCompleteForCreate(typeIdentifier);
            string createHint = null;
            if (!complete)
            {
                createHint =
                    "TypeIdentifier is not a full OrderNumber:…/V… catalog string. For tia.project.device.create use orderNumber + firmwareVersion, paste the full type from the TIA hardware catalog, or set cloneTypeFromDevice.";
            }

            return new
            {
                typeIdentifier = string.IsNullOrEmpty(typeIdentifier) ? null : typeIdentifier,
                name,
                orderNumber,
                firmwareVersion,
                isCompleteForCreate = complete,
                createHint,
                findHint = findHint
            };
        }

        private static object BuildHardwareCatalogResultItem(CatalogCandidate c)
        {
            var complete = IsOrderNumberTypeIdCompleteForCreate(c.TypeIdentifier);
            string createHint = null;
            if (!complete)
            {
                createHint =
                    "typeIdentifier may be incomplete for CreateWithItem. Prefer a full OrderNumber:MLFB/Vfirmware from the catalog, or use orderNumber + firmwareVersion in device.create.";
            }

            return new
            {
                typeIdentifier = c.TypeIdentifier,
                name = c.Name,
                orderNumber = c.OrderNumber,
                isCompleteForCreate = complete,
                createHint,
                howFound = c.HowFound
            };
        }

        private const int TypeSearchMaxItems = 10;
        private const int CatalogDescriptionMaxChars = 200;

        /// <summary>Resolves catalog types via <c>TiaPortal.HardwareCatalog.Find(filter)</c>; best matches first.</summary>
        public static object SearchHardwareTypes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string query,
            int? maxResults = null,
            bool refresh = false)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                throw new ArgumentException("args.query (or q) is required.");
            }

            var catalog = GetPropertyValue(tiaPortalInstance, "HardwareCatalog");
            if (catalog == null)
            {
                return SearchHardwareTypesLegacy(tiaPortalInstance, tiaPortalType, projectKey, query);
            }

            var notes = new List<string>();
            var rows = FindHardwareCatalogRows(catalog, query.Trim(), null, CatalogFindDefaultMaxEntries, refresh, notes, out var truncated);
            var max = maxResults is > 0 and <= 200 ? maxResults.Value : TypeSearchMaxItems;
            var items = rows.Take(max).Select(r => BuildCatalogRowItem(r, false)).ToList();
            return new
            {
                count = items.Count,
                totalMatches = rows.Count,
                truncated = truncated || rows.Count > items.Count,
                items,
                searchHint = items.Count == 0
                    ? "No catalog entry matches. Try a shorter fragment (e.g. 6ES7 515, 1516, Unified PC) with TiaDevice(catalogSearch); "
                        + "a missing entry usually means the HSP or GSD is not installed."
                    : "Best matches first, newest firmware first among equal matches. Use typeIdentifier (OrderNumber:…/V…) unchanged as "
                        + "deviceType for TiaDevice(create); a lowercase x in an order number (e.g. 6AV2 128-3GB06-0AXx) is part of the "
                        + "catalog entry, not a placeholder."
                        + (rows.Count > items.Count ? " " + (rows.Count - items.Count) + " more: raise maxResults or refine the query." : string.Empty),
                notes = string.Join(" ", notes)
            };
        }

        /// <summary>
        /// Lists catalog entries via <c>TiaPortal.HardwareCatalog.Find(filter)</c>, or with <paramref name="compatibleWith"/>
        /// via <c>Find(filter, typeIdentifier)</c> (entries pluggable into that type).
        /// </summary>
        public static object SearchHardwareCatalog(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string query,
            string compatibleWith,
            int? maxResults,
            int? maxNodes,
            bool refresh = false)
        {
            if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(compatibleWith))
            {
                throw new ArgumentException("args.query (or q) is required.");
            }

            var catalog = GetPropertyValue(tiaPortalInstance, "HardwareCatalog");
            if (catalog == null)
            {
                return SearchHardwareCatalogLegacy(tiaPortalInstance, tiaPortalType, projectKey, query, maxResults, null, maxNodes);
            }

            var max = maxResults is > 0 and <= 200 ? maxResults.Value : 40;
            var maxEntries = maxNodes is > 0 and <= 200000 ? maxNodes.Value : CatalogFindDefaultMaxEntries;
            var compat = string.IsNullOrWhiteSpace(compatibleWith) ? null : HardwareTypeIdentifier.Normalize(compatibleWith);
            var notes = new List<string>();
            var rows = FindHardwareCatalogRows(catalog, (query ?? string.Empty).Trim(), compat, maxEntries, refresh, notes, out var truncated);
            var items = rows.Take(max).Select(r => BuildCatalogRowItem(r, true)).ToList();
            return new
            {
                count = items.Count,
                totalMatches = rows.Count,
                truncated = truncated || rows.Count > items.Count,
                compatibleWith = compat,
                items,
                notes = string.Join(" ", notes)
                    + (rows.Count > items.Count ? " Raise maxResults or refine the query to see more." : string.Empty)
            };
        }

        private const int CatalogFindDefaultMaxEntries = 2000;

        /// <summary>
        /// Calls <c>HardwareCatalog.Find</c> with each filter variant until one returns entries; reads at most
        /// <paramref name="maxEntries"/> entries and ranks them.
        /// </summary>
        private static List<HardwareCatalogRow> FindHardwareCatalogRows(
            object catalog,
            string query,
            string compatibleWith,
            int maxEntries,
            bool refresh,
            List<string> notes,
            out bool truncated)
        {
            var version = TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel;
            var key = HardwareCatalogCache.Key(query, compatibleWith, maxEntries);
            if (!refresh)
            {
                var cached = HardwareCatalogCache.TryGet(version, key, DateTime.UtcNow, out var readProblem);
                if (readProblem != null)
                {
                    notes.Add(readProblem + ".");
                }

                if (cached != null)
                {
                    truncated = cached.Truncated;
                    notes.Add("From the " + version + " catalog cache (HardwareCatalog.Find(\"" + cached.Filter + "\"), saved "
                        + cached.SavedUtc.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                        + " UTC); pass refresh true after installing an HSP or GSD.");
                    return HardwareCatalogQuery.Rank(cached.Rows, query);
                }
            }

            var rows = FindHardwareCatalogRowsUncached(catalog, query, compatibleWith, maxEntries, notes, out truncated, out var usedFilter);
            if (rows.Count > 0)
            {
                var writeProblem = HardwareCatalogCache.Put(
                    version,
                    key,
                    new HardwareCatalogCache.Entry { SavedUtc = DateTime.UtcNow, Filter = usedFilter, Truncated = truncated, Rows = rows },
                    DateTime.UtcNow);
                if (writeProblem != null)
                {
                    notes.Add(writeProblem + ".");
                }
            }

            return rows;
        }

        private static List<HardwareCatalogRow> FindHardwareCatalogRowsUncached(
            object catalog,
            string query,
            string compatibleWith,
            int maxEntries,
            List<string> notes,
            out bool truncated,
            out string usedFilter)
        {
            truncated = false;
            usedFilter = null;
            var variants = HardwareCatalogQuery.BuildFilterVariants(query);
            if (variants.Count == 0)
            {
                variants = new[] { string.Empty };
            }

            foreach (var filter in variants)
            {
                object found;
                string err;
                var ok = compatibleWith == null
                    ? TiaOpennessProjectOperations.TryInvokeAnyCatching(catalog, "Find", out found, out err, filter)
                    : TiaOpennessProjectOperations.TryInvokeAnyCatching(catalog, "Find", out found, out err, filter, compatibleWith);
                var call = "HardwareCatalog.Find(\"" + filter + "\"" + (compatibleWith == null ? string.Empty : ", \"" + compatibleWith + "\"") + ")";
                if (!ok)
                {
                    notes.Add(call + " failed: " + err + ".");
                    continue;
                }

                var rows = new List<HardwareCatalogRow>();
                if (found is IEnumerable entries)
                {
                    foreach (var entry in AsEnumerable(entries))
                    {
                        if (rows.Count >= maxEntries)
                        {
                            truncated = true;
                            break;
                        }

                        rows.Add(new HardwareCatalogRow
                        {
                            TypeIdentifier = TiaOpennessProjectOperations.GetStringProperty(entry, "TypeIdentifier"),
                            TypeName = TiaOpennessProjectOperations.GetStringProperty(entry, "TypeName"),
                            ArticleNumber = TiaOpennessProjectOperations.GetStringProperty(entry, "ArticleNumber"),
                            Version = TiaOpennessProjectOperations.GetStringProperty(entry, "Version"),
                            CatalogPath = TiaOpennessProjectOperations.GetStringProperty(entry, "CatalogPath"),
                            Description = TiaOpennessProjectOperations.GetStringProperty(entry, "Description")
                        });
                    }
                }

                notes.Add(call + " returned " + rows.Count + (truncated ? "+ (read limit reached)" : string.Empty) + " entries.");
                if (rows.Count > 0)
                {
                    usedFilter = filter;
                    return HardwareCatalogQuery.Rank(rows, query);
                }
            }

            return new List<HardwareCatalogRow>();
        }

        private static object BuildCatalogRowItem(HardwareCatalogRow r, bool withDescription)
        {
            var description = withDescription ? (r.Description ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim() : null;
            if (description != null && description.Length > CatalogDescriptionMaxChars)
            {
                description = description.Substring(0, CatalogDescriptionMaxChars) + "…";
            }

            return new
            {
                typeIdentifier = r.TypeIdentifier,
                name = r.TypeName,
                orderNumber = r.ArticleNumber,
                firmwareVersion = r.Version,
                catalogPath = r.CatalogPath,
                description = string.IsNullOrEmpty(description) ? null : description,
                isCompleteForCreate = IsOrderNumberTypeIdCompleteForCreate(r.TypeIdentifier)
            };
        }

        private static object SearchHardwareTypesLegacy(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string query)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var q0 = query.Trim();
            var items = new List<object>();
            var compactOrder = q0;
            if (compactOrder.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                compactOrder = compactOrder.Substring("OrderNumber:".Length);
            }

            var slash = compactOrder.IndexOf('/');
            if (slash > 0)
            {
                compactOrder = compactOrder.Substring(0, slash);
            }

            compactOrder = compactOrder.Replace(" ", string.Empty).Replace("\t", string.Empty);

            if (!string.IsNullOrEmpty(compactOrder))
            {
                var t = FindDeviceType(
                    project,
                    tiaPortalInstance,
                    "OrderNumber",
                    compactOrder,
                    out var h1);
                if (t != null)
                {
                    items.Add(BuildHardwareSearchResultItem(t, h1));
                }
            }

            if (items.Count == 0)
            {
                var t2 = FindDeviceTypeInCatalogs(
                    project,
                    tiaPortalInstance,
                    q0,
                    out var h2);
                if (t2 != null)
                {
                    items.Add(BuildHardwareSearchResultItem(t2, h2));
                }
            }

            return new
            {
                count = items.Count,
                items,
                searchHint = items.Count == 0
                    ? "No matching device type. Use a full TIA type identifier from the hardware catalog (e.g. OrderNumber:6ES7515-2AM01-0AB0/V2.8) or tia.project.device.create with a known type."
                    : "At most one catalog hit is returned. Check isCompleteForCreate: if false, do not use typeIdentifier alone for create — add firmware or copy the full OrderNumber:…/V… string from TIA."
            };
        }

        /// <summary>
        /// Fallback without <c>TiaPortal.HardwareCatalog</c>: multiple <c>Find</c> strategies + best-effort graph walk.
        /// </summary>
        private static object SearchHardwareCatalogLegacy(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string query,
            int? maxResults,
            int? maxDepth,
            int? maxNodes)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var q0 = query.Trim();
            var max = maxResults is > 0 and < 200 ? maxResults.Value : 40;
            var depth = maxDepth is > 0 and <= 32 ? maxDepth.Value : 6;
            var nodes = maxNodes is > 0 and <= 200000 ? maxNodes.Value : 8000;
            var seen = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var walkNotes = new List<string>();
            var compactMlfb = q0;
            if (compactMlfb.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                compactMlfb = compactMlfb.Substring("OrderNumber:".Length);
            }

            var sli = compactMlfb.IndexOf('/');
            if (sli > 0)
            {
                compactMlfb = compactMlfb.Substring(0, sli);
            }

            compactMlfb = compactMlfb.Replace(" ", string.Empty).Replace("\t", string.Empty);

            foreach (var host in new[] { new { o = project, label = "Project" }, new { o = tiaPortalInstance, label = "TiaPortal" } })
            {
                if (host.o == null)
                {
                    continue;
                }

                var cat = GetDeviceTypeCatalogRoot(host.o, out var sourceName);
                if (cat == null)
                {
                    continue;
                }

                var prefix = host.label + "." + sourceName;
                AddFindCandidates(cat, sourceName, prefix, q0, seen);
                if (!string.IsNullOrEmpty(compactMlfb) && !string.Equals(compactMlfb, q0, StringComparison.Ordinal))
                {
                    AddFindCandidates(cat, sourceName, prefix, compactMlfb, seen);
                }
            }

            if (seen.Count < max)
            {
                BestEffortEnumerateCatalog(
                    project,
                    tiaPortalInstance,
                    q0,
                    seen,
                    max,
                    walkNotes,
                    depth,
                    nodes);
            }

            var items = new List<object>();
            foreach (var kv in seen)
            {
                if (items.Count >= max)
                {
                    break;
                }

                var c = (CatalogCandidate)kv.Value;
                items.Add(BuildHardwareCatalogResultItem(c));
            }

            return new
            {
                count = items.Count,
                items,
                maxResults = max,
                maxDepthUsed = depth,
                maxNodesBudget = nodes,
                notes = "If count is 0, the bounded graph walk may not have reached your article — it does not mean the device is missing from the installed HSP. Prefer TiaDevice(typeSearch) with a full MLFB, or paste OrderNumber:…/V… from the TIA catalog. "
                        + "If several matches fit, ask the user which to create. "
                        + (walkNotes.Count > 0 ? string.Join(" ", walkNotes) : string.Empty)
            };
        }

        private sealed class CatalogCandidate
        {
            public string TypeIdentifier;
            public string Name;
            public string OrderNumber;
            public string HowFound;
        }

        private static void AddCatalogHit(
            Dictionary<string, object> seen,
            object deviceType,
            string how)
        {
            if (deviceType == null)
            {
                return;
            }

            var tid = TiaOpennessProjectOperations.GetStringProperty(deviceType, "TypeIdentifier");
            if (string.IsNullOrEmpty(tid))
            {
                tid = TiaOpennessProjectOperations.GetStringProperty(deviceType, "Name");
            }

            if (string.IsNullOrEmpty(tid))
            {
                return;
            }

            if (seen.ContainsKey(tid))
            {
                return;
            }

            seen.Add(
                tid,
                new CatalogCandidate
                {
                    TypeIdentifier = TiaOpennessProjectOperations.GetStringProperty(deviceType, "TypeIdentifier") ?? tid,
                    Name = TiaOpennessProjectOperations.GetStringProperty(deviceType, "Name") ?? TiaOpennessProjectOperations.GetStringProperty(deviceType, "Identifier"),
                    OrderNumber = TiaOpennessProjectOperations.GetStringProperty(deviceType, "OrderNumber"),
                    HowFound = how
                });
        }

        private static void AddFindCandidates(
            object catalog,
            string sourceName,
            string resultPrefix,
            string probe,
            Dictionary<string, object> seen)
        {
            if (string.IsNullOrEmpty(probe))
            {
                return;
            }

            var t0 = TryInvokeDeviceTypeFindSingleString(catalog, sourceName, probe, out _);
            if (t0 != null)
            {
                AddCatalogHit(seen, t0, resultPrefix + " Find(\"" + probe + "\")");
            }

            foreach (var pair in new (string, string)[]
                     {
                         ("OrderNumber", probe),
                         ("SIMATIC", probe),
                         ("WinCC", probe),
                         ("Hmi", probe),
                         ("HMI", probe),
                         ("Mlfb", probe),
                         ("MlfB", probe),
                         (string.Empty, probe)
                     })
            {
                if (string.IsNullOrEmpty(pair.Item2))
                {
                    continue;
                }

                var t2 = default(object);
                try
                {
                    t2 = TryInvokeDeviceTypeFind(
                        catalog,
                        sourceName,
                        pair.Item1,
                        pair.Item2,
                        out _);
                }
                catch
                {
                    t2 = null;
                }

                if (t2 == null)
                {
                    continue;
                }

                AddCatalogHit(
                    seen,
                    t2,
                    resultPrefix + " Find(\"" + pair.Item1 + "\",\"" + pair.Item2 + "\")");
            }
        }

        private static void BestEffortEnumerateCatalog(
            object project,
            object tiaPortalInstance,
            string query,
            Dictionary<string, object> seen,
            int max,
            List<string> notes,
            int maxDepth,
            int maxNodes)
        {
            if (string.IsNullOrEmpty(query) || seen.Count >= max)
            {
                return;
            }

            var qLower = query.ToLowerInvariant();
            var visitCount = 0;
            foreach (var host in new[] { new { o = project, label = "Project" }, new { o = tiaPortalInstance, label = "TiaPortal" } })
            {
                if (host.o == null)
                {
                    continue;
                }

                var cat = GetDeviceTypeCatalogRoot(host.o, out var sourceName);
                if (cat == null)
                {
                    continue;
                }

                var scanCount = new[] { 0 };
                foreach (var o in WalkCatalogObjectGraph(cat, scanCount, maxDepth, maxNodes))
                {
                    if (seen.Count >= max)
                    {
                        break;
                    }

                    if (!NodeMatchesCatalogQuery(o, qLower))
                    {
                        continue;
                    }

                    var keyId = TiaOpennessProjectOperations.GetStringProperty(o, "TypeIdentifier");
                    if (string.IsNullOrEmpty(keyId))
                    {
                        keyId = TiaOpennessProjectOperations.GetStringProperty(o, "OrderNumber");
                    }

                    if (string.IsNullOrEmpty(keyId))
                    {
                        keyId = TiaOpennessProjectOperations.GetStringProperty(o, "Name")
                            ?? TiaOpennessProjectOperations.GetStringProperty(o, "Identifier");
                    }

                    if (string.IsNullOrEmpty(keyId) || seen.ContainsKey(keyId))
                    {
                        continue;
                    }

                    AddCatalogHit(seen, o, host.label + "." + sourceName + " enumerate");
                }

                visitCount += scanCount[0];
            }

            if (visitCount > 0)
            {
                notes.Add("Walk visited " + visitCount + " catalog object(s) (rough). Matches: typeIdentifier, orderNumber, or name contains the query (case-insensitive).");
            }
        }

        private static bool NodeMatchesCatalogQuery(object o, string qLower)
        {
            if (string.IsNullOrEmpty(qLower))
            {
                return true;
            }

            var tid = TiaOpennessProjectOperations.GetStringProperty(o, "TypeIdentifier");
            if (!string.IsNullOrEmpty(tid) && StringFieldMentionsQuery(tid, qLower))
            {
                return true;
            }

            var order = TiaOpennessProjectOperations.GetStringProperty(o, "OrderNumber");
            if (!string.IsNullOrEmpty(order) && StringFieldMentionsQuery(order, qLower))
            {
                return true;
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(o, "Name")
                ?? TiaOpennessProjectOperations.GetStringProperty(o, "Identifier");
            if (!string.IsNullOrEmpty(name) && StringFieldMentionsQuery(name, qLower))
            {
                return true;
            }

            return false;
        }

        private static bool StringFieldMentionsQuery(string field, string qLower)
        {
            if (string.IsNullOrEmpty(field) || string.IsNullOrEmpty(qLower))
            {
                return false;
            }

            var t = field.ToLowerInvariant();
            if (t.IndexOf(qLower, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            var compactQ = qLower.Replace(" ", string.Empty).Replace("\t", string.Empty);
            var compactT = t.Replace(" ", string.Empty).Replace("\t", string.Empty);
            return compactQ.Length >= 2 && compactT.IndexOf(compactQ, StringComparison.Ordinal) >= 0;
        }

        private static IEnumerable WalkCatalogObjectGraph(object root, int[] visitCounter, int maxDepth, int maxNodes)
        {
            if (root == null || maxDepth < 0 || visitCounter == null)
            {
                yield break;
            }

            var queue = new Queue<(object node, int d)>();
            var visited = new HashSet<object>();
            queue.Enqueue((root, 0));
            while (queue.Count > 0)
            {
                if (visitCounter[0] >= maxNodes)
                {
                    yield break;
                }

                var (node, d) = queue.Dequeue();
                if (node == null)
                {
                    continue;
                }

                if (!visited.Add(node))
                {
                    continue;
                }

                visitCounter[0]++;
                if (d <= maxDepth && LooksPlausibleDeviceTypeNode(node))
                {
                    yield return node;
                }

                if (d >= maxDepth)
                {
                    continue;
                }

                if (node is IEnumerable enu && !(node is string))
                {
                    try
                    {
                        foreach (var x in TiaMcpAsEnumerableLocal(enu))
                        {
                            if (x != null)
                            {
                                queue.Enqueue((x, d + 1));
                            }
                        }
                    }
                    catch
                    {
                        // ignored
                    }
                }

                try
                {
                    foreach (var p in node.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                    {
                        if (p.GetIndexParameters().Length > 0)
                        {
                            continue;
                        }

                        if (p.Name == "Item" || p.Name == "Length" || p.Name == "Count")
                        {
                            continue;
                        }

                        object v;
                        try
                        {
                            v = p.GetValue(node, null);
                        }
                        catch
                        {
                            continue;
                        }

                        if (v == null || v is string)
                        {
                            continue;
                        }

                        if (v is IEnumerable e2 && !(v is string))
                        {
                            try
                            {
                                foreach (var x in TiaMcpAsEnumerableLocal(e2))
                                {
                                    if (x != null)
                                    {
                                        queue.Enqueue((x, d + 1));
                                    }
                                }
                            }
                            catch
                            {
                                // ignored
                            }
                        }
                    }
                }
                catch
                {
                    // ignored
                }
            }
        }

        private static System.Collections.IEnumerable TiaMcpAsEnumerableLocal(System.Collections.IEnumerable e)
        {
            var x = e.GetEnumerator();
            while (x.MoveNext())
            {
                yield return x.Current;
            }
        }

        private static bool LooksPlausibleDeviceTypeNode(object o)
        {
            if (o == null)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(TiaOpennessProjectOperations.GetStringProperty(o, "TypeIdentifier")))
            {
                return true;
            }

            return !string.IsNullOrEmpty(TiaOpennessProjectOperations.GetStringProperty(o, "OrderNumber"));
        }

        /// <summary>
        /// Resolves a creatable type identifier for TiaDevice(create): V21 <c>TiaPortal.HardwareCatalog.Find(filter)</c>
        /// returns <c>IList&lt;CatalogEntry&gt;</c>, so the entries are read and ranked like TiaDevice(typeSearch) and one
        /// <c>TypeIdentifier</c> string is chosen (see <see cref="HardwareCatalogQuery.SelectCreatableTypeIdentifier"/>).
        /// Null with a hint when the catalog has no fitting or no unambiguous entry.
        /// </summary>
        private static string ResolveCatalogTypeIdentifier(
            object tiaPortalInstance,
            string query,
            string preferred,
            string exclude,
            out string hint)
        {
            var catalog = GetPropertyValue(tiaPortalInstance, "HardwareCatalog");
            if (catalog == null)
            {
                hint = "TiaPortal.HardwareCatalog is not available.";
                return null;
            }

            var notes = new List<string>();
            var rows = FindHardwareCatalogRows(catalog, (query ?? string.Empty).Trim(), null, CatalogFindDefaultMaxEntries, false, notes, out _);
            var picked = HardwareCatalogQuery.SelectCreatableTypeIdentifier(rows, query, preferred, exclude);
            hint = string.Join(" ", notes)
                + (picked != null
                    ? " Picked " + picked + "."
                    : rows.Count == 0
                        ? " No catalog entry."
                        : " No unambiguous creatable entry among " + rows.Count + " (e.g. "
                          + string.Join(", ", rows.Take(3).Select(r => r.TypeIdentifier)) + ").");
            return picked;
        }

        /// <summary>Tries <c>Find(string)</c> and two-arg <c>Find</c> for Openness <c>TypeIdentifier</c> values (e.g. <c>System:Device.S71500</c>).</summary>
        private static object FindDeviceTypeInCatalogs(
            object project,
            object tiaPortalInstance,
            string typeIdentifier,
            out string hint)
        {
            hint = string.Empty;
            if (string.IsNullOrWhiteSpace(typeIdentifier))
            {
                return null;
            }

            foreach (var host in new[] { new { o = project, label = "Project" }, new { o = tiaPortalInstance, label = "TiaPortal" } })
            {
                if (host.o == null)
                {
                    continue;
                }

                var cat = GetDeviceTypeCatalogRoot(host.o, out var sourceName);
                if (cat == null)
                {
                    continue;
                }

                var t = TryInvokeDeviceTypeFindSingleString(cat, sourceName, typeIdentifier, out var h0);
                if (t != null)
                {
                    hint = host.label + "." + h0;
                    return t;
                }

                foreach (var pair in new (string, string)[]
                         {
                             (string.Empty, typeIdentifier),
                             ("SIMATIC", typeIdentifier),
                             ("TypeIdentifier", typeIdentifier)
                         })
                {
                    t = TryInvokeDeviceTypeFind(cat, sourceName, pair.Item1, pair.Item2, out h0);
                    if (t != null)
                    {
                        hint = host.label + "." + h0;
                        return t;
                    }
                }

                hint = host.label + ": " + h0;
            }

            if (string.IsNullOrEmpty(hint))
            {
                hint = "No catalog to resolve TypeIdentifier.";
            }

            return null;
        }

        private static object TryInvokeDeviceTypeFindSingleString(object deviceTypes, string sourceName, string typeIdentifier, out string hint)
        {
            hint = string.Empty;
            var find1 = deviceTypes
                .GetType()
                .GetMethod("Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            if (find1 == null)
            {
                hint = "no Find(string) on " + sourceName;
                return null;
            }

            try
            {
                var r = find1.Invoke(deviceTypes, new object[] { typeIdentifier });
                hint = sourceName + ".Find(\"" + typeIdentifier + "\")";
                return r;
            }
            catch (TargetInvocationException ex)
            {
                hint = sourceName + ".Find(string) threw: " + (ex.InnerException?.Message ?? ex.Message);
                return null;
            }
        }

        private static object FindDeviceType(
            object project,
            object tiaPortalInstance,
            string catalog,
            string typeId,
            out string hint)
        {
            hint = string.Empty;
            foreach (var host in new[] { new { o = project, label = "Project" }, new { o = tiaPortalInstance, label = "TiaPortal" } })
            {
                if (host.o == null)
                {
                    continue;
                }

                var deviceTypes = GetDeviceTypeCatalogRoot(host.o, out var sourceName);
                if (deviceTypes == null)
                {
                    continue;
                }

                var result = TryInvokeDeviceTypeFind(deviceTypes, sourceName, catalog, typeId, out var h);
                if (result != null)
                {
                    hint = host.label + "." + h;
                    return result;
                }

                hint = host.label + ": " + h;
            }

            if (string.IsNullOrEmpty(hint))
            {
                hint = "No device type catalog on Project or TiaPortal (named properties and Find(string,string) scan).";
            }

            return null;
        }

        private static object TryInvokeDeviceTypeFind(
            object deviceTypes,
            string sourceName,
            string catalog,
            string typeId,
            out string hint)
        {
            hint = string.Empty;
            var find = deviceTypes
                .GetType()
                .GetMethod("Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string), typeof(string) }, null);
            if (find == null)
            {
                hint = "no Find(string,string) on " + sourceName + " (" + deviceTypes.GetType().Name + ").";
                return null;
            }

            try
            {
                var result = find.Invoke(deviceTypes, new object[] { catalog, typeId });
                hint = sourceName + ".Find(\"" + catalog + "\",\"" + typeId + "\")";
                return result;
            }
            catch (TargetInvocationException ex)
            {
                hint = sourceName + ".Find threw: " + (ex.InnerException?.Message ?? ex.Message);
                return null;
            }
        }

        /// <summary>V21+ may expose the catalog under different property names; the catalog can sit on <c>TiaPortal</c> instead of <c>Project</c>.</summary>
        private static object GetDeviceTypeCatalogRoot(object host, out string sourceName)
        {
            sourceName = null;
            if (host == null)
            {
                return null;
            }

            foreach (var name in new[]
                     {
                         "DeviceTypes", "DeviceTypeCatalog", "Catalogs", "HardwareCatalog", "DeviceCatalog",
                         "DeviceItemTypeCatalog", "ProjectDeviceTypeCatalog", "DeviceTypeSystem"
                     })
            {
                var v = GetPropertyValue(host, name);
                if (v != null)
                {
                    sourceName = name;
                    return v;
                }
            }

            foreach (var p in host.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                object v;
                try
                {
                    v = p.GetValue(host, null);
                }
                catch
                {
                    continue;
                }

                if (v == null)
                {
                    continue;
                }

                var m = v.GetType().GetMethod("Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string), typeof(string) }, null);
                if (m != null)
                {
                    sourceName = p.Name;
                    return v;
                }
            }

            return null;
        }
    }
}
