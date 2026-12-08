// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// A member of a structured WinCC Unified HMI tag (UDT or array) in the HMI notation, e.g.
    /// <c>Recipe.station[0].line[1].slot[7].count</c>: the root tag name and one segment per member, each
    /// with the indices written after it. Indices are the ones of the HMI tag (the HMI view starts at 0), kept as text.
    /// </summary>
    public sealed class HmiTagMemberPath
    {
        private HmiTagMemberPath(string root, IReadOnlyList<string> rootIndices, IReadOnlyList<Segment> segments, string text)
        {
            Root = root;
            RootIndices = rootIndices;
            Segments = segments;
            Text = text;
        }

        /// <summary>Name of the HMI tag the path starts at.</summary>
        public string Root { get; }

        /// <summary>Indices directly after the root tag (an array tag, e.g. Values[3]).</summary>
        public IReadOnlyList<string> RootIndices { get; }

        public IReadOnlyList<Segment> Segments { get; }

        /// <summary>The path as given, trimmed.</summary>
        public string Text { get; }

        /// <summary>True when the text names a member (contains . or [), so the whole name is not a plain tag name.</summary>
        public static bool LooksLikeMemberPath(string text)
        {
            return !string.IsNullOrWhiteSpace(text) && text.IndexOfAny(new[] { '.', '[' }) > 0;
        }

        /// <summary>Parses the path; null when it is not a well-formed member path (empty part, unclosed bracket).</summary>
        public static HmiTagMemberPath TryParse(string text)
        {
            if (!LooksLikeMemberPath(text))
            {
                return null;
            }

            var trimmed = text.Trim();
            var parts = new List<KeyValuePair<string, List<string>>>();
            var name = new StringBuilder();
            List<string> indices = null;
            var i = 0;
            while (i <= trimmed.Length)
            {
                var c = i < trimmed.Length ? trimmed[i] : '\0';
                if (c == '[')
                {
                    var close = trimmed.IndexOf(']', i + 1);
                    if (close < 0 || name.Length == 0)
                    {
                        return null;
                    }

                    var index = trimmed.Substring(i + 1, close - i - 1).Replace(" ", string.Empty);
                    if (index.Length == 0)
                    {
                        return null;
                    }

                    (indices ?? (indices = new List<string>())).Add(index);
                    i = close + 1;
                    if (i < trimmed.Length && trimmed[i] != '.' && trimmed[i] != '[')
                    {
                        return null;
                    }

                    continue;
                }

                if (c == '.' || c == '\0')
                {
                    if (name.Length == 0)
                    {
                        return null;
                    }

                    parts.Add(new KeyValuePair<string, List<string>>(name.ToString(), indices ?? new List<string>()));
                    name.Clear();
                    indices = null;
                    i++;
                    continue;
                }

                if (indices != null)
                {
                    // Text after an index without a dot (a[1]b) is not a member path.
                    return null;
                }

                name.Append(c);
                i++;
            }

            if (parts.Count == 0 || (parts.Count == 1 && parts[0].Value.Count == 0))
            {
                return null;
            }

            var segments = new List<Segment>();
            for (var p = 1; p < parts.Count; p++)
            {
                segments.Add(new Segment(parts[p].Key, parts[p].Value));
            }

            return new HmiTagMemberPath(parts[0].Key, parts[0].Value, segments, trimmed);
        }

        /// <summary>
        /// Names a member can have in the Members composition for one step of the path: the member name with its first
        /// index (push[0], when TIA lists array elements flat), the name alone (push), and for an array element below its
        /// array the index alone ([0] or 0).
        /// </summary>
        public static IEnumerable<string> CandidateNames(string name, string index)
        {
            if (name != null && index != null)
            {
                yield return name + "[" + index + "]";
            }

            if (name != null)
            {
                yield return name;
            }

            if (index != null)
            {
                yield return "[" + index + "]";
                yield return index;
            }
        }

        private static readonly HashSet<string> ElementaryTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Bool", "Byte", "Word", "DWord", "LWord", "SInt", "Int", "DInt", "LInt", "USInt", "UInt", "UDInt", "ULInt",
            "Real", "LReal", "Float", "Double", "Char", "WChar", "String", "WString", "WideString", "Date", "Time", "LTime",
            "Time_Of_Day", "TOD", "LTOD", "DateTime", "Date_And_Time", "DTL", "LDT", "S5Time", "Timer", "Counter"
        };

        /// <summary>
        /// True for an elementary HMI or PLC data type (Bool, Int, Real, String[20], ...), which has no members; false for
        /// Struct, arrays, UDT names and unknown or empty types.
        /// </summary>
        public static bool IsElementaryDataType(string dataType)
        {
            var text = (dataType ?? string.Empty).Trim();
            var bracket = text.IndexOf('[');
            if (bracket > 0 && !text.StartsWith("Array", StringComparison.OrdinalIgnoreCase))
            {
                // String[20], WString[10]
                text = text.Substring(0, bracket).Trim();
            }

            return text.Length > 0 && ElementaryTypes.Contains(text);
        }

        public sealed class Segment
        {
            public Segment(string name, IReadOnlyList<string> indices)
            {
                Name = name ?? throw new ArgumentNullException(nameof(name));
                Indices = indices ?? new List<string>();
            }

            public string Name { get; }

            public IReadOnlyList<string> Indices { get; }
        }
    }
}
