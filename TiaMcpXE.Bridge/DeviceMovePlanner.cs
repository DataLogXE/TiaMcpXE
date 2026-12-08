// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Pure planning logic of TiaDevice(move): strategy parsing, attribute diffs between the original station and its
    /// copy, write order of dependent attributes, and the fixed list of what the copyDelete workaround cannot carry over.
    /// Openness V21 has no API that moves a station between device groups (DeviceComposition offers Create,
    /// CreateWithItem, CreateFrom and Find; Device offers Delete and ShowInEditor), so a move is either refused or done
    /// as master copy, CreateFrom in the target group, delete of the original, and restore of its links.
    /// </summary>
    internal static class DeviceMovePlanner
    {
        internal const string StrategyDirect = "direct";
        internal const string StrategyCopyDelete = "copyDelete";

        /// <summary>
        /// Attributes that must be written before the others because they unlock or change them
        /// (PnDeviceNameAutoGeneration false makes PnDeviceName writable; the IP protocol selection gates Address).
        /// </summary>
        private static readonly string[] LeadingAttributes =
        {
            "IpProtocolSelection",
            "PnDeviceNameAutoGeneration",
            "PnDeviceNameSetDirectly",
            "IpAddressSetDirectly",
            "RouterUsed"
        };

        /// <summary>What the copyDelete strategy restores and verifies after the copy replaced the original.</summary>
        internal static readonly string[] RestoredLinks =
        {
            "station name and every DeviceItem name",
            "subnet connection of every interface node",
            "IO system connection of every IO connector (the station as IO device)",
            "port-to-port interconnections (topology), also to other stations",
            "node and IO connector attributes (IP address, subnet mask, router, PROFINET device name and number, ...)",
            "logical I/O start addresses of every address row"
        };

        /// <summary>What the copyDelete strategy cannot carry over; documented in the result and the tool help.</summary>
        internal static readonly string[] NotCarriedOver =
        {
            "Openness object identity: the station is a new object; hardware identifiers (HW IDs) may change and are reported",
            "references from other objects that the snapshot does not cover, e.g. extension rack links (ImConnection), shared device "
            + "or MRP/sync domain assignments set outside the node attributes; verify them after the move",
            "the TIA undo history entry is one transaction 'TiaMcp: move device (copy)', not a native move"
        };

        /// <summary>Normalizes the strategy argument; null or empty is <see cref="StrategyDirect"/>.</summary>
        internal static string ParseStrategy(string raw)
        {
            var s = (raw ?? string.Empty).Trim();
            if (s.Length == 0 || s.Equals(StrategyDirect, StringComparison.OrdinalIgnoreCase))
            {
                return StrategyDirect;
            }

            if (s.Equals(StrategyCopyDelete, StringComparison.OrdinalIgnoreCase)
                || s.Equals("copy-delete", StringComparison.OrdinalIgnoreCase)
                || s.Equals("copy_delete", StringComparison.OrdinalIgnoreCase))
            {
                return StrategyCopyDelete;
            }

            throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "args.strategy: unknown value '" + raw + "'.",
                "Use direct (default; Openness has no move API, so it reports notSupportedByOpenness with a plan) or copyDelete "
                + "(master copy, create in the target group, delete the original, restore links; run with dryRun true first).");
        }

        /// <summary>One attribute that differs between the original (expected) and the copy (actual).</summary>
        internal sealed class AttributeDifference
        {
            public string Name;
            public string Expected;
            public string Actual;
        }

        /// <summary>
        /// Attributes whose comparable text differs between <paramref name="expected"/> and <paramref name="actual"/>.
        /// Attributes missing on one side are reported with a null value. Ordinal comparison, ordered by name.
        /// </summary>
        internal static List<AttributeDifference> DiffAttributes(
            IReadOnlyDictionary<string, string> expected,
            IReadOnlyDictionary<string, string> actual)
        {
            var result = new List<AttributeDifference>();
            var names = new SortedSet<string>(StringComparer.Ordinal);
            if (expected != null)
            {
                names.UnionWith(expected.Keys);
            }

            if (actual != null)
            {
                names.UnionWith(actual.Keys);
            }

            foreach (var name in names)
            {
                string e = null;
                string a = null;
                expected?.TryGetValue(name, out e);
                actual?.TryGetValue(name, out a);
                if (!string.Equals(e, a, StringComparison.Ordinal))
                {
                    result.Add(new AttributeDifference { Name = name, Expected = e, Actual = a });
                }
            }

            return result;
        }

        /// <summary>Write order for attribute names: the gating attributes first (in their fixed order), then the rest by name.</summary>
        internal static List<string> OrderAttributeWrites(IEnumerable<string> names)
        {
            var all = (names ?? Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal).ToList();
            var ordered = new List<string>();
            foreach (var lead in LeadingAttributes)
            {
                var hit = all.FirstOrDefault(n => string.Equals(n, lead, StringComparison.Ordinal));
                if (hit != null)
                {
                    ordered.Add(hit);
                    all.Remove(hit);
                }
            }

            ordered.AddRange(all.OrderBy(n => n, StringComparer.Ordinal));
            return ordered;
        }

        /// <summary>
        /// Text used to compare attribute values; null for values that are not comparable (Openness objects, collections).
        /// Enums compare by name, everything else by invariant string.
        /// </summary>
        internal static string ComparableValue(object value)
        {
            switch (value)
            {
                case null:
                    return string.Empty;
                case string s:
                    return s;
                case Enum e:
                    return e.ToString();
                case IFormattable f when value.GetType().IsPrimitive || value is decimal:
                    return f.ToString(null, System.Globalization.CultureInfo.InvariantCulture);
                case bool b:
                    return b ? "true" : "false";
                case Version v:
                    return v.ToString();
                default:
                    return null;
            }
        }

        /// <summary>Positional key of a DeviceItem below the station, e.g. 0/2/1 (child indexes from the station root).</summary>
        internal static string ItemKey(IEnumerable<int> childIndexes)
        {
            return string.Join("/", childIndexes ?? Enumerable.Empty<int>());
        }
    }
}
