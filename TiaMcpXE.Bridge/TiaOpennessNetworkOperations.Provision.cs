// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Batch provisioning of PROFINET stations: subnet membership, IPv4 settings, and IO-system assignment
    /// in a single pass. Project, subnet, controller interface, and IO system are resolved once for the whole
    /// run instead of once per station, and all writes share one Openness transaction.
    /// </summary>
    internal static partial class TiaOpennessNetworkOperations
    {
        /// <summary>A DeviceItem that exposes a <c>NetworkInterface</c> with at least one node.</summary>
        private sealed class ProvisionInterface
        {
            public string Path;
            public object NetworkInterface;
            public object Node;
        }

        /// <summary>One selected station with everything the write loop needs, resolved exactly once.</summary>
        private sealed class ProvisionTarget
        {
            public string DeviceKey;
            public string DeviceName;
            public string GroupPath;
            public ProvisionInterface Interface;
            public string DetectionHint;
            public string CurrentAddress;
            public string CurrentSubnetMask;
            public string CurrentSubnetName;
            public string CurrentIoSystemName;
            public string CurrentProfinetName;
            public int? CurrentPnDeviceNumber;

            /// <summary>First IoConnector of the interface; null when the station cannot be an IO device.</summary>
            public object IoConnector;

            /// <summary><c>IoConnector.ConnectedToIoSystem</c>: the IO system this station is a device of.</summary>
            public object ConnectedIoSystem;

            public bool IsIoSystemConnected =>
                ConnectedIoSystem != null || !string.IsNullOrEmpty(CurrentIoSystemName);
        }

        /// <summary>Everything a provisioning run resolves once up front.</summary>
        private sealed class ProvisionContext
        {
            public object Project;
            public object Subnet;
            public string SubnetName;
            public object IoSystem;
            public string IoSystemName;

            /// <summary>Set when the controller has no IO system yet: apply creates it under this name first.</summary>
            public string IoSystemToCreate;

            public bool IoSystemCreated;
            public object ControllerInterface;

            /// <summary>Node of the controller interface; CreateIoSystem needs it connected to the target subnet.</summary>
            public object ControllerNode;

            /// <summary>Set when the controller node is on no subnet yet: apply connects it to the target subnet first.</summary>
            public bool ControllerConnectSubnet;

            public bool ControllerSubnetConnected;

            /// <summary>
            /// Set when the controller node is on no subnet and the target subnet does not exist: apply creates it under
            /// this name with Node.CreateAndConnectToSubnet.
            /// </summary>
            public string SubnetToCreate;

            public bool SubnetCreated;

            /// <summary>Violated V21 preconditions found while resolving the context; they block apply like plan conflicts.</summary>
            public List<string> Conflicts = new List<string>();
            public string ControllerDeviceKey;
            public string ControllerDeviceItemPath;
            public List<ProvisionTarget> Targets;

            /// <summary>IPv4 addresses other nodes hold on the target subnet (address to owner).</summary>
            public Dictionary<string, string> OccupiedAddresses;
        }

        /// <summary>Name TIA Portal gives a new PROFINET IO system; used when the caller names none.</summary>
        internal const string DefaultIoSystemName = "PROFINET IO-System";

        /// <summary>
        /// Read-only plan for a provisioning run.
        /// Bridge: <c>tia.network.provision.preview</c>.
        /// </summary>
        public static object NetworkProvisionPreview(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string controllerDeviceKey,
            string controllerDeviceItemPath,
            string subnetNameOrIndex,
            string ioSystemNameOrIndex,
            string deviceFilter,
            string groupFilter,
            string devicesJson,
            string startAddress,
            string subnetMask,
            string defaultGateway,
            bool skipExisting)
        {
            var context = BuildProvisionContext(
                asm, tiaPortalInstance, tiaPortalType, projectKey, controllerDeviceKey, controllerDeviceItemPath,
                subnetNameOrIndex, ioSystemNameOrIndex, deviceFilter, groupFilter, devicesJson, out var overrides);

            var plan = BuildProvisionPlan(context, startAddress, subnetMask, defaultGateway, overrides, skipExisting);

            var items = plan.Steps.Select(step =>
            {
                var target = (ProvisionTarget)step.Candidate.Tag;
                return (object)new
                {
                    device = target.DeviceKey,
                    name = target.DeviceName,
                    groupPath = target.GroupPath,
                    deviceItemPath = step.DeviceItemPath,
                    address = step.TargetAddress,
                    addressSource = step.AddressIsExplicit ? "devicesJson" : "startAddress",
                    subnetMask = step.SubnetMask,
                    defaultGateway = step.DefaultGateway,
                    profinetName = step.ProfinetName,
                    pnDeviceNumber = step.PnDeviceNumber,
                    actions = DescribePlannedActions(step),
                    currentAddress = target.CurrentAddress,
                    currentSubnet = target.CurrentSubnetName,
                    currentIoSystem = target.CurrentIoSystemName,
                    currentPnDeviceNumber = target.CurrentPnDeviceNumber,
                    ioSystemConnected = target.IsIoSystemConnected
                };
            }).ToArray();

            var withWork = plan.Steps.Count(s => s.HasWork);
            return new
            {
                path = projectKey,
                controllerDevice = context.ControllerDeviceKey,
                controllerDeviceItemPath = context.ControllerDeviceItemPath,
                subnet = context.SubnetName,
                ioSystem = context.IoSystemName,
                ioSystemCreate = context.IoSystemToCreate != null,
                subnetCreate = context.SubnetToCreate != null,
                controllerConnectSubnet = context.ControllerConnectSubnet,
                count = items.Length,
                items,
                nextAddress = plan.NextAddress,
                occupiedAddresses = context.OccupiedAddresses,
                conflicts = plan.Conflicts.ToArray(),
                ready = !plan.HasConflicts,
                summary = plan.HasConflicts
                    ? "Plan blocked by " + plan.Conflicts.Count + " conflict(s); nothing would be written."
                    : "Ready: " + withWork + " of " + items.Length + " stations need changes"
                        + (context.SubnetToCreate != null
                            ? "; apply first creates the subnet " + context.SubnetToCreate + " and connects the controller interface to it"
                            : context.ControllerConnectSubnet
                                ? "; apply first connects the controller interface to " + context.SubnetName
                                : string.Empty)
                        + (context.IoSystemToCreate == null
                            ? string.Empty
                            : "; apply first creates the IO system '" + context.IoSystemToCreate + "' on the controller")
                        + ". Run TiaNetworkProvision(apply) with the same arguments."
            };
        }

        /// <summary>
        /// Writes the provisioning plan inside one Openness transaction.
        /// Bridge: <c>tia.network.provision.apply</c>.
        /// </summary>
        public static object NetworkProvisionApply(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string controllerDeviceKey,
            string controllerDeviceItemPath,
            string subnetNameOrIndex,
            string ioSystemNameOrIndex,
            string deviceFilter,
            string groupFilter,
            string devicesJson,
            string startAddress,
            string subnetMask,
            string defaultGateway,
            bool skipExisting)
        {
            var context = BuildProvisionContext(
                asm, tiaPortalInstance, tiaPortalType, projectKey, controllerDeviceKey, controllerDeviceItemPath,
                subnetNameOrIndex, ioSystemNameOrIndex, deviceFilter, groupFilter, devicesJson, out var overrides);

            var plan = BuildProvisionPlan(context, startAddress, subnetMask, defaultGateway, overrides, skipExisting);
            if (plan.HasConflicts)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Nothing was written because the plan has " + plan.Conflicts.Count + " conflict(s): "
                    + string.Join(" ", plan.Conflicts),
                    "Fix the arguments named in the conflicts; inspect the full plan with TiaNetworkProvision(preview).");
            }

            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                context.Project,
                "Provision PROFINET stations",
                () =>
                {
                    // V21 "Creating an IO system": the controller interface must be connected to a subnet, and IO
                    // devices must be on the same subnet as the controller ("Connecting an IO connector to an IO system").
                    if (context.SubnetToCreate != null)
                    {
                        if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                                context.ControllerNode, "CreateAndConnectToSubnet", out var created, out var createError, context.SubnetToCreate)
                            || created == null)
                        {
                            throw new InvalidOperationException(
                                "Node.CreateAndConnectToSubnet('" + context.SubnetToCreate + "') failed for the controller interface "
                                + context.ControllerDeviceItemPath + ": " + createError + "; nothing else was written.");
                        }

                        context.Subnet = created;
                        context.SubnetName = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? context.SubnetToCreate;
                        context.SubnetCreated = true;
                        context.ControllerSubnetConnected = true;
                    }
                    else if (context.ControllerConnectSubnet)
                    {
                        if (!TiaOpennessProjectOperations.TryInvokeAny(context.ControllerNode, "ConnectToSubnet", out _, context.Subnet))
                        {
                            throw new InvalidOperationException(
                                "ConnectToSubnet failed for the controller interface " + context.ControllerDeviceItemPath
                                + " and subnet " + context.SubnetName + "; nothing else was written.");
                        }

                        context.ControllerSubnetConnected = true;
                    }

                    if (context.IoSystemToCreate != null)
                    {
                        context.IoSystem = CreateIoSystemOnInterface(context.ControllerInterface, context.IoSystemToCreate);
                        context.IoSystemName = TiaOpennessProjectOperations.GetStringProperty(context.IoSystem, "Name")
                            ?? context.IoSystemToCreate;
                        context.IoSystemCreated = true;
                    }

                    return WriteProvisionPlan(context, plan, projectKey);
                });
        }

        /// <summary>
        /// Current subnet, IPv4, and IO-system state of a station selection in one call.
        /// Bridge: <c>tia.network.provision.status</c>.
        /// </summary>
        public static object NetworkProvisionStatus(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceFilter,
            string groupFilter,
            string devicesJson)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            if (!TiaNetworkProvisionPlanner.TryParseOverrides(devicesJson, out var overrides, out var parseError))
            {
                throw new ArgumentException(parseError);
            }

            // Read-only: without a selection the status covers every station of the project.
            var selectAll = string.IsNullOrWhiteSpace(deviceFilter)
                && string.IsNullOrWhiteSpace(groupFilter)
                && overrides.Count == 0;

            var targets = CollectProvisionTargets(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                project,
                deviceFilter,
                groupFilter,
                overrides.Select(o => o.DeviceKey).ToList(),
                excludeDeviceKey: null,
                selectAll: selectAll);

            var items = targets.Select(target => (object)new
            {
                device = target.DeviceKey,
                name = target.DeviceName,
                groupPath = target.GroupPath,
                deviceItemPath = target.Interface?.Path,
                address = target.CurrentAddress,
                subnetMask = target.CurrentSubnetMask,
                subnet = target.CurrentSubnetName,
                ioSystem = target.CurrentIoSystemName,
                ioSystemConnected = target.IsIoSystemConnected,
                pnDeviceNumber = target.CurrentPnDeviceNumber,
                profinetName = target.CurrentProfinetName,
                detectionHint = target.DetectionHint
            }).ToArray();

            var connected = targets.Count(t => t.IsIoSystemConnected);
            return new
            {
                path = projectKey,
                selection = selectAll ? "all stations (no deviceFilter, groupFilter, or devicesJson given)" : null,
                count = items.Length,
                items,
                summary = items.Length == 0
                    ? "No stations matched. Check deviceFilter, groupFilter, or devicesJson against TiaDevice(list)."
                    : connected + " of " + items.Length + " stations are connected to an IO system."
            };
        }

        /// <summary>One PROFINET device number assignment for setPnDeviceNumbers.</summary>
        private sealed class PnAssignmentEntry
        {
            public ProvisionTarget Target;
            public int TargetPn;
            public string Error;
        }

        /// <summary>
        /// Sets PROFINET device numbers for a station selection without subnet or IO-system changes.
        /// Bridge: <c>tia.network.provision.set_pn_device_numbers</c>.
        /// </summary>
        public static object NetworkProvisionSetPnDeviceNumbers(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceFilter,
            string groupFilter,
            string devicesJson,
            bool pnDeviceNumberFromIpOctet)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            if (!TiaNetworkProvisionPlanner.TryParseOverrides(devicesJson, out var overrides, out var parseError))
            {
                throw new ArgumentException(parseError);
            }

            ValidateProvisionSelection(deviceFilter, groupFilter, overrides);

            var targets = CollectProvisionTargets(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                project,
                deviceFilter,
                groupFilter,
                overrides.Select(o => o.DeviceKey).ToList(),
                excludeDeviceKey: null);

            var overrideMap = new Dictionary<string, NetworkProvisionOverride>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in overrides)
            {
                overrideMap[entry.DeviceKey] = entry;
            }

            var assignments = new List<PnAssignmentEntry>();
            foreach (var target in targets)
            {
                overrideMap.TryGetValue(target.DeviceKey, out var entry);
                if (entry == null && !string.IsNullOrEmpty(target.DeviceName))
                {
                    overrideMap.TryGetValue(target.DeviceName, out entry);
                }

                var assignment = new PnAssignmentEntry { Target = target };
                if (entry?.PnDeviceNumber is int explicitPn)
                {
                    assignment.TargetPn = explicitPn;
                }
                else if (pnDeviceNumberFromIpOctet)
                {
                    if (string.IsNullOrWhiteSpace(target.CurrentAddress))
                    {
                        assignment.Error = "No IPv4 address on the station; assign addresses first.";
                    }
                    else if (!TiaNetworkProvisionPlanner.TryComputePnFromIpOctet(
                                 target.CurrentAddress, out var fromIp, out var ipError))
                    {
                        assignment.Error = ipError;
                    }
                    else
                    {
                        assignment.TargetPn = fromIp;
                    }
                }
                else
                {
                    assignment.Error =
                        "No pnDeviceNumber in devicesJson and pnDeviceNumberFromIpOctet is false.";
                }

                assignments.Add(assignment);
            }

            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "Set PROFINET device numbers",
                () => WritePnDeviceNumbers(assignments, projectKey));
        }

        private static object WritePnDeviceNumbers(List<PnAssignmentEntry> assignments, string projectKey)
        {
            var workable = assignments
                .Where(a => string.IsNullOrEmpty(a.Error) && a.Target.Interface != null)
                .ToList();

            for (var i = 0; i < workable.Count; i++)
            {
                var assignment = workable[i];
                try
                {
                    SetProfinetDeviceNumber(
                        assignment.Target.Interface.NetworkInterface,
                        assignment.Target.Interface.Node,
                        1000 + i + 1);
                }
                catch (Exception ex)
                {
                    assignment.Error = FormatOpennessError(ex);
                }
            }

            foreach (var assignment in workable.Where(a => string.IsNullOrEmpty(a.Error)))
            {
                try
                {
                    SetProfinetDeviceNumber(
                        assignment.Target.Interface.NetworkInterface,
                        assignment.Target.Interface.Node,
                        assignment.TargetPn);
                }
                catch (Exception ex)
                {
                    assignment.Error = FormatOpennessError(ex);
                }
            }

            var items = new List<object>();
            var ok = 0;
            var failed = 0;
            foreach (var assignment in assignments)
            {
                var resolvedError = assignment.Error;
                if (string.IsNullOrEmpty(resolvedError) && assignment.Target.Interface == null)
                {
                    resolvedError = assignment.Target.DetectionHint ?? "no network interface detected";
                }

                var success = string.IsNullOrEmpty(resolvedError);
                if (success)
                {
                    ok++;
                }
                else
                {
                    failed++;
                }

                items.Add(new
                {
                    device = assignment.Target.DeviceKey,
                    pnDeviceNumber = success ? (int?)assignment.TargetPn : null,
                    currentPnDeviceNumber = assignment.Target.CurrentPnDeviceNumber,
                    ok = success,
                    error = resolvedError
                });
            }

            return new
            {
                path = projectKey,
                count = items.Count,
                ok,
                failed,
                items,
                summary = failed == 0
                    ? "Set PROFINET device number on " + ok + " station(s)."
                    : ok + " station(s) updated, " + failed + " failed; see items[].error."
            };
        }

        private static ProvisionContext BuildProvisionContext(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string controllerDeviceKey,
            string controllerDeviceItemPath,
            string subnetNameOrIndex,
            string ioSystemNameOrIndex,
            string deviceFilter,
            string groupFilter,
            string devicesJson,
            out List<NetworkProvisionOverride> overrides)
        {
            if (string.IsNullOrWhiteSpace(controllerDeviceKey) || string.IsNullOrWhiteSpace(controllerDeviceItemPath))
            {
                throw new ArgumentException(
                    "controllerDevice and controllerDeviceItemPath are required; take the CPU interface path from "
                    + "TiaNetwork(interfacesDiscover), e.g. PLC_1/PROFINET interface_1.");
            }

            if (!TiaNetworkProvisionPlanner.TryParseOverrides(devicesJson, out overrides, out var parseError))
            {
                throw new ArgumentException(parseError);
            }

            if (string.IsNullOrWhiteSpace(deviceFilter) && string.IsNullOrWhiteSpace(groupFilter) && overrides.Count == 0)
            {
                throw new ArgumentException(
                    "Select the IO devices with deviceFilter (station name substring), groupFilter (group path "
                    + "substring), or devicesJson (explicit list).");
            }

            // Resolved once for the whole run; these are identical for every station.
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            var controllerInterface = ResolveNetworkInterface(
                asm, tiaPortalInstance, tiaPortalType, projectKey, controllerDeviceKey, controllerDeviceItemPath, out _);

            // A controller without IO system gets one (apply creates it, preview shows ioSystemCreate), as TIA Portal does
            // when the first IO device is assigned; live test needed three extra calls without this.
            object ioSystem = null;
            string ioSystemToCreate = null;
            if (ListIoSystemsFromNif(controllerInterface).Count == 0)
            {
                ioSystemToCreate = string.IsNullOrWhiteSpace(ioSystemNameOrIndex) || int.TryParse(ioSystemNameOrIndex.Trim(), out _)
                    ? DefaultIoSystemName
                    : ioSystemNameOrIndex.Trim();
            }
            else if (!TryGetIoSystemFromNif(asm, controllerInterface, ioSystemNameOrIndex, out ioSystem, out var ioHint))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "No usable IO system on " + controllerDeviceItemPath + ": " + ioHint + ".",
                    "Pass ioSystem with one of the listed names, or leave it out when the controller has exactly one IO system.");
            }

            var subnet = ResolveProvisionSubnet(
                project, controllerInterface, subnetNameOrIndex, out var subnetName, out var subnetToCreate);

            var conflicts = new List<string>();
            if (ioSystemToCreate != null && !HasIoController(controllerInterface))
            {
                conflicts.Add(
                    controllerDeviceItemPath + " has no IoController, so it cannot own an IO system. Pass the PROFINET "
                    + "interface of the CPU from TiaNetwork(interfacesDiscover) as controllerDeviceItemPath.");
            }

            // V21: the IO system lives on the controller's subnet and IO devices join it only on that subnet.
            TryGetNodeFromInterface(controllerInterface, 0, out var controllerNode, out _);
            var controllerSubnet = GetConnectedSubnetOfNode(controllerNode);
            var controllerConnectSubnet = false;
            if (controllerNode == null)
            {
                conflicts.Add(controllerDeviceItemPath + " has no node, so it cannot be connected to " + subnetName + ".");
            }
            else if (controllerSubnet == null)
            {
                controllerConnectSubnet = true;
            }
            else if (!IsSameSubnet(controllerSubnet, subnet))
            {
                conflicts.Add(
                    "The controller interface " + controllerDeviceItemPath + " is on subnet "
                    + TiaOpennessProjectOperations.GetStringProperty(controllerSubnet, "Name") + ", not on " + subnetName
                    + "; IO devices can only join the controller's IO system on the controller's subnet. Leave subnet out, "
                    + "or move the controller first with TiaNetworkSubnet(nodeConnect).");
            }

            var controllerKey = controllerDeviceKey.Trim();
            var targets = CollectProvisionTargets(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                project,
                deviceFilter,
                groupFilter,
                overrides.Select(o => o.DeviceKey).ToList(),
                controllerKey);

            return new ProvisionContext
            {
                Project = project,
                Subnet = subnet,
                SubnetName = subnetName,
                IoSystem = ioSystem,
                IoSystemName = ioSystem == null ? ioSystemToCreate : TiaOpennessProjectOperations.GetStringProperty(ioSystem, "Name"),
                IoSystemToCreate = ioSystemToCreate,
                ControllerInterface = controllerInterface,
                ControllerNode = controllerNode,
                ControllerConnectSubnet = controllerConnectSubnet,
                SubnetToCreate = subnetToCreate,
                Conflicts = conflicts,
                ControllerDeviceKey = controllerKey,
                ControllerDeviceItemPath = controllerDeviceItemPath,
                Targets = targets,
                OccupiedAddresses = CollectOccupiedAddresses(asm, project, subnetName, targets)
            };
        }

        /// <summary>
        /// Addresses held by every node on <paramref name="subnetName"/> except the interfaces the run will write
        /// (owner text: station key and interface path). Live test: the planner handed an ET 200SP the
        /// address of the HMI panel on the same subnet because only explicit addresses were reserved.
        /// </summary>
        private static Dictionary<string, string> CollectOccupiedAddresses(
            Assembly asm,
            object project,
            string subnetName,
            List<ProvisionTarget> targets)
        {
            var occupied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(subnetName))
            {
                return occupied;
            }

            var written = new HashSet<string>(
                targets.Where(t => t.Interface != null).Select(t => t.DeviceKey + "|" + t.Interface.Path),
                StringComparer.OrdinalIgnoreCase);
            foreach (var station in TiaOpennessDeviceOperations.CollectStations(project))
            {
                var key = TiaNetworkProvisionKeys.ResolveStationDeviceKey(station.Path, station.Name ?? string.Empty);
                foreach (var entry in CollectNetworkInterfaceEntries(asm, station.Device))
                {
                    if (string.IsNullOrWhiteSpace(entry.Address)
                        || !string.Equals(entry.ConnectedSubnetName, subnetName, StringComparison.OrdinalIgnoreCase)
                        || written.Contains(key + "|" + entry.DeviceItemPath)
                        || occupied.ContainsKey(entry.Address.Trim()))
                    {
                        continue;
                    }

                    occupied[entry.Address.Trim()] = key + " (" + entry.DeviceItemPath + ")";
                }
            }

            return occupied;
        }

        private static bool HasIoController(object networkInterface)
        {
            return GetPropertyValue(networkInterface, "IoControllers") is IEnumerable controllers
                && AsEnumerable(controllers).OfType<object>().Any();
        }

        /// <summary><c>Node.ConnectedSubnet</c>, or null when the node is on no subnet.</summary>
        private static object GetConnectedSubnetOfNode(object node)
        {
            if (node == null)
            {
                return null;
            }

            return GetPropertyValue(node, "ConnectedSubnet")
                ?? (TryGetAttributeObject(node, "ConnectedSubnet", out var viaAttribute) ? viaAttribute : null);
        }

        /// <summary>Compares Openness subnets by identity, falling back to the project-unique subnet name.</summary>
        private static bool IsSameSubnet(object a, object b)
        {
            if (a == null || b == null)
            {
                return false;
            }

            if (ReferenceEquals(a, b) || a.Equals(b))
            {
                return true;
            }

            var nameA = TiaOpennessProjectOperations.GetStringProperty(a, "Name");
            return !string.IsNullOrEmpty(nameA)
                && string.Equals(nameA, TiaOpennessProjectOperations.GetStringProperty(b, "Name"), StringComparison.Ordinal);
        }

        /// <summary>Compares Openness IO systems by identity (Openness objects override Equals).</summary>
        private static bool IsSameIoSystem(object a, object b)
        {
            return a != null && b != null && (ReferenceEquals(a, b) || a.Equals(b));
        }

        /// <summary>
        /// Uses the named project subnet, or the one the controller interface is already attached to. When the controller
        /// is on no subnet and none is named, the project's only subnet is used; when the named subnet does not exist or the
        /// project has none, <paramref name="subnetToCreate"/> names the
        /// subnet apply creates (the given name, else the first free PN/IE_n), as TIA Portal does when the first IO device
        /// is assigned (live test pump); the method then returns null.
        /// </summary>
        private static object ResolveProvisionSubnet(
            object project,
            object controllerInterface,
            string subnetNameOrIndex,
            out string subnetName,
            out string subnetToCreate)
        {
            subnetToCreate = null;
            object connected = null;
            var controllerOnSubnet = TryGetNodeFromInterface(controllerInterface, 0, out var controllerNode, out _)
                && TryGetAttributeObject(controllerNode, "ConnectedSubnet", out connected)
                && connected != null;
            if (!string.IsNullOrWhiteSpace(subnetNameOrIndex))
            {
                if (TryResolveSubnet(project, subnetNameOrIndex, out var named, out var hint))
                {
                    subnetName = TiaOpennessProjectOperations.GetStringProperty(named, "Name");
                    return named;
                }

                if (!controllerOnSubnet && !int.TryParse(subnetNameOrIndex.Trim(), out _))
                {
                    subnetToCreate = subnetNameOrIndex.Trim();
                    subnetName = subnetToCreate;
                    return null;
                }

                throw new InvalidOperationException(
                    "Subnet not found: " + subnetNameOrIndex + ". " + hint
                    + " List them with TiaNetworkSubnet(list).");
            }

            if (controllerOnSubnet)
            {
                subnetName = TiaOpennessProjectOperations.GetStringProperty(connected, "Name");
                return connected;
            }

            var existing = new List<object>();
            if (GetPropertyValue(project, "Subnets") is IEnumerable subnets)
            {
                existing.AddRange(subnets.Cast<object>().Where(s => s != null));
            }

            // Live check: with the project's only subnet at hand the plan must not invent PN/IE_2.
            if (existing.Count == 1)
            {
                subnetName = TiaOpennessProjectOperations.GetStringProperty(existing[0], "Name");
                return existing[0];
            }

            var names = existing.Select(s => TiaOpennessProjectOperations.GetStringProperty(s, "Name")).ToList();
            if (existing.Count > 1)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "The controller interface is not attached to a subnet, and the project has several: " + string.Join(", ", names) + ".",
                    "Pass subnet with one of them (the controller is connected to it first), or attach the controller with "
                    + "TiaNetworkSubnet(nodeConnect).");
            }

            subnetToCreate = NextFreeSubnetName(names, null);
            subnetName = subnetToCreate;
            return null;
        }

        private static void ValidateProvisionSelection(
            string deviceFilter,
            string groupFilter,
            List<NetworkProvisionOverride> overrides)
        {
            if (string.IsNullOrWhiteSpace(deviceFilter)
                && string.IsNullOrWhiteSpace(groupFilter)
                && (overrides == null || overrides.Count == 0))
            {
                throw new ArgumentException(
                    "Select the IO devices with deviceFilter (station name substring), groupFilter (group path "
                    + "substring), or devicesJson (explicit list).");
            }
        }

        /// <summary>
        /// Walks the project station tree once and resolves the network interface plus current state of every
        /// selected station. <paramref name="deviceFilter"/> matches a station name substring;
        /// <paramref name="groupFilter"/> matches a group path substring.
        /// </summary>
        private static List<ProvisionTarget> CollectProvisionTargets(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object project,
            string deviceFilter,
            string groupFilter,
            IReadOnlyCollection<string> explicitDeviceKeys,
            string excludeDeviceKey,
            bool selectAll = false)
        {
            var filter = (deviceFilter ?? string.Empty).Trim();
            var group = (groupFilter ?? string.Empty).Trim();
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in explicitDeviceKeys ?? Array.Empty<string>())
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    wanted.Add(key.Trim());
                }
            }

            var targets = new List<ProvisionTarget>();
            foreach (var station in TiaOpennessDeviceOperations.CollectStations(project))
            {
                var name = station.Name ?? string.Empty;
                var key = TiaNetworkProvisionKeys.ResolveStationDeviceKey(station.Path, name);
                TiaNetworkProvisionKeys.SplitDeviceKey(key, name, out var groupPath, out _);

                if (!string.IsNullOrEmpty(excludeDeviceKey)
                    && (string.Equals(key, excludeDeviceKey, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, excludeDeviceKey, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var selectedByName = filter.Length > 0
                    && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                var selectedByGroup = group.Length > 0
                    && groupPath.IndexOf(group, StringComparison.OrdinalIgnoreCase) >= 0;
                var selectedByExplicit = wanted.Count > 0
                    && (wanted.Contains(key) || wanted.Contains(name));
                if (!selectAll && !selectedByName && !selectedByGroup && !selectedByExplicit)
                {
                    continue;
                }

                targets.Add(BuildProvisionTarget(
                    asm, tiaPortalInstance, tiaPortalType, projectKey, station.Device, key, name));
            }

            return targets;
        }

        private static ProvisionTarget BuildProvisionTarget(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object device,
            string deviceKey,
            string deviceName)
        {
            TiaNetworkProvisionKeys.SplitDeviceKey(deviceKey, deviceName, out var groupPath, out var resolvedName);
            var target = new ProvisionTarget
            {
                DeviceKey = deviceKey,
                DeviceName = resolvedName,
                GroupPath = groupPath
            };

            var entries = CollectNetworkInterfaceEntries(asm, device);
            if (entries.Count == 0)
            {
                target.DetectionHint = "no DeviceItem exposes a NetworkInterface with a node";
                return target;
            }

            if (entries.Count > 1)
            {
                target.DetectionHint = "several interfaces: "
                    + string.Join(", ", entries.Select(c => c.DeviceItemPath));
                return target;
            }

            var selectedEntry = entries[0];
            target.Interface = new ProvisionInterface
            {
                Path = selectedEntry.DeviceItemPath,
                NetworkInterface = selectedEntry.NetworkInterface,
                Node = selectedEntry.Node
            };
            var node = selectedEntry.Node;
            target.CurrentAddress = selectedEntry.Address;
            target.CurrentSubnetMask = TryGetNodeAttributeString(node, "SubnetMask", out var mask) ? mask : null;
            target.CurrentProfinetName = TryGetNodeAttributeString(node, "PnDeviceName", out var pnName) ? pnName : null;
            target.CurrentSubnetName = selectedEntry.ConnectedSubnetName;
            target.IoConnector = GetFirstIoConnector(selectedEntry.NetworkInterface);
            target.ConnectedIoSystem = GetConnectedIoSystem(target.IoConnector);
            target.CurrentIoSystemName = target.ConnectedIoSystem == null
                ? null
                : TiaOpennessProjectOperations.GetStringProperty(target.ConnectedIoSystem, "Name");

            var nodeInfos = GetAttributeInfoRowList(node);
            if (TryResolveProfinetDeviceNumber(
                    asm,
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey,
                    deviceKey,
                    selectedEntry.DeviceItemPath,
                    node,
                    nodeInfos,
                    out var pnDeviceNumber,
                    out _))
            {
                target.CurrentPnDeviceNumber = pnDeviceNumber;
            }

            return target;
        }

        private static object GetFirstIoConnector(object networkInterface)
        {
            return GetPropertyValue(networkInterface, "IoConnectors") is IEnumerable connectors
                ? AsEnumerable(connectors).OfType<object>().FirstOrDefault()
                : null;
        }

        /// <summary>
        /// <c>IoConnector.ConnectedToIoSystem</c>: the IO system the interface is a device of (V21 "Get master system or
        /// IO system of an interface"). Not the IO system the interface owns as controller.
        /// </summary>
        private static object GetConnectedIoSystem(object ioConnector)
        {
            return ioConnector == null ? null : GetPropertyValue(ioConnector, "ConnectedToIoSystem");
        }

        private static string TryGetConnectedIoSystemName(object networkInterface)
        {
            var ioSystem = GetConnectedIoSystem(GetFirstIoConnector(networkInterface));
            return ioSystem == null ? null : TiaOpennessProjectOperations.GetStringProperty(ioSystem, "Name");
        }

        private static NetworkProvisionPlanResult BuildProvisionPlan(
            ProvisionContext context,
            string startAddress,
            string subnetMask,
            string defaultGateway,
            List<NetworkProvisionOverride> overrides,
            bool skipExisting)
        {
            var candidates = context.Targets.Select(target => new NetworkProvisionCandidate(
                target.DeviceKey,
                target.DeviceName,
                target.Interface?.Path,
                target.CurrentAddress,
                target.CurrentSubnetName,
                target.CurrentIoSystemName,
                target.DetectionHint,
                target,
                target.CurrentPnDeviceNumber,
                ioSystemConnected: target.ConnectedIoSystem != null));

            var plan = TiaNetworkProvisionPlanner.Plan(
                candidates,
                startAddress,
                subnetMask,
                defaultGateway,
                context.SubnetName,
                context.IoSystemName,
                overrides,
                skipExisting,
                context.OccupiedAddresses);
            plan.Conflicts.InsertRange(0, context.Conflicts);
            return plan;
        }

        private static string[] DescribePlannedActions(NetworkProvisionPlanStep step)
        {
            var actions = new List<string>();
            if (step.ConnectIoSystem && step.Candidate.IsIoSystemConnected)
            {
                // V21: ConnectToIoSystem requires an IoConnector that is not yet connected to an IO system.
                actions.Add("disconnectIoSystem");
            }

            if (step.ConnectSubnet)
            {
                actions.Add("connectSubnet");
            }

            if (step.WriteAddress)
            {
                actions.Add("setIpv4");
            }

            if (step.ConnectIoSystem)
            {
                actions.Add("connectIoSystem");
            }

            if (!string.IsNullOrEmpty(step.ProfinetName))
            {
                actions.Add("setProfinetName");
            }

            if (step.PnDeviceNumber.HasValue)
            {
                actions.Add("setProfinetDeviceNumber");
            }

            return actions.ToArray();
        }

        private static object WriteProvisionPlan(
            ProvisionContext context,
            NetworkProvisionPlanResult plan,
            string projectKey)
        {
            var items = new List<object>(plan.Steps.Count);
            var applied = 0;
            var skipped = 0;
            var failed = 0;
            var partial = 0;

            foreach (var step in plan.Steps)
            {
                var target = (ProvisionTarget)step.Candidate.Tag;
                var actions = new List<string>();
                string error = null;

                if (!step.HasWork)
                {
                    skipped++;
                    items.Add(new
                    {
                        device = target.DeviceKey,
                        deviceItemPath = step.DeviceItemPath,
                        address = step.TargetAddress,
                        ok = true,
                        skipped = true,
                        actions = Array.Empty<string>(),
                        error = (string)null
                    });
                    continue;
                }

                try
                {
                    ApplyProvisionStep(context, step, target, actions);
                }
                catch (Exception ex)
                {
                    error = FormatOpennessError(ex);
                    if (actions.Count > 0)
                    {
                        // The station is half-done: name the steps that already ran instead of hiding them.
                        partial++;
                        error += " Written for this station before the failure: " + string.Join(", ", actions)
                            + ". Check the station with TiaNetworkProvision(status).";
                    }
                }

                if (error == null)
                {
                    applied++;
                }
                else
                {
                    failed++;
                }

                items.Add(new
                {
                    device = target.DeviceKey,
                    deviceItemPath = step.DeviceItemPath,
                    address = step.TargetAddress,
                    ok = error == null,
                    skipped = false,
                    partial = error != null && actions.Count > 0,
                    actions = actions.ToArray(),
                    error
                });
            }

            return new
            {
                path = projectKey,
                subnet = context.SubnetName,
                ioSystem = context.IoSystemName,
                ioSystemCreated = context.IoSystemCreated,
                subnetCreated = context.SubnetCreated,
                controllerSubnetConnected = context.ControllerSubnetConnected,
                count = items.Count,
                applied,
                skipped,
                failed,
                partial,
                nextAddress = plan.NextAddress,
                items,
                summary = failed == 0
                    ? "Provisioned " + applied + " station(s), skipped " + skipped + " already matching on "
                        + context.SubnetName + "."
                    : applied + " station(s) provisioned, " + skipped + " skipped, " + failed
                        + " failed"
                        + (partial == 0
                            ? string.Empty
                            : " (" + partial + " of them half-done: the actions listed in items[].actions were written)")
                        + "; see items[].error. Verify with TiaNetworkProvision(status)."
            };
        }

        private static string FormatOpennessError(Exception ex)
        {
            var message = ex?.Message ?? string.Empty;
            for (var inner = ex?.InnerException; inner != null; inner = inner.InnerException)
            {
                if (!string.IsNullOrWhiteSpace(inner.Message))
                {
                    message = inner.Message;
                }
            }

            return message;
        }

        /// <summary>
        /// Applies one station using only the planner flags from preview; no snapshot re-checks that would
        /// contradict skipExisting or GSD IO-system detection. Everything that can fail without writing (missing
        /// IoConnector, invalid gateway) is checked before the first write, so a station is rarely left half-done.
        /// </summary>
        private static void ApplyProvisionStep(
            ProvisionContext context,
            NetworkProvisionPlanStep step,
            ProvisionTarget target,
            List<string> actions)
        {
            var node = target.Interface.Node;

            var connector = target.IoConnector ?? GetFirstIoConnector(target.Interface.NetworkInterface);
            if (step.ConnectIoSystem && connector == null)
            {
                throw new InvalidOperationException(
                    "No IoConnector on " + step.DeviceItemPath + "; this station cannot join an IO system. Nothing was written.");
            }

            var gatewayWrites = new List<KeyValuePair<string, object>>();
            if (step.WriteAddress
                && !TiaNetworkProvisionPlanner.TryMapDefaultGateway(step.DefaultGateway, out gatewayWrites, out var gatewayError))
            {
                throw new ArgumentException(gatewayError + " Nothing was written.");
            }

            var connectIoSystem = step.ConnectIoSystem;
            if (connectIoSystem)
            {
                // V21 "Connecting an IO connector to an IO system": the IoConnector must not be connected to an IO
                // system yet. Leave the old IO system before the subnet changes.
                var current = GetConnectedIoSystem(connector);
                if (IsSameIoSystem(current, context.IoSystem))
                {
                    connectIoSystem = false;
                }
                else if (current != null)
                {
                    if (!TiaOpennessProjectOperations.TryInvokeAny(connector, "DisconnectFromIoSystem", out _, Array.Empty<object>()))
                    {
                        throw new InvalidOperationException(
                            "DisconnectFromIoSystem failed on " + step.DeviceItemPath + " (connected to "
                            + TiaOpennessProjectOperations.GetStringProperty(current, "Name") + ").");
                    }

                    actions.Add("disconnectIoSystem");
                }
            }

            if (step.ConnectSubnet)
            {
                if (!TiaOpennessProjectOperations.TryInvokeAny(node, "ConnectToSubnet", out _, context.Subnet))
                {
                    throw new InvalidOperationException("ConnectToSubnet failed for subnet " + context.SubnetName + ".");
                }

                actions.Add("connectSubnet");
            }

            if (step.WriteAddress)
            {
                WriteNodeAttribute(node, "Address", step.TargetAddress);
                if (!string.IsNullOrWhiteSpace(step.SubnetMask))
                {
                    WriteNodeAttribute(node, "SubnetMask", step.SubnetMask.Trim());
                }

                // V21 has no DefaultGateway node attribute: UseRouter first, then RouterAddress (writable only then).
                foreach (var write in gatewayWrites)
                {
                    WriteNodeAttribute(node, write.Key, write.Value);
                }

                actions.Add("setIpv4");
            }

            if (connectIoSystem)
            {
                if (!TiaOpennessProjectOperations.TryInvokeAny(connector, "ConnectToIoSystem", out _, context.IoSystem))
                {
                    throw new InvalidOperationException(
                        "ConnectToIoSystem failed for IO system " + context.IoSystemName + ".");
                }

                actions.Add("connectIoSystem");
            }

            if (!string.IsNullOrEmpty(step.ProfinetName))
            {
                // Node attribute Name is the interface label (e.g. X1); the PROFINET device name is PnDeviceName,
                // writable only after PnDeviceNameAutoGeneration is switched off.
                WriteNodeAttribute(node, "PnDeviceNameAutoGeneration", false);
                WriteNodeAttribute(node, "PnDeviceName", step.ProfinetName);
                actions.Add("setProfinetName");
            }

            if (step.PnDeviceNumber.HasValue)
            {
                SetProfinetDeviceNumber(target.Interface.NetworkInterface, node, step.PnDeviceNumber.Value);
                actions.Add("setProfinetDeviceNumber");
            }
        }

        /// <summary>
        /// Writes one node attribute. Address and SubnetMask are treated as writable without
        /// a GetAttributeInfos round trip, matching <see cref="IsCommonOptimisticNodeAttribute"/>.
        /// </summary>
        private static void WriteNodeAttribute(object node, string name, object value)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "SetAttribute", out _, out var error, name, value))
            {
                throw new InvalidOperationException(
                    "SetAttribute " + name + "=" + value + " failed"
                    + (string.IsNullOrEmpty(error) ? "." : ": " + error));
            }
        }

        /// <summary>
        /// Sets the PROFINET device number. V21 documents PnDeviceNumber as a read-write IoConnector attribute
        /// ("Accessing attributes of IoConnector"), so the IoConnector comes first; the node and the NetworkInterface
        /// remain fallbacks for GSD devices. The IoController number is read-only and never written.
        /// </summary>
        private static void SetProfinetDeviceNumber(object networkInterface, object node, int value)
        {
            const string AttributeName = "PnDeviceNumber";
            var connector = GetFirstIoConnector(networkInterface);
            if (connector != null
                && TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    connector, "SetAttribute", out _, out _, AttributeName, value))
            {
                return;
            }

            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "SetAttribute", out _, out _, AttributeName, value))
            {
                return;
            }

            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    networkInterface, "SetAttribute", out _, out _, AttributeName, value))
            {
                return;
            }

            throw new InvalidOperationException(
                "PnDeviceNumber is not writable on the IoConnector, node, or NetworkInterface of this station.");
        }
    }
}
