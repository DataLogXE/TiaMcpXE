// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Rewrites classic SCL data block and PLC data type sources (.db/.udt text, as sourceExport writes them and models
    /// tend to produce) into SIMATIC SD, so documentWrite accepts them (user test). Every rewrite was checked against
    /// a V21 import; constructs without a verified SD form are left in place and reported as markers.
    /// </summary>
    internal static class ClassicSclNormalizer
    {
        internal sealed class Result
        {
            public string Source { get; set; }

            /// <summary>One line per rewrite that was applied, e.g. "VERSION : 0.1 -> pragma S7_Version".</summary>
            public List<string> Applied { get; } = new List<string>();

            /// <summary>Classic constructs that were left unchanged because no SD form is verified.</summary>
            public List<string> Remaining { get; } = new List<string>();

            public bool Changed => Applied.Count > 0;
        }

        private static readonly Regex DataBlockHeader = new Regex(
            @"^\s*DATA_BLOCK\s+(?<name>""(?:[^""]|"""")+""|[A-Za-z_]\w*)\s*(?<rest>.*)$", RegexOptions.IgnoreCase);

        private static readonly Regex TypeHeader = new Regex(
            @"^\s*TYPE\s+(?<name>""(?:[^""]|"""")+""|[A-Za-z_]\w*)\s*(?<rest>.*)$", RegexOptions.IgnoreCase);

        private static readonly Regex ClassicAttributeLine = new Regex(
            @"^\s*\{\s*(?<pairs>S7_\w+\s*:=\s*'[^']*'\s*(;\s*S7_\w+\s*:=\s*'[^']*'\s*)*;?)\s*\}\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex ClassicAttributePair = new Regex(@"(?<key>S7_\w+)\s*:=\s*'(?<value>[^']*)'", RegexOptions.IgnoreCase);

        private static readonly Regex VersionLine = new Regex(@"^\s*VERSION\s*:\s*'?(?<v>\d+\.\d+)'?\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex RetainLine = new Regex(@"^\s*(?<kw>NON_RETAIN|RETAIN)\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex VarLine = new Regex(@"^(?<indent>\s*)VAR(?<rest>\s+(NON_RETAIN|RETAIN))?\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex StructOpen = new Regex(
            @"^\s*(?<name>""(?:[^""]|"""")+""|[A-Za-z_]\w*)\s*:\s*STRUCT\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex StructClose = new Regex(@"^\s*END_STRUCT\s*;?\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex Declaration = new Regex(
            @"^(?<indent>\s*)(?<name>""(?:[^""]|"""")+""|[A-Za-z_]\w*)\s*:\s*(?<type>[^:;{]+?)\s*:=\s*(?<value>.+?)\s*;\s*$",
            RegexOptions.IgnoreCase);

        private static readonly Regex MemberName = new Regex(
            @"^\s*(?<name>""(?:[^""]|"""")+""|[A-Za-z_]\w*)\s*(\{[^}]*\}\s*)?:", RegexOptions.IgnoreCase);

        /// <summary>Rewrites a classic DATA_BLOCK or TYPE source; any other source comes back unchanged.</summary>
        internal static Result Normalize(string source)
        {
            var result = new Result { Source = source };
            if (string.IsNullOrWhiteSpace(source))
            {
                return result;
            }

            var newLine = source.Contains("\r\n") ? "\r\n" : "\n";
            var lines = source.TrimStart('﻿').Replace("\r\n", "\n").Split('\n').ToList();
            var headerIndex = lines.FindIndex(l => DataBlockHeader.IsMatch(l) || TypeHeader.IsMatch(l));
            if (headerIndex < 0)
            {
                return result;
            }

            var isDataBlock = DataBlockHeader.IsMatch(lines[headerIndex]);
            var normalized = isDataBlock ? NormalizeDataBlock(lines, headerIndex, result) : NormalizeType(lines, headerIndex, result);
            if (result.Changed)
            {
                result.Source = string.Join(newLine, normalized);
            }

            return result;
        }

        private static List<string> NormalizeDataBlock(List<string> lines, int headerIndex, Result result)
        {
            var header = DataBlockHeader.Match(lines[headerIndex]);
            if (header.Groups["rest"].Value.Trim().Length > 0)
            {
                // DATA_BLOCK "DB" "UDT_x" / "FB_x": derived and instance DBs have no verified SD form here.
                result.Remaining.Add("DATA_BLOCK derived from a type or FB (" + header.Groups["rest"].Value.Trim() + ")");
                return lines;
            }

            var pragmas = new List<string>();
            var output = new List<string>();
            output.AddRange(lines.Take(headerIndex));
            var headerLine = lines[headerIndex];
            var startValues = new List<string>();
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var structPath = new List<string>();
            var inVar = false;
            var pendingRetain = (string)null;
            var inBegin = false;
            var beginValues = new List<string>();
            var lastEndVar = -1;
            var bodyStarted = false;

            for (var i = headerIndex + 1; i < lines.Count; i++)
            {
                var line = lines[i];
                var trimmed = line.Trim();

                if (!bodyStarted && TryReadClassicAttributes(line, pragmas, result))
                {
                    continue;
                }

                var version = VersionLine.Match(line);
                if (!bodyStarted && version.Success)
                {
                    pragmas.Add("S7_Version := \"" + version.Groups["v"].Value + "\"");
                    result.Applied.Add("VERSION : " + version.Groups["v"].Value + " -> header pragma S7_Version");
                    continue;
                }

                var retain = RetainLine.Match(line);
                if (!inVar && retain.Success)
                {
                    pendingRetain = retain.Groups["kw"].Value.ToUpperInvariant();
                    result.Applied.Add(pendingRetain + " line -> " + (pendingRetain == "RETAIN" ? "VAR RETAIN" : "VAR (non-retain is the default)"));
                    continue;
                }

                var varMatch = VarLine.Match(line);
                if (!inVar && !inBegin && varMatch.Success)
                {
                    bodyStarted = true;
                    inVar = true;
                    var keyword = varMatch.Groups["rest"].Value.Trim().ToUpperInvariant();
                    if (keyword.Length == 0 && pendingRetain == "RETAIN")
                    {
                        keyword = "RETAIN";
                    }

                    if (keyword == "NON_RETAIN")
                    {
                        result.Applied.Add("VAR NON_RETAIN -> VAR (non-retain is the default)");
                        keyword = string.Empty;
                    }

                    pendingRetain = null;
                    output.Add(varMatch.Groups["indent"].Value + "VAR" + (keyword.Length == 0 ? string.Empty : " " + keyword));
                    continue;
                }

                if (inVar)
                {
                    if (Regex.IsMatch(trimmed, @"^END_VAR\b", RegexOptions.IgnoreCase))
                    {
                        inVar = false;
                        structPath.Clear();
                        output.Add(line);
                        lastEndVar = output.Count - 1;
                        continue;
                    }

                    var open = StructOpen.Match(StripComment(line));
                    if (open.Success)
                    {
                        structPath.Add(open.Groups["name"].Value);
                        output.Add(line);
                        continue;
                    }

                    if (StructClose.IsMatch(StripComment(line)))
                    {
                        if (structPath.Count > 0)
                        {
                            structPath.RemoveAt(structPath.Count - 1);
                        }

                        output.Add(line);
                        continue;
                    }

                    var code = StripComment(line);
                    var comment = line.Length > code.Length ? line.Substring(code.Length) : string.Empty;
                    var declaration = Declaration.Match(code);
                    if (declaration.Success)
                    {
                        var type = declaration.Groups["type"].Value.Trim();
                        if (type.StartsWith("Array", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Remaining.Add("inline start value of array " + declaration.Groups["name"].Value);
                            output.Add(line);
                            continue;
                        }

                        var path = string.Join(".", structPath.Concat(new[] { declaration.Groups["name"].Value }));
                        startValues.Add(path + " := " + declaration.Groups["value"].Value.Trim() + ";");
                        output.Add(declaration.Groups["indent"].Value + declaration.Groups["name"].Value + " : " + type + ";" + comment);
                        continue;
                    }

                    if (code.IndexOf('{') >= 0)
                    {
                        result.Remaining.Add("member attributes { ... } in '" + code.Trim() + "'");
                    }

                    output.Add(line);
                    continue;
                }

                if (Regex.IsMatch(trimmed, @"^BEGIN$", RegexOptions.IgnoreCase))
                {
                    inBegin = true;
                    result.Applied.Add("BEGIN removed; its assignments are start values after END_VAR");
                    continue;
                }

                if (Regex.IsMatch(trimmed, @"^END_DATA_BLOCK\b", RegexOptions.IgnoreCase))
                {
                    var values = startValues
                        .Where(v => !beginValues.Any(b => SameTarget(b, v)))
                        .Concat(beginValues)
                        .ToList();
                    if (startValues.Count > 0)
                    {
                        result.Applied.Add("inline start values moved after END_VAR: " + string.Join(" ", startValues));
                    }

                    if (values.Count > 0)
                    {
                        var insertAt = lastEndVar >= 0 ? lastEndVar + 1 : output.Count;
                        output.InsertRange(insertAt, values.Select(v => "   " + v));
                    }

                    output.Add(line);
                    output.AddRange(lines.Skip(i + 1));
                    break;
                }

                if (inBegin)
                {
                    if (trimmed.Length > 0)
                    {
                        beginValues.Add(trimmed);
                    }

                    continue;
                }

                output.Add(line);
            }

            if (pragmas.Count > 0)
            {
                output.Insert(headerIndex, "{ " + string.Join("; ", pragmas) + " }");
                headerIndex++;
            }

            output.Insert(headerIndex, headerLine);
            return output;
        }

        private static List<string> NormalizeType(List<string> lines, int headerIndex, Result result)
        {
            var header = TypeHeader.Match(lines[headerIndex]);
            var rest = header.Groups["rest"].Value.Trim();
            if (rest.Length > 0)
            {
                // Already SD (TYPE "X" : STRUCT) or a form without a verified rewrite.
                return lines;
            }

            var output = new List<string>(lines.Take(headerIndex));
            var name = header.Groups["name"].Value;
            var structIndex = -1;
            var i = headerIndex + 1;
            for (; i < lines.Count; i++)
            {
                var line = lines[i];
                if (TryReadClassicAttributes(line, new List<string>(), result))
                {
                    continue;
                }

                var version = VersionLine.Match(line);
                if (version.Success)
                {
                    result.Applied.Add("VERSION : " + version.Groups["v"].Value + " removed (a PLC data type has no version in SD)");
                    continue;
                }

                if (line.Trim().Length == 0)
                {
                    continue;
                }

                if (Regex.IsMatch(line.Trim(), @"^STRUCT$", RegexOptions.IgnoreCase))
                {
                    structIndex = i;
                }

                break;
            }

            if (structIndex < 0)
            {
                result.Remaining.Add("TYPE without a STRUCT line");
                return lines;
            }

            var quoted = name.StartsWith("\"", StringComparison.Ordinal) ? name : "\"" + name + "\"";
            var indent = lines[headerIndex].Substring(0, lines[headerIndex].Length - lines[headerIndex].TrimStart().Length);
            output.Add(indent + "TYPE " + quoted + " : STRUCT");
            result.Applied.Add("TYPE " + name + " STRUCT -> TYPE " + quoted + " : STRUCT");

            var depth = 0;
            for (var j = structIndex + 1; j < lines.Count; j++)
            {
                var code = StripComment(lines[j]);
                if (StructOpen.IsMatch(code))
                {
                    depth++;
                }
                else if (StructClose.IsMatch(code))
                {
                    if (depth == 0)
                    {
                        if (!code.TrimEnd().EndsWith(";", StringComparison.Ordinal))
                        {
                            output.Add(lines[j].Replace(code.TrimEnd(), code.TrimEnd() + ";"));
                            result.Applied.Add("END_STRUCT -> END_STRUCT;");
                        }
                        else
                        {
                            output.Add(lines[j]);
                        }

                        output.AddRange(lines.Skip(j + 1));
                        return output;
                    }

                    depth--;
                }

                output.Add(lines[j]);
            }

            return output;
        }

        /// <summary>Classic attribute line { S7_Optimized_Access := 'TRUE' } after the header; only mapped keys are taken.</summary>
        private static bool TryReadClassicAttributes(string line, List<string> pragmas, Result result)
        {
            var match = ClassicAttributeLine.Match(line);
            if (!match.Success)
            {
                return false;
            }

            var pairs = ClassicAttributePair.Matches(match.Groups["pairs"].Value).Cast<Match>().ToList();
            if (pairs.Any(p => !string.Equals(p.Groups["key"].Value, "S7_Optimized_Access", StringComparison.OrdinalIgnoreCase)))
            {
                result.Remaining.Add("block attributes " + line.Trim());
                return false;
            }

            foreach (var pair in pairs)
            {
                pragmas.Add("S7_Optimized := \"" + pair.Groups["value"].Value.ToUpperInvariant() + "\"");
            }

            result.Applied.Add(line.Trim() + " -> header pragma S7_Optimized");
            return true;
        }

        /// <summary>Top-level member names declared in the VAR sections (VAR, VAR_INPUT, ... and STRUCT of a TYPE).</summary>
        internal static List<string> TopLevelMembers(string source)
        {
            var members = new List<string>();
            if (string.IsNullOrWhiteSpace(source))
            {
                return members;
            }

            var inSection = false;
            var depth = 0;
            foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
            {
                var code = StripComment(raw).Trim();
                if (code.Length == 0)
                {
                    continue;
                }

                if (!inSection)
                {
                    if (Regex.IsMatch(code, @"^VAR(_\w+)?\b", RegexOptions.IgnoreCase) || Regex.IsMatch(code, @":\s*STRUCT$", RegexOptions.IgnoreCase))
                    {
                        inSection = true;
                        depth = 0;
                    }

                    continue;
                }

                if (depth == 0 && Regex.IsMatch(code, @"^(END_VAR|END_STRUCT)\b", RegexOptions.IgnoreCase))
                {
                    inSection = false;
                    continue;
                }

                if (StructClose.IsMatch(code))
                {
                    depth--;
                    continue;
                }

                var member = MemberName.Match(code);
                if (member.Success && depth == 0)
                {
                    members.Add(member.Groups["name"].Value.Trim('"'));
                }

                if (Regex.IsMatch(code, @":\s*STRUCT$", RegexOptions.IgnoreCase))
                {
                    depth++;
                }
            }

            return members;
        }

        private static bool SameTarget(string a, string b)
        {
            string Target(string s) => s.Split(new[] { ":=" }, StringSplitOptions.None)[0].Replace("\"", string.Empty).Trim();
            return string.Equals(Target(a), Target(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Code part of a line without a trailing // comment (quotes respected).</summary>
        private static string StripComment(string line)
        {
            var inSingle = false;
            var inDouble = false;
            for (var i = 0; i < line.Length - 1; i++)
            {
                var c = line[i];
                if (c == '\'' && !inDouble)
                {
                    inSingle = !inSingle;
                }
                else if (c == '"' && !inSingle)
                {
                    inDouble = !inDouble;
                }
                else if (c == '/' && line[i + 1] == '/' && !inSingle && !inDouble)
                {
                    return line.Substring(0, i).TrimEnd();
                }
            }

            return line;
        }
    }
}
