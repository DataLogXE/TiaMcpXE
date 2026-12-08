// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// CPU address space view. This is the only place in the bridge that touches
    /// <c>GetService&lt;AddressController&gt;</c>: the controller reports every address of every IO device
    /// assigned to one CPU, which is useful as an overview but must never drive a write or a collision check.
    /// Module addresses come from <c>DeviceItem.Addresses</c> in TiaOpennessDeviceOperations.Address.cs.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private static readonly string[] AddressControllerTypeNames =
        {
            "Siemens.Engineering.HW.AddressController",
            "Siemens.Engineering.HW.Features.AddressController"
        };

        /// <summary>
        /// Reads the complete peripheral address space of one CPU including the owning module per row.
        /// Bridge: <c>tia.project.device_item.address.space_list</c>.
        /// </summary>
        public static object ListDeviceItemAddressSpace(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string ioType,
            bool includeDiagnosis)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            if (dk.Length == 0)
            {
                throw new ArgumentException("args.device is required (CPU station name or key).", nameof(deviceKey));
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            if (!TryFindDeviceInProject(project, dk, out var device, out var deviceHint))
            {
                throw new InvalidOperationException("Device not found: " + dk + ". " + deviceHint);
            }

            var stationName = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? dk;
            var cpuItem = ResolveAddressControllerHost(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                dk,
                device,
                deviceItemPath,
                out var controller,
                out var probedCpuCount);

            var addresses = ReadControllerAddresses(controller);
            var ioFilter = (ioType ?? string.Empty).Trim();

            var items = new List<object>(addresses.Count);
            var analyzerEntries = new List<IoAddressSpaceEntry>(addresses.Count);
            var assignableCount = 0;

            foreach (var address in addresses)
            {
                if (!TryReadAddressRow(address, out var label, out var start, out var lengthBits))
                {
                    continue;
                }

                var lengthBytes = (lengthBits + 7) / 8;
                var assignable = TiaIoAddressPlanner.IsAssignableIoType(label) && start >= 0 && lengthBits > 0;

                var owner = BuildAddressOwner(address);
                if (assignable)
                {
                    assignableCount++;
                    analyzerEntries.Add(new IoAddressSpaceEntry(
                        NormalizeIoType(label),
                        start,
                        lengthBytes,
                        owner.Station + "/" + owner.DeviceItemPath));
                }
                else if (!includeDiagnosis)
                {
                    continue;
                }

                if (!IoTypeMatchesLabel(label, ioFilter))
                {
                    continue;
                }

                items.Add(new
                {
                    ioType = label,
                    startAddress = start,
                    endAddress = assignable ? start + lengthBytes - 1 : start,
                    lengthBits,
                    lengthBytes,
                    ownerStation = owner.Station,
                    ownerDeviceItemPath = owner.DeviceItemPath,
                    ownerSlotPath = owner.SlotPath,
                    assignable
                });
            }

            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(analyzerEntries);

            return new
            {
                source = "AddressController",
                readOnly = true,
                cpuDevice = stationName,
                cpuDeviceItemPath = BuildDeviceItemPathToStation(cpuItem, out _, out _),
                probedCpuCount,
                count = items.Count,
                assignableCount,
                items,
                hint = addresses.Count == 0
                    ? "The AddressController of this CPU exposes no addresses. Stations only appear here once they are "
                      + "assigned to an IO system of this CPU; module addresses are readable regardless via "
                      + "TiaDeviceItem(addressList)."
                    : null,
                analysis = new
                {
                    input = DescribeDirection(analysis.Input),
                    output = DescribeDirection(analysis.Output)
                },
                note = "Address space view of one CPU. Informational only - write addresses via "
                    + "TiaDeviceItem(addressSetStart) or TiaDeviceItem(addressAssignRange) on the owning module, "
                    + "and read module rows via TiaDeviceItem(addressList). analysis always covers the whole "
                    + "address space, also when ioType filters items.",
                summary = "Address space of CPU " + stationName + ": " + items.Count + " row(s), next free input "
                    + analysis.Input.NextFreeAddress + ", next free output " + analysis.Output.NextFreeAddress + "."
            };
        }

        /// <summary>
        /// Reads the address rows of an <c>AddressController</c>. The <c>Addresses</c> property is the documented
        /// path; the reflected scan covers TIA versions that expose the composition under another name.
        /// </summary>
        private static List<object> ReadControllerAddresses(object controller)
        {
            var direct = FlattenAddressesEnumerable(GetPropertyValue(controller, "Addresses"));
            if (direct.Count > 0 || controller == null)
            {
                return direct;
            }

            foreach (var property in controller.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (property == null
                    || !property.CanRead
                    || property.PropertyType == typeof(string)
                    || !typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                var name = property.Name ?? string.Empty;
                if (name.IndexOf("Address", StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("Composition", StringComparison.OrdinalIgnoreCase) < 0
                    && !string.Equals(name, "Items", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                object value;
                try
                {
                    value = property.GetValue(controller, null);
                }
                catch
                {
                    continue;
                }

                var rows = FlattenAddressesEnumerable(value);
                if (rows.Count > 0)
                {
                    return rows;
                }
            }

            return direct;
        }

        private static object DescribeDirection(IoAddressSpaceDirection direction)
        {
            var gaps = new List<object>(direction.Gaps.Count);
            foreach (var gap in direction.Gaps)
            {
                gaps.Add(new { from = gap.From, to = gap.To, sizeBytes = gap.SizeBytes });
            }

            var overlaps = new List<object>(direction.Overlaps.Count);
            foreach (var overlap in direction.Overlaps)
            {
                overlaps.Add(new
                {
                    firstOwner = overlap.FirstOwner,
                    secondOwner = overlap.SecondOwner,
                    from = overlap.From,
                    to = overlap.To,
                    sizeBytes = overlap.SizeBytes
                });
            }

            return new
            {
                rowCount = direction.RowCount,
                usedBytes = direction.UsedBytes,
                firstAddress = direction.FirstAddress,
                lastAddress = direction.LastAddress,
                nextFreeAddress = direction.NextFreeAddress,
                gaps,
                overlaps
            };
        }

        /// <summary>
        /// The assignable I/O rows of the CPU of station <paramref name="deviceKey"/> (its AddressController, central and
        /// distributed I/O), for checking tag addresses; null when the station or its address space cannot be read.
        /// </summary>
        internal static List<IoAddressSpaceEntry> TryReadCpuAddressEntries(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            try
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
                if (!TryFindDeviceInProject(project, deviceKey, out var device, out _))
                {
                    return null;
                }

                ResolveAddressControllerHost(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, device, null, out var controller, out _);
                var entries = new List<IoAddressSpaceEntry>();
                foreach (var address in ReadControllerAddresses(controller))
                {
                    if (!TryReadAddressRow(address, out var label, out var start, out var lengthBits)
                        || !TiaIoAddressPlanner.IsAssignableIoType(label) || start < 0 || lengthBits <= 0)
                    {
                        continue;
                    }

                    var owner = BuildAddressOwner(address);
                    entries.Add(new IoAddressSpaceEntry(NormalizeIoType(label), start, (lengthBits + 7) / 8, owner.Station + "/" + owner.DeviceItemPath));
                }

                return entries;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                System.Diagnostics.Trace.WriteLine("TiaMcpXE: address space of '" + deviceKey + "' not readable for the tag check: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Resolves the DeviceItem whose <c>AddressController</c> owns the address space: the explicit
        /// <paramref name="deviceItemPath"/> when given, otherwise the DeviceItems with
        /// <c>Classification == DeviceItemClassifications.CPU</c>.
        /// </summary>
        private static object ResolveAddressControllerHost(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            object device,
            string deviceItemPath,
            out object controller,
            out int probedCpuCount)
        {
            var dip = (deviceItemPath ?? string.Empty).Trim();
            var controllerType = ResolveAddressControllerType(device, tiaPortalType);

            if (dip.Length > 0)
            {
                if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                        tiaPortalInstance,
                        tiaPortalType,
                        projectKey,
                        deviceKey,
                        dip,
                        out var explicitItem,
                        out var itemHint))
                {
                    throw new InvalidOperationException("DeviceItem not found. " + itemHint);
                }

                probedCpuCount = 1;
                controller = GetAddressController(explicitItem, controllerType);
                if (controller == null)
                {
                    throw new InvalidOperationException(
                        "GetService<AddressController>() returned null for deviceItemPath=" + dip
                        + ". Only address managing DeviceItems (typically the CPU head) expose it; omit deviceItemPath "
                        + "to let the bridge pick the DeviceItem with Classification == CPU, or use "
                        + "TiaDeviceItem(addressList) for the module view.");
                }

                return explicitItem;
            }

            var cpuItems = TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(
                device,
                tiaPortalType?.Assembly);
            probedCpuCount = cpuItems.Count;

            foreach (var cpu in cpuItems)
            {
                var candidate = GetAddressController(cpu, controllerType);
                if (candidate != null)
                {
                    controller = candidate;
                    return cpu;
                }
            }

            throw new InvalidOperationException(
                cpuItems.Count == 0
                    ? "No DeviceItem with Classification == DeviceItemClassifications.CPU found under device "
                      + deviceKey + "; this station manages no address space. Use TiaDeviceItem(addressList) "
                      + "for the module addresses of the station."
                    : "None of the " + cpuItems.Count + " CPU DeviceItem(s) under device " + deviceKey
                      + " returned an AddressController. Use TiaDeviceItem(addressList) for the module addresses, "
                      + "or pass deviceItemPath to target another DeviceItem.");
        }

        /// <summary>
        /// Resolves the <c>AddressController</c> service of a DeviceItem: first through the type instance Openness
        /// registered in <c>GetServiceInfos</c>, then through the reflected type. The registered instance matters
        /// because a type resolved from another assembly load context is a different identity for GetService.
        /// </summary>
        private static object GetAddressController(object deviceItem, Type controllerType)
        {
            if (deviceItem == null)
            {
                return null;
            }

            var byRegisteredType = TiaOpennessEngineeringServiceInfos.TryGetServiceByRegisteredType(
                deviceItem,
                TiaOpennessEngineeringServiceInfos.IsAddressControllerServiceType);
            if (byRegisteredType != null)
            {
                return byRegisteredType;
            }

            return controllerType == null ? null : InvokeGetServiceAny(deviceItem, controllerType);
        }

        private static Type ResolveAddressControllerType(object contextObject, Type tiaPortalType)
        {
            var assemblies = new List<Assembly>();
            if (contextObject != null)
            {
                try
                {
                    assemblies.Add(contextObject.GetType().Assembly);
                }
                catch
                {
                    // Openness proxies can fail here; the remaining candidates still apply.
                }
            }

            if (tiaPortalType != null)
            {
                assemblies.Add(tiaPortalType.Assembly);
            }

            foreach (var assembly in assemblies)
            {
                if (assembly == null)
                {
                    continue;
                }

                foreach (var fullName in AddressControllerTypeNames)
                {
                    Type type = null;
                    try
                    {
                        type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
                    }
                    catch
                    {
                        // ignored
                    }

                    if (type != null)
                    {
                        return type;
                    }
                }

                try
                {
                    foreach (var type in assembly.GetExportedTypes())
                    {
                        if (type != null
                            && string.Equals(type.Name, "AddressController", StringComparison.Ordinal)
                            && (type.Namespace ?? string.Empty).IndexOf("Siemens.Engineering", StringComparison.Ordinal) >= 0)
                        {
                            return type;
                        }
                    }
                }
                catch
                {
                    // GetExportedTypes can throw for reflection-only assemblies; ignore.
                }
            }

            return null;
        }

        private struct AddressOwner
        {
            public string Station;
            public string DeviceItemPath;
            public string SlotPath;
        }

        /// <summary>
        /// Resolves the module an <c>Address</c> belongs to. <c>Address.Parent</c> is the carrying DeviceItem;
        /// walking its parents up to the <c>Device</c> yields a path that can be fed back into
        /// <c>addressList</c> or <c>addressSetStart</c> as deviceItemPath.
        /// </summary>
        private static AddressOwner BuildAddressOwner(object address)
        {
            var owner = new AddressOwner
            {
                Station = string.Empty,
                DeviceItemPath = string.Empty,
                SlotPath = string.Empty
            };

            var parent = GetPropertyValue(address, "Parent");
            if (parent == null)
            {
                return owner;
            }

            owner.DeviceItemPath = BuildDeviceItemPathToStation(parent, out var station, out var slotPath);
            owner.Station = station;
            owner.SlotPath = slotPath;
            return owner;
        }

        /// <summary>
        /// Builds the slash separated DeviceItem path of <paramref name="deviceItem"/> relative to its station.
        /// Names containing a slash (for example "DQ 8x24VDC/0.5A ST") stay unchanged; the path resolver
        /// matches them segment wise.
        /// </summary>
        private static string BuildDeviceItemPathToStation(object deviceItem, out string station, out string slotPath)
        {
            station = string.Empty;
            slotPath = string.Empty;
            if (deviceItem == null)
            {
                return string.Empty;
            }

            var names = new List<string>();
            var slots = new List<string>();
            var node = deviceItem;
            var guard = 0;

            while (node != null && IsDeviceItemLike(node) && guard++ < 64)
            {
                names.Add(TiaOpennessProjectOperations.GetStringProperty(node, "Name") ?? "?");
                slots.Add((TryReadIntProperty(node, "PositionNumber") ?? 0).ToString(CultureInfo.InvariantCulture));
                node = GetPropertyValue(node, "Parent");
            }

            if (node != null)
            {
                station = TiaOpennessProjectOperations.GetStringProperty(node, "Name") ?? string.Empty;
            }

            names.Reverse();
            slots.Reverse();
            slotPath = string.Join("/", slots.ToArray());
            return string.Join("/", names.ToArray());
        }

        /// <summary>
        /// True for Openness <c>DeviceItem</c> objects; the walk up the parent chain stops at the
        /// <c>Device</c> (the station) or at a project group.
        /// </summary>
        private static bool IsDeviceItemLike(object o)
        {
            if (o == null)
            {
                return false;
            }

            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                if (string.Equals(t.Name, "DeviceItem", StringComparison.Ordinal))
                {
                    return true;
                }

                if (string.Equals(t.Name, "Device", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return o.GetType().GetProperty("PositionNumber", BindingFlags.Instance | BindingFlags.Public) != null
                && GetPropertyValue(o, "DeviceItems") is IEnumerable;
        }
    }
}
