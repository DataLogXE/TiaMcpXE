// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Read-only content access without client-side XML: <c>get</c> returns a compact model of one or many objects,
    /// <c>textSearch</c> searches the texts of many objects. Both export to a temporary SimaticML file, parse it
    /// (<see cref="SimaticMlDocumentReader"/>), and cache the model until the object changes; <c>export</c> fills the
    /// same cache.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private const int DefaultMaxHits = 500;
        private const int HitWindow = 120;

        public static object GetPlcObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            bool includeInstanceDbs,
            string detail,
            string culture,
            int? network,
            bool refresh)
        {
            var kind = KindByName(objectKind);
            var bulk = PlcObjectSelection.ParseList(names).Count > 0
                || (string.IsNullOrWhiteSpace(name) && (!string.IsNullOrWhiteSpace(groupPath) || !string.IsNullOrWhiteSpace(nameFilter)));
            if (!bulk && string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name (one object) or args.names / args.groupPath / args.nameFilter (several objects) "
                    + "is required for " + kind.BridgeMethodPrefix + ".get.");
            }

            var options = new SimaticMlProjection.Options
            {
                Detail = SimaticMlProjection.NormalizeDetail(detail),
                Culture = string.IsNullOrWhiteSpace(culture) ? null : culture.Trim(),
                Network = network
            };
            var phase = Stopwatch.StartNew();
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind.BridgeMethodPrefix + ".get", out var deviceName, out var projectName);
            var resolveMs = phase.ElapsedMilliseconds;
            phase.Restart();
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var onlineCheckMs = phase.ElapsedMilliseconds;
            phase.Restart();
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            if (bulk)
            {
                return GetPlcObjects(tiaPortalType, sw, startGroup, projectName, deviceName, kind, names, groupPath, nameFilter, recursive, includeInstanceDbs, options, refresh);
            }

            var item = FindItemRecursive(startGroup, name.Trim(), kind, out var foundGroupPath, NormalizeGroupPath(groupPath));
            if (item == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    kind.Kind + " not found: " + name.Trim() + ".",
                    "TiaPlcSoftware(list) shows the names.");
            }

            EnsureExportable(item, name.Trim(), kind);
            var findMs = phase.ElapsedMilliseconds;
            var source = LoadDocument(tiaPortalType, item, projectName, deviceName, kind, refresh);
            var result = SimaticMlProjection.Project(source.Document, options);
            result["kind"] = kind.Kind;
            result["device"] = deviceName;
            result["groupPath"] = foundGroupPath;
            phase.Restart();
            var contentHash = TryContentHash(sw, item, kind);
            result["source"] = new
            {
                cache = source.CacheHit ? "hit" : "miss",
                exportMs = source.ExportMs,
                parseMs = source.ParseMs,
                resolveMs,
                onlineCheckMs,
                findMs,
                hashMs = phase.ElapsedMilliseconds
            };
            result["contentHash"] = contentHash;
            MarkInterfaceOnly(result, item);
            AddInterfaceOnlyNotice(IsInterfaceOnly(item) ? 1 : 0);
            return result;
        }

        /// <summary>Bulk <c>get</c>: every selected object projected like a single get (names, or all below groupPath).</summary>
        private static object GetPlcObjects(
            Type tiaPortalType,
            object plcSoftware,
            object startGroup,
            string projectName,
            string deviceName,
            PlcObjectKindInfo kind,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            bool includeInstanceDbs,
            SimaticMlProjection.Options options,
            bool refresh)
        {
            var refs = SelectObjectRefs(CollectObjectRefs(startGroup, NormalizeGroupPath(groupPath), kind, recursive), names, nameFilter, out var missing);
            if (ReferenceEquals(kind, BlockKind) && !includeInstanceDbs && PlcObjectSelection.ParseList(names).Count == 0)
            {
                // Instance DBs repeat the FB interface; request them by name or with includeInstanceDbs.
                refs = refs.Where(r => r.ObjectType != "InstanceDB").ToList();
            }

            var objects = new List<object>();
            var skipped = missing.Select(n => (object)new { name = n, reason = McpErrorCodes.NotFound }).ToList();
            int cacheHits = 0, cacheMisses = 0, interfaceOnlyCount = 0;
            for (var i = 0; i < refs.Count; i++)
            {
                var r = refs[i];
                TiaMcpCallContext.ReportProgress(i, refs.Count, r.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    skipped.AddRange(refs.Skip(i).Select(x => (object)new { name = x.Name, reason = McpErrorCodes.Cancelled }));
                    break;
                }

                var skipReason = ExportSkipReason(r.Item);
                if (skipReason != null)
                {
                    skipped.Add(new { name = r.Name, reason = skipReason });
                    continue;
                }

                LoadedDocument source;
                try
                {
                    source = LoadDocument(tiaPortalType, r.Item, projectName, deviceName, kind, refresh);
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

                if (source.CacheHit)
                {
                    cacheHits++;
                }
                else
                {
                    cacheMisses++;
                }

                var projected = SimaticMlProjection.Project(source.Document, options);
                projected["groupPath"] = r.GroupPath;
                projected["contentHash"] = TryContentHash(plcSoftware, r.Item, kind);
                interfaceOnlyCount += MarkInterfaceOnly(projected, r.Item) ? 1 : 0;
                objects.Add(projected);
            }

            TiaMcpCallContext.ReportProgress(refs.Count, refs.Count, null);
            AddInterfaceOnlyNotice(interfaceOnlyCount);
            return new
            {
                kind = kind.Kind,
                device = deviceName,
                detail = options.Detail,
                count = objects.Count,
                cache = new { hits = cacheHits, misses = cacheMisses },
                skipped,
                objects
            };
        }

        public static object SearchPlcTexts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string pattern,
            bool ignoreCase,
            string culture,
            string scopes,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            bool includeInstanceDbs,
            int? maxHits)
        {
            var kind = KindByName(objectKind);
            var method = kind.BridgeMethodPrefix + ".text.search";
            var regex = BuildSearchRegex(pattern, ignoreCase);
            var scopeSet = ParseScopes(scopes);
            var hitLimit = maxHits.HasValue && maxHits.Value > 0 ? maxHits.Value : DefaultMaxHits;
            var cultureFilter = string.IsNullOrWhiteSpace(culture) ? null : culture.Trim();

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName, out var projectName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var refs = SelectObjectRefs(CollectObjectRefs(startGroup, NormalizeGroupPath(groupPath), kind, recursive), names, nameFilter, out var missing);
            if (ReferenceEquals(kind, BlockKind) && !includeInstanceDbs && PlcObjectSelection.ParseList(names).Count == 0)
            {
                // Instance DB texts are copies of the FB interface; searching them only duplicates hits.
                refs = refs.Where(r => r.ObjectType != "InstanceDB").ToList();
            }

            var results = new List<object>();
            var skipped = missing.Select(n => (object)new { name = n, reason = McpErrorCodes.NotFound }).ToList();
            int hitCount = 0, cacheHits = 0, cacheMisses = 0, scanned = 0, interfaceOnlyCount = 0;
            var truncated = false;
            for (var i = 0; i < refs.Count; i++)
            {
                var r = refs[i];
                TiaMcpCallContext.ReportProgress(i, refs.Count, r.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    skipped.AddRange(refs.Skip(i).Select(x => (object)new { name = x.Name, reason = McpErrorCodes.Cancelled }));
                    break;
                }

                var skipReason = ExportSkipReason(r.Item);
                if (skipReason != null)
                {
                    skipped.Add(new { name = r.Name, reason = skipReason });
                    continue;
                }

                LoadedDocument source;
                try
                {
                    source = LoadDocument(tiaPortalType, r.Item, projectName, deviceName, kind, refresh: false);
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
                var interfaceOnly = IsInterfaceOnly(r.Item);
                interfaceOnlyCount += interfaceOnly ? 1 : 0;
                if (source.CacheHit)
                {
                    cacheHits++;
                }
                else
                {
                    cacheMisses++;
                }

                var hits = new List<object>();
                foreach (var occurrence in SimaticMlTextIndex.Enumerate(source.Document))
                {
                    if (!scopeSet.Contains(occurrence.Scope)
                        || occurrence.Informative
                        || (cultureFilter != null && !string.IsNullOrEmpty(occurrence.Culture)
                            && !string.Equals(occurrence.Culture, cultureFilter, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    var match = MatchText(regex, occurrence.Text);
                    if (match == null)
                    {
                        continue;
                    }

                    if (hitCount >= hitLimit)
                    {
                        truncated = true;
                        break;
                    }

                    hitCount++;
                    hits.Add(Hit(occurrence, match));
                }

                if (hits.Count > 0)
                {
                    results.Add(new { @object = r.Name, objectType = r.ObjectType, groupPath = r.GroupPath, knowHowProtected = interfaceOnly, hits });
                }

                if (truncated)
                {
                    break;
                }
            }

            TiaMcpCallContext.ReportProgress(refs.Count, refs.Count, null);
            AddInterfaceOnlyNotice(interfaceOnlyCount);
            return new
            {
                kind = kind.Kind,
                device = deviceName,
                pattern,
                ignoreCase,
                scopes = scopeSet.ToArray(),
                scanned,
                matchedObjects = results.Count,
                hitCount,
                truncated,
                cache = new { hits = cacheHits, misses = cacheMisses },
                skipped,
                results
            };
        }

        /// <summary>Marks the projection of a know-how protected object (public interface only). Returns true when marked.</summary>
        private static bool MarkInterfaceOnly(Dictionary<string, object> projected, object item)
        {
            if (!IsInterfaceOnly(item))
            {
                return false;
            }

            projected["knowHowProtected"] = true;
            projected["interfaceOnly"] = true;
            return true;
        }

        private sealed class LoadedDocument
        {
            public SimaticMlDocument Document;
            public bool CacheHit;
            public long ExportMs;
            public long ParseMs;
        }

        /// <summary>Parsed SimaticML model of <paramref name="item"/> from the cache or a fresh temporary export.</summary>
        private static LoadedDocument LoadDocument(Type tiaPortalType, object item, string projectName, string deviceName, PlcObjectKindInfo kind, bool refresh)
        {
            var name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? string.Empty;
            var key = SimaticMlModelCache.Key(projectName, UnitCacheDevice(deviceName), kind.Kind, name);
            var stamp = ModificationStamp(item, kind);
            if (!refresh && stamp != null && SimaticMlModelCache.Shared.TryGet(key, stamp, out var cached))
            {
                return new LoadedDocument { Document = cached, CacheHit = true };
            }

            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "work");
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var watch = Stopwatch.StartNew();
                ExportItemToFile(item, file, ResolveExportOptionsValue(tiaPortalType, item, null));
                var exportMs = watch.ElapsedMilliseconds;
                watch.Restart();
                var document = SimaticMlDocumentReader.ReadFile(file);
                var parseMs = watch.ElapsedMilliseconds;
                if (stamp != null)
                {
                    SimaticMlModelCache.Shared.Put(key, stamp, document, new FileInfo(file).Length);
                }

                return new LoadedDocument { Document = document, ExportMs = exportMs, ParseMs = parseMs };
            }
            finally
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Left for the next cleanup of the work directory; never fails the read.
                }
            }
        }

        /// <summary>Exports larger than this are not parsed into the cache after an export (memory; they parse on demand).</summary>
        private const long MaxCachedExportBytes = 32L * 1024 * 1024;

        /// <summary>
        /// Puts a file just exported with default export options into the model cache, so a following get, textSearch,
        /// or codeSearch does not export the object again. Returns null when cached, otherwise the reason.
        /// </summary>
        private static string CacheExportedFile(object item, string file, string projectName, string deviceName, PlcObjectKindInfo kind)
        {
            var stamp = ModificationStamp(item, kind);
            if (stamp == null)
            {
                return "no modification stamp";
            }

            var length = new FileInfo(file).Length;
            if (length > MaxCachedExportBytes)
            {
                return "file larger than " + (MaxCachedExportBytes / (1024 * 1024)) + " MB";
            }

            try
            {
                var document = SimaticMlDocumentReader.ReadFile(file);
                var name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? string.Empty;
                SimaticMlModelCache.Shared.Put(SimaticMlModelCache.Key(projectName, UnitCacheDevice(deviceName), kind.Kind, name), stamp, document, length);
                return null;
            }
            catch (Exception ex) when (ex is System.Xml.XmlException || ex is InvalidDataException || ex is IOException)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Value that changes with every edit of the object: blocks ModifiedDate|CompileDate|IsConsistent, types
        /// ModifiedDate|InterfaceModifiedDate|IsConsistent, tag tables ModifiedTimeStamp. Null disables caching.
        /// </summary>
        private static string ModificationStamp(object item, PlcObjectKindInfo kind)
        {
            string[] properties;
            if (ReferenceEquals(kind, BlockKind))
            {
                properties = new[] { "ModifiedDate", "CompileDate", "IsConsistent" };
            }
            else if (ReferenceEquals(kind, TypeKind))
            {
                properties = new[] { "ModifiedDate", "InterfaceModifiedDate", "IsConsistent" };
            }
            else
            {
                properties = new[] { "ModifiedTimeStamp" };
            }

            var values = new List<string>();
            foreach (var property in properties)
            {
                var value = TryGetProperty(item, property);
                if (value == null)
                {
                    return null;
                }

                values.Add(value is DateTime dt ? dt.ToString("o") : value.ToString());
            }

            // Protecting or unprotecting changes what the export contains (interface only vs. complete object).
            var knowHowProtected = TryGetNullableBool(item, "IsKnowHowProtected");
            if (knowHowProtected.HasValue)
            {
                values.Add(knowHowProtected.Value ? "khp" : "open");
            }

            return string.Join("|", values);
        }

        private static PlcObjectKindInfo KindByName(string objectKind)
        {
            switch (objectKind)
            {
                case "block":
                    return BlockKind;
                case "tagTable":
                    return TagTableKind;
                case "type":
                    return TypeKind;
                case "watchTable":
                    return WatchTableKind;
                case "technologyObject":
                    return TechnologyObjectKind;
                default:
                    throw new ArgumentException("objectKind must be block, tagTable, type, watchTable, or technologyObject.");
            }
        }

        /// <summary>Objects named in <paramref name="names"/> (reporting missing ones) or filtered by <paramref name="nameFilter"/>.</summary>
        private static List<PlcObjectRef> SelectObjectRefs(List<PlcObjectRef> refs, string names, string nameFilter, out List<string> missing)
        {
            missing = new List<string>();
            var nameList = PlcObjectSelection.ParseList(names);
            if (nameList.Count > 0)
            {
                var byName = refs.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                var selected = new List<PlcObjectRef>();
                foreach (var requested in nameList)
                {
                    if (byName.TryGetValue(requested, out var found))
                    {
                        selected.Add(found);
                    }
                    else
                    {
                        missing.Add(requested);
                    }
                }

                return selected;
            }

            var filter = (nameFilter ?? string.Empty).Trim();
            if (filter == McpArgumentValidator.SelectAllNameFilter)
            {
                filter = string.Empty;
            }

            return refs.Where(r => filter.Length == 0 || r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        private static Regex BuildSearchRegex(string pattern, bool ignoreCase)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                throw new ArgumentException("args.pattern is required (regular expression, e.g. Recipe).");
            }

            try
            {
                return new Regex(
                    pattern,
                    RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None),
                    TimeSpan.FromSeconds(2));
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException("Invalid pattern: " + ex.Message);
            }
        }

        private static HashSet<string> ParseScopes(string scopes)
        {
            var requested = PlcObjectSelection.ParseList(scopes);
            if (requested.Count == 0)
            {
                return new HashSet<string>(SimaticMlTextIndex.DefaultScopes, StringComparer.Ordinal);
            }

            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scope in requested)
            {
                var known = SimaticMlTextIndex.AllScopes.FirstOrDefault(s => string.Equals(s, scope, StringComparison.OrdinalIgnoreCase));
                if (known == null)
                {
                    throw new ArgumentException("Unknown scope '" + scope + "'. Valid: " + string.Join(", ", SimaticMlTextIndex.AllScopes) + ".");
                }

                result.Add(known);
            }

            return result;
        }

        private static Match MatchText(Regex regex, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            try
            {
                var match = regex.Match(text);
                return match.Success ? match : null;
            }
            catch (RegexMatchTimeoutException)
            {
                throw new ArgumentException("Pattern evaluation timed out; simplify the regular expression.");
            }
        }

        private static object Hit(SimaticMlTextOccurrence occurrence, Match match)
        {
            var text = occurrence.Text;
            var shortened = text.Length > 2 * HitWindow + 60;
            if (shortened)
            {
                var start = Math.Max(0, match.Index - HitWindow);
                var end = Math.Min(text.Length, match.Index + match.Length + HitWindow);
                text = (start > 0 ? "…" : string.Empty) + text.Substring(start, end - start) + (end < occurrence.Text.Length ? "…" : string.Empty);
            }

            var hit = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["scope"] = occurrence.Scope,
                ["location"] = occurrence.Location
            };
            if (occurrence.Network.HasValue)
            {
                hit["network"] = occurrence.Network.Value;
            }

            if (!string.IsNullOrEmpty(occurrence.Member))
            {
                hit["member"] = occurrence.Member;
            }

            if (!string.IsNullOrEmpty(occurrence.Culture))
            {
                hit["culture"] = occurrence.Culture;
            }

            hit["text"] = text;
            if (shortened)
            {
                // Never use a shortened text as before for textEdit; read the full text with get.
                hit["textShortened"] = true;
            }

            hit["match"] = match.Value;
            return hit;
        }
    }
}
