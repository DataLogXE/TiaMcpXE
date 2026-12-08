// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Dynamic attributes of the PROFINET objects below a network interface that are no DeviceItems (V21 "Accessing
    /// attributes of IoController", "... of IoConnector", "Accessing attributes of an I/O device interface"): SyncRole of the
    /// IoController, RtClass and update/watchdog times of the IoConnector, isochronous Ti/To of the IoSystem.
    /// </summary>
    internal static partial class TiaOpennessNetworkOperations
    {
        private static readonly string[] IoAttributeTargets = { "ioController", "ioConnector", "ioSystem" };

        public static object NetworkIoAttributesGet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string target,
            int? index,
            string ioSystemNameOrIndex,
            string attributeNames)
        {
            var resolved = ResolveIoAttributeTarget(
                asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, target, index, ioSystemNameOrIndex,
                out var kind, out var selectedIndex);
            var selected = PlcObjectSelection.ParseList(attributeNames);
            var attributes = TiaOpennessDeviceOperations.CollectDeviceItemDynamicAttributes(resolved, selected.Count > 0 ? selected : null);
            return new
            {
                deviceItemPath,
                target = kind,
                index = selectedIndex,
                name = TiaOpennessProjectOperations.GetStringProperty(resolved, "Name"),
                attributeCount = attributes.Count,
                attributes
            };
        }

        public static object NetworkIoAttributesSet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string target,
            int? index,
            string ioSystemNameOrIndex,
            string attributesJson)
        {
            JsonObject attributes;
            try
            {
                attributes = JsonNode.Parse(attributesJson ?? string.Empty) as JsonObject;
            }
            catch (Exception ex)
            {
                throw new ArgumentException("attributesJson is not valid JSON: " + ex.Message, ex);
            }

            if (attributes == null || attributes.Count == 0)
            {
                throw new ArgumentException("attributesJson must be a non-empty JSON object, e.g. {\"SyncRole\":\"SyncMaster\"}.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var resolved = ResolveIoAttributeTarget(
                asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, target, index, ioSystemNameOrIndex,
                out var kind, out var selectedIndex);
            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "Set " + kind + " attributes",
                () =>
                {
                    var rejected = false;
                    var results = TiaOpennessDeviceOperations.ApplyDeviceItemAttributeWrites(resolved, attributes, ref rejected);
                    var ok = results.Count(TiaOpennessDeviceOperations.ResultRowIsOk);
                    return new
                    {
                        deviceItemPath,
                        target = kind,
                        index = selectedIndex,
                        attributeResults = results,
                        summary = "Attributes ok/fail: " + ok + "/" + (results.Count - ok) + "."
                    };
                });
        }

        private static object ResolveIoAttributeTarget(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string target,
            int? index,
            string ioSystemNameOrIndex,
            out string kind,
            out int selectedIndex)
        {
            if (string.IsNullOrWhiteSpace(deviceKey) || string.IsNullOrWhiteSpace(deviceItemPath))
            {
                throw new ArgumentException("device and deviceItemPath (the PROFINET interface) are required.");
            }

            kind = IoAttributeTargets.FirstOrDefault(t => string.Equals(t, (target ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("target must be one of " + string.Join(", ", IoAttributeTargets) + ".");
            selectedIndex = index ?? 0;

            if (kind == "ioSystem")
            {
                if (!TryResolveIoSystem(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, ioSystemNameOrIndex, out var io, out var hint))
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "IO system not found. " + hint, "TiaNetworkIoSystem(list) shows the IO systems the interface owns.");
                }

                return io;
            }

            var nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "'" + deviceItemPath + "' has no NetworkInterface.", "Pass the PROFINET interface DeviceItem.");
            var composition = kind == "ioController" ? "IoControllers" : "IoConnectors";
            var items = (GetPropertyValue(nif, composition) as IEnumerable)?.Cast<object>().Where(o => o != null).ToList() ?? new List<object>();
            if (items.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "'" + deviceItemPath + "' has no " + (kind == "ioController" ? "IoController (it is no IO controller interface)" : "IoConnector (it is no IO device interface)") + ".",
                    kind == "ioController" ? "Use the PROFINET interface of the CPU." : "Use the PROFINET interface of the IO device (e.g. the interface module).");
            }

            if (selectedIndex < 0 || selectedIndex >= items.Count)
            {
                throw new ArgumentException("index " + selectedIndex + " is out of range; '" + deviceItemPath + "' has " + items.Count + " " + composition + ".");
            }

            return items[selectedIndex];
        }
    }
}
