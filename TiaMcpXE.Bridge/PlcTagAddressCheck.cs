// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Checks the I/O address of a PLC tag against the address space of its CPU, so that a tag on an address no module
    /// owns, or a word that straddles two analog channels, is reported when the tag is created. In a live test
    /// the AI module started at input byte 1, the model created the level tag on %IW2 (half of channel 0 and half
    /// of channel 1); the project compiled and no tool said anything.
    /// </summary>
    public static class PlcTagAddressCheck
    {
        private static readonly Regex AddressPattern = new Regex(
            @"^%?(?<area>I|E|Q|A)(?<size>[XBWD])?(?<byte>\d+)(\.(?<bit>[0-7]))?(:P)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A parsed I/O address: direction (Input/Output), first byte and length in bytes.</summary>
        public sealed class IoAddress
        {
            public string IoType { get; set; }

            public int Byte { get; set; }

            public int LengthBytes { get; set; }

            /// <summary>B, W, D or empty for a bit address.</summary>
            public string Size { get; set; }
        }

        /// <summary>Parses %I/%Q (and the German %E/%A) addresses; null for other areas (M, DB, ...) or text that is no address.</summary>
        public static IoAddress Parse(string logicalAddress)
        {
            var match = AddressPattern.Match((logicalAddress ?? string.Empty).Trim().Replace(" ", string.Empty));
            if (!match.Success)
            {
                return null;
            }

            var area = match.Groups["area"].Value.ToUpperInvariant();
            var size = match.Groups["size"].Value.ToUpperInvariant();
            if (size == "X")
            {
                size = string.Empty;
            }

            if (size.Length == 0 && !match.Groups["bit"].Success)
            {
                return null;
            }

            return new IoAddress
            {
                IoType = area == "I" || area == "E" ? TiaIoAddressPlanner.IoTypeInput : TiaIoAddressPlanner.IoTypeOutput,
                Byte = int.Parse(match.Groups["byte"].Value, CultureInfo.InvariantCulture),
                LengthBytes = size == "W" ? 2 : size == "D" ? 4 : 1,
                Size = size
            };
        }

        /// <summary>
        /// A warning for <paramref name="tagName"/> on <paramref name="logicalAddress"/>, or null when the address is fine,
        /// is no I/O address, or <paramref name="entries"/> (the assignable rows of the CPU) is empty.
        /// </summary>
        public static string Check(string tagName, string logicalAddress, IReadOnlyCollection<IoAddressSpaceEntry> entries)
        {
            var address = Parse(logicalAddress);
            if (address == null || entries == null)
            {
                return null;
            }

            var rows = entries.Where(e => e.IsAssignable && string.Equals(e.IoType, address.IoType, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rows.Count == 0)
            {
                return null;
            }

            var label = "Tag '" + tagName + "' on " + logicalAddress.Trim();
            var first = rows.FirstOrDefault(e => address.Byte >= e.StartAddress && address.Byte <= e.EndAddress);
            if (first == null)
            {
                return label + ": no module of the CPU uses this " + address.IoType.ToLowerInvariant() + " address, so the tag "
                    + "never sees a process value. Module " + address.IoType.ToLowerInvariant() + " addresses: "
                    + string.Join("; ", rows.OrderBy(e => e.StartAddress).Take(8).Select(Describe)) + ".";
            }

            var lastByte = address.Byte + address.LengthBytes - 1;
            if (lastByte > first.EndAddress)
            {
                return label + ": the address runs past the end of " + Describe(first) + " into the next module.";
            }

            if (address.Size == "W" && first.LengthBytes >= 2 && first.LengthBytes % 2 == 0
                && (address.Byte - first.StartAddress) % 2 != 0)
            {
                return label + ": " + Describe(first) + " has 16-bit channels at " + string.Join(", ", WordAddresses(first).Take(8))
                    + "; this word reads half of two channels. Use the channel address.";
            }

            return null;
        }

        /// <summary>Owner and byte range of a row, e.g. "ET200SP/AI_1 (%IB1..%IB8)".</summary>
        public static string Describe(IoAddressSpaceEntry entry)
        {
            var prefix = Prefix(entry.IoType);
            return (string.IsNullOrEmpty(entry.Owner) ? string.Empty : entry.Owner + " ")
                + "(%" + prefix + "B" + entry.StartAddress.ToString(CultureInfo.InvariantCulture)
                + (entry.LengthBytes > 1 ? "..%" + prefix + "B" + entry.EndAddress.ToString(CultureInfo.InvariantCulture) : string.Empty) + ")";
        }

        /// <summary>The word addresses of a row with an even byte length (one per 16-bit channel), else empty.</summary>
        public static IEnumerable<string> WordAddresses(IoAddressSpaceEntry entry)
        {
            if (entry == null || entry.LengthBytes < 2 || entry.LengthBytes % 2 != 0)
            {
                yield break;
            }

            for (var b = entry.StartAddress; b < entry.StartAddress + entry.LengthBytes; b += 2)
            {
                yield return "%" + Prefix(entry.IoType) + "W" + b.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>The first and last bit address of a row, e.g. "%I0.0..%I0.7".</summary>
        public static string BitRange(IoAddressSpaceEntry entry)
        {
            var prefix = "%" + Prefix(entry.IoType);
            return prefix + entry.StartAddress.ToString(CultureInfo.InvariantCulture) + ".0.." + prefix
                + entry.EndAddress.ToString(CultureInfo.InvariantCulture) + ".7";
        }

        private static string Prefix(string ioType) =>
            string.Equals(ioType, TiaIoAddressPlanner.IoTypeInput, StringComparison.OrdinalIgnoreCase) ? "I" : "Q";
    }
}
