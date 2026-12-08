// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Openness V21 device item editing: <c>HardwareObject.CanPlugNew/PlugNew</c>, <c>DeviceItem.Delete</c>,
    /// <c>DeviceItem.ChangeType</c>, <c>DeviceItem.Channels</c>, and <c>ModuleInformationProvider.FindModuleTypes</c>.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private const int ChannelScanMaxDepth = 12;
        private const int ChannelScanMaxRows = 5000;

        /// <summary>Create a module from the catalog and plug it via <c>HardwareObject.PlugNew(typeIdentifier, name, positionNumber)</c>.</summary>
        public static object PlugNewDeviceItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string parentDeviceItemPath,
            string typeIdentifier,
            string name,
            int positionNumber)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device is required for tia.project.device_item.plug_new.");
            }

            // Without a name TIA names the item itself (PlugNew with null).
            var newName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();

            var typeId = HardwareTypeIdentifier.Normalize(typeIdentifier);
            if (HardwareTypeIdentifier.IsUnifiedPcRuntime(typeId))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    HardwareTypeIdentifier.UnifiedPcRuntimeNotCreatable,
                    HardwareTypeIdentifier.UnifiedPcRuntimeWorkaround);
            }
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            string firmwareDefaulted = null;
            if (!HardwareTypeIdentifier.HasVersionSegment(typeId))
            {
                // PlugNew needs the /V firmware segment; like the TIA catalog, default to the newest variant.
                var newest = FindNewestModuleVariant(project, typeId);
                if (newest != null)
                {
                    firmwareDefaulted = newest;
                    typeId = newest;
                }
            }

            var hosts = BuildPlugNewHostCandidates(
                tiaPortalInstance, tiaPortalType, projectKey, dk, parentDeviceItemPath, project);
            if (hosts.Count == 0)
            {
                throw new InvalidOperationException(
                    "No PlugNew host found under device '" + dk + "'; set args.parentDeviceItemPath (e.g. Rack).");
            }

            Exception PlugNewFailed(List<string> failures)
            {
                var license = FindMissingLicenseMessage(string.Join("\n", failures));
                if (license != null)
                {
                    return new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "TIA Portal refused to plug '" + typeId + "': " + license,
                        LicenseMissingHint);
                }

                return new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "PlugNew of '" + typeId + "' at position " + positionNumber + " failed: "
                    + string.Join("; ", failures)
                    + ". CanPlugNew is false for an occupied or missing slot, a duplicate name, a type that does not fit "
                    + "the container, an unknown type identifier, or an online device."
                    + DescribeServerModuleAt(hosts[0], positionNumber)
                    + BuildPlugNewFreeSlotHint(hosts[0]),
                    HardwareTypeIdentifier.HasVersionSegment(typeId)
                        ? "Pick a free slot (TiaDeviceItem(plugLocationsList)) and a catalog type from TiaDeviceItem(moduleTypeSearch)."
                        : "The type identifier has no /V firmware segment. " + DescribeModuleVariants(project, typeId));
            }

            // CanPlugNew probes run before the undo transaction: V21 refuses the commit of a transaction once any Openness
            // call inside it failed, so only the one PlugNew on the chosen host runs inside it.
            var probeFailures = new List<string>();
            object ProbeHost(string probedName, List<string> failures)
            {
                foreach (var hw in hosts)
                {
                    if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                            hw, "CanPlugNew", out var canObj, out var canErr, typeId, probedName, positionNumber))
                    {
                        failures.Add(DescribePlugHost(hw) + ": CanPlugNew failed — " + (canErr ?? "not available"));
                        continue;
                    }

                    if (!(canObj is bool can) || !can)
                    {
                        failures.Add(DescribePlugHost(hw) + ": CanPlugNew returned false");
                        continue;
                    }

                    return hw;
                }

                return null;
            }

            var host = ProbeHost(newName, probeFailures);
            string generatedName = null;
            if (host == null && newName == null)
            {
                // An S7-1500 rail offers no slot without a name (CanPlugNew false for every module, live test),
                // while an ET 200SP names the module itself: probe again with a generated unique name.
                generatedName = GeneratedModuleName(positionNumber, CollectStationItemNames(GetPropertyValue(hosts[0], "Parent") ?? hosts[0]));
                host = ProbeHost(generatedName, new List<string>());
                if (host != null)
                {
                    newName = generatedName;
                    TiaMcpCallContext.AddNotice(
                        "This station plugs a module only with a name; none was given, so the module is named '" + generatedName
                        + "'. Rename it with TiaDevice(rename) and deviceItemPath, or pass name next time.");
                }
            }

            if (host == null)
            {
                throw PlugNewFailed(probeFailures);
            }

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "PlugNew device item",
                () =>
                {
                    if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                            host, "PlugNew", out var created, out var plugErr, typeId, newName, positionNumber)
                        || created == null)
                    {
                        // No retry on another host: the failed call already makes TIA roll back this transaction.
                        probeFailures.Add(DescribePlugHost(host) + ": CanPlugNew returned true, but PlugNew failed — " + (plugErr ?? "not available"));
                        throw PlugNewFailed(probeFailures);
                    }

                    TryGetDeviceItemPositionNumber(created, out var actualPosition);
                    var potentialGroupNotice = StartPotentialGroupOnFirstEt200SpModule(GetPropertyValue(host, "Parent"), created, actualPosition);
                    if (potentialGroupNotice != null)
                    {
                        TiaMcpCallContext.AddNotice(potentialGroupNotice);
                    }

                    return new
                    {
                        plugged = true,
                        name = TiaOpennessProjectOperations.GetStringProperty(created, "Name"),
                        deviceItemPath = BuildDeviceItemPathToStation(created, out _, out _),
                        typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(created, "TypeIdentifier") ?? typeId,
                        positionNumber = actualPosition,
                        plugNewHost = DescribePlugHost(host),
                        requestedTypeIdentifier = typeId,
                        firmwareDefaulted = firmwareDefaulted == null
                            ? null
                            : "No /V segment given; used the newest catalog variant " + firmwareDefaulted + ".",
                        serverModuleNotice = DescribeEt200SpServerModuleProblem(GetPropertyValue(host, "Parent"))
                    };
                });
        }

        /// <summary>Name for a module plugged without one: Module_&lt;slot&gt;, with a counter when the station has that name.</summary>
        internal static string GeneratedModuleName(int positionNumber, IEnumerable<string> existingNames)
        {
            var taken = new HashSet<string>(existingNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var name = "Module_" + positionNumber;
            for (var i = 2; taken.Contains(name); i++)
            {
                name = "Module_" + positionNumber + "_" + i;
            }

            return name;
        }

        /// <summary>Names of the station (or item) and all DeviceItems below it.</summary>
        private static List<string> CollectStationItemNames(object root)
        {
            var names = new List<string>();
            void Walk(object node, int depth)
            {
                if (node == null || depth > 6)
                {
                    return;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(node, "Name");
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }

                if (GetPropertyValue(node, "DeviceItems") is IEnumerable children)
                {
                    foreach (var child in AsEnumerable(children))
                    {
                        Walk(child, depth + 1);
                    }
                }
            }

            Walk(root, 0);
            return names;
        }

        /// <summary>
        /// ET 200SP: the first I/O module after the interface module needs a light BaseUnit (new potential group); TIA plugs
        /// it with the dark one and the station does not compile ("requires a new potential group (light-colored BaseUnit)",
        /// live test). Sets PotentialGroup 1 on that module and returns a notice, or null when the station
        /// is no ET 200SP, the module is not the first one, or it already starts a group.
        /// </summary>
        internal static string StartPotentialGroupOnFirstEt200SpModule(object station, object created, int position)
        {
            if (station == null || created == null || position < 1 || !(GetPropertyValue(station, "DeviceItems") is IEnumerable items))
            {
                return null;
            }

            var isEt200Sp = false;
            foreach (var item in AsEnumerable(items))
            {
                var type = TiaOpennessProjectOperations.GetStringProperty(item, "TypeIdentifier") ?? string.Empty;
                if (string.Equals(type, "System:Rack.ET200SP", StringComparison.OrdinalIgnoreCase))
                {
                    isEt200Sp = true;
                    continue;
                }

                if (ReferenceEquals(item, created) || type.IndexOf("193-6PA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                if (TryGetDeviceItemPositionNumber(item, out var other) && other >= 1 && other < position)
                {
                    return null;
                }
            }

            var createdType = TiaOpennessProjectOperations.GetStringProperty(created, "TypeIdentifier") ?? string.Empty;
            if (!isEt200Sp || createdType.IndexOf("193-6PA", StringComparison.OrdinalIgnoreCase) >= 0
                || !TiaOpennessProjectOperations.TryInvokeAnyCatching(created, "GetAttribute", out var current, out _, "PotentialGroup")
                || current == null)
            {
                return null;
            }

            if (Convert.ToUInt64(current, System.Globalization.CultureInfo.InvariantCulture) != 0)
            {
                return null;
            }

            var newGroup = current is Enum ? Enum.ToObject(current.GetType(), 1) : Convert.ChangeType(1, current.GetType(), System.Globalization.CultureInfo.InvariantCulture);
            var name = TiaOpennessProjectOperations.GetStringProperty(created, "Name");
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(created, "SetAttribute", out _, out var setError, "PotentialGroup", newGroup))
            {
                return "'" + name + "' is the first module of the ET 200SP and needs a new potential group (light BaseUnit), but "
                    + "setting it failed (" + setError + "); set it with TiaDeviceItem(setDetails) attributesJson {\"PotentialGroup\":1}.";
            }

            return "'" + name + "' is the first module of the ET 200SP, so it now starts a new potential group (PotentialGroup 1, "
                + "light BaseUnit); without it the station does not compile. Change it with TiaDeviceItem(setDetails) if the "
                + "installed BaseUnit differs.";
        }

        /// <summary>
        /// ET 200SP: the server module (6ES7 193-6PA..) must be the last module on the rack. Openness PlugNew neither adds
        /// nor moves it (live V21), so a slot taken by it blocks the next module. Names the module and the way out when it
        /// sits at the requested slot.
        /// </summary>
        private static string DescribeServerModuleAt(object host, int positionNumber)
        {
            var station = GetPropertyValue(host, "Parent") ?? host;
            foreach (var container in new[] { host, station })
            {
                if (!(GetPropertyValue(container, "DeviceItems") is IEnumerable items))
                {
                    continue;
                }

                foreach (var item in AsEnumerable(items))
                {
                    var type = TiaOpennessProjectOperations.GetStringProperty(item, "TypeIdentifier") ?? string.Empty;
                    if (type.IndexOf("193-6PA", StringComparison.OrdinalIgnoreCase) >= 0
                        && TryGetDeviceItemPositionNumber(item, out var position)
                        && position == positionNumber)
                    {
                        var serverName = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
                        return " Slot " + positionNumber + " holds the ET 200SP server module '" + serverName
                            + "', which must stay the last module: move it one slot further with "
                            + "TiaDeviceItem(plugMove) (deviceItemPath '" + serverName + "', positionNumber " + (positionNumber + 1)
                            + "), then plug the new module.";
                    }
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// ET 200SP station check for <c>TiaDevice(getDetails)</c> and <c>TiaDeviceItem(plugNew)</c>: Openness creates the
        /// station without a server module and PlugNew never adds or moves it (live V21), unlike the device view. Returns the
        /// next step when the server module is missing or not behind the last I/O module, otherwise null.
        /// </summary>
        internal static string DescribeEt200SpServerModuleProblem(object device)
        {
            if (!(GetPropertyValue(device, "DeviceItems") is IEnumerable items))
            {
                return null;
            }

            var isEt200Sp = false;
            object server = null;
            var serverPosition = 0;
            var lastIoPosition = 0;
            foreach (var item in AsEnumerable(items))
            {
                var type = TiaOpennessProjectOperations.GetStringProperty(item, "TypeIdentifier") ?? string.Empty;
                if (string.Equals(type, "System:Rack.ET200SP", StringComparison.OrdinalIgnoreCase))
                {
                    isEt200Sp = true;
                    continue;
                }

                // Slot 0 is the head (IM or CPU), 127 the BusAdapter; I/O modules and the server module use 1..126.
                if (!TryGetDeviceItemPositionNumber(item, out var position) || position < 1 || position > 126)
                {
                    continue;
                }

                if (type.IndexOf("193-6PA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    server = item;
                    serverPosition = position;
                }
                else
                {
                    lastIoPosition = Math.Max(lastIoPosition, position);
                }
            }

            if (!isEt200Sp)
            {
                return null;
            }

            if (server == null)
            {
                return "ET 200SP station without server module (Openness does not add it): plug it behind the last module with "
                    + "TiaDeviceItem(plugNew) (typeIdentifier 'OrderNumber:6ES7 193-6PA00-0AA0', name 'Server module_1', positionNumber "
                    + (lastIoPosition + 1) + "), and move it again with TiaDeviceItem(plugMove) when more modules follow.";
            }

            if (serverPosition < lastIoPosition)
            {
                var serverName = TiaOpennessProjectOperations.GetStringProperty(server, "Name");
                return "The ET 200SP server module '" + serverName + "' at slot " + serverPosition + " is not the last module "
                    + "(I/O module at slot " + lastIoPosition + "; Openness does not move it): TiaDeviceItem(plugMove) "
                    + "(deviceItemPath '" + serverName + "', positionNumber " + (lastIoPosition + 1) + ").";
            }

            return null;
        }

        /// <summary>Delete one plugged module or submodule via <c>DeviceItem.Delete</c>.</summary>
        public static object DeleteDeviceItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device is required for tia.project.device_item.delete.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.delete.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "Delete device item",
                () =>
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance, tiaPortalType, projectKey, dk, dip, out var item, out var hint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + hint);
                    }

                    if (GetPropertyValue(item, "IsBuiltIn") is bool builtIn && builtIn)
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.OperationNotSupported,
                            "DeviceItem '" + dip + "' is built in (IsBuiltIn = true) and cannot be deleted on its own.",
                            "Delete the owning module, or the whole station with TiaDevice(delete).");
                    }

                    var itemName = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
                    var itemType = TiaOpennessProjectOperations.GetStringProperty(item, "TypeIdentifier");
                    TryGetDeviceItemPositionNumber(item, out var position);

                    if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(item, "Delete", out _, out var err))
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.OpennessError,
                            "DeviceItem.Delete failed for '" + dip + "': " + (err ?? "Delete() not available on this item."),
                            "Check the item with TiaDevice(getDetails); built-in submodules are removed with their module.");
                    }

                    return new
                    {
                        deleted = true,
                        deviceItemPath = dip,
                        name = itemName,
                        typeIdentifier = itemType,
                        positionNumber = position
                    };
                });
        }

        /// <summary>Change the catalog type or firmware version of a module via <c>DeviceItem.ChangeType(string)</c>.</summary>
        public static object ChangeDeviceItemType(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string typeIdentifier)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device is required for tia.project.device_item.change_type.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.change_type.");
            }

            var typeId = HardwareTypeIdentifier.Normalize(typeIdentifier);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "ChangeType device item",
                () =>
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance, tiaPortalType, projectKey, dk, dip, out var item, out var hint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + hint);
                    }

                    var previousType = TiaOpennessProjectOperations.GetStringProperty(item, "TypeIdentifier");
                    if (string.Equals(previousType, typeId, StringComparison.OrdinalIgnoreCase))
                    {
                        return new
                        {
                            changed = false,
                            deviceItemPath = dip,
                            previousTypeIdentifier = previousType,
                            typeIdentifier = previousType
                        };
                    }

                    if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(item, "ChangeType", out _, out var err, typeId))
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "DeviceItem.ChangeType('" + typeId + "') failed for '" + dip + "': "
                            + (err ?? "ChangeType(string) not available on this item.")
                            + " ChangeType fails for an unknown type identifier, a read-only item, or a change to a different "
                            + "module family.",
                            DescribeModuleVariants(project, previousType));
                    }

                    // ChangeType may replace the underlying object; re-resolve by path before reading the new type.
                    var current = TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance, tiaPortalType, projectKey, dk, dip, out var refreshed, out _)
                        ? refreshed
                        : item;
                    return new
                    {
                        changed = true,
                        deviceItemPath = dip,
                        previousTypeIdentifier = previousType,
                        typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(current, "TypeIdentifier") ?? typeId,
                        name = TiaOpennessProjectOperations.GetStringProperty(current, "Name")
                    };
                });
        }

        /// <summary>List <c>DeviceItem.Channels</c> of one module or of every item in a station subtree.</summary>
        public static object ListDeviceItemChannels(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device is required for tia.project.device_item.channel.list.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var dip = (deviceItemPath ?? string.Empty).Trim().Trim('/', '\\');

            var roots = new List<KeyValuePair<string, object>>();
            if (!string.IsNullOrEmpty(dip))
            {
                if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                        tiaPortalInstance, tiaPortalType, projectKey, dk, dip, out var item, out var hint))
                {
                    throw new InvalidOperationException("DeviceItem not found. " + hint);
                }

                roots.Add(new KeyValuePair<string, object>(DeviceItemPathHelper.ToCanonicalPath(dk, dip), item));
            }
            else
            {
                if (!TryFindDeviceInProject(project, dk, out var station, out var findHint))
                {
                    throw new InvalidOperationException("Device not found: " + dk + ". " + findHint);
                }

                if (GetPropertyValue(station, "DeviceItems") is IEnumerable top)
                {
                    foreach (var child in AsEnumerable(top))
                    {
                        var childName = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                        roots.Add(new KeyValuePair<string, object>(DeviceItemPathHelper.BuildChildPath(null, childName), child));
                    }
                }
            }

            var rows = new List<object>();
            var truncated = false;
            string firstError = null;
            foreach (var root in roots)
            {
                CollectChannels(root.Value, null, root.Key, 0, rows, ref truncated, ref firstError);
            }

            return new
            {
                device = dk,
                deviceItemPath = string.IsNullOrEmpty(dip) ? null : dip,
                count = rows.Count,
                truncated,
                attributeReadNote = firstError == null ? null : "Some dynamic channel attribute values could not be converted (first: " + firstError + ").",
                items = rows.ToArray()
            };
        }

        /// <summary>
        /// All module type identifiers matching a partial identifier via
        /// <c>Project.HwUtilities.Find("ModuleInformationProvider").FindModuleTypes</c>.
        /// </summary>
        public static object SearchModuleTypes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string typeIdentifier)
        {
            var normalized = HardwareTypeIdentifier.Normalize(typeIdentifier);
            var partial = HardwareTypeIdentifier.StripVersionSegment(normalized);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            var provider = ResolveModuleInformationProvider(project);
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    provider, "FindModuleTypes", out var typesObj, out var err, partial))
            {
                throw new InvalidOperationException(
                    "ModuleInformationProvider.FindModuleTypes('" + partial + "') failed: " + (err ?? "not available")
                    + ". A partial identifier needs complete '/' parts: OrderNumber needs at least one part, GSD at least two "
                    + "(GSD:FILE.XML/M), System at least one; wildcards are not supported.");
            }

            var types = HardwareTypeIdentifier.SortByFirmware((typesObj as IEnumerable)?.Cast<object>().Select(o => o?.ToString()));

            string[] containers = null;
            string containerError = null;
            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    provider, "FindContainerTypes", out var containersObj, out containerError, types.FirstOrDefault() ?? normalized))
            {
                containers = (containersObj as IEnumerable)?.Cast<object>().Select(o => o?.ToString()).Where(s => !string.IsNullOrEmpty(s)).ToArray();
            }

            return new
            {
                query = normalized,
                partialTypeIdentifier = partial,
                count = types.Length,
                typeIdentifiers = types,
                containerTypes = containers,
                containerTypesNote = containers == null || containers.Length == 0
                    ? "FindContainerTypes returned no container for this type; it covers only modules visible in the network view "
                        + "(e.g. CPUs, interface modules), not central I/O modules or submodules."
                        + (string.IsNullOrEmpty(containerError) ? string.Empty : " " + containerError)
                    : null
            };
        }

        /// <summary>Hint text listing the firmware variants of <paramref name="typeIdentifier"/> via <c>FindModuleTypes</c>.</summary>
        private static string DescribeModuleVariants(object project, string typeIdentifier)
        {
            const string fallback = "List compatible firmware variants with TiaDeviceItem(moduleTypeSearch).";
            if (string.IsNullOrEmpty(typeIdentifier))
            {
                return fallback;
            }

            var partial = HardwareTypeIdentifier.StripVersionSegment(typeIdentifier);
            object provider;
            try
            {
                provider = ResolveModuleInformationProvider(project);
            }
            catch (InvalidOperationException ex)
            {
                return fallback + " (" + ex.Message + ")";
            }

            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(provider, "FindModuleTypes", out var typesObj, out var err, partial))
            {
                return fallback + " (FindModuleTypes('" + partial + "') failed: " + err + ")";
            }

            var types = HardwareTypeIdentifier.SortByFirmware((typesObj as IEnumerable)?.Cast<object>().Select(o => o?.ToString())).Take(20).ToArray();
            return types.Length == 0
                ? "No catalog variants found for '" + partial + "'; check the order number with TiaDevice(typeSearch)."
                : "Catalog variants of '" + partial + "': " + string.Join(", ", types) + ".";
        }

        /// <summary>
        /// Newest firmware variant (<c>FindModuleTypes</c>) of a type identifier without /V segment whose order number matches
        /// exactly (spaces ignored); null when none matches or the lookup fails.
        /// </summary>
        private static string FindNewestModuleVariant(object project, string typeIdentifier)
        {
            object provider;
            try
            {
                provider = ResolveModuleInformationProvider(project);
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(provider, "FindModuleTypes", out var typesObj, out _, typeIdentifier))
            {
                return null;
            }

            string Compact(string s) => (s ?? string.Empty).Replace(" ", string.Empty);
            var wanted = Compact(typeIdentifier);
            return HardwareTypeIdentifier.SortByFirmware((typesObj as IEnumerable)?.Cast<object>().Select(o => o?.ToString()))
                .Where(t => string.Equals(Compact(HardwareTypeIdentifier.StripVersionSegment(t)), wanted, StringComparison.OrdinalIgnoreCase))
                .LastOrDefault();
        }

        private static object ResolveModuleInformationProvider(object project)
        {
            var utilities = GetPropertyValue(project, "HwUtilities");
            if (utilities == null)
            {
                throw new InvalidOperationException("Project.HwUtilities is not available in this Openness version.");
            }

            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    utilities, "Find", out var provider, out var err, "ModuleInformationProvider")
                || provider == null)
            {
                throw new InvalidOperationException(
                    "HwUtilities.Find(\"ModuleInformationProvider\") returned nothing. " + (err ?? string.Empty));
            }

            return provider;
        }

        private static void CollectChannels(object item, object parent, string path, int depth, List<object> rows, ref bool truncated, ref string firstError)
        {
            if (item == null || truncated)
            {
                return;
            }

            if (GetPropertyValue(item, "Channels") is IEnumerable channels)
            {
                // F-modules: the F-I/O DB name (e.g. F00012_F-DI_1) sits on the module or its submodule; test run 2
                // needed one getDetails per F-module to find it.
                var fIoDbName = ReadFIoDbName(item) ?? ReadFIoDbName(parent ?? GetPropertyValue(item, "Parent"));
                foreach (var channel in AsEnumerable(channels))
                {
                    if (channel == null)
                    {
                        continue;
                    }

                    if (rows.Count >= ChannelScanMaxRows)
                    {
                        truncated = true;
                        return;
                    }

                    var bitAddress = TryReadChannelInt(channel, "ChannelAddress", ref firstError);
                    rows.Add(new
                    {
                        ownerDeviceItemPath = path,
                        number = GetPropertyValue(channel, "Number"),
                        type = GetPropertyValue(channel, "Type")?.ToString(),
                        ioType = GetPropertyValue(channel, "IoType")?.ToString(),
                        channelAddress = bitAddress,
                        channelAddressByteBit = bitAddress.HasValue && bitAddress.Value <= int.MaxValue
                            ? HardwareTypeIdentifier.FormatBitAddress((int)bitAddress.Value)
                            : null,
                        channelWidth = TryReadChannelInt(channel, "ChannelWidth", ref firstError),
                        fIoDbName
                    });
                }
            }

            if (depth >= ChannelScanMaxDepth || !(GetPropertyValue(item, "DeviceItems") is IEnumerable children))
            {
                return;
            }

            foreach (var child in AsEnumerable(children))
            {
                var childName = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                CollectChannels(child, item, DeviceItemPathHelper.BuildChildPath(path, childName), depth + 1, rows, ref truncated, ref firstError);
            }
        }

        /// <summary>The attribute Failsafe_FIODBName of a PROFIsafe F-module, or null.</summary>
        private static string ReadFIoDbName(object deviceItem)
        {
            return deviceItem != null
                && TiaOpennessProjectOperations.TryInvokeAnyCatching(deviceItem, "GetAttribute", out var value, out _, "Failsafe_FIODBName")
                && value is string name
                && !string.IsNullOrWhiteSpace(name)
                ? name
                : null;
        }

        /// <summary>Reads the dynamic channel attributes <c>ChannelAddress</c> (Int32) / <c>ChannelWidth</c> (UInt32).</summary>
        private static long? TryReadChannelInt(object channel, string attributeName, ref string firstError)
        {
            // Channels without the attribute (e.g. Technology / Complex channels) throw here; that is a regular null.
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(channel, "GetAttribute", out var value, out _, attributeName))
            {
                return null;
            }

            if (value is IConvertible convertible && !(value is string) && !(value is bool))
            {
                try
                {
                    return convertible.ToInt64(System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (OverflowException ex)
                {
                    firstError = firstError ?? attributeName + ": " + ex.Message;
                    return null;
                }
            }

            firstError = firstError ?? attributeName + ": unexpected value type " + (value?.GetType().FullName ?? "null");
            return null;
        }

        /// <summary>
        /// PlugNew hosts: the explicit <paramref name="parentDeviceItemPathOpt"/> only, or else <c>Rack</c>,
        /// the station's top-level DeviceItems, then the station <c>Device</c>.
        /// </summary>
        private static List<object> BuildPlugNewHostCandidates(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string parentDeviceItemPathOpt,
            object project)
        {
            var list = new List<object>();
            void add(object o)
            {
                if (o != null && !list.Any(x => ReferenceEquals(x, o)))
                {
                    list.Add(o);
                }
            }

            var trimmed = (parentDeviceItemPathOpt ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                        tiaPortalInstance, tiaPortalType, projectKey, deviceKey, trimmed, out var explicitParent, out var h))
                {
                    throw new InvalidOperationException("parentDeviceItemPath not found: " + h);
                }

                add(explicitParent);
                return list;
            }

            if (TiaOpennessNetworkOperations.TryFindDeviceItem(
                    tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "Rack", out var rack, out _))
            {
                add(rack);
            }

            if (!TryFindDeviceInProject(project, deviceKey, out var station, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey + ". " + hint);
            }

            if (GetPropertyValue(station, "DeviceItems") is IEnumerable topItems)
            {
                foreach (var child in AsEnumerable(topItems))
                {
                    add(child);
                }
            }

            add(station);
            return list;
        }

        private static string BuildPlugNewFreeSlotHint(object host)
        {
            if (!TryInvokeGetPlugLocations(host, out var rows, out _) || rows.Count == 0)
            {
                return " Check free slots with TiaDeviceItem(plugLocationsList).";
            }

            var slots = rows
                .Take(24)
                .Select(r => r.GetType().GetProperty("positionNumber")?.GetValue(r, null)?.ToString())
                .Where(s => !string.IsNullOrEmpty(s));
            return " Free slots on " + DescribePlugHost(host) + ": " + string.Join(", ", slots) + ".";
        }
    }
}
