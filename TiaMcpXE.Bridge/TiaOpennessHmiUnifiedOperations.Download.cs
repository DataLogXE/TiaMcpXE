// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Download of a WinCC Unified device through the DownloadProvider of its HMI runtime device item. The target is
    /// always the local WinCC Unified (simulation) runtime: non-loopback target addresses are refused.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        public static object DownloadSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string mode,
            string pcInterface,
            string targetInterface,
            string targetAddress,
            string downloadOptions,
            string dryRun)
        {
            const string method = "tia.project.hmi_unified.software.download";
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device is required for " + method + ".");
            }

            if (string.IsNullOrWhiteSpace(targetAddress))
            {
                throw new ArgumentException(
                    "args.targetAddress is required for " + method + "; use 127.0.0.1 for the local WinCC Unified simulation runtime.");
            }

            // Hard rule: only the local simulation runtime. Real devices on the network are never a download target.
            if (!TiaOpennessDownloadSupport.IsLoopbackTarget(targetAddress))
            {
                throw new ArgumentException(
                    "targetAddress " + targetAddress.Trim() + " is not a loopback address. Downloads go only to the local "
                    + "WinCC Unified simulation runtime (127.0.0.1); network targets are always refused.");
            }

            var plan = !string.Equals((dryRun ?? "true").Trim(), "false", StringComparison.OrdinalIgnoreCase);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey.Trim() + ". " + hint);
            }

            var engineering = tiaPortalType.Assembly;
            var providerType = engineering.GetType("Siemens.Engineering.Download.DownloadProvider", true);
            var (itemPath, provider) = FindDownloadProvider(device, providerType)
                ?? throw new InvalidOperationException("No device item of " + deviceKey.Trim() + " offers a DownloadProvider.");

            var configuration = GetProperty(provider, "Configuration");
            var modes = EnumerateComposition(GetProperty(configuration, "Modes")).Cast<object>().ToList();
            if (modes.Count == 0)
            {
                throw NoDownloadModes(device, itemPath);
            }

            var modeName = string.IsNullOrWhiteSpace(mode) ? "PN/IE" : mode.Trim();
            var configurationMode = modes.FirstOrDefault(m => string.Equals(ObjectName(m), modeName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException(
                    "Mode '" + modeName + "' not offered. Available: " + string.Join(", ", modes.Select(ObjectName)) + ".");

            var pcInterfaces = EnumerateComposition(GetProperty(configurationMode, "PcInterfaces")).Cast<object>().ToList();
            var pc = SelectPcInterface(pcInterfaces, pcInterface)
                ?? throw new ArgumentException(
                    (string.IsNullOrWhiteSpace(pcInterface)
                        ? "No loopback PC interface found; pass pcInterface explicitly (only an adapter isolated from real devices)."
                        : "PC interface '" + pcInterface + "' not found.")
                    + " Available: " + string.Join(", ", pcInterfaces.Select(ObjectName)) + ".");

            var targets = EnumerateComposition(GetProperty(pc, "TargetInterfaces")).Cast<object>().ToList();
            var target = string.IsNullOrWhiteSpace(targetInterface)
                ? targets.FirstOrDefault()
                : targets.FirstOrDefault(t => string.Equals(ObjectName(t), targetInterface.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null)
            {
                throw new ArgumentException(
                    "Target interface '" + (targetInterface ?? "(first)") + "' not found on " + ObjectName(pc) + ". Available: "
                    + string.Join(", ", targets.Select(ObjectName)) + ".");
            }

            var optionsType = engineering.GetType("Siemens.Engineering.Download.DownloadOptions", true);
            var options = TiaOpennessDownloadSupport.ParseDownloadOptions(optionsType, downloadOptions);
            var planned = new
            {
                device = ObjectName(device),
                deviceItem = itemPath,
                mode = ObjectName(configurationMode),
                pcInterface = ObjectName(pc),
                targetInterface = ObjectName(target),
                targetAddress = targetAddress.Trim(),
                downloadOptions = options.ToString()
            };

            if (plan)
            {
                return new
                {
                    dryRun = true,
                    planned,
                    availableModes = modes.Select(ObjectName).ToList(),
                    availablePcInterfaces = pcInterfaces.Select(ObjectName).ToList(),
                    availableTargetInterfaces = targets.Select(ObjectName).ToList(),
                    note = "Nothing was downloaded. Call again with dryRun false to download."
                };
            }

            var address = InvokeCreate(GetProperty(target, "Addresses"), targetAddress.Trim());
            var delegateType = engineering.GetType("Siemens.Engineering.Download.DownloadConfigurationDelegate", true);
            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>();
            var pre = TiaOpennessDownloadSupport.CreateDelegate(delegateType, false, log);
            var post = TiaOpennessDownloadSupport.CreateDelegate(delegateType, true, log);
            var download = providerType.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Download" && m.GetParameters().Length == 5)
                ?? throw new InvalidOperationException("DownloadProvider.Download(IConfiguration, ConfigurationAddress, ...) not found.");
            var result = download.Invoke(provider, new[] { target, address, pre, post, options });
            var messages = DescribeDownloadMessages(GetProperty(result, "Messages"), 0);
            var connectFailed = System.Text.Json.JsonSerializer.Serialize(messages).IndexOf("Connect to module", StringComparison.OrdinalIgnoreCase) >= 0;

            return new
            {
                dryRun = false,
                planned,
                state = Convert.ToString(GetProperty(result, "State")),
                errorCount = GetProperty(result, "ErrorCount"),
                warningCount = GetProperty(result, "WarningCount"),
                messages,
                hint = connectFailed
                    ? "TIA could not reach the HMI runtime. The local WinCC Unified simulation must run (WinCC Unified Runtime "
                        + "started, simulation enabled) and be reachable on a loopback adapter (pcInterface); a LAN or PLCSIM adapter "
                        + "does not work. List the adapters with TiaHmiUnified(downloadInfo, software)."
                    : null,
                configurations = log.Select(e => (object)new { phase = e.Phase, type = e.Type, message = e.Message, action = e.Action, value = e.Value, options = e.Options }).ToList()
            };
        }

        /// <summary>True for a SIMATIC PC station (WinCC Unified PC RT lives in one).</summary>
        internal static bool IsPcStation(object device)
        {
            return string.Equals(TiaOpennessProjectOperations.GetStringProperty(device, "TypeIdentifier"), "System:Device.PC", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The HMI item of a PC station returns a DownloadProvider without connection modes, and the Stationmanager,
        /// which the V21 help ("Downloading PC System") names as the download path of a PC station, offers none; the PC interface
        /// assignment exists only from PC station version 2.x ("Assigning PC interface"). Openness cannot download such a station.
        /// </summary>
        internal const string PcStationDownloadLimit =
            "Openness V21 offers no download path for this PC station: its WinCC Unified PC RT item returns a DownloadProvider "
            + "without connection modes, and the Stationmanager, through which Openness downloads a PC station, offers no "
            + "DownloadProvider (SIMATIC PC station V1.0; the PC interface assignment that a local download needs exists only "
            + "from PC station version 2.x). This is a TIA Portal Openness limit, not a wrong argument; retrying does not help.";

        private static TiaMcpException NoDownloadModes(object device, string itemPath)
        {
            return IsPcStation(device)
                ? new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    PcStationDownloadLimit,
                    "Download the PC station by hand in TIA Portal (select the station, Download to device, PG/PC interface of the "
                    + "local runtime). Compile and all other TiaHmiUnified operations work on this station.")
                : new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "The DownloadProvider of '" + itemPath + "' offers no connection mode, so TIA Portal has no download path to this device.",
                    "Check the device's interfaces and its PG/PC assignment in TIA Portal; TiaHmiUnified(downloadInfo, software) lists the modes.");
        }

        /// <summary>First device item (depth first) of the station that returns a DownloadProvider, with its path.</summary>
        private static (string Path, object Provider)? FindDownloadProvider(object device, Type providerType)
        {
            (string, object)? Visit(object item, string path, int depth)
            {
                foreach (var child in EnumerateComposition(GetProperty(item, "DeviceItems")))
                {
                    var childPath = path.Length == 0 ? ObjectName(child) : path + "/" + ObjectName(child);
                    var provider = TiaOpennessDeviceOperations.InvokeGetGenericService(child, providerType);
                    if (provider != null)
                    {
                        return (childPath, provider);
                    }

                    if (depth + 1 < 8)
                    {
                        var nested = Visit(child, childPath, depth + 1);
                        if (nested != null)
                        {
                            return nested;
                        }
                    }
                }

                return null;
            }

            return Visit(device, string.Empty, 0);
        }

        /// <summary>
        /// PC interface by name (case-insensitive). Without a name only a loopback adapter (name contains "Loopback") is
        /// chosen automatically: other adapters, including the PLCSIM virtual adapter, may be bridged into a network with
        /// real devices, so they are never picked by default. Null when nothing matches.
        /// </summary>
        internal static object SelectPcInterface(IList<object> pcInterfaces, string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                return pcInterfaces.FirstOrDefault(p => string.Equals(ObjectName(p), name.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            return pcInterfaces.FirstOrDefault(p => ObjectName(p).IndexOf("Loopback", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static List<object> DescribeDownloadMessages(object messages, int depth)
        {
            return EnumerateComposition(messages).Cast<object>()
                .Select(m => (object)new
                {
                    state = Convert.ToString(GetProperty(m, "State")),
                    message = TiaOpennessProjectOperations.GetStringProperty(m, "Message"),
                    messages = depth + 1 < 6 ? DescribeDownloadMessages(GetProperty(m, "Messages"), depth + 1) : null
                })
                .ToList();
        }
    }
}
