// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Online state of PLC CPUs via Openness <c>OnlineProvider</c> (service of the CPU DeviceItem): read the state,
    /// go offline, and guard exports/imports, which Openness rejects while the CPU is online.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private const string OnlineProviderTypeName = "Siemens.Engineering.Online.OnlineProvider";

        public static object GetOnlineStates(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var items = SelectOnlineTargets(tiaPortalInstance, tiaPortalType, projectKey, deviceKey)
                .Select(t =>
                {
                    var state = ReadOnlineState(t.Provider);
                    return (object)new
                    {
                        device = t.Info.DevicePath,
                        plc = t.Info.PlcName,
                        cpu = t.Info.CpuName,
                        state = state ?? "Unknown",
                        isOnline = IsOnlineState(state),
                        primaryState = t.IsRedundant ? ReadStationPartState(t, StationPart.Primary) : null,
                        backupState = t.IsRedundant ? ReadStationPartState(t, StationPart.Backup) : null
                    };
                })
                .ToList();
            return new { count = items.Count, items };
        }

        public static object GoOffline(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var items = new List<object>();
            foreach (var target in SelectOnlineTargets(tiaPortalInstance, tiaPortalType, projectKey, deviceKey))
            {
                var previous = ReadOnlineState(target.Provider);
                var changed = false;
                if (IsOnlineState(previous))
                {
                    var goOffline = target.Provider.GetType().GetMethod("GoOffline", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)
                        ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "OnlineProvider.GoOffline() is not available.");
                    goOffline.Invoke(target.Provider, null);
                    changed = true;
                }

                items.Add(new
                {
                    device = target.Info.DevicePath,
                    cpu = target.Info.CpuName,
                    previousState = previous ?? "Unknown",
                    state = ReadOnlineState(target.Provider) ?? "Unknown",
                    changed
                });
            }

            return new { count = items.Count, items };
        }

        /// <summary>Throws ONLINE_MODE when the CPU of <paramref name="plcSoftware"/> is connected online.</summary>
        private static void EnsurePlcOffline(object plcSoftware, Type tiaPortalType, string deviceName)
        {
            var provider = OnlineProviderOf(plcSoftware, tiaPortalType);
            var state = provider == null ? null : ReadOnlineState(provider);
            if (IsOnlineState(state))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OnlineMode,
                    "PLC '" + deviceName + "' is connected online (state " + state + "); Openness export and import need offline mode.",
                    "Go offline with TiaDevice(goOffline) (or in TIA Portal), then retry.");
            }
        }

        private sealed class OnlineTarget
        {
            public PlcSoftwareCandidateInfo Info;

            /// <summary>OnlineProvider of the CPU, or RHOnlineProvider of the station of an R/H system.</summary>
            public object Provider;

            /// <summary>The CPU with the program; in an R/H system the primary CPU.</summary>
            public object Cpu;

            public bool IsRedundant => Provider.GetType().Name.StartsWith("RHOnlineProvider", StringComparison.Ordinal);
        }

        /// <summary>The part of a station an online connection or a download goes to.</summary>
        internal enum StationPart
        {
            /// <summary>The CPU, in an R/H system the primary CPU.</summary>
            Primary,

            /// <summary>The backup CPU of an R/H system.</summary>
            Backup,

            /// <summary>The configuration of a PC station (its station manager).</summary>
            PcStation
        }

        internal static StationPart ParseStationPart(string text)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "":
                case "primary":
                    return StationPart.Primary;
                case "backup":
                    return StationPart.Backup;
                case "pcstation":
                    return StationPart.PcStation;
                default:
                    throw new ArgumentException("stationPart must be primary, backup or pcStation, got '" + text.Trim() + "'.");
            }
        }

        private static void RequireRedundantForBackup(OnlineTarget target, StationPart part)
        {
            if (part == StationPart.Backup && !target.IsRedundant)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "'" + target.Info.DevicePath + "' is no R/H system; it has no backup CPU.",
                    "Leave stationPart out for a single CPU.");
            }
        }

        private static string ReadStationPartState(OnlineTarget target, StationPart part)
        {
            return target.IsRedundant
                ? TryGetProperty(target.Provider, part == StationPart.Backup ? "BackupState" : "PrimaryState")?.ToString()
                : ReadOnlineState(target.Provider);
        }

        private static List<OnlineTarget> SelectOnlineTargets(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var candidates = CollectPlcSoftwareCandidates(project, tiaPortalType);
            if (!string.IsNullOrWhiteSpace(deviceKey))
            {
                candidates = new List<PlcSoftwareCandidate>
                {
                    candidates[PlcSoftwareCandidateSelector.Select(candidates.Select(c => c.Info).ToList(), deviceKey, out _)]
                };
            }

            return candidates
                .Select(c => new OnlineTarget
                {
                    Info = c.Info,
                    Provider = OnlineProviderOf(c.PlcSoftware, tiaPortalType),
                    Cpu = CpuOf(c.PlcSoftware)
                })
                .Where(t => t.Provider != null)
                .ToList();
        }

        /// <summary>
        /// The provider of the station for an R/H system, else that of the CPU. The station is asked first: the CPUs of an R/H
        /// system offer an OnlineProvider too, but it knows no backup CPU.
        /// </summary>
        private static object OnlineProviderOf(object plcSoftware, Type tiaPortalType)
        {
            var redundant = RedundantOnlineProviderOf(plcSoftware, tiaPortalType);
            if (redundant != null)
            {
                return redundant;
            }

            var providerType = tiaPortalType.Assembly.GetType(OnlineProviderTypeName, false);
            if (providerType == null)
            {
                return null;
            }

            var cpu = CpuOf(plcSoftware);
            return cpu == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, providerType);
        }

        /// <summary>PlcSoftware (or a software unit) -> SoftwareContainer -> CPU DeviceItem.</summary>
        private static object CpuOf(object plcSoftware)
        {
            var container = TiaOpennessDeviceOperations.GetPropertyValue(PlcSoftwareOf(plcSoftware), "Parent");
            return TiaOpennessDeviceOperations.GetPropertyValue(container, "Parent");
        }

        /// <summary>State of the CPU; for an R/H system the state of the CPU that is online, else that of the primary CPU.</summary>
        private static string ReadOnlineState(object provider)
        {
            if (provider?.GetType().GetProperty("PrimaryState", BindingFlags.Instance | BindingFlags.Public) != null)
            {
                var backup = TryGetProperty(provider, "BackupState")?.ToString();
                return IsOnlineState(backup) ? backup : TryGetProperty(provider, "PrimaryState")?.ToString();
            }

            return provider?.GetType().GetProperty("State", BindingFlags.Instance | BindingFlags.Public)?.GetValue(provider, null)?.ToString();
        }

        /// <summary>Online and Connecting block Openness export/import; Offline, NotReachable etc. do not.</summary>
        private static bool IsOnlineState(string state)
        {
            return string.Equals(state, "Online", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state, "Connecting", StringComparison.OrdinalIgnoreCase);
        }
    }
}
