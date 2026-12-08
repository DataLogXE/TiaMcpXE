// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Shared network interface discovery and selection for integrate, provision, and interfacesDiscover.
    /// </summary>
    internal static partial class TiaOpennessNetworkOperations
    {
        internal sealed class NetworkInterfaceDiscoveryEntry
        {
            public string DeviceItemPath { get; set; }

            public object DeviceItem { get; set; }

            public object NetworkInterface { get; set; }

            public object Node { get; set; }

            public string ConnectedSubnetName { get; set; }

            public string Address { get; set; }

            public bool HasIoSystem { get; set; }

            public string InterfaceType { get; set; }

            public NetworkInterfaceCandidate ToCandidate()
            {
                return new NetworkInterfaceCandidate
                {
                    DeviceItemPath = DeviceItemPath,
                    ConnectedSubnetName = ConnectedSubnetName,
                    Address = Address,
                    HasIoSystem = HasIoSystem,
                    InterfaceType = InterfaceType
                };
            }
        }

        internal static List<NetworkInterfaceDiscoveryEntry> CollectNetworkInterfaceEntries(Assembly asm, object device)
        {
            var found = new List<NetworkInterfaceDiscoveryEntry>();
            if (GetPropertyValue(device, "DeviceItems") is not IEnumerable top)
            {
                return found;
            }

            foreach (var item in AsEnumerable(top).OfType<object>())
            {
                if (item != null)
                {
                    CollectNetworkInterfaceEntriesRecursive(asm, item, string.Empty, found);
                }
            }

            return found;
        }

        internal static NetworkInterfaceSelectionResult SelectNetworkInterface(
            Assembly asm,
            object device,
            string deviceName,
            string explicitPath)
        {
            var entries = CollectNetworkInterfaceEntries(asm, device);
            var candidates = entries.Select(e => e.ToCandidate()).ToList();
            return NetworkInterfaceSelectionPlanner.Select(candidates, explicitPath, deviceName);
        }

        internal static void ApplyInterfaceDiscoveryEnrichment(Assembly asm, object device, List<object> items)
        {
            var entries = CollectNetworkInterfaceEntries(asm, device);
            var candidates = entries.Select(e => e.ToCandidate()).ToList();
            var recommendedPath = NetworkInterfaceSelectionPlanner.RecommendedForIntegrate(candidates)?.DeviceItemPath;
            if (recommendedPath == null)
            {
                return;
            }

            foreach (var item in items)
            {
                if (item is Dictionary<string, object> dict
                    && dict.TryGetValue("deviceItemPath", out var pathObj)
                    && pathObj is string path
                    && string.Equals(path, recommendedPath, StringComparison.OrdinalIgnoreCase))
                {
                    dict["recommendedForIntegrate"] = true;
                }
            }
        }

        internal static bool TryResolveSelectedNetworkInterface(
            Assembly asm,
            object device,
            string deviceName,
            string explicitPath,
            string role,
            out NetworkInterfaceDiscoveryEntry entry,
            out NetworkInterfaceSelectionResult selection,
            out string resolvedPath)
        {
            entry = null;
            resolvedPath = null;
            selection = SelectNetworkInterface(asm, device, deviceName, explicitPath);
            if (!selection.Success)
            {
                return false;
            }

            var entries = CollectNetworkInterfaceEntries(asm, device);
            resolvedPath = selection.Selected.DeviceItemPath;
            var selectedPath = resolvedPath;
            entry = entries.FirstOrDefault(e =>
                string.Equals(e.DeviceItemPath, selectedPath, StringComparison.OrdinalIgnoreCase));
            if (entry != null)
            {
                return true;
            }

            selection = NetworkInterfaceSelectionResult.Failed(
                role + " interface selection succeeded but the DeviceItem could not be resolved: " + resolvedPath,
                selection.CandidateCount);
            return false;
        }

        private static void CollectNetworkInterfaceEntriesRecursive(
            Assembly asm,
            object deviceItem,
            string pathPrefix,
            List<NetworkInterfaceDiscoveryEntry> found)
        {
            if (deviceItem == null)
            {
                return;
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(deviceItem, "Name") ?? "?";
            var path = DeviceItemPathHelper.BuildChildPath(pathPrefix, name);

            if (GetNetworkInterface(asm, deviceItem) is { } nif
                && TryGetNodeFromInterface(nif, 0, out var node, out _))
            {
                TryGetNodeAttributeString(node, "Address", out var address);
                found.Add(new NetworkInterfaceDiscoveryEntry
                {
                    DeviceItemPath = path,
                    DeviceItem = deviceItem,
                    NetworkInterface = nif,
                    Node = node,
                    ConnectedSubnetName = TryGetConnectedSubnetName(node),
                    Address = address,
                    HasIoSystem = !string.IsNullOrEmpty(TryGetConnectedIoSystemName(nif)),
                    InterfaceType = GetPropertyValue(nif, "InterfaceType")?.ToString()
                });
            }

            if (GetPropertyValue(deviceItem, "DeviceItems") is IEnumerable children)
            {
                foreach (var child in AsEnumerable(children).OfType<object>())
                {
                    if (child != null)
                    {
                        CollectNetworkInterfaceEntriesRecursive(asm, child, path, found);
                    }
                }
            }
        }
    }
}
