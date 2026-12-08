// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Pure selection rules for WinCC Unified HMI integration via HW CommunicationManagement.
    /// </summary>
    internal static class HmiConnectionIntegratePlanner
    {
        private static readonly string[] PanelKeywords = { "Comfort", "Panel", "MTP", "Unified" };

        internal sealed class CommunicationManagementCandidate
        {
            public string OwnedByPath { get; set; }

            /// <summary>Last path segment of <see cref="OwnedByPath"/> (CommunicationManagement OwnedBy name).</summary>
            public string OwnedByName { get; set; }

            public int ConnectionCount { get; set; }

            /// <summary>True when the owner DeviceItem hosts the WinCC Unified HmiSoftware (the runtime item, e.g. HMI_RT_1).</summary>
            public bool HostsHmiSoftware { get; set; }
        }

        /// <summary>
        /// Prefer the CommunicationManagement instance that already owns integrated connections
        /// (Comfort panels: panel module, not the PROFINET interface item); among equals and in the empty state the
        /// owner that hosts the HmiSoftware wins, independent of its name.
        /// </summary>
        internal static CommunicationManagementCandidate SelectCommunicationManagement(
            IEnumerable<CommunicationManagementCandidate> candidates)
        {
            if (candidates == null)
            {
                return null;
            }

            var list = candidates.ToList();
            if (list.Count == 0)
            {
                return null;
            }

            var withConnections = list.Where(c => c.ConnectionCount > 0).ToList();
            if (withConnections.Count > 0)
            {
                var filtered = withConnections
                    .Where(c => !IsExcludedEmptyStateCandidate(c))
                    .ToList();
                if (filtered.Count == 0)
                {
                    filtered = withConnections;
                }

                var hostsWithConnections = filtered.Where(c => c.HostsHmiSoftware).ToList();
                if (hostsWithConnections.Count > 0)
                {
                    filtered = hostsWithConnections;
                }

                return filtered
                    .OrderByDescending(c => c.ConnectionCount)
                    .ThenByDescending(c => c.OwnedByPath ?? string.Empty, StringComparer.Ordinal)
                    .First();
            }

            var softwareHosts = list.Where(c => c.HostsHmiSoftware).ToList();
            return SelectEmptyStateCandidate(softwareHosts.Count > 0 ? softwareHosts : list);
        }

        /// <summary>
        /// Picks one of several CommunicationManagement owners that share the requested ownedByPath (a runtime item
        /// renamed like the station has the same path as the station root item): the HmiSoftware host first, then the
        /// owner with the most connections. Returns null for an empty list.
        /// </summary>
        internal static CommunicationManagementCandidate SelectAmongSamePath(
            IEnumerable<CommunicationManagementCandidate> candidates)
        {
            return candidates?
                .OrderByDescending(c => c.HostsHmiSoftware)
                .ThenByDescending(c => c.ConnectionCount)
                .FirstOrDefault();
        }

        /// <summary>
        /// Hint for a failed HW <c>Create&lt;HmiConnection&gt;</c>, built from what is actually known about the attempt
        /// instead of always blaming the subnet.
        /// </summary>
        internal static string BuildCreateFailureHint(
            CommunicationManagementCandidate selected,
            bool ownedByPathAmbiguous,
            string hmiSubnetName,
            string plcSubnetName,
            IReadOnlyList<string> cpuCompileErrors = null)
        {
            var parts = new List<string>();
            if (cpuCompileErrors != null && cpuCompileErrors.Count > 0)
            {
                parts.Add("The HMI or PLC station does not compile (details.context.cpuCompileErrors: " + cpuCompileErrors[0]
                    + "); Create<HmiConnection> needs both compiled. Fix these errors first and check with TiaProject(compile).");
            }

            if (selected != null && !selected.HostsHmiSoftware)
            {
                parts.Add("CommunicationManagement '" + selected.OwnedByPath + "' is not on the DeviceItem that hosts the "
                    + "HmiSoftware; pass the hostsHmiSoftware item from TiaNetwork(hmiConnectionManagementDiscover) as "
                    + "communicationManagementOwnedBy.");
            }

            if (ownedByPathAmbiguous)
            {
                parts.Add("Several DeviceItems share the path '" + selected?.OwnedByPath + "' (e.g. a runtime named like the "
                    + "station); the HmiSoftware host was used.");
            }

            var hmiOnSubnet = !string.IsNullOrWhiteSpace(hmiSubnetName);
            var plcOnSubnet = !string.IsNullOrWhiteSpace(plcSubnetName);
            if (!hmiOnSubnet || !plcOnSubnet)
            {
                parts.Add("Connect both interfaces to one project subnet (TiaNetworkSubnet(nodeConnect)) with IP addresses in "
                    + "one IPv4 subnet.");
            }
            else if (!string.Equals(hmiSubnetName, plcSubnetName, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add("The HMI interface is on subnet '" + hmiSubnetName + "' and the PLC interface on '" + plcSubnetName
                    + "'; pass hmiInterfacePath and plcInterfacePath on the same subnet.");
            }

            if (parts.Count == 0)
            {
                // Only when the CPU security settings and the CPU compile are clean (checked by the caller).
                parts.Add("Both interfaces are on subnet '" + hmiSubnetName + "' and the HmiSoftware host was used; check "
                    + "TiaNetwork(hmiConnectionManagementDiscover) for a conflicting connection and the IP addresses with "
                    + "TiaNetwork(validate).");
            }

            return string.Join(" ", parts);
        }

        internal static string ResolveOwnedByName(string ownedByPath)
        {
            if (string.IsNullOrWhiteSpace(ownedByPath))
            {
                return string.Empty;
            }

            var trimmed = ownedByPath.Trim();
            var lastSlash = trimmed.LastIndexOf('/');
            return lastSlash >= 0 ? trimmed.Substring(lastSlash + 1) : trimmed;
        }

        private static CommunicationManagementCandidate SelectEmptyStateCandidate(
            IReadOnlyList<CommunicationManagementCandidate> candidates)
        {
            var filtered = candidates
                .Where(c => !IsExcludedEmptyStateCandidate(c))
                .ToList();
            if (filtered.Count == 0)
            {
                filtered = candidates.ToList();
            }

            var panelPreferred = filtered
                .Where(c => HasPanelKeyword(c.OwnedByName ?? ResolveOwnedByName(c.OwnedByPath)))
                .ToList();
            var pool = panelPreferred.Count > 0 ? panelPreferred : filtered;

            return pool
                .OrderByDescending(c => CountPathSegments(c.OwnedByPath))
                .ThenByDescending(c => c.OwnedByPath ?? string.Empty, StringComparer.Ordinal)
                .First();
        }

        private static bool IsExcludedEmptyStateCandidate(CommunicationManagementCandidate candidate)
        {
            var path = candidate.OwnedByPath ?? string.Empty;
            var name = candidate.OwnedByName ?? ResolveOwnedByName(path);
            return IsNetworkTopologyOwnedBy(name, path) || IsDeviceRootDuplicatePath(path);
        }

        internal static bool IsNetworkTopologyOwnedBy(string ownedByName, string ownedByPath)
        {
            var name = ownedByName ?? string.Empty;
            if (name.StartsWith("Port_", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (name.IndexOf("Interface", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("PROFINET", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("PN-", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(ownedByPath))
            {
                var lastSlash = ownedByPath.LastIndexOf('/');
                if (lastSlash >= 0)
                {
                    var lastSegment = ownedByPath.Substring(lastSlash + 1);
                    if (lastSegment.StartsWith("Port_", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        internal static bool IsDeviceRootDuplicatePath(string ownedByPath)
        {
            if (string.IsNullOrWhiteSpace(ownedByPath))
            {
                return false;
            }

            var segments = ownedByPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2)
            {
                return false;
            }

            return string.Equals(
                segments[segments.Length - 1].Trim(),
                segments[segments.Length - 2].Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        internal static bool HasPanelKeyword(string ownedByName)
        {
            if (string.IsNullOrWhiteSpace(ownedByName))
            {
                return false;
            }

            foreach (var keyword in PanelKeywords)
            {
                if (ownedByName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        internal static int CountPathSegments(string ownedByPath)
        {
            if (string.IsNullOrWhiteSpace(ownedByPath))
            {
                return 0;
            }

            return ownedByPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries).Length;
        }

        /// <summary>What integrate does to put the HMI and the PLC interface on one subnet.</summary>
        internal enum SubnetAction
        {
            /// <summary>Both interfaces are already on the same subnet.</summary>
            None,

            /// <summary>Connect the HMI interface to the subnet the PLC interface is on.</summary>
            ConnectHmi,

            /// <summary>Connect the PLC interface to the subnet the HMI interface is on.</summary>
            ConnectPlc,

            /// <summary>Neither is on a subnet: create a new subnet on the PLC interface and connect the HMI to it.</summary>
            CreateAndConnectBoth,

            /// <summary>The interfaces are on different subnets; integrate never moves a node between subnets.</summary>
            DifferentSubnets,

            /// <summary>connectSubnet false and no common subnet: nothing is changed, the result warns.</summary>
            Skipped
        }

        /// <summary>
        /// Live test: integrate succeeded with both interfaces off any subnet, and only the project compile
        /// reported it. TIA Portal itself connects both sides when an HMI connection is drawn in the network view.
        /// </summary>
        internal static SubnetAction PlanSubnet(string hmiSubnet, string plcSubnet, bool connectSubnet)
        {
            var hmiOn = !string.IsNullOrWhiteSpace(hmiSubnet);
            var plcOn = !string.IsNullOrWhiteSpace(plcSubnet);
            if (hmiOn && plcOn)
            {
                return string.Equals(hmiSubnet.Trim(), plcSubnet.Trim(), StringComparison.OrdinalIgnoreCase)
                    ? SubnetAction.None
                    : SubnetAction.DifferentSubnets;
            }

            if (!connectSubnet)
            {
                return SubnetAction.Skipped;
            }

            if (plcOn)
            {
                return SubnetAction.ConnectHmi;
            }

            return hmiOn ? SubnetAction.ConnectPlc : SubnetAction.CreateAndConnectBoth;
        }

        /// <summary>
        /// First free <c>HMI_Connection_n</c> (TIA Portal's own pattern) that is not in <paramref name="existingNames"/>;
        /// used when connectionName is left out, so an existing connection is never replaced by accident.
        /// </summary>
        internal static string NextFreeConnectionName(IEnumerable<string> existingNames)
        {
            var taken = new HashSet<string>(
                (existingNames ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()),
                StringComparer.OrdinalIgnoreCase);
            for (var i = 1; ; i++)
            {
                var candidate = "HMI_Connection_" + i;
                if (!taken.Contains(candidate))
                {
                    return candidate;
                }
            }
        }
    }
}
