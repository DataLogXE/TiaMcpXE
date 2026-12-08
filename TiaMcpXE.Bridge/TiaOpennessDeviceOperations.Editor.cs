// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Opens the "Devices &amp; networks" editor (manual "Open the Devices &amp; networks editor"): <c>Project.ShowHwEditor(View)</c>
    /// without a device, <c>Device.ShowInEditor(View)</c> for one device; View is Topology, Network or Device.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        public static object ShowDevicesAndNetworksEditor(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string view)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var viewName = string.IsNullOrWhiteSpace(view) ? "Network" : view.Trim();
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                TiaOpennessPlcSoftwareOperations.ShowInEditor(project, viewName, "the Devices & networks editor", "ShowHwEditor");
                return new { opened = true, view = viewName, device = (string)null };
            }

            if (!TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + deviceKey.Trim() + ". " + hint,
                    "TiaDevice(list) shows the station names.");
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? deviceKey.Trim();
            TiaOpennessPlcSoftwareOperations.ShowInEditor(device, viewName, "device '" + name + "'");
            return new { opened = true, view = viewName, device = name };
        }
    }
}
