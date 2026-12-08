// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Makes the MLC ids of a SIMATIC SD document pair unique. ExportAsDocuments can write one id for several texts (e.g.
    /// a copied network whose title was changed later): the .s7dcl references the id once per use and the .s7res lists
    /// it once per text, in the same order. Looked up by id, every use gets the same text, and ImportFromDocuments rejects
    /// the pair ("Mlc ids ... does not match the count"). The n-th use of a repeated id belongs to its n-th resource
    /// entry; every use after the first gets a new id (<c>id_2</c>, <c>id_3</c>, ...) in both files.
    /// </summary>
    internal static class SimaticSdMlcIds
    {
        private static readonly Regex IdLine = new Regex(@"^(\s*-\s*id:\s*)(""[^""]*""|'[^']*'|\S+)\s*$", RegexOptions.Compiled);
        private static readonly Regex QuotedValue = new Regex(@":=\s*""([^""]+)""", RegexOptions.Compiled);

        /// <summary>One repeated id and the ids its later uses got.</summary>
        internal sealed class Renaming
        {
            public string Id;
            public int Uses;
            public int Texts;
            public bool TextsDiffer;
            public List<string> NewIds = new List<string>();

            public override string ToString()
            {
                return Id + " (" + Uses + " uses, " + Texts + (TextsDiffer ? " different texts" : " texts") + ") -> "
                    + string.Join(", ", NewIds);
            }
        }

        /// <summary>
        /// Rewrites <paramref name="source"/> and <paramref name="resources"/> so every MLC id is used once. Returns the
        /// renamed ids (empty when the documents were unique already); the texts themselves are unchanged.
        /// </summary>
        public static IReadOnlyList<Renaming> MakeUnique(ref string source, ref string resources)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(resources))
            {
                return Array.Empty<Renaming>();
            }

            var newLine = resources.Contains("\r\n") ? "\r\n" : "\n";
            var lines = resources.Replace("\r\n", "\n").Split('\n').ToList();
            var entries = ReadEntries(lines);
            var entriesById = entries.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var uses = QuotedValue.Matches(source).Cast<Match>().Where(m => entriesById.ContainsKey(m.Groups[1].Value)).ToList();
            var usesById = uses.GroupBy(m => m.Groups[1].Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var taken = new HashSet<string>(entriesById.Keys, StringComparer.Ordinal);
            var renamings = new List<Renaming>();
            var sourceReplacements = new Dictionary<int, string>();
            var copies = new List<KeyValuePair<Entry, string>>();
            foreach (var pair in usesById)
            {
                var id = pair.Key;
                var idUses = pair.Value;
                var idEntries = entriesById[id];
                if (idUses.Count <= 1 && idEntries.Count <= 1)
                {
                    continue;
                }

                var renaming = new Renaming
                {
                    Id = id,
                    Uses = idUses.Count,
                    Texts = idEntries.Count,
                    TextsDiffer = idEntries.Select(e => e.Body(lines)).Distinct(StringComparer.Ordinal).Count() > 1
                };
                for (var k = 1; k < Math.Max(idUses.Count, idEntries.Count); k++)
                {
                    var newId = NextFreeId(id, taken);
                    renaming.NewIds.Add(newId);
                    if (k < idUses.Count)
                    {
                        sourceReplacements[idUses[k].Groups[1].Index] = newId;
                    }

                    if (k < idEntries.Count)
                    {
                        idEntries[k].NewId = newId;
                    }
                    else
                    {
                        // More uses than texts: TIA wants one text per use, so the last text is repeated under the new id.
                        copies.Add(new KeyValuePair<Entry, string>(idEntries[idEntries.Count - 1], newId));
                    }
                }

                renamings.Add(renaming);
            }

            if (renamings.Count == 0)
            {
                return renamings;
            }

            var sb = new StringBuilder(source);
            foreach (var replacement in sourceReplacements.OrderByDescending(r => r.Key))
            {
                var oldId = source.Substring(replacement.Key, source.IndexOf('"', replacement.Key) - replacement.Key);
                sb.Remove(replacement.Key, oldId.Length).Insert(replacement.Key, replacement.Value);
            }

            source = sb.ToString();
            foreach (var entry in entries.Where(e => e.NewId != null))
            {
                lines[entry.Line] = entry.Prefix + entry.NewId;
            }

            foreach (var copy in copies.OrderByDescending(c => c.Key.End))
            {
                var block = lines.GetRange(copy.Key.Line, copy.Key.End - copy.Key.Line);
                block[0] = copy.Key.Prefix + copy.Value;
                lines.InsertRange(copy.Key.End, block);
            }

            resources = string.Join(newLine, lines);
            return renamings;
        }

        /// <summary>Notice text for renamings, or null; names the ids whose texts differed (lookups by id were wrong before).</summary>
        public static string Describe(IReadOnlyList<Renaming> renamings, string objectName)
        {
            if (renamings == null || renamings.Count == 0)
            {
                return null;
            }

            var differing = renamings.Where(r => r.TextsDiffer).ToList();
            return "SIMATIC SD of '" + objectName + "' used " + renamings.Count + " MLC id(s) more than once"
                + (differing.Count > 0 ? " (" + differing.Count + " with different texts)" : string.Empty)
                + "; each use got its own id so texts resolve per use and the document can be imported again: "
                + string.Join("; ", renamings) + ".";
        }

        private sealed class Entry
        {
            public string Id;
            public string Prefix;
            public int Line;
            public int End;
            public string NewId;

            public string Body(List<string> lines)
            {
                return string.Join("\n", lines.Skip(Line + 1).Take(End - Line - 1));
            }
        }

        private static List<Entry> ReadEntries(List<string> lines)
        {
            var entries = new List<Entry>();
            var inTexts = false;
            Entry current = null;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i].TrimStart('﻿');
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                if (!char.IsWhiteSpace(line[0]))
                {
                    if (current != null)
                    {
                        current.End = i;
                        current = null;
                    }

                    inTexts = line.TrimEnd() == "MultiLingualTexts:";
                    continue;
                }

                if (!inTexts)
                {
                    continue;
                }

                var match = IdLine.Match(lines[i]);
                if (!match.Success)
                {
                    continue;
                }

                if (current != null)
                {
                    current.End = i;
                }

                current = new Entry { Id = Unquote(match.Groups[2].Value), Prefix = match.Groups[1].Value, Line = i };
                entries.Add(current);
            }

            if (current != null)
            {
                current.End = lines.Count;
                while (current.End > current.Line + 1 && lines[current.End - 1].Trim().Length == 0)
                {
                    current.End--;
                }
            }

            return entries;
        }

        private static string NextFreeId(string id, HashSet<string> taken)
        {
            for (var n = 2; ; n++)
            {
                var candidate = id + "_" + n;
                if (taken.Add(candidate))
                {
                    return candidate;
                }
            }
        }

        private static string Unquote(string value)
        {
            return value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[value.Length - 1] == value[0]
                ? value.Substring(1, value.Length - 2)
                : value;
        }
    }
}
