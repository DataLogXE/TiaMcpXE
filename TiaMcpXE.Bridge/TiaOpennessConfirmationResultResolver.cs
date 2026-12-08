// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Maps preferred Openness <c>ConfirmationResult</c> names to a fallback order for auto-acknowledgement.
    /// </summary>
    public static class TiaOpennessConfirmationResultResolver
    {
        /// <summary>Default preference chain when the configured choice is unavailable.</summary>
        public static readonly string[] DefaultFallbackOrder = { "OK", "Yes", "Cancel", "No" };

        /// <summary>
        /// Builds the ordered list of result names to try: preferred first, then the default fallback chain
        /// without duplicates (case-insensitive).
        /// </summary>
        public static IReadOnlyList<string> BuildPreferenceOrder(string preferredResult)
        {
            var order = new List<string>(DefaultFallbackOrder.Length + 1);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(preferredResult))
            {
                var normalized = NormalizeResultName(preferredResult);
                if (normalized.Length > 0 && seen.Add(normalized))
                {
                    order.Add(normalized);
                }
            }

            foreach (var fallback in DefaultFallbackOrder)
            {
                if (seen.Add(fallback))
                {
                    order.Add(fallback);
                }
            }

            return order;
        }

        /// <summary>Normalizes a confirmation result token (trim; canonical casing for known values).</summary>
        public static string NormalizeResultName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();
            foreach (var known in DefaultFallbackOrder)
            {
                if (string.Equals(trimmed, known, StringComparison.OrdinalIgnoreCase))
                {
                    return known;
                }
            }

            return trimmed;
        }
    }
}
