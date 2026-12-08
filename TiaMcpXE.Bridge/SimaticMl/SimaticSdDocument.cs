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
    /// SIMATIC SD block document (.s7dcl, from PlcBlock.ExportAsDocuments): block header and interface, then networks of
    /// the form <c>{ S7_Language := "LAD"; S7_NetworkTitle := "MLC_x" } NETWORK ... END_NETWORK</c>, then the block end.
    /// LAD and FBD networks are text (RUNG wire#powerrail, Contact(#a), Coil(#q), boxes with := and =&gt; pins), SCL
    /// networks contain the SCL code. Splits a document into networks and renders it back without touching other text.
    /// </summary>
    internal sealed class SimaticSdDocument
    {
        private static readonly Regex PragmaPair = new Regex(@"(?<key>S7_\w+)\s*:=\s*""(?<value>(?:[^""]|"""")*)""", RegexOptions.Compiled);
        private static readonly Regex BlockHeader = new Regex(
            @"^\s*(?<kind>FUNCTION_BLOCK|FUNCTION|ORGANIZATION_BLOCK|DATA_BLOCK|TYPE)\s+(?:""(?<name>(?:[^""]|"""")+)""|(?<name>[A-Za-z_]\w*)(?=\s|:|$))",
            RegexOptions.Compiled | RegexOptions.Multiline);

        public List<string> Header = new List<string>();
        public List<SimaticSdNetwork> Networks = new List<SimaticSdNetwork>();
        public List<string> Footer = new List<string>();
        public string NewLine = "\r\n";

        /// <summary>Block kind keyword and name from the first declaration line, e.g. FUNCTION and "FC_x"; null when absent.</summary>
        public static bool TryReadName(string source, out string kind, out string name)
        {
            var match = BlockHeader.Match(source ?? string.Empty);
            kind = match.Success ? match.Groups["kind"].Value : null;
            name = match.Success ? match.Groups["name"].Value.Replace("\"\"", "\"") : null;
            return match.Success;
        }

        public static SimaticSdDocument Parse(string text)
        {
            var doc = new SimaticSdDocument();
            var source = (text ?? string.Empty).TrimStart('﻿');
            doc.NewLine = source.Contains("\r\n") ? "\r\n" : "\n";
            var lines = source.Replace("\r\n", "\n").Split('\n').ToList();
            var networkStarts = new List<int>();
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].Trim() == "NETWORK")
                {
                    networkStarts.Add(i);
                }
            }

            if (networkStarts.Count == 0)
            {
                var end = LastBlockEnd(lines);
                doc.Header.AddRange(lines.Take(end));
                doc.Footer.AddRange(lines.Skip(end));
                return doc;
            }

            var cursor = 0;
            foreach (var start in networkStarts)
            {
                var pragmaStart = PragmaStart(lines, start, cursor);
                var finish = start + 1;
                while (finish < lines.Count && lines[finish].Trim() != "END_NETWORK")
                {
                    finish++;
                }

                if (finish >= lines.Count)
                {
                    throw new FormatException("NETWORK in line " + (start + 1) + " has no END_NETWORK.");
                }

                if (doc.Networks.Count == 0)
                {
                    doc.Header.AddRange(lines.Take(pragmaStart));
                }

                var network = new SimaticSdNetwork();
                var pragmaText = string.Join("\n", lines.Skip(pragmaStart).Take(start - pragmaStart));
                foreach (Match m in PragmaPair.Matches(pragmaText))
                {
                    network.Pragmas[m.Groups["key"].Value] = m.Groups["value"].Value.Replace("\"\"", "\"");
                }

                network.Body.AddRange(Dedent(lines.Skip(start + 1).Take(finish - start - 1).ToList()));
                doc.Networks.Add(network);
                cursor = finish + 1;
            }

            doc.Footer.AddRange(lines.Skip(cursor));
            return doc;
        }

        public string Render()
        {
            var sb = new StringBuilder();
            foreach (var line in Header)
            {
                sb.Append(line).Append(NewLine);
            }

            foreach (var network in Networks)
            {
                network.RenderTo(sb, NewLine);
            }

            for (var i = 0; i < Footer.Count; i++)
            {
                sb.Append(Footer[i]);
                if (i < Footer.Count - 1)
                {
                    sb.Append(NewLine);
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Value of a block attribute (e.g. S7_BlockTitle) from the attribute pragma before the declaration line; null when
        /// the source has no such attribute.
        /// </summary>
        public static string GetBlockAttribute(string source, string key)
        {
            var header = BlockAttributeRange(source, out _, out _);
            if (header == null)
            {
                return null;
            }

            foreach (Match m in PragmaPair.Matches(header))
            {
                if (m.Groups["key"].Value == key)
                {
                    return m.Groups["value"].Value.Replace("\"\"", "\"");
                }
            }

            return null;
        }

        /// <summary>
        /// Sets a block attribute in the attribute pragma before the declaration line (creates the pragma when missing) and
        /// renders it in the export layout: one attribute per line, sorted by name.
        /// </summary>
        public static string SetBlockAttribute(string source, string key, string value)
        {
            var text = (source ?? string.Empty).TrimStart('﻿');
            var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
            var header = BlockAttributeRange(text, out var start, out var length);
            var pairs = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (header != null)
            {
                foreach (Match m in PragmaPair.Matches(header))
                {
                    pairs[m.Groups["key"].Value] = m.Groups["value"].Value.Replace("\"\"", "\"");
                }
            }
            else
            {
                start = BlockHeader.Match(text).Index;
                length = 0;
            }

            pairs[key] = value;
            var sb = new StringBuilder("{").Append(newLine);
            var i = 0;
            foreach (var pair in pairs)
            {
                sb.Append("    ").Append(pair.Key).Append(" := \"").Append(pair.Value.Replace("\"", "\"\"")).Append('"');
                sb.Append(++i < pairs.Count ? ";" : string.Empty).Append(newLine);
            }

            sb.Append('}');
            if (header == null)
            {
                sb.Append(newLine);
            }

            return text.Substring(0, start) + sb + text.Substring(start + length);
        }

        /// <summary>The <c>{ ... }</c> attribute pragma in front of the declaration line, or null.</summary>
        private static string BlockAttributeRange(string source, out int start, out int length)
        {
            start = 0;
            length = 0;
            var text = (source ?? string.Empty).TrimStart('﻿');
            var declaration = BlockHeader.Match(text);
            if (!declaration.Success)
            {
                return null;
            }

            var close = text.LastIndexOf('}', Math.Max(0, declaration.Index - 1));
            var open = close < 0 ? -1 : text.LastIndexOf('{', close);
            if (open < 0 || text.Substring(close + 1, declaration.Index - close - 1).Trim().Length > 0)
            {
                return null;
            }

            start = open;
            length = close - open + 1;
            return text.Substring(open, length);
        }

        /// <summary>Normalizes network code: accepts the body only or a full NETWORK ... END_NETWORK block (pragma dropped).</summary>
        public static List<string> NormalizeBody(string code)
        {
            var lines = (code ?? string.Empty).Replace("\r\n", "\n").Split('\n').ToList();
            var start = lines.FindIndex(l => l.Trim() == "NETWORK");
            if (start >= 0)
            {
                var end = lines.FindIndex(start + 1, l => l.Trim() == "END_NETWORK");
                lines = lines.Skip(start + 1).Take((end < 0 ? lines.Count : end) - start - 1).ToList();
            }

            while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            while (lines.Count > 0 && lines[0].Trim().Length == 0)
            {
                lines.RemoveAt(0);
            }

            return Dedent(lines);
        }

        private static int PragmaStart(List<string> lines, int networkLine, int lowerBound)
        {
            var i = networkLine - 1;
            while (i >= lowerBound && lines[i].Trim().Length == 0)
            {
                i--;
            }

            if (i < lowerBound || !lines[i].TrimEnd().EndsWith("}", StringComparison.Ordinal))
            {
                return networkLine;
            }

            var j = i;
            while (j >= lowerBound && !lines[j].TrimStart().StartsWith("{", StringComparison.Ordinal))
            {
                j--;
            }

            return j >= lowerBound ? j : networkLine;
        }

        private static int LastBlockEnd(List<string> lines)
        {
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                if (lines[i].TrimStart().StartsWith("END_", StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return lines.Count;
        }

        private static List<string> Dedent(List<string> lines)
        {
            var indent = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
            return lines.Select(l => l.Length >= indent ? l.Substring(indent) : l.TrimStart()).ToList();
        }
    }

    /// <summary>One network of a SIMATIC SD document: pragma attributes (S7_Language, S7_NetworkTitle, ...) and code lines.</summary>
    internal sealed class SimaticSdNetwork
    {
        public Dictionary<string, string> Pragmas = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<string> Body = new List<string>();

        public string Language
        {
            get => Pragmas.TryGetValue("S7_Language", out var l) ? l : null;
            set => Pragmas["S7_Language"] = value;
        }

        public string Code => string.Join("\n", Body);

        public void RenderTo(StringBuilder sb, string newLine)
        {
            const string indent = "    ";
            if (Pragmas.Count == 1)
            {
                var p = Pragmas.First();
                sb.Append(indent).Append("{ ").Append(p.Key).Append(" := \"").Append(p.Value.Replace("\"", "\"\"")).Append("\" }").Append(newLine);
            }
            else if (Pragmas.Count > 1)
            {
                sb.Append(indent).Append('{').Append(newLine);
                var pairs = Pragmas.OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
                for (var i = 0; i < pairs.Count; i++)
                {
                    sb.Append(indent).Append(indent).Append(pairs[i].Key).Append(" := \"").Append(pairs[i].Value.Replace("\"", "\"\"")).Append('"');
                    sb.Append(i < pairs.Count - 1 ? ";" : string.Empty).Append(newLine);
                }

                sb.Append(indent).Append('}').Append(newLine);
            }

            sb.Append(indent).Append("NETWORK").Append(newLine);
            foreach (var line in Body)
            {
                sb.Append(line.Length == 0 ? string.Empty : indent + indent + line).Append(newLine);
            }

            sb.Append(indent).Append("END_NETWORK").Append(newLine);
        }
    }

    /// <summary>
    /// SIMATIC SD resource file (.s7res): YAML list <c>MultiLingualTexts: - id: MLC_x / en-US: text</c>. Parses plain,
    /// quoted and block (| / |-) scalars; renders every text double quoted.
    /// </summary>
    internal sealed class SimaticSdResources
    {
        public readonly Dictionary<string, Dictionary<string, string>> Texts =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        /// <summary>Sections other than MultiLingualTexts, kept verbatim.</summary>
        public readonly List<string> OtherLines = new List<string>();

        public static SimaticSdResources Parse(string text)
        {
            var res = new SimaticSdResources();
            var lines = (text ?? string.Empty).TrimStart('﻿').Replace("\r\n", "\n").Split('\n');
            var inTexts = false;
            Dictionary<string, string> current = null;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                if (!char.IsWhiteSpace(line[0]))
                {
                    inTexts = line.TrimEnd() == "MultiLingualTexts:";
                    if (!inTexts)
                    {
                        res.OtherLines.Add(line);
                    }

                    continue;
                }

                if (!inTexts)
                {
                    res.OtherLines.Add(line);
                    continue;
                }

                var trimmed = line.Trim();
                if (trimmed.StartsWith("- id:", StringComparison.Ordinal))
                {
                    var id = Unquote(trimmed.Substring(5).Trim());
                    current = new Dictionary<string, string>(StringComparer.Ordinal);
                    res.Texts[id] = current;
                    continue;
                }

                var colon = trimmed.IndexOf(':');
                if (current == null || colon <= 0)
                {
                    continue;
                }

                var culture = trimmed.Substring(0, colon).Trim();
                var value = trimmed.Substring(colon + 1).Trim();
                if (value == "|" || value == "|-" || value == ">" || value == ">-")
                {
                    var indent = line.Length - line.TrimStart().Length;
                    var block = new List<string>();
                    while (i + 1 < lines.Length && (lines[i + 1].Trim().Length == 0 || lines[i + 1].Length - lines[i + 1].TrimStart().Length > indent))
                    {
                        i++;
                        block.Add(lines[i].Trim());
                    }

                    value = string.Join(value.StartsWith(">", StringComparison.Ordinal) ? " " : "\n", block).TrimEnd('\n');
                }
                else
                {
                    value = Unquote(value);
                }

                current[culture] = value;
            }

            return res;
        }

        public string Render()
        {
            var sb = new StringBuilder();
            if (Texts.Count > 0)
            {
                sb.Append("MultiLingualTexts:\r\n");
                foreach (var entry in Texts)
                {
                    sb.Append("  - id: ").Append(entry.Key).Append("\r\n");
                    foreach (var text in entry.Value)
                    {
                        sb.Append("    ").Append(text.Key).Append(": ").Append(Quote(text.Value)).Append("\r\n");
                    }
                }
            }

            foreach (var line in OtherLines)
            {
                sb.Append(line).Append("\r\n");
            }

            return sb.ToString();
        }

        /// <summary>Drops texts whose id the source no longer references (TIA rejects resource files with extra ids).</summary>
        public void RemoveUnreferenced(string source)
        {
            foreach (var id in Texts.Keys.ToList())
            {
                if ((source ?? string.Empty).IndexOf("\"" + id + "\"", StringComparison.Ordinal) < 0)
                {
                    Texts.Remove(id);
                }
            }
        }

        public string NewId(string prefix)
        {
            var n = Texts.Count + 1;
            string id;
            do
            {
                id = prefix + n++;
            }
            while (Texts.ContainsKey(id));
            return id;
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                return value.Substring(1, value.Length - 2).Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\\\", "\\");
            }

            if (value.Length >= 2 && value[0] == '\'' && value[value.Length - 1] == '\'')
            {
                return value.Substring(1, value.Length - 2).Replace("''", "'");
            }

            return value;
        }

        private static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", string.Empty).Replace("\n", "\\n") + "\"";
        }
    }
}
