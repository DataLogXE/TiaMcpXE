// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>One operand use in the code of a block, with the SCL line or LAD/FBD statement as context.</summary>
    internal sealed class SimaticMlCodeOccurrence
    {
        public int Network;
        public int? Line;
        public string Access;
        public string Operand;
        public string Code;
    }

    /// <summary>Enumerates and matches operand uses (<see cref="SimaticMlOperandUse"/>) of a block document.</summary>
    internal static class SimaticMlCodeIndex
    {
        public const string AccessAny = "any";
        public static readonly string[] AccessFilters = { AccessAny, "read", "write", SimaticMlOperandUse.Call };

        private const int MaxCodeLength = 300;

        public static IEnumerable<SimaticMlCodeOccurrence> Enumerate(SimaticMlDocument doc)
        {
            if (doc?.Block == null)
            {
                yield break;
            }

            foreach (var network in doc.Block.Networks)
            {
                string[] lines = null;
                foreach (var use in network.Uses)
                {
                    string code = null;
                    if (use.Line.HasValue && (network.Scl ?? network.Stl) != null)
                    {
                        lines = lines ?? (network.Scl ?? network.Stl).Split('\n');
                        code = use.Line.Value >= 1 && use.Line.Value <= lines.Length ? lines[use.Line.Value - 1].Trim() : null;
                    }
                    else if (use.Statement.HasValue && use.Statement.Value < network.Statements.Count)
                    {
                        code = network.Statements[use.Statement.Value];
                    }

                    yield return new SimaticMlCodeOccurrence
                    {
                        Network = network.Index,
                        Line = use.Line,
                        Access = use.Access,
                        Operand = use.Operand,
                        Code = Shorten(code)
                    };
                }
            }
        }

        /// <summary>any | read | write | call (case-insensitive); throws for other values.</summary>
        public static string NormalizeAccessFilter(string access)
        {
            if (string.IsNullOrWhiteSpace(access))
            {
                return AccessAny;
            }

            var known = AccessFilters.FirstOrDefault(a => string.Equals(a, access.Trim(), StringComparison.OrdinalIgnoreCase));
            return known ?? throw new ArgumentException("access must be one of: " + string.Join(", ", AccessFilters) + ".");
        }

        /// <summary>
        /// read includes readWrite and arg, write includes readWrite and arg (a call argument may be an InOut the callee
        /// writes), call only called blocks and instances.
        /// </summary>
        public static bool MatchesAccess(string useAccess, string filter)
        {
            switch (filter)
            {
                case "read":
                    return useAccess == SimaticMlOperandUse.Read || useAccess == SimaticMlOperandUse.ReadWrite || useAccess == SimaticMlOperandUse.Argument;
                case "write":
                    return useAccess == SimaticMlOperandUse.Write || useAccess == SimaticMlOperandUse.ReadWrite || useAccess == SimaticMlOperandUse.Argument;
                case SimaticMlOperandUse.Call:
                    return useAccess == SimaticMlOperandUse.Call;
                default:
                    return true;
            }
        }

        /// <summary>
        /// True when <paramref name="operand"/> is <paramref name="query"/> or a member / element of it: quotes and blanks
        /// are ignored, case-insensitive, and the match must end at a member boundary ("DB".a matches "DB".a.b and
        /// "DB".a[#i], not "DB".ab).
        /// </summary>
        public static bool MatchesOperand(string operand, string query)
        {
            var q = Normalize(query);
            return q.Length > 0 && IsSameOrMember(Normalize(operand), q);
        }

        /// <summary>
        /// True when <paramref name="operand"/> is a structure that encloses <paramref name="query"/>, e.g. a MOVE of
        /// "DB".kow also reads and writes "DB".kow.flag.
        /// </summary>
        public static bool EnclosesOperand(string operand, string query)
        {
            var o = Normalize(operand);
            var q = Normalize(query);
            return o.Length > 0 && o.Length < q.Length && IsSameOrMember(q, o);
        }

        private static bool IsSameOrMember(string candidate, string root)
        {
            if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return candidate.Length == root.Length || candidate[root.Length] == '.' || candidate[root.Length] == '[' || root[root.Length - 1] == '.';
        }

        private static string Normalize(string operand)
        {
            var sb = new StringBuilder(operand?.Length ?? 0);
            foreach (var c in operand ?? string.Empty)
            {
                if (c != '"' && !char.IsWhiteSpace(c))
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string Shorten(string code)
        {
            return code != null && code.Length > MaxCodeLength ? code.Substring(0, MaxCodeLength) + "…" : code;
        }
    }
}
