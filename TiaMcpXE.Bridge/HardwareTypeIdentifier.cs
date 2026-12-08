// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Openness-free normalization of hardware catalog type identifiers for <c>HardwareObject.PlugNew</c>,
    /// <c>DeviceItem.ChangeType</c>, and <c>ModuleInformationProvider.FindModuleTypes</c>.
    /// </summary>
    internal static class HardwareTypeIdentifier
    {
        private static readonly string[] KnownPrefixes = { "OrderNumber:", "GSD:", "System:" };

        /// <summary>
        /// Why WinCC Unified PC RT cannot be added through Openness V21 and what to do instead.
        /// </summary>
        internal const string UnifiedPcRuntimeNotCreatable =
            "TIA Portal V21 Openness cannot add WinCC Unified PC RT (6AV2 155-...): DeviceComposition.CreateWithItem refuses every "
            + "item name (\"Invalid 'Name' parameter\") and ends TIA Portal without one, and PlugNew into a PC station refuses "
            + "every name (\"The name could not be set\") and is not offered without one (CanPlugNew false). Nothing was changed.";

        internal const string UnifiedPcRuntimeWorkaround =
            "Add the PC station with WinCC Unified PC RT once by hand in TIA Portal (Add new device > PC systems > SIMATIC HMI "
            + "application > WinCC Unified PC RT) or open a project or library copy that has one; then TiaHmiUnified, compile and "
            + "the other tools work on it. Do not retry create or plugNew with other names: the result is the same.";

        /// <summary>True for a WinCC Unified PC RT type identifier (order number 6AV2 155-..., with or without space).</summary>
        internal static bool IsUnifiedPcRuntime(string typeIdentifier)
        {
            if (string.IsNullOrWhiteSpace(typeIdentifier))
            {
                return false;
            }

            var t = typeIdentifier.Trim();
            if (t.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring("OrderNumber:".Length);
            }

            return t.Replace(" ", string.Empty).StartsWith("6AV2155-", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns the identifier with a canonical prefix. Known prefixes are re-cased; a bare order number
        /// (starts with a digit and contains a dash, e.g. <c>6ES7 521-1BL00-0AB0/V2.2</c>) gets <c>OrderNumber:</c>.
        /// Spaces inside the order number are kept because the catalog accepts both spellings.
        /// </summary>
        internal static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ArgumentException("A hardware type identifier is required (e.g. OrderNumber:6ES7 521-1BL00-0AB0/V2.2).");
            }

            var t = raw.Trim();
            foreach (var prefix in KnownPrefixes)
            {
                if (t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var rest = t.Substring(prefix.Length).Trim();
                    if (rest.Length == 0)
                    {
                        throw new ArgumentException("Type identifier '" + t + "' has no value after the prefix.");
                    }

                    return prefix + rest;
                }
            }

            if (t.IndexOf(':') < 0 && char.IsDigit(t[0]) && t.IndexOf('-') > 0)
            {
                return "OrderNumber:" + t;
            }

            return t;
        }

        /// <summary>True when an <c>OrderNumber:</c> identifier carries a firmware segment (<c>/V…</c>).</summary>
        internal static bool HasVersionSegment(string normalized)
        {
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            var slash = normalized.IndexOf('/');
            return slash > 0 && slash < normalized.Length - 1;
        }

        /// <summary>
        /// Partial identifier for <c>FindModuleTypes</c>: the identifier without its last <c>/</c> segment when that
        /// segment is a firmware version (<c>V…</c>), so all firmware variants of the same module are returned.
        /// </summary>
        internal static string StripVersionSegment(string normalized)
        {
            if (string.IsNullOrEmpty(normalized))
            {
                return normalized;
            }

            var slash = normalized.LastIndexOf('/');
            if (slash <= 0 || slash >= normalized.Length - 1)
            {
                return normalized;
            }

            return IsFirmwareSegment(normalized.Substring(slash + 1))
                ? normalized.Substring(0, slash)
                : normalized;
        }

        /// <summary>
        /// True for a firmware segment: <c>V2.2</c> (modules, CPUs) or a dotted number without <c>V</c> such as
        /// <c>21.0.1.0</c> (WinCC Unified panels); GSD segments like <c>M</c> or <c>DAP1</c> are not.
        /// </summary>
        internal static bool IsFirmwareSegment(string segment)
        {
            if (string.IsNullOrEmpty(segment))
            {
                return false;
            }

            if (segment.Length > 1 && (segment[0] == 'V' || segment[0] == 'v') && char.IsDigit(segment[1]))
            {
                return true;
            }

            return segment.IndexOf('.') > 0 && segment.All(c => char.IsDigit(c) || c == '.');
        }

        /// <summary>
        /// Picks the head module type of a station for cloning: the first item classified <c>CPU</c>, else the first
        /// <c>HM</c> (head module), else the first item with a versioned <c>OrderNumber:…/V…</c> identifier.
        /// Items are (typeIdentifier, classification) pairs in tree order; returns null when none qualifies.
        /// </summary>
        internal static string SelectCloneHeadTypeIdentifier(IEnumerable<KeyValuePair<string, string>> items)
        {
            var candidates = (items ?? Enumerable.Empty<KeyValuePair<string, string>>())
                .Where(p => IsVersionedOrderNumber(p.Key))
                .ToList();
            foreach (var classification in new[] { "CPU", "HM" })
            {
                var match = candidates.FirstOrDefault(p => string.Equals(p.Value, classification, StringComparison.OrdinalIgnoreCase));
                if (match.Key != null)
                {
                    return match.Key;
                }
            }

            return candidates.Select(p => p.Key).FirstOrDefault();
        }

        private static bool IsVersionedOrderNumber(string typeIdentifier)
        {
            return !string.IsNullOrEmpty(typeIdentifier)
                && typeIdentifier.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(StripVersionSegment(typeIdentifier), typeIdentifier, StringComparison.Ordinal);
        }

        /// <summary>
        /// Orders identifiers by their part before the firmware segment, then by firmware version numerically
        /// (<c>V2.10</c> after <c>V2.9</c>); identifiers without a parsable version keep ordinal order.
        /// </summary>
        internal static string[] SortByFirmware(IEnumerable<string> identifiers)
        {
            return (identifiers ?? Enumerable.Empty<string>())
                .Where(s => !string.IsNullOrEmpty(s))
                .OrderBy(s => StripVersionSegment(s), StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => TryParseFirmware(s) ?? new Version(0, 0))
                .ThenBy(s => s, StringComparer.Ordinal)
                .ToArray();
        }

        private static Version TryParseFirmware(string identifier)
        {
            var stripped = StripVersionSegment(identifier);
            if (stripped.Length >= identifier.Length)
            {
                return null;
            }

            var text = identifier.Substring(stripped.Length + 1).TrimStart('V', 'v');
            if (text.IndexOf('.') < 0)
            {
                text += ".0";
            }

            return Version.TryParse(text, out var version) ? version : null;
        }

        /// <summary>Formats a bit offset (Openness <c>Channel</c> attribute <c>ChannelAddress</c>) as <c>byte.bit</c>.</summary>
        internal static string FormatBitAddress(int bitAddress)
        {
            if (bitAddress < 0)
            {
                return null;
            }

            return (bitAddress / 8) + "." + (bitAddress % 8);
        }
    }
}
