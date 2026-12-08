// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One network interface candidate on a station (testable DTO without Openness references).
    /// </summary>
    internal sealed class NetworkInterfaceCandidate
    {
        public string DeviceItemPath { get; set; }

        public string ConnectedSubnetName { get; set; }

        public string Address { get; set; }

        public bool HasIoSystem { get; set; }

        /// <summary>NetworkInterface.InterfaceType (NetType name, e.g. Ethernet, Profibus); null when not readable.</summary>
        public string InterfaceType { get; set; }

        public bool IsSubnetConnected => !string.IsNullOrWhiteSpace(ConnectedSubnetName);
    }

    /// <summary>
    /// Outcome of automatic or explicit network interface selection.
    /// </summary>
    internal sealed class NetworkInterfaceSelectionResult
    {
        public bool Success { get; set; }

        public NetworkInterfaceCandidate Selected { get; set; }

        /// <summary>explicit | singleCandidate | subnetConnected | firstEthernet</summary>
        public string Reason { get; set; }

        public string Error { get; set; }

        public int CandidateCount { get; set; }

        public static NetworkInterfaceSelectionResult Succeeded(
            NetworkInterfaceCandidate selected,
            string reason,
            int candidateCount)
        {
            return new NetworkInterfaceSelectionResult
            {
                Success = true,
                Selected = selected,
                Reason = reason,
                CandidateCount = candidateCount
            };
        }

        public static NetworkInterfaceSelectionResult Failed(string error, int candidateCount)
        {
            return new NetworkInterfaceSelectionResult
            {
                Success = false,
                Error = error,
                CandidateCount = candidateCount
            };
        }
    }

    /// <summary>
    /// Pure selection rules for network interfaces (integrate, provision auto-detect).
    /// Several candidates resolve only through a unique subnet connection or, when no interface is on a subnet yet (a new
    /// station), through the first Ethernet interface (X1), the one TIA offers first as well.
    /// </summary>
    internal static class NetworkInterfaceSelectionPlanner
    {
        internal static NetworkInterfaceSelectionResult SelectAutomatic(
            IEnumerable<NetworkInterfaceCandidate> candidates)
        {
            var list = (candidates ?? Enumerable.Empty<NetworkInterfaceCandidate>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.DeviceItemPath))
                .ToList();

            return SelectAutomatic(list);
        }

        internal static NetworkInterfaceSelectionResult Select(
            IEnumerable<NetworkInterfaceCandidate> candidates,
            string explicitPath,
            string deviceName)
        {
            var list = (candidates ?? Enumerable.Empty<NetworkInterfaceCandidate>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.DeviceItemPath))
                .ToList();

            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                return SelectExplicit(list, explicitPath, deviceName);
            }

            return SelectAutomatic(list);
        }

        internal static bool ComputeRecommendedForIntegrate(IReadOnlyList<NetworkInterfaceCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return false;
            }

            if (candidates.Count == 1)
            {
                return true;
            }

            return RecommendedForIntegrate(candidates) != null;
        }

        /// <summary>The candidate integrate picks without an explicit path, or null when the choice is ambiguous.</summary>
        internal static NetworkInterfaceCandidate RecommendedForIntegrate(IReadOnlyList<NetworkInterfaceCandidate> candidates)
        {
            var result = SelectAutomatic(candidates ?? new List<NetworkInterfaceCandidate>());
            return result.Success ? result.Selected : null;
        }

        internal static bool IsEthernet(NetworkInterfaceCandidate candidate)
        {
            return string.Equals(candidate?.InterfaceType, "Ethernet", StringComparison.OrdinalIgnoreCase);
        }

        internal static string FormatCandidateSummary(IEnumerable<NetworkInterfaceCandidate> candidates)
        {
            return string.Join(
                ", ",
                (candidates ?? Enumerable.Empty<NetworkInterfaceCandidate>())
                    .Select(c => c.DeviceItemPath
                        + (c.IsSubnetConnected ? " (subnet: " + c.ConnectedSubnetName + ")" : " (not on subnet)")));
        }

        private static NetworkInterfaceSelectionResult SelectExplicit(
            IReadOnlyList<NetworkInterfaceCandidate> list,
            string explicitPath,
            string deviceName)
        {
            foreach (var candidatePath in DeviceItemPathHelper.BuildResolutionCandidates(deviceName, explicitPath))
            {
                var match = list.FirstOrDefault(c =>
                    string.Equals(c.DeviceItemPath, candidatePath, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return NetworkInterfaceSelectionResult.Succeeded(match, "explicit", list.Count);
                }
            }

            return NetworkInterfaceSelectionResult.Failed(
                "No network interface candidate matches path '" + explicitPath.Trim() + "'. Candidates: "
                + FormatCandidateSummary(list)
                + ". Copy items[].deviceItemPath from TiaNetwork(interfacesDiscover) and pass hmiInterfacePath or "
                + "plcInterfacePath. Do not use TiaHmiUnified(create, connection) as fallback.",
                list.Count);
        }

        private static NetworkInterfaceSelectionResult SelectAutomatic(IReadOnlyList<NetworkInterfaceCandidate> list)
        {
            if (list.Count == 0)
            {
                return NetworkInterfaceSelectionResult.Failed(
                    "No network interface with a node found on this station. Run TiaNetwork(interfacesDiscover).",
                    0);
            }

            if (list.Count == 1)
            {
                return NetworkInterfaceSelectionResult.Succeeded(list[0], "singleCandidate", 1);
            }

            var subnetConnected = list.Where(c => c.IsSubnetConnected).ToList();
            if (subnetConnected.Count == 1)
            {
                return NetworkInterfaceSelectionResult.Succeeded(subnetConnected[0], "subnetConnected", list.Count);
            }

            if (subnetConnected.Count == 0)
            {
                var firstEthernet = list.FirstOrDefault(IsEthernet);
                if (firstEthernet != null)
                {
                    return NetworkInterfaceSelectionResult.Succeeded(firstEthernet, "firstEthernet", list.Count);
                }

                return NetworkInterfaceSelectionResult.Failed(
                    "Several network interfaces found but none is connected to a project subnet: "
                    + FormatCandidateSummary(list)
                    + ". Pass hmiInterfacePath or plcInterfacePath explicitly. Do not use TiaHmiUnified(create, connection) "
                    + "as fallback.",
                    list.Count);
            }

            return NetworkInterfaceSelectionResult.Failed(
                "Several subnet-connected network interfaces found: "
                + FormatCandidateSummary(subnetConnected)
                + ". Pass hmiInterfacePath or plcInterfacePath explicitly. Do not use TiaHmiUnified(create, connection) "
                + "as fallback.",
                list.Count);
        }
    }
}
