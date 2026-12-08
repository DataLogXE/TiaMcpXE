// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>Openness §5.10.3–5.10.4: <c>PlugMove</c>, <c>PlugCopy</c>, <c>GetPlugLocations</c> on <c>HardwareObject</c>.</summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        /// <summary>Move a plugged <c>DeviceItem</c> to <paramref name="positionNumber"/> via <c>HardwareObject.PlugMove</c>.</summary>
        public static object PlugMoveDeviceItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string parentDeviceItemPath,
            int? positionNumber,
            string siblingDeviceItemPath)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device_item.plug_move.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.plug_move.");
            }

            var sib = (siblingDeviceItemPath ?? string.Empty).Trim();
            if (!positionNumber.HasValue && string.IsNullOrEmpty(sib))
            {
                throw new ArgumentException(
                    "Either args.positionNumber or args.siblingDeviceItemPath (target slot) is required for tia.project.device_item.plug_move.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "PlugMove device item",
                () =>
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance,
                            tiaPortalType,
                            projectKey,
                            dk,
                            dip,
                            out var moduleItem,
                            out var modHint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + modHint);
                    }

                    var pos = positionNumber ?? 0;
                    if (!positionNumber.HasValue)
                    {
                        if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                                tiaPortalInstance,
                                tiaPortalType,
                                projectKey,
                                dk,
                                sib,
                                out var siblingItem,
                                out var sHint))
                        {
                            throw new InvalidOperationException("Sibling DeviceItem not found. " + sHint);
                        }

                        if (!TryGetDeviceItemPositionNumber(siblingItem, out pos))
                        {
                            throw new InvalidOperationException(
                                "Sibling has no readable PositionNumber; pass args.positionNumber explicitly.");
                        }
                    }

                    var hosts = BuildPlugHardwareHostCandidates(
                        tiaPortalInstance,
                        tiaPortalType,
                        projectKey,
                        dk,
                        moduleItem,
                        parentDeviceItemPath,
                        project);
                    if (hosts.Count == 0)
                    {
                        throw new InvalidOperationException(
                            "No PlugMove host candidates; set args.parentDeviceItemPath (e.g. Rack or station Device).");
                    }

                    Exception lastFail = null;
                    foreach (var hw in hosts)
                    {
                        if (hw == null)
                        {
                            continue;
                        }

                        if (!TryHardwareCanPlugMove(hw, moduleItem, pos, out var canReason))
                        {
                            lastFail = new InvalidOperationException(
                                "Host '"
                                + DescribePlugHost(hw)
                                + "': CanPlugMove not available or false — "
                                + (canReason ?? "?"));
                            continue;
                        }

                        if (!TryHardwarePlugMove(hw, moduleItem, pos, out var moved, out var err))
                        {
                            lastFail = new InvalidOperationException(
                                "Host '" + DescribePlugHost(hw) + "': PlugMove failed — " + (err ?? "?"));
                            continue;
                        }

                        var movedName = TiaOpennessProjectOperations.GetStringProperty(moved ?? moduleItem, "Name");
                        return new
                        {
                            moved = true,
                            deviceItemPath = dip,
                            positionNumber = pos,
                            resultName = movedName,
                            siblingDeviceItemPath = string.IsNullOrEmpty(sib) ? null : sib,
                            plugMoveHost = DescribePlugHost(hw)
                        };
                    }

                    throw WrapPlugMoveCopyHostFailures(lastFail, "PlugMove failed for all host candidates.");
                });
        }

        /// <summary>Copy a <c>DeviceItem</c> into a free slot via <c>HardwareObject.PlugCopy</c>.</summary>
        public static object PlugCopyDeviceItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string parentDeviceItemPath,
            int positionNumber)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device_item.plug_copy.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.plug_copy.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "PlugCopy device item",
                () =>
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance,
                            tiaPortalType,
                            projectKey,
                            dk,
                            dip,
                            out var sourceItem,
                            out var srcHint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + srcHint);
                    }

                    var hosts = BuildPlugHardwareHostCandidates(
                        tiaPortalInstance,
                        tiaPortalType,
                        projectKey,
                        dk,
                        sourceItem,
                        parentDeviceItemPath,
                        project);
                    if (hosts.Count == 0)
                    {
                        throw new InvalidOperationException(
                            "No PlugCopy host candidates; set args.parentDeviceItemPath.");
                    }

                    Exception lastFail = null;
                    foreach (var hw in hosts)
                    {
                        if (hw == null)
                        {
                            continue;
                        }

                        if (!TryHardwareCanPlugCopy(hw, sourceItem, positionNumber, out var canReason))
                        {
                            lastFail = new InvalidOperationException(
                                "Host '"
                                + DescribePlugHost(hw)
                                + "': CanPlugCopy not available or false — "
                                + (canReason ?? "?"));
                            continue;
                        }

                        if (!TryHardwarePlugCopy(hw, sourceItem, positionNumber, out var copy, out var err))
                        {
                            lastFail = new InvalidOperationException(
                                "Host '" + DescribePlugHost(hw) + "': PlugCopy failed — " + (err ?? "?"));
                            continue;
                        }

                        return new
                        {
                            copied = true,
                            sourceDeviceItemPath = dip,
                            positionNumber,
                            copyName = TiaOpennessProjectOperations.GetStringProperty(copy, "Name"),
                            copyTypeIdentifier = TiaOpennessProjectOperations.GetStringProperty(copy, "TypeIdentifier"),
                            plugCopyHost = DescribePlugHost(hw)
                        };
                    }

                    throw WrapPlugMoveCopyHostFailures(lastFail, "PlugCopy failed for all host candidates.");
                });
        }

        /// <summary>
        /// Lists <c>GetPlugLocations</c> on a <c>HardwareObject</c> (free slots).
        /// Returns <c>suggestedPlugParentDeviceItemPath</c> for use as <c>parentDeviceItemPath</c> on PlugMove/PlugCopy.
        /// </summary>
        public static object ListPlugLocations(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string parentDeviceItemPath)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device_item.plug_locations.list.");
            }

            var parentPath = (parentDeviceItemPath ?? "Rack").Trim();
            if (string.IsNullOrEmpty(parentPath))
            {
                parentPath = "Rack";
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            var isDefaultRack = string.Equals(parentPath, "Rack", StringComparison.OrdinalIgnoreCase);
            List<object> rows;
            if (TiaOpennessNetworkOperations.TryFindDeviceItem(
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey,
                    dk,
                    parentPath,
                    out var parentItem,
                    out var hint))
            {
                if (!TryInvokeGetPlugLocations(parentItem, out rows, out var err))
                {
                    throw new InvalidOperationException("GetPlugLocations not available: " + (err ?? "?"));
                }
            }
            else if (isDefaultRack)
            {
                // S7-1500 stations have no item named Rack (the rail is e.g. Rail_0); probe the top-level items below.
                parentItem = null;
                rows = new List<object>();
            }
            else
            {
                throw new InvalidOperationException("Parent DeviceItem not found. " + hint);
            }

            var hostLabel = (parentItem != null ? TiaOpennessProjectOperations.GetStringProperty(parentItem, "Name") : null)
                ?? parentPath;
            var usedFallbackTopLevelItem = false;

            // Default Rack path often yields no slots while slots exist under another top-level DeviceItem — probe siblings.
            if (rows.Count == 0
                && isDefaultRack
                && TryFindDeviceInProject(project, dk, out var stationForFallback, out _))
            {
                if (GetPropertyValue(stationForFallback, "DeviceItems") is IEnumerable topItems)
                {
                    foreach (var child in AsEnumerable(topItems))
                    {
                        if (child == null || ReferenceEquals(child, parentItem))
                        {
                            continue;
                        }

                        if (!TryInvokeGetPlugLocations(child, out var altRows, out _) || altRows.Count <= 0)
                        {
                            continue;
                        }

                        rows = altRows;
                        hostLabel = TiaOpennessProjectOperations.GetStringProperty(child, "Name") ?? hostLabel;
                        usedFallbackTopLevelItem = true;
                        break;
                    }
                }
            }

            var suggestedPlugParentDeviceItemPath = usedFallbackTopLevelItem
                ? (!string.IsNullOrEmpty(hostLabel) ? hostLabel : parentPath)
                : parentPath;

            return new
            {
                deviceKey = dk,
                parentDeviceItemPath = parentPath,
                plugLocationsHostName = hostLabel,
                suggestedPlugParentDeviceItemPath,
                usedFallbackTopLevelDeviceItem = usedFallbackTopLevelItem,
                count = rows.Count,
                items = rows.ToArray(),
                summary = "Free plug locations: " + rows.Count
                    + (usedFallbackTopLevelItem ? " (host item: " + hostLabel + ")" : string.Empty)
            };
        }

        /// <summary>
        /// Appended when every PlugMove/PlugCopy host candidate fails — callers should align host with <see cref="ListPlugLocations"/>.
        /// </summary>
        private const string PlugMoveCopyHostMismatchHint =
            " Hint: call TiaDeviceItem(plugLocationsList), then pass parentDeviceItemPath equal to suggestedPlugParentDeviceItemPath"
            + " from its response and positionNumber from items (a free slot).";

        private static InvalidOperationException WrapPlugMoveCopyHostFailures(Exception lastFail, string fallbackMessage)
        {
            var tail = PlugMoveCopyHostMismatchHint;
            if (lastFail != null)
            {
                return new InvalidOperationException(lastFail.Message + tail, lastFail);
            }

            return new InvalidOperationException(fallbackMessage + tail);
        }

        /// <summary>
        /// Openness PlugMove/PlugCopy host resolution when <paramref name="parentDeviceItemPathOpt"/> is empty:
        /// direct Parent, then <c>Rack</c> when found under the station, then remaining ancestors toward the station,
        /// then station top-level <c>DeviceItems</c>, then the station <c>Device</c>.
        /// </summary>
        private static List<object> BuildPlugHardwareHostCandidates(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            object moduleDeviceItem,
            string parentDeviceItemPathOpt,
            object project)
        {
            var list = new List<object>();
            var trimmed = (parentDeviceItemPathOpt ?? string.Empty).Trim();

            void add(object o)
            {
                if (o == null)
                {
                    return;
                }

                if (!list.Any(x => ReferenceEquals(x, o)))
                {
                    list.Add(o);
                }
            }

            if (!string.IsNullOrEmpty(trimmed))
            {
                if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                        tiaPortalInstance,
                        tiaPortalType,
                        projectKey,
                        deviceKey,
                        trimmed,
                        out var explicitParent,
                        out var h))
                {
                    throw new InvalidOperationException("parentDeviceItemPath not found: " + h);
                }

                add(explicitParent);
                return list;
            }

            TryFindDeviceInProject(project, deviceKey.Trim(), out var stationDevice, out _);

            add(GetPropertyValue(moduleDeviceItem, "Parent"));

            if (TiaOpennessNetworkOperations.TryFindDeviceItem(
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey,
                    deviceKey,
                    "Rack",
                    out var rack,
                    out _))
            {
                add(rack);
            }

            var ancestor = GetPropertyValue(moduleDeviceItem, "Parent");
            if (ancestor != null)
            {
                ancestor = GetPropertyValue(ancestor, "Parent");
                while (ancestor != null && !ReferenceEquals(ancestor, stationDevice))
                {
                    add(ancestor);
                    ancestor = GetPropertyValue(ancestor, "Parent");
                }
            }

            if (stationDevice != null && GetPropertyValue(stationDevice, "DeviceItems") is IEnumerable topItems)
            {
                var n = 0;
                foreach (var child in AsEnumerable(topItems))
                {
                    if (++n > 48)
                    {
                        break;
                    }

                    add(child);
                }
            }

            add(stationDevice);

            return list;
        }

        private static string DescribePlugHost(object hw)
        {
            if (hw == null)
            {
                return "?";
            }

            var n = TiaOpennessProjectOperations.GetStringProperty(hw, "Name");
            var t = hw.GetType().Name;
            return string.IsNullOrEmpty(n) ? t : n + " (" + t + ")";
        }

        private static bool TryGetDeviceItemPositionNumber(object deviceItem, out int positionNumber)
        {
            positionNumber = 0;
            if (deviceItem == null)
            {
                return false;
            }

            var p = deviceItem.GetType().GetProperty(
                "PositionNumber",
                BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return false;
            }

            var v = p.GetValue(deviceItem, null);
            if (v is int i)
            {
                positionNumber = i;
                return true;
            }

            if (v is long l)
            {
                positionNumber = unchecked((int)l);
                return true;
            }

            return false;
        }

        private static bool TryHardwareCanPlugMove(object hwObject, object deviceItem, int positionNumber, out string reason)
        {
            reason = null;
            if (TryInvokeBoolHardware(
                    hwObject,
                    "CanPlugMove",
                    deviceItem,
                    positionNumber,
                    out var ok,
                    out var err))
            {
                if (!ok)
                {
                    reason = "CanPlugMove returned false.";
                }

                return ok;
            }

            reason = err ?? "CanPlugMove not found or not invokable.";
            return false;
        }

        private static bool TryHardwarePlugMove(
            object hwObject,
            object deviceItem,
            int positionNumber,
            out object movedDeviceItem,
            out string error)
        {
            movedDeviceItem = null;
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    hwObject,
                    "PlugMove",
                    out movedDeviceItem,
                    out error,
                    deviceItem,
                    positionNumber))
            {
                error ??= "PlugMove invoke failed.";
                return false;
            }

            error = null;
            return true;
        }

        private static bool TryHardwareCanPlugCopy(object hwObject, object deviceItem, int positionNumber, out string reason)
        {
            reason = null;
            if (TryInvokeBoolHardware(
                    hwObject,
                    "CanPlugCopy",
                    deviceItem,
                    positionNumber,
                    out var ok,
                    out var err))
            {
                if (!ok)
                {
                    reason = "CanPlugCopy returned false.";
                }

                return ok;
            }

            reason = err ?? "CanPlugCopy not found or not invokable.";
            return false;
        }

        private static bool TryHardwarePlugCopy(
            object hwObject,
            object deviceItem,
            int positionNumber,
            out object copyItem,
            out string error)
        {
            copyItem = null;
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    hwObject,
                    "PlugCopy",
                    out copyItem,
                    out error,
                    deviceItem,
                    positionNumber))
            {
                error ??= "PlugCopy invoke failed.";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>Tries <c>CanPlugMove</c>/<c>CanPlugCopy</c> with <c>(DeviceItem, int)</c> parameter order.</summary>
        private static bool TryInvokeBoolHardware(
            object hwObject,
            string methodName,
            object deviceItem,
            int positionNumber,
            out bool result,
            out string error)
        {
            result = false;
            error = null;
            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    hwObject,
                    methodName,
                    out var r,
                    out error,
                    deviceItem,
                    positionNumber))
            {
                if (r is bool b)
                {
                    result = b;
                    error = null;
                    return true;
                }

                error = methodName + " did not return bool.";
                return false;
            }

            return false;
        }

        private static bool TryInvokeGetPlugLocations(object hwObject, out List<object> rows, out string error)
        {
            rows = new List<object>();
            error = null;
            if (!TiaOpennessProjectOperations.TryInvokeAny(hwObject, "GetPlugLocations", out var listObj))
            {
                error = "GetPlugLocations not found.";
                return false;
            }

            if (listObj is not IEnumerable en)
            {
                error = "GetPlugLocations did not return IEnumerable.";
                return false;
            }

            foreach (var x in AsEnumerable(en))
            {
                if (x == null)
                {
                    continue;
                }

                var pn = TryReadPlugLocationPositionNumber(x);
                var label = TiaOpennessProjectOperations.GetStringProperty(x, "Label");
                rows.Add(
                    new
                    {
                        positionNumber = pn,
                        label = label ?? string.Empty
                    });
            }

            return true;
        }

        private static int TryReadPlugLocationPositionNumber(object plugLocation)
        {
            var p = plugLocation.GetType().GetProperty(
                "PositionNumber",
                BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return 0;
            }

            var v = p.GetValue(plugLocation, null);
            if (v is int i)
            {
                return i;
            }

            if (v is long l)
            {
                return unchecked((int)l);
            }

            return 0;
        }
    }
}