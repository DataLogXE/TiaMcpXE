// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>One value entry of a WinCC Unified text list: the value and its text per culture (empty key = editing language).</summary>
    internal sealed class HmiTextListEntry
    {
        public long Value { get; set; }

        public List<KeyValuePair<string, string>> Texts { get; } = new List<KeyValuePair<string, string>>();
    }

    /// <summary>
    /// The .hmi.yml format of HmiTextListComposition.Import/Export (Openness V21 has no Create for text lists). Learned live:
    /// an entry needs Value (FromValue and ToValue equal to it); entries without Value or with a range are
    /// dropped by the import without an error; Text takes a string (editing language) or a map of culture to text; quoted
    /// YAML strings are accepted. Export writes text library references (MyTextLibrary.Text_n) instead of the texts.
    /// </summary>
    internal static class HmiTextListYaml
    {
        internal static string BuildTextList(string listName, IReadOnlyList<HmiTextListEntry> entries)
        {
            var sb = new StringBuilder();
            sb.Append("#Version: 2.0\r\n\r\n");
            sb.Append("TextListContainers:\r\n");
            sb.Append("  DeviceTextList:\r\n");
            sb.Append("    ResourceListType: TextList\r\n");
            sb.Append("    ResourceLists:\r\n");
            sb.Append("      ").Append(Key(listName)).Append(":\r\n");
            sb.Append("        Entries:\r\n");
            for (var i = 0; i < entries.Count; i++)
            {
                var value = entries[i].Value.ToString(CultureInfo.InvariantCulture);
                sb.Append("          Text_list_entry_").Append(i.ToString(CultureInfo.InvariantCulture)).Append(":\r\n");
                sb.Append("            Value: ").Append(value).Append("\r\n");
                sb.Append("            FromValue: ").Append(value).Append("\r\n");
                sb.Append("            ToValue: ").Append(value).Append("\r\n");
                var texts = entries[i].Texts;
                if (texts.Count == 1 && string.IsNullOrEmpty(texts[0].Key))
                {
                    sb.Append("            Text: ").Append(Quote(texts[0].Value)).Append("\r\n");
                    continue;
                }

                sb.Append("            Text:\r\n");
                foreach (var text in texts)
                {
                    sb.Append("              ").Append(Key(text.Key)).Append(": ").Append(Quote(text.Value)).Append("\r\n");
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Entry count per list name of a text or graphic list file (ResourceLists → list name → Entries → entry keys).
        /// A list without entries counts 0.
        /// </summary>
        internal static Dictionary<string, int> CountEntries(string yaml)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            int? listsIndent = null;
            int? listIndent = null;
            int? entriesIndent = null;
            int? entryIndent = null;
            string current = null;
            foreach (var raw in (yaml ?? string.Empty).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var trimmed = line.TrimStart(' ');
                if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var indent = line.Length - trimmed.Length;
                if (listsIndent.HasValue && indent <= listsIndent.Value)
                {
                    listsIndent = null;
                    listIndent = null;
                    current = null;
                }

                if (trimmed.StartsWith("ResourceLists:", StringComparison.Ordinal))
                {
                    listsIndent = indent;
                    listIndent = null;
                    continue;
                }

                if (!listsIndent.HasValue)
                {
                    continue;
                }

                if (listIndent == null || indent == listIndent)
                {
                    listIndent = indent;
                    current = Unquote(KeyOf(trimmed));
                    counts[current] = 0;
                    entriesIndent = null;
                    entryIndent = null;
                    continue;
                }

                if (entriesIndent == null && trimmed.StartsWith("Entries:", StringComparison.Ordinal))
                {
                    entriesIndent = indent;
                    continue;
                }

                if (entriesIndent.HasValue && indent > entriesIndent.Value && (entryIndent == null || indent == entryIndent))
                {
                    entryIndent = indent;
                    counts[current]++;
                }
            }

            return counts;
        }

        internal static string Quote(string text)
        {
            return "\"" + (text ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n")
                .Replace("\t", "\\t") + "\"";
        }

        /// <summary>A key as TIA writes it (plain) when it is a simple name, otherwise quoted.</summary>
        internal static string Key(string key)
        {
            var text = key ?? string.Empty;
            return text.Length > 0 && text.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')
                ? text
                : Quote(text);
        }

        private static string KeyOf(string trimmed)
        {
            var colon = trimmed.LastIndexOf(':');
            return colon < 0 ? trimmed : trimmed.Substring(0, colon).Trim();
        }

        private static string Unquote(string key)
        {
            return key.Length >= 2 && key[0] == '"' && key[key.Length - 1] == '"'
                ? key.Substring(1, key.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\")
                : key;
        }
    }
}
