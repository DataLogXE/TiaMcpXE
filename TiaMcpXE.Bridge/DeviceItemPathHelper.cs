// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Canonical station-root DeviceItem paths used across network and device-item tools.
    /// </summary>
    internal static class DeviceItemPathHelper
    {
        /// <summary>
        /// Builds a child path segment under an optional parent prefix (station-root convention).
        /// </summary>
        internal static string BuildChildPath(string pathPrefix, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return pathPrefix ?? string.Empty;
            }

            var trimmedName = name.Trim();
            return string.IsNullOrEmpty(pathPrefix) ? trimmedName : pathPrefix + "/" + trimmedName;
        }

        /// <summary>
        /// Returns path variants to try when resolving a user-supplied DeviceItem path against a station.
        /// Order: station-root as given, then one legacy station-name prefix stripped when applicable.
        /// Never emits an empty candidate — a single segment equal to the station name may name a DeviceItem.
        /// </summary>
        internal static IReadOnlyList<string> BuildResolutionCandidates(string deviceName, string path)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(path))
            {
                return results;
            }

            var trimmed = path.Trim().Trim('/', '\\');
            if (string.IsNullOrEmpty(trimmed))
            {
                return results;
            }

            AddCandidate(results, trimmed);

            if (!string.IsNullOrWhiteSpace(deviceName))
            {
                var stationName = deviceName.Trim();
                var prefix = stationName + "/";
                if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var legacy = trimmed.Substring(prefix.Length).Trim('/', '\\');
                    AddCandidate(results, legacy);
                }
            }

            return results;
        }

        /// <summary>
        /// Strips a single leading station-name prefix for canonical output when the input used a legacy
        /// device-prefixed path. Does not strip when the result would be empty.
        /// </summary>
        internal static string ToCanonicalPath(string deviceName, string resolvedPath)
        {
            if (string.IsNullOrWhiteSpace(resolvedPath))
            {
                return resolvedPath;
            }

            var trimmed = resolvedPath.Trim().Trim('/', '\\');
            if (string.IsNullOrWhiteSpace(deviceName))
            {
                return trimmed;
            }

            var prefix = deviceName.Trim() + "/";
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var legacy = trimmed.Substring(prefix.Length).Trim('/', '\\');
                if (!string.IsNullOrEmpty(legacy))
                {
                    return legacy;
                }
            }

            return trimmed;
        }

        private static void AddCandidate(List<string> results, string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            foreach (var existing in results)
            {
                if (string.Equals(existing, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            results.Add(candidate);
        }
    }
}
