// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Device-key conventions for TiaNetworkProvision, aligned with <c>TiaDevice(list)</c>:
    /// grouped stations use <c>groupPath/stationName</c>; ungrouped stations use the plain name.
    /// </summary>
    internal static class TiaNetworkProvisionKeys
    {
        /// <summary>
        /// Returns the canonical device key for a station entry from <see cref="TiaOpennessDeviceOperations.CollectStations"/>.
        /// <paramref name="stationPath"/> is already <c>groupPath/name</c> when the station is grouped.
        /// </summary>
        public static string ResolveStationDeviceKey(string stationPath, string stationName)
        {
            if (!string.IsNullOrEmpty(stationPath))
            {
                return stationPath;
            }

            return stationName ?? string.Empty;
        }

        /// <summary>Splits a device key into group path and station name for status responses.</summary>
        public static void SplitDeviceKey(string deviceKey, string deviceName, out string groupPath, out string name)
        {
            name = deviceName ?? string.Empty;
            groupPath = string.Empty;

            if (string.IsNullOrEmpty(deviceKey))
            {
                return;
            }

            if (!string.IsNullOrEmpty(name)
                && deviceKey.Length > name.Length + 1
                && deviceKey.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase))
            {
                groupPath = deviceKey.Substring(0, deviceKey.Length - name.Length - 1);
                return;
            }

            var lastSlash = deviceKey.LastIndexOf('/');
            if (lastSlash >= 0)
            {
                groupPath = deviceKey.Substring(0, lastSlash);
                name = deviceKey.Substring(lastSlash + 1);
            }
            else
            {
                name = deviceKey;
            }
        }
    }
}
