// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Names of one PlcSoftware in a project (station, PLC software, CPU device item).</summary>
    public sealed class PlcSoftwareCandidateInfo
    {
        public string DeviceName { get; set; }

        /// <summary>Station key with device group prefix (e.g. Line1/Station_1); equals DeviceName when ungrouped.</summary>
        public string DevicePath { get; set; }

        public string PlcName { get; set; }

        public string CpuName { get; set; }
    }

    /// <summary>
    /// Picks the PlcSoftware for a <c>device</c> key: station name/path, PLC software name, or CPU device item name
    /// (case-insensitive). Station and PLC names differ in TIA (the PLC software follows the CPU name), so a key that
    /// names the station of one PLC and the PLC/CPU of another is ambiguous. An empty key selects the only PLC.
    /// </summary>
    public static class PlcSoftwareCandidateSelector
    {
        /// <summary>Key prefix that limits the match to station names.</summary>
        public const string ScopeStation = "station";

        /// <summary>Key prefix that limits the match to PLC software and CPU names.</summary>
        public const string ScopePlc = "plc";

        /// <summary>
        /// Splits an optional <c>station:</c> or <c>plc:</c> prefix off <paramref name="rawKey"/>; returns the scope
        /// (<see cref="ScopeStation"/>, <see cref="ScopePlc"/>) or null when the key has no prefix.
        /// </summary>
        public static string SplitScope(string rawKey, out string key)
        {
            key = rawKey?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            foreach (var scope in new[] { ScopeStation, ScopePlc })
            {
                if (key.StartsWith(scope + ":", StringComparison.OrdinalIgnoreCase))
                {
                    key = key.Substring(scope.Length + 1).Trim();
                    return scope;
                }
            }

            return null;
        }

        /// <summary>
        /// Throws AMBIGUOUS_DEVICE when <paramref name="key"/>, already resolved to the station
        /// <paramref name="stationName"/>, is also the PLC software or CPU name of a PLC on another station.
        /// </summary>
        public static void EnsureStationKeyUnambiguous(IReadOnlyList<PlcSoftwareCandidateInfo> candidates, string key, string stationName)
        {
            var trimmed = key?.Trim();
            if (string.IsNullOrEmpty(trimmed) || candidates == null)
            {
                return;
            }

            var others = candidates
                .Where(c => !string.Equals(c.DeviceName, stationName, StringComparison.OrdinalIgnoreCase)
                            && (string.Equals(c.PlcName, trimmed, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(c.CpuName, trimmed, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (others.Count > 0)
            {
                throw Ambiguous(
                    "Device key '" + trimmed + "' is the station '" + stationName + "' and also the PLC/CPU name on station '"
                    + others[0].DevicePath + "'.",
                    candidates.Where(c => string.Equals(c.DeviceName, stationName, StringComparison.OrdinalIgnoreCase)).Concat(others).ToList());
            }
        }

        /// <summary>Human-readable statement of what a non-station match resolved to, or null for station/default matches.</summary>
        public static string DescribeMatch(PlcSoftwareCandidateInfo candidate, string key, string matchedBy)
        {
            if (candidate == null || (matchedBy != "plc" && matchedBy != "cpu"))
            {
                return null;
            }

            return "device '" + key.Trim() + "' is the " + (matchedBy == "plc" ? "PLC software" : "CPU") + " name, not a station; "
                   + "used the PLC '" + candidate.PlcName + "' of station '" + candidate.DevicePath + "'.";
        }

        public static int Select(IReadOnlyList<PlcSoftwareCandidateInfo> candidates, string key, out string matchedBy, bool plcNamesOnly = false)
        {
            matchedBy = null;
            var list = candidates ?? Array.Empty<PlcSoftwareCandidateInfo>();
            if (string.IsNullOrWhiteSpace(key))
            {
                if (list.Count == 1)
                {
                    matchedBy = "default";
                    return 0;
                }

                if (list.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NoPlcSoftware,
                        "The project contains no PLC software (no S7 CPU).",
                        "Add a PLC with TiaDevice(create) or open the right project.");
                }

                throw Ambiguous("Set args.device: the project contains " + list.Count + " PLCs.", list);
            }

            var trimmed = key.Trim();
            var matched = new List<int>();
            foreach (var (label, selector) in new (string, Func<PlcSoftwareCandidateInfo, string>)[]
            {
                ("device", c => c.DevicePath),
                ("device", c => c.DeviceName),
                ("plc", c => c.PlcName),
                ("cpu", c => c.CpuName)
            })
            {
                if (plcNamesOnly && label == "device")
                {
                    continue;
                }

                foreach (var i in Enumerable.Range(0, list.Count)
                             .Where(i => string.Equals(selector(list[i]), trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!matched.Contains(i))
                    {
                        matched.Add(i);
                        matchedBy = matchedBy ?? label;
                    }
                }
            }

            if (matched.Count == 1)
            {
                return matched[0];
            }

            if (matched.Count > 1)
            {
                matchedBy = null;
                throw Ambiguous(
                    "Device key '" + trimmed + "' matches " + matched.Count + " PLCs by station, PLC software or CPU name.",
                    matched.Select(i => list[i]).ToList());
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "No PLC matches device '" + trimmed + "' (station, PLC software, or CPU name).",
                "TiaDevice(list) shows the stations; omit device when the project has a single PLC.",
                null,
                new { candidates = Describe(list) });
        }

        private static TiaMcpException Ambiguous(string message, IReadOnlyList<PlcSoftwareCandidateInfo> list)
        {
            return new TiaMcpException(
                McpErrorCodes.AmbiguousDevice,
                message + " Candidates: " + string.Join("; ", list.Select(c => "station " + c.DevicePath + " (PLC software " + c.PlcName + ", CPU " + c.CpuName + ")")),
                "Pass device as station:<station name> or plc:<PLC software or CPU name> to choose; station and PLC names differ.",
                null,
                new { candidates = Describe(list) });
        }

        private static object[] Describe(IReadOnlyList<PlcSoftwareCandidateInfo> list)
        {
            return list.Select(c => (object)new { device = c.DevicePath, plc = c.PlcName, cpu = c.CpuName }).ToArray();
        }
    }
}
