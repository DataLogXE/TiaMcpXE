// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>PlcSoftware resolution: station key, PLC software / CPU name, or the only PLC of the project.</summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private static object ResolvePlcSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod)
        {
            return ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod, out _);
        }

        /// <summary>
        /// Resolves the PlcSoftware for <paramref name="deviceKey"/>: a station (fast path), otherwise the PLC software or CPU
        /// name, and without a key the only PLC of the project (reported as defaulted <c>device</c>).
        /// </summary>
        private static object ResolvePlcSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod,
            out string deviceName)
        {
            return ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod, out deviceName, out _);
        }

        private static object ResolvePlcSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod,
            out string deviceName,
            out string projectName)
        {
            var plcSoftware = ResolveWholePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod, out deviceName, out projectName);
            return ApplyUnitScope(plcSoftware, deviceName);
        }

        /// <summary>As <see cref="ResolvePlcSoftware(object, Type, string, string, string, out string, out string)"/>, but never a software unit.</summary>
        private static object ResolveWholePlcSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod,
            out string deviceName,
            out string projectName)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            projectName = TiaOpennessProjectOperations.GetStringProperty(project, "Name");
            var scope = PlcSoftwareCandidateSelector.SplitScope(deviceKey, out var key);
            var candidates = CollectPlcSoftwareCandidates(project, tiaPortalType);
            var infos = candidates.Select(c => c.Info).ToList();
            if (!string.IsNullOrEmpty(key) && scope != PlcSoftwareCandidateSelector.ScopePlc)
            {
                if (TiaOpennessDeviceOperations.TryFindDeviceInProject(project, key, out var station, out var stationHint))
                {
                    deviceName = TiaOpennessProjectOperations.GetStringProperty(station, "Name") ?? key;
                    if (scope == null)
                    {
                        PlcSoftwareCandidateSelector.EnsureStationKeyUnambiguous(infos, key, deviceName);
                    }

                    var stationName = deviceName;
                    return CachedPlcSoftware(project, station, "station", () => new List<object> { ResolvePlcSoftwareOnStation(station, stationName, tiaPortalType) })[0];
                }

                if (scope == PlcSoftwareCandidateSelector.ScopeStation)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Station not found: " + key + ". " + stationHint,
                        "TiaDevice(list) shows the station names.");
                }
            }

            var index = PlcSoftwareCandidateSelector.Select(infos, key, out var matchedBy, scope == PlcSoftwareCandidateSelector.ScopePlc);
            var selected = candidates[index];
            deviceName = selected.Info.DeviceName;
            if (matchedBy == "default")
            {
                TiaMcpCallContext.RecordDefault("device", selected.Info.DevicePath);
            }

            TiaMcpCallContext.AddNotice(PlcSoftwareCandidateSelector.DescribeMatch(selected.Info, key, matchedBy));
            return selected.PlcSoftware;
        }

        /// <summary>PlcSoftware of a station for other operation classes; throws NO_PLC_SOFTWARE when it has no CPU.</summary>
        internal static object FindPlcSoftwareOnStation(object station, string stationName, Type tiaPortalType)
        {
            return ResolvePlcSoftwareOnStation(station, stationName, tiaPortalType);
        }

        private static object ResolvePlcSoftwareOnStation(object station, string stationName, Type tiaPortalType)
        {
            var plcSwType = ResolvePlcSoftwareType(tiaPortalType.Assembly, station);
            if (plcSwType == null)
            {
                throw new InvalidOperationException("Type Siemens.Engineering.SW.PlcSoftware not found in Openness assembly.");
            }

            // S7-1500 stations attach PlcSoftware via SoftwareContainer.Software, not as a direct service.
            var sw = GetGenericService(station, plcSwType)
                ?? WalkDeviceItemTree(station, o => GetGenericService(o, plcSwType))
                ?? TiaOpennessDeviceOperations.TryResolvePlcSoftwareFromDeviceViaSoftwareContainer(station, plcSwType, tiaPortalType.Assembly)
                ?? TiaOpennessDeviceOperations.TryResolvePlcSoftwareFromDeviceViaSoftwareContainer(station, plcSwType, plcSwType.Assembly);
            if (sw == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NoPlcSoftware,
                    "PlcSoftware not found on device '" + stationName + "'. The device must contain a PLC CPU.",
                    "Omit device to use the only PLC of the project, or pass the station that contains the CPU (TiaDevice(list)).");
            }

            return sw;
        }

        internal sealed class PlcSoftwareCandidate
        {
            public PlcSoftwareCandidateInfo Info;
            public object PlcSoftware;
        }

        private static List<PlcSoftwareCandidate> CollectPlcSoftwareCandidates(object project, Type tiaPortalType)
        {
            var result = new List<PlcSoftwareCandidate>();
            Type plcSwType = null;
            foreach (var (device, parentPath) in TiaOpennessDeviceOperations.EnumerateAllProjectDevices(project))
            {
                plcSwType = plcSwType ?? ResolvePlcSoftwareType(tiaPortalType.Assembly, device);
                if (plcSwType == null)
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(device, "Name");
                var isGrouped = !string.IsNullOrEmpty(parentPath)
                    && parentPath != TiaOpennessDeviceOperations.UnassignedPathLabel
                    && parentPath != TiaOpennessDeviceOperations.UngroupedDevicesPathLabel;
                var swType = plcSwType;
                var found = CachedPlcSoftware(project, device, "all",
                    () => TiaOpennessDeviceOperations.CollectPlcSoftwareUnderDeviceStation(device, swType, tiaPortalType.Assembly));
                foreach (var sw in found)
                {
                    result.Add(new PlcSoftwareCandidate
                    {
                        PlcSoftware = sw,
                        Info = new PlcSoftwareCandidateInfo
                        {
                            DeviceName = name,
                            DevicePath = isGrouped ? parentPath + "/" + name : name,
                            PlcName = TiaOpennessProjectOperations.GetStringProperty(sw, "Name"),
                            CpuName = TryGetCpuName(sw)
                        }
                    });
                }
            }

            return result;
        }

        private static readonly object PlcSoftwareCacheGate = new object();
        private static readonly Dictionary<string, List<object>> PlcSoftwareCache = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// PlcSoftware objects of one station from a per-worker cache: walking the device item tree with two GetService calls
        /// per item took 1.4 s on every PLC software call in a project with one PLC and one HMI (live measurement
        ///). The key holds the project path, the station name (unique in a project) and its number of top-level
        /// device items, so plugging or removing a CPU, a software PLC or an HMI runtime collects again; a cached PlcSoftware that TIA
        /// deleted (project closed, station deleted) no longer answers Name and is collected again too.
        /// </summary>
        private static List<object> CachedPlcSoftware(object project, object station, string purpose, Func<List<object>> collect)
        {
            var key = PlcSoftwareCacheKey(project, station, purpose);
            if (key != null)
            {
                lock (PlcSoftwareCacheGate)
                {
                    if (PlcSoftwareCache.TryGetValue(key, out var cached) && cached.All(IsLivePlcSoftware))
                    {
                        return cached;
                    }

                    PlcSoftwareCache.Remove(key);
                }
            }

            var collected = collect() ?? new List<object>();
            // Stations without a PLC (HMI, IO devices) are cached as empty lists: they had the deepest trees to walk.
            if (key != null && collected.All(sw => sw != null))
            {
                lock (PlcSoftwareCacheGate)
                {
                    PlcSoftwareCache[key] = collected;
                }
            }

            return collected;
        }

        private static string PlcSoftwareCacheKey(object project, object station, string purpose)
        {
            var projectPath = TiaOpennessProjectLibraryOperations.GetProjectPathString(project);
            var stationName = TiaOpennessProjectOperations.GetStringProperty(station, "Name");
            if (string.IsNullOrEmpty(projectPath) || string.IsNullOrEmpty(stationName))
            {
                return null;
            }

            var itemCount = 0;
            if (TiaOpennessDeviceOperations.GetPropertyValue(station, "DeviceItems") is IEnumerable items)
            {
                foreach (var unused in items)
                {
                    itemCount++;
                }
            }

            return projectPath + "|" + stationName + "|" + itemCount + "|" + purpose;
        }

        private static bool IsLivePlcSoftware(object plcSoftware)
        {
            try
            {
                return TiaOpennessProjectOperations.GetStringProperty(plcSoftware, "Name") != null;
            }
            catch (TargetInvocationException)
            {
                // Openness throws EngineeringObjectDisposedException for a deleted object: the entry is stale.
                return false;
            }
        }

        /// <summary>CPU device item name via PlcSoftware.Parent (SoftwareContainer) → Parent (DeviceItem).</summary>
        private static string TryGetCpuName(object plcSoftware)
        {
            var container = TiaOpennessDeviceOperations.GetPropertyValue(plcSoftware, "Parent");
            var deviceItem = TiaOpennessDeviceOperations.GetPropertyValue(container, "Parent");
            return TiaOpennessProjectOperations.GetStringProperty(deviceItem, "Name");
        }
    }
}
