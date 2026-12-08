// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Hardware inventory for TiaProject(compatibility): every station with the catalog types (order number and
    /// firmware) of its modules, so the catalog of another TIA Portal version can be asked whether it knows them.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private const int InventoryMaxDepth = 4;

        public static object ListProjectHardwareTypes(object tiaPortalInstance, Type tiaPortalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var stations = new List<object>();
            using (var listed = JsonDocument.Parse(JsonSerializer.Serialize(ListDevices(tiaPortalInstance, tiaPortalType, projectKey))))
            {
                foreach (var entry in listed.RootElement.GetProperty("items").EnumerateArray())
                {
                    var name = entry.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (string.IsNullOrEmpty(name) || !TryFindDeviceInProject(project, name, out var device, out _))
                    {
                        continue;
                    }

                    var types = new List<KeyValuePair<string, string>>();
                    CollectCatalogTypes(device, 0, types);
                    stations.Add(new
                    {
                        device = name,
                        softwareKind = entry.TryGetProperty("softwareKind", out var k) ? k.GetString() : null,
                        types = types
                            .GroupBy(t => t.Value, StringComparer.OrdinalIgnoreCase)
                            .Select(g => new { typeIdentifier = g.Key, count = g.Count(), items = g.Select(t => t.Key).Take(5).ToArray() })
                            .ToArray()
                    });
                }
            }

            return new
            {
                project = TiaOpennessProjectOperations.GetStringProperty(project, "Name"),
                stationCount = stations.Count,
                stations
            };
        }

        /// <summary>Name and TypeIdentifier of every DeviceItem below <paramref name="node"/> that is a catalog type.</summary>
        private static void CollectCatalogTypes(object node, int depth, List<KeyValuePair<string, string>> types)
        {
            if (node == null || depth > InventoryMaxDepth || !(GetPropertyValue(node, "DeviceItems") is IEnumerable children))
            {
                return;
            }

            foreach (var child in AsEnumerable(children))
            {
                if (child == null)
                {
                    continue;
                }

                var type = TiaOpennessProjectOperations.GetStringProperty(child, "TypeIdentifier");
                if (IsCatalogTypeIdentifier(type))
                {
                    types.Add(new KeyValuePair<string, string>(TiaOpennessProjectOperations.GetStringProperty(child, "Name"), type.Trim()));
                }

                CollectCatalogTypes(child, depth + 1, types);
            }
        }

        /// <summary>True for types a catalog lists by order number or GSD id; System: entries (racks, interfaces) are not.</summary>
        internal static bool IsCatalogTypeIdentifier(string typeIdentifier)
        {
            var type = (typeIdentifier ?? string.Empty).Trim();
            return type.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase)
                || type.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase);
        }
    }
}
