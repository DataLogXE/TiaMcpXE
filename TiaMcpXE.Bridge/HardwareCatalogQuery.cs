// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One <c>Siemens.Engineering.HW.HardwareCatalog.CatalogEntry</c> read into plain strings.</summary>
    internal sealed class HardwareCatalogRow
    {
        public string TypeIdentifier { get; set; }

        public string TypeName { get; set; }

        public string ArticleNumber { get; set; }

        public string Version { get; set; }

        public string CatalogPath { get; set; }

        public string Description { get; set; }
    }

    /// <summary>
    /// Openness-free filter and ranking logic for <c>TiaPortal.HardwareCatalog.Find(filter)</c> /
    /// <c>Find(filter, typeIdentifier)</c> used by TiaDevice(typeSearch) and TiaDevice(catalogSearch).
    /// </summary>
    internal static class HardwareCatalogQuery
    {
        /// <summary>
        /// Filter strings to pass to <c>HardwareCatalog.Find</c>, most specific first: the query without an
        /// <c>OrderNumber:</c> prefix and <c>/V…</c> firmware segment, then the order number with and without the space
        /// after the product family (<c>6ES7 515-…</c> / <c>6ES7515-…</c>), because catalog article numbers carry the space.
        /// </summary>
        internal static IReadOnlyList<string> BuildFilterVariants(string query)
        {
            var list = new List<string>();
            void add(string s)
            {
                s = (s ?? string.Empty).Trim();
                if (s.Length > 0 && !list.Contains(s, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(s);
                }
            }

            var q = (query ?? string.Empty).Trim();
            foreach (var prefix in new[] { "OrderNumber:", "GSD:", "System:" })
            {
                if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    q = q.Substring(prefix.Length).Trim();
                    break;
                }
            }

            q = StripFirmwareSuffix(q);
            add(q);
            if (LooksLikeOrderNumber(q))
            {
                var compact = q.Replace(" ", string.Empty);
                add(compact);
                if (compact.Length > 4)
                {
                    add(compact.Substring(0, 4) + " " + compact.Substring(4));
                }
            }
            else
            {
                // Catalog names separate family and number ("CPU 1511"); "CPU1511" found nothing.
                add(System.Text.RegularExpressions.Regex.Replace(q, @"(?<=[A-Za-z])(?=\d)", " "));
            }

            return list;
        }

        /// <summary>
        /// Removes duplicate type identifiers and orders rows by relevance to <paramref name="query"/>: exact type
        /// identifier, exact article number, type name containing the query, article number containing it, the rest;
        /// the catalog order is kept within each group.
        /// </summary>
        internal static List<HardwareCatalogRow> Rank(IEnumerable<HardwareCatalogRow> rows, string query)
        {
            var q = (query ?? string.Empty).Trim();
            var bare = BuildFilterVariants(q).FirstOrDefault() ?? q;
            var compactBare = Compact(bare);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return (rows ?? Enumerable.Empty<HardwareCatalogRow>())
                .Where(r => r != null && !string.IsNullOrEmpty(r.TypeIdentifier) && seen.Add(r.TypeIdentifier))
                .Select((r, index) => new { r, index, score = Score(r, q, compactBare) })
                .OrderBy(x => x.score)
                .ThenByDescending(x => FirmwareOf(x.r))
                .ThenBy(x => x.index)
                .Select(x => x.r)
                .ToList();
        }

        /// <summary>
        /// Picks the type identifier to create from catalog rows ranked by <see cref="Rank"/> for <paramref name="query"/>:
        /// <paramref name="preferred"/> when it is one of the entries, otherwise the best complete entry (OrderNumber:…/V…,
        /// GSD:, System:) other than <paramref name="exclude"/>. That entry must match the query exactly (type identifier or
        /// article number), or all remaining complete entries must share one article number (newest firmware wins); null
        /// when nothing fits or the match is ambiguous.
        /// </summary>
        internal static string SelectCreatableTypeIdentifier(
            IReadOnlyList<HardwareCatalogRow> ranked,
            string query,
            string preferred,
            string exclude)
        {
            var candidates = (ranked ?? Array.Empty<HardwareCatalogRow>())
                .Where(r => r != null && TiaOpennessDeviceOperations.IsOrderNumberTypeIdCompleteForCreate(r.TypeIdentifier))
                .ToList();
            if (!string.IsNullOrWhiteSpace(preferred))
            {
                var hit = candidates.FirstOrDefault(r => SameTypeIdentifier(r.TypeIdentifier, preferred));
                if (hit != null)
                {
                    return hit.TypeIdentifier;
                }
            }

            candidates = candidates.Where(r => string.IsNullOrWhiteSpace(exclude) || !SameTypeIdentifier(r.TypeIdentifier, exclude)).ToList();
            if (candidates.Count == 0)
            {
                return null;
            }

            var q = (query ?? string.Empty).Trim();
            var compactBare = Compact(BuildFilterVariants(q).FirstOrDefault() ?? q);
            var best = candidates[0];
            if (Score(best, q, compactBare) <= 1)
            {
                return best.TypeIdentifier;
            }

            var articles = candidates
                .Select(r => Compact(r.ArticleNumber))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return articles.Count == 1 && articles[0].Length > 0 ? best.TypeIdentifier : null;
        }

        private static bool SameTypeIdentifier(string a, string b)
        {
            return string.Equals(Compact(a).Trim(), Compact(b).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Firmware of a catalog row (Version, else the /V segment of the type identifier); newest first among equal matches.</summary>
        internal static Version FirmwareOf(HardwareCatalogRow r)
        {
            var raw = r?.Version;
            if (string.IsNullOrWhiteSpace(raw) && r?.TypeIdentifier != null)
            {
                var slash = r.TypeIdentifier.LastIndexOf('/');
                raw = slash >= 0 ? r.TypeIdentifier.Substring(slash + 1) : null;
            }

            raw = (raw ?? string.Empty).Trim().TrimStart('V', 'v');
            return Version.TryParse(raw.Contains(".") ? raw : raw + ".0", out var version) ? version : new Version(0, 0);
        }

        private static int Score(HardwareCatalogRow r, string query, string compactBare)
        {
            if (string.Equals(r.TypeIdentifier, query, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Compact(r.TypeIdentifier), Compact(query), StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var article = Compact(r.ArticleNumber);
            if (compactBare.Length > 0 && string.Equals(article, compactBare, StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            if (compactBare.Length > 0 && Compact(r.TypeName).IndexOf(compactBare, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 2;
            }

            if (compactBare.Length > 0 && article.IndexOf(compactBare, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 3;
            }

            return 4;
        }

        private static string StripFirmwareSuffix(string q)
        {
            return HardwareTypeIdentifier.StripVersionSegment(q);
        }

        private static bool LooksLikeOrderNumber(string q)
        {
            return q.Length >= 5 && char.IsDigit(q[0]) && char.IsLetter(q[1]) && q.Any(char.IsDigit) && q.IndexOf(' ') <= 4;
        }

        private static string Compact(string s)
        {
            return (s ?? string.Empty).Replace(" ", string.Empty).Replace("\t", string.Empty);
        }
    }
}
