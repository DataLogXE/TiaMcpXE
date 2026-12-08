// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Pure partner-target rules for WinCC Unified HMI integration via HW CommunicationManagement.
    /// ET200SP distributed I/O stations often host PlcSoftware on the station Device, not on the CPU module.
    /// </summary>
    internal static class HmiConnectionPartnerTargetPlanner
    {
        internal const string Et200SpPartnerHint =
            "For distributed I/O stations (ET200SP), omit plcCpuPath or pass the station name; both resolve to the "
            + "station's CPU DeviceItem.";

        /// <summary>
        /// True when <paramref name="path"/> names the station root (PartnerTarget = Device), not a nested DeviceItem.
        /// </summary>
        internal static bool IsStationRootPartnerPath(string deviceName, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(deviceName))
            {
                return false;
            }

            var trimmed = path.Trim().Trim('/', '\\');
            return string.Equals(trimmed, deviceName.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Canonical partner path from user input; no reverse lookup through Openness object references.
        /// </summary>
        internal static string ResolveCanonicalPartnerPath(string deviceName, string explicitPath)
        {
            return DeviceItemPathHelper.ToCanonicalPath(deviceName, explicitPath);
        }

        /// <summary>
        /// Resolved path when the partner is the station Device itself.
        /// </summary>
        internal static string ResolveStationRootPartnerPath(string deviceName)
        {
            return string.IsNullOrWhiteSpace(deviceName) ? string.Empty : deviceName.Trim();
        }

        /// <summary>
        /// Auto-detect: use station root when PlcSoftware is hosted on the Device, not on a CPU DeviceItem.
        /// </summary>
        internal static bool ShouldUseStationAsPartner(bool hostIsStationDevice, int plcSoftwareHostCount)
        {
            return hostIsStationDevice && plcSoftwareHostCount == 1;
        }
    }
}
