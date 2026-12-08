// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// HMI–PLC integration (WinCC Unified and classic Comfort/Advanced) via HW <c>CommunicationManagement.Connections</c>
    /// (Siemens.Engineering.HW.CommunicationConnections). Bridge: <c>tia.network.hmi_connection.*</c>.
    /// </summary>
    internal static partial class TiaOpennessNetworkOperations
    {
        private const string CommunicationManagementTypeName = "Siemens.Engineering.HW.Features.CommunicationManagement";
        private const string SoftwareContainerTypeName = "Siemens.Engineering.HW.Features.SoftwareContainer";
        private const string HwHmiConnectionTypeName = "Siemens.Engineering.HW.CommunicationConnections.HmiConnection";
        private const string UnifiedHmiSoftwareTypeName = "Siemens.Engineering.HmiUnified.HmiSoftware";
        private const string PlcSoftwareTypeName = "Siemens.Engineering.SW.PlcSoftware";
        private const string IntegrateFailureHint =
            " Run TiaNetwork(hmiConnectionManagementDiscover) on Comfort panels. Do not use "
            + "TiaHmiUnified(create, connection) as fallback for an in-project PLC.";
        private const string InterfaceSelectionHint =
            "Copy one candidate path into hmiInterfacePath or plcInterfacePath (TiaNetwork(interfacesDiscover) lists them); "
            + "integrate then connects both interfaces to a common subnet.";
        private const int UnifiedMirrorRetryCount = 3;
        private const int UnifiedMirrorRetryDelayMs = 150;

        /// <summary>
        /// Creates an integrated HMI connection linked to an in-project PLC CPU.
        /// </summary>
        public static object HmiConnectionIntegrate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string hmiDeviceKey,
            string plcDeviceKey,
            string connectionName,
            string hmiInterfacePath,
            string plcCpuPath,
            string plcInterfacePath,
            string communicationManagementOwnedBy,
            bool connectSubnet = true)
        {
            const string method = "tia.network.hmi_connection.integrate";
            RequireNonEmpty(hmiDeviceKey, "args.hmiDevice", method);
            RequireNonEmpty(plcDeviceKey, "args.plcDevice", method);

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, hmiDeviceKey.Trim(), out var hmiDevice, out var hmiHint))
            {
                throw new InvalidOperationException("HMI device not found: " + hmiDeviceKey.Trim() + ". " + hmiHint);
            }

            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, plcDeviceKey.Trim(), out var plcDevice, out var plcHint))
            {
                throw new InvalidOperationException("PLC device not found: " + plcDeviceKey.Trim() + ". " + plcHint);
            }

            var hmiDeviceName = TiaOpennessProjectOperations.GetStringProperty(hmiDevice, "Name") ?? hmiDeviceKey.Trim();

            // Unified panels mirror the HW connection in HmiSoftware.Connections. Comfort/Advanced panels do not: HmiTarget.Connections
            // holds only non-integrated connections (live: an integrated HMI_Connection_1 compiled under the HMI but was
            // missing there), so on a classic panel only the name check against that composition is done.
            var classicHmi = TiaOpennessProjectLibraryOperations.FindSoftwareByTypeName(
                hmiDevice, tiaPortalType.Assembly, TiaOpennessHmiClassicOperations.HmiTargetTypeName, out _);
            Func<List<string>> mirrorNames = classicHmi != null
                ? (Func<List<string>>)(() => TiaOpennessHmiClassicOperations.ConnectionNames(classicHmi))
                : () => TiaOpennessHmiUnifiedOperations.ConnectionNames(tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey.Trim());
            Func<string, bool> mirrorHas = name => classicHmi != null
                ? mirrorNames().Contains(name, StringComparer.Ordinal)
                : TryReadUnifiedConnectionSnapshot(tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey.Trim(), name) != null;
            var plcDeviceName = TiaOpennessProjectOperations.GetStringProperty(plcDevice, "Name") ?? plcDeviceKey.Trim();

            if (!TryResolveSelectedNetworkInterface(
                    asm, hmiDevice, hmiDeviceName, hmiInterfacePath?.Trim(), "HMI",
                    out var hmiInterfaceEntry, out var hmiInterfaceSelection, out var resolvedHmiInterfacePath))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, hmiInterfaceSelection.Error, InterfaceSelectionHint);
            }

            if (!TryResolveSelectedNetworkInterface(
                    asm, plcDevice, plcDeviceName, plcInterfacePath?.Trim(), "PLC",
                    out var plcInterfaceEntry, out var plcInterfaceSelection, out var resolvedPlcInterfacePath))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, plcInterfaceSelection.Error, InterfaceSelectionHint);
            }

            AddFirstEthernetNotice("HMI", "hmiInterfacePath", hmiInterfaceSelection, resolvedHmiInterfacePath);
            AddFirstEthernetNotice("PLC", "plcInterfacePath", plcInterfaceSelection, resolvedPlcInterfacePath);

            if (!TryResolvePlcCpuDeviceItem(
                    asm,
                    plcDevice,
                    plcDeviceKey.Trim(),
                    plcCpuPath?.Trim(),
                    plcInterfaceEntry,
                    method,
                    out var plcCpuItem,
                    out var resolvedPlcCpuPath,
                    out var cpuError))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, cpuError, IntegrateFailureHint.Trim());
            }

            var hmiInterfaceItem = hmiInterfaceEntry.DeviceItem;
            var partnerNode = plcInterfaceEntry.Node
                ?? throw new InvalidOperationException(
                    "No partner Node on PLC interface '" + resolvedPlcInterfacePath + "'." + IntegrateFailureHint);

            if (asm.GetType(CommunicationManagementTypeName, throwOnError: false) == null)
            {
                // HW.Features.CommunicationManagement exists from Openness V21 only (V19/V20 DLLs compared).
                throw new TiaMcpException(
                    McpErrorCodes.NotSupportedInVersion,
                    "TIA Portal " + (TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel ?? "of this instance")
                    + " has no Openness API for integrated HMI connections (CommunicationManagement, from V21).",
                    "Create the HMI connection in TIA Portal itself (devices & networks), or use a TIA Portal V21 instance "
                    + "(TiaInstance(acquire) with version V21).");
            }

            var cmCandidates = FindAllCommunicationManagement(asm, hmiDevice);
            if (cmCandidates.Count == 0)
            {
                throw new InvalidOperationException(
                    "CommunicationManagement not found on HMI device '" + hmiDeviceKey.Trim() + "'." + IntegrateFailureHint);
            }

            var selected = SelectCommunicationManagementEntry(
                cmCandidates,
                communicationManagementOwnedBy?.Trim(),
                hmiDeviceKey.Trim(),
                out var ownedByPathAmbiguous);

            var hwConnections = selected.Connections
                ?? throw new InvalidOperationException("CommunicationManagement.Connections not found.");

            string trimmedName;
            if (string.IsNullOrWhiteSpace(connectionName))
            {
                var taken = AsEnumerable(hwConnections as IEnumerable).OfType<object>()
                    .Select(c => TiaOpennessProjectOperations.GetStringProperty(c, "LocalConnectionName"))
                    .ToList();
                trimmedName = HmiConnectionIntegratePlanner.NextFreeConnectionName(taken);
                while (mirrorHas(trimmedName))
                {
                    taken.Add(trimmedName);
                    trimmedName = HmiConnectionIntegratePlanner.NextFreeConnectionName(taken);
                }

                TiaMcpCallContext.RecordDefault("connectionName", trimmedName);
            }
            else
            {
                trimmedName = connectionName.Trim();
            }

            var subnetReport = EnsureCommonSubnet(project, hmiInterfaceEntry, plcInterfaceEntry, connectSubnet);

            var ownedByItem = selected.OwnedByItem ?? hmiInterfaceItem;
            var localNode = GetFirstNetworkNode(asm, ownedByItem)
                ?? GetFirstNetworkNode(asm, hmiInterfaceItem)
                ?? throw new InvalidOperationException(
                    "No local Node on CommunicationManagement OwnedBy '" + selected.OwnedByPath + "' or HMI interface '"
                    + resolvedHmiInterfacePath + "'." + IntegrateFailureHint);

            var unifiedNamesBefore = mirrorNames();
            var hwConnection = TryCreateHwHmiConnection(asm, hwConnections, localNode, plcCpuItem, partnerNode, out var createError)
                ?? RecoverFailedCreate(
                    createError,
                    asm,
                    project,
                    hmiDevice,
                    hmiDeviceName,
                    plcDevice,
                    plcDeviceName,
                    plcCpuItem,
                    () => TryCreateHwHmiConnection(asm, hwConnections, localNode, plcCpuItem, partnerNode, out _),
                    compileErrors => HmiConnectionIntegratePlanner.BuildCreateFailureHint(
                        ToPlannerCandidate(selected),
                        ownedByPathAmbiguous,
                        hmiInterfaceEntry.ConnectedSubnetName,
                        plcInterfaceEntry.ConnectedSubnetName,
                        compileErrors),
                    new
                    {
                        hmiDevice = hmiDeviceName,
                        hmiInterfacePath = resolvedHmiInterfacePath,
                        hmiSubnet = hmiInterfaceEntry.ConnectedSubnetName,
                        plcDevice = plcDeviceName,
                        plcCpuPath = resolvedPlcCpuPath,
                        plcInterfacePath = resolvedPlcInterfacePath,
                        plcSubnet = plcInterfaceEntry.ConnectedSubnetName,
                        plcAddress = plcInterfaceEntry.Address,
                        communicationManagementOwnedBy = selected.OwnedByPath,
                        // Kept on failure: a client that disconnected a node before must know integrate connected it again.
                        subnetChange = new
                        {
                            action = subnetReport.Action,
                            name = subnetReport.Name,
                            created = subnetReport.Created,
                            hmiAddressChanged = subnetReport.HmiAddressAfter == null
                                ? null
                                : new { from = subnetReport.HmiAddressBefore, to = subnetReport.HmiAddressAfter }
                        }
                    });
            SetStringProperty(hwConnection, "LocalConnectionName", trimmedName);

            // TIA keeps connection names unique in the project and silently gives the connection another name when the
            // wanted one is used elsewhere (live: a second HMI got HMI_Connection_3 instead of _1, and the
            // result said integrated false because the mirror was looked up under the wanted name).
            var actualName = TiaOpennessProjectOperations.GetStringProperty(hwConnection, "LocalConnectionName");
            if (!string.IsNullOrWhiteSpace(actualName) && !string.Equals(actualName.Trim(), trimmedName, StringComparison.Ordinal))
            {
                TiaMcpCallContext.AddNotice("TIA named the connection '" + actualName.Trim() + "' instead of '" + trimmedName
                    + "' (connection names are unique in the project); use that name in later calls.");
                trimmedName = actualName.Trim();
                RecordRenamedDefault(connectionName, trimmedName);
            }

            DeleteExistingHwConnectionExcept(hwConnections, trimmedName, hwConnection);

            // The Unified mirror can carry another name than the HW connection; take the one connection that is new.
            if (!mirrorHas(trimmedName))
            {
                var added = mirrorNames()
                    .Except(unifiedNamesBefore, StringComparer.Ordinal)
                    .ToList();
                if (added.Count == 1)
                {
                    TiaMcpCallContext.AddNotice("TIA named the connection '" + added[0] + "' instead of '" + trimmedName
                        + "' (connection names are unique in the project); use that name in later calls.");
                    trimmedName = added[0];
                    RecordRenamedDefault(connectionName, trimmedName);
                }
            }

            if (classicHmi != null)
            {
                return new
                {
                    integrated = true,
                    connectionName = trimmedName,
                    hmiSoftwareKind = "HmiTarget",
                    communicationManagementOwnedBy = selected.OwnedByPath,
                    localInterface = ReadNodeName(GetPropertyValue(hwConnection, "LocalInterface")),
                    partnerInterface = ReadNodeName(GetPropertyValue(hwConnection, "PartnerInterface")),
                    hmiInterfacePath = resolvedHmiInterfacePath,
                    plcCpuPath = resolvedPlcCpuPath,
                    plcInterfacePath = resolvedPlcInterfacePath,
                    partnerAddress = plcInterfaceEntry.Address,
                    subnet = new
                    {
                        action = subnetReport.Action,
                        name = subnetReport.Name,
                        created = subnetReport.Created,
                        hmiAddressChanged = subnetReport.HmiAddressAfter == null
                            ? null
                            : new { from = subnetReport.HmiAddressBefore, to = subnetReport.HmiAddressAfter },
                        warning = subnetReport.Warning
                    },
                    hwIsValid = CoerceBool(GetPropertyValue(hwConnection, "IsValid")),
                    hint = "Integrated connection created in the device configuration of the classic HMI. It is not listed by "
                        + "TiaHmiClassic(list, connection), which holds only non-integrated connections; TiaProject(compile) checks it.",
                    nextSteps = new[]
                    {
                        "TiaHmiClassic(import, tag) with external tags that link Connection '" + trimmedName + "' and a ControllerTag.",
                        "TiaProject(compile) checks both devices."
                    }
                };
            }

            TryDeleteStaleUnifiedConnection(tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey.Trim(), trimmedName);

            var snapshot = TryReadUnifiedConnectionSnapshotWithRetry(
                tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey.Trim(), trimmedName);
            var integrated = snapshot != null && !string.IsNullOrEmpty(snapshot.Partner);

            // Openness V21 reports the "Online" setting of the TIA connection editor as DisabledAtStartup with the opposite
            // meaning of its name: true is online. TIA creates integrated connections
            // online; one that comes up offline is switched online, because an engineered PLC link is meant to be active.
            var startupReset = false;
            if (integrated && snapshot.Online == false)
            {
                TiaOpennessHmiUnifiedOperations.SetConnection(
                    tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey.Trim(), trimmedName,
                    HmiConnectionPropertyCatalog.OnlineProperty, "true");
                startupReset = true;
            }

            return new
            {
                integrated,
                connectionName = trimmedName,
                partner = snapshot?.Partner,
                node = snapshot?.Node,
                station = snapshot?.Station,
                communicationDriver = snapshot?.CommunicationDriver,
                communicationManagementOwnedBy = selected.OwnedByPath,
                communicationManagementHostsHmiSoftware = selected.HostsHmiSoftware,
                localInterface = ReadNodeName(GetPropertyValue(hwConnection, "LocalInterface")),
                partnerInterface = ReadNodeName(GetPropertyValue(hwConnection, "PartnerInterface")),
                hmiInterfacePath = resolvedHmiInterfacePath,
                plcCpuPath = resolvedPlcCpuPath,
                plcInterfacePath = resolvedPlcInterfacePath,
                partnerAddress = plcInterfaceEntry.Address,
                partnerConnectedSubnet = plcInterfaceEntry.ConnectedSubnetName,
                subnet = new
                {
                    action = subnetReport.Action,
                    name = subnetReport.Name,
                    created = subnetReport.Created,
                    hmiAddressChanged = subnetReport.HmiAddressAfter == null
                        ? null
                        : new { from = subnetReport.HmiAddressBefore, to = subnetReport.HmiAddressAfter },
                    warning = subnetReport.Warning
                },
                hmiInterfaceSelection = new
                {
                    reason = hmiInterfaceSelection.Reason,
                    candidateCount = hmiInterfaceSelection.CandidateCount
                },
                plcInterfaceSelection = new
                {
                    reason = plcInterfaceSelection.Reason,
                    candidateCount = plcInterfaceSelection.CandidateCount
                },
                hwIsValid = CoerceBool(GetPropertyValue(hwConnection, "IsValid")),
                online = startupReset ? true : snapshot?.Online,
                switchedOnline = startupReset,
                hint = (integrated
                    ? "Integrated connection created. Confirm partnerAddress against TiaNetworkNode(getAttributes) and TiaHmiUnified(get, connection)."
                    : "HW connection was created but the Unified mirror has no partner yet. Run TiaHmiUnified(get, connection) "
                    + "after a short wait; if partner stays null, run TiaNetwork(hmiConnectionManagementDiscover) and pass "
                    + "communicationManagementOwnedBy.")
                    + (subnetReport.Warning == null ? string.Empty : " " + subnetReport.Warning),
                nextSteps = integrated
                    ? new[]
                    {
                        "TiaHmiUnified(set, tag) with attributes {\"Connection\":\"" + trimmedName + "\",\"PlcTag\":\"...\"} binds HMI tags to PLC tags.",
                        "TiaProject(compile) checks both devices."
                    }
                    : new[] { "TiaHmiUnified(get, connection) with name '" + trimmedName + "'." }
            };
        }

        /// <summary>A defaulted connection name that TIA changed is reported with the name TIA chose.</summary>
        private static void RecordRenamedDefault(string requestedName, string actualName)
        {
            if (string.IsNullOrWhiteSpace(requestedName))
            {
                TiaMcpCallContext.RecordDefault("connectionName", actualName);
            }
        }

        private static void AddFirstEthernetNotice(
            string role,
            string argumentName,
            NetworkInterfaceSelectionResult selection,
            string resolvedPath)
        {
            if (selection.Reason != "firstEthernet")
            {
                return;
            }

            TiaMcpCallContext.RecordDefault(argumentName, resolvedPath);
            TiaMcpCallContext.AddNotice(
                "No " + role + " interface was on a subnet yet; integrate took the first Ethernet interface " + resolvedPath
                + " of " + selection.CandidateCount + " candidates. Pass " + argumentName
                + " (TiaNetwork(interfacesDiscover)) to use another one.");
        }

        /// <summary>Outcome of <see cref="EnsureCommonSubnet"/>, serialized as the subnet field of the integrate result.</summary>
        internal sealed class IntegrateSubnetReport
        {
            public string Action { get; set; }

            public string Name { get; set; }

            public bool Created { get; set; }

            public string HmiAddressBefore { get; set; }

            public string HmiAddressAfter { get; set; }

            public string Warning { get; set; }
        }

        /// <summary>
        /// Puts the HMI and the PLC interface on one subnet (see <see cref="HmiConnectionIntegratePlanner.PlanSubnet"/>)
        /// and moves the HMI address to the next free one when it collides with another node on that subnet (MTP700 and
        /// ET 200SP both came with the same default address in the live test).
        /// </summary>
        private static IntegrateSubnetReport EnsureCommonSubnet(
            object project,
            NetworkInterfaceDiscoveryEntry hmi,
            NetworkInterfaceDiscoveryEntry plc,
            bool connectSubnet)
        {
            var action = HmiConnectionIntegratePlanner.PlanSubnet(hmi.ConnectedSubnetName, plc.ConnectedSubnetName, connectSubnet);
            var report = new IntegrateSubnetReport
            {
                Action = char.ToLowerInvariant(action.ToString()[0]) + action.ToString().Substring(1),
                Name = plc.ConnectedSubnetName ?? hmi.ConnectedSubnetName
            };
            object subnet = null;
            switch (action)
            {
                case HmiConnectionIntegratePlanner.SubnetAction.ConnectHmi:
                    subnet = ConnectedSubnetOf(plc.Node);
                    ConnectNodeToSubnet(hmi.Node, subnet, hmi.DeviceItemPath, report.Name);
                    hmi.ConnectedSubnetName = report.Name;
                    break;
                case HmiConnectionIntegratePlanner.SubnetAction.ConnectPlc:
                    subnet = ConnectedSubnetOf(hmi.Node);
                    ConnectNodeToSubnet(plc.Node, subnet, plc.DeviceItemPath, report.Name);
                    plc.ConnectedSubnetName = report.Name;
                    break;
                case HmiConnectionIntegratePlanner.SubnetAction.CreateAndConnectBoth:
                    var existing = AsEnumerable(GetPropertyValue(project, "Subnets") as IEnumerable).OfType<object>()
                        .Select(s => TiaOpennessProjectOperations.GetStringProperty(s, "Name"));
                    report.Name = NextFreeSubnetName(existing, null);
                    if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(plc.Node, "CreateAndConnectToSubnet", out subnet, out var err, report.Name))
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.OpennessError,
                            "Node.CreateAndConnectToSubnet('" + report.Name + "') failed on " + plc.DeviceItemPath + ": " + err,
                            "Create the subnet with TiaNetworkSubnet(nodeCreateAndConnect), or call integrate with connectSubnet false.");
                    }

                    report.Created = true;
                    ConnectNodeToSubnet(hmi.Node, subnet, hmi.DeviceItemPath, report.Name);
                    plc.ConnectedSubnetName = report.Name;
                    hmi.ConnectedSubnetName = report.Name;
                    break;
                case HmiConnectionIntegratePlanner.SubnetAction.DifferentSubnets:
                    report.Warning = "The HMI interface is on subnet " + hmi.ConnectedSubnetName + " and the PLC interface on "
                        + plc.ConnectedSubnetName + "; the compile reports the connection until both share one subnet "
                        + "(TiaNetworkSubnet(nodeDisconnect), then TiaNetworkSubnet(nodeConnect)).";
                    break;
                case HmiConnectionIntegratePlanner.SubnetAction.Skipped:
                    report.Warning = "The HMI and PLC interfaces are not on a common subnet (connectSubnet false); the compile "
                        + "reports the connection until they are. Connect them with TiaNetworkSubnet(nodeConnect).";
                    break;
            }

            if (subnet != null && action != HmiConnectionIntegratePlanner.SubnetAction.ConnectPlc)
            {
                ResolveHmiAddressConflict(subnet, hmi, report);
            }

            return report;
        }

        private static object ConnectedSubnetOf(object node)
        {
            return TryGetAttributeObject(node, "ConnectedSubnet", out var subnet) && subnet != null
                ? subnet
                : throw new InvalidOperationException("The interface node reports a subnet name but no ConnectedSubnet object.");
        }

        private static void ConnectNodeToSubnet(object node, object subnet, string deviceItemPath, string subnetName)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "ConnectToSubnet", out _, out var err, subnet))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "ConnectToSubnet(" + subnetName + ") failed on " + deviceItemPath + ": " + err,
                    "Connect it with TiaNetworkSubnet(nodeConnect), or call integrate with connectSubnet false.");
            }
        }

        private static void ResolveHmiAddressConflict(object subnet, NetworkInterfaceDiscoveryEntry hmi, IntegrateSubnetReport report)
        {
            if (!TryGetNodeAttributeString(hmi.Node, "Address", out var hmiAddress) || string.IsNullOrWhiteSpace(hmiAddress))
            {
                return;
            }

            var addresses = new List<string>();
            foreach (var node in AsEnumerable(GetPropertyValue(subnet, "Nodes") as IEnumerable).OfType<object>())
            {
                if (TryGetNodeAttributeString(node, "Address", out var address) && !string.IsNullOrWhiteSpace(address))
                {
                    addresses.Add(address.Trim());
                }
            }

            if (addresses.Count(a => string.Equals(a, hmiAddress.Trim(), StringComparison.OrdinalIgnoreCase)) < 2)
            {
                return;
            }

            TryGetNodeAttributeString(hmi.Node, "SubnetMask", out var mask);
            var free = TiaNetworkProvisionPlanner.FindFreeAddress(hmiAddress, mask, addresses);
            if (free == null)
            {
                report.Warning = "The HMI address " + hmiAddress + " is used by another node on " + report.Name
                    + " and the subnet has no free address; set one with TiaNetworkNode(setIpv4).";
                return;
            }

            WriteNodeAttribute(hmi.Node, "Address", free);
            hmi.Address = free;
            report.HmiAddressBefore = hmiAddress;
            report.HmiAddressAfter = free;
        }

        private static CommunicationManagementEntry SelectCommunicationManagementEntry(
            List<CommunicationManagementEntry> cmCandidates,
            string explicitOwnedByPath,
            string hmiDeviceKey,
            out bool ownedByPathAmbiguous)
        {
            var plannerCandidates = cmCandidates.Select(ToPlannerCandidate).ToList();
            HmiConnectionIntegratePlanner.CommunicationManagementCandidate selectedPlanner;
            if (!string.IsNullOrWhiteSpace(explicitOwnedByPath))
            {
                var matches = plannerCandidates
                    .Where(c => string.Equals(c.OwnedByPath, explicitOwnedByPath, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (matches.Count == 0)
                {
                    var available = string.Join(
                        ", ",
                        cmCandidates.Select(c => c.OwnedByPath ?? string.Empty));
                    throw new InvalidOperationException(
                        "CommunicationManagement ownedByPath '" + explicitOwnedByPath
                        + "' not found on HMI device '" + hmiDeviceKey + "'. Available: " + available + "."
                        + IntegrateFailureHint);
                }

                selectedPlanner = HmiConnectionIntegratePlanner.SelectAmongSamePath(matches);
            }
            else
            {
                selectedPlanner = HmiConnectionIntegratePlanner.SelectCommunicationManagement(plannerCandidates);
            }

            // Paths are not unique: a runtime item renamed like the station shares its path with the station root item,
            // so map back by position, never by path.
            ownedByPathAmbiguous = plannerCandidates.Count(c =>
                string.Equals(c.OwnedByPath, selectedPlanner.OwnedByPath, StringComparison.OrdinalIgnoreCase)) > 1;
            return cmCandidates[plannerCandidates.IndexOf(selectedPlanner)];
        }

        /// <summary>Lists CommunicationManagement instances on a WinCC Unified HMI device (read-only).</summary>
        public static object HmiConnectionManagementDiscover(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string hmiDeviceKey)
        {
            const string method = "tia.network.hmi_connection.management_discover";
            RequireNonEmpty(hmiDeviceKey, "args.hmiDevice", method);

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, hmiDeviceKey.Trim(), out var hmiDevice, out var hint))
            {
                throw new InvalidOperationException("HMI device not found: " + hmiDeviceKey.Trim() + ". " + hint);
            }

            var candidates = FindAllCommunicationManagement(asm, hmiDevice);
            var items = candidates.Select(c => (object)new
            {
                ownedByPath = c.OwnedByPath,
                hostsHmiSoftware = c.HostsHmiSoftware,
                pathAmbiguous = candidates.Count(other =>
                    string.Equals(other.OwnedByPath, c.OwnedByPath, StringComparison.OrdinalIgnoreCase)) > 1,
                connectionCount = c.ConnectionCount,
                connections = DescribeHwConnections(c.Connections)
            }).ToArray();

            var recommended = HmiConnectionIntegratePlanner.SelectCommunicationManagement(
                candidates.Select(ToPlannerCandidate));

            return new
            {
                hmiDevice = hmiDeviceKey.Trim(),
                count = items.Length,
                recommendedOwnedByPath = recommended?.OwnedByPath,
                items,
                recommendedHostsHmiSoftware = recommended?.HostsHmiSoftware,
                hint = "Prefer recommendedOwnedByPath for TiaNetwork(hmiConnectionIntegrate); it is the DeviceItem hosting the "
                    + "HmiSoftware (hostsHmiSoftware) when that item has a CommunicationManagement. A pathAmbiguous path "
                    + "(runtime named like the station) resolves to the HmiSoftware host."
            };
        }

        private sealed class CommunicationManagementEntry
        {
            public object Service { get; set; }

            public object Connections { get; set; }

            public object OwnedByItem { get; set; }

            public string OwnedByPath { get; set; }

            public int ConnectionCount { get; set; }

            public bool HostsHmiSoftware { get; set; }
        }

        private sealed class UnifiedConnectionSnapshot
        {
            public string Partner { get; set; }

            public string Node { get; set; }

            public string Station { get; set; }

            public string CommunicationDriver { get; set; }

            public bool? Online { get; set; }
        }

        /// <summary>HW <c>Create&lt;HmiConnection&gt;</c>; null with <paramref name="error"/> when Openness rejects it.</summary>
        private static object TryCreateHwHmiConnection(
            Assembly asm,
            object hwConnections,
            object localNode,
            object partnerCpuItem,
            object partnerNode,
            out string error)
        {
            error = null;
            var hmiConnectionType = asm.GetType(HwHmiConnectionTypeName, throwOnError: true);
            var createMethod = hwConnections.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3)
                ?? throw new InvalidOperationException("ConnectionComposition.Create<T>(Node, DeviceItem, Node) not found.");

            var genericCreate = createMethod.MakeGenericMethod(hmiConnectionType);
            try
            {
                return genericCreate.Invoke(hwConnections, new[] { localNode, partnerCpuItem, partnerNode })
                    ?? throw new InvalidOperationException("HW Create<HmiConnection> returned null.");
            }
            catch (TargetInvocationException ex)
            {
                error = "HW Create<HmiConnection> failed: " + DescribeExceptionChain(UnwrapReflectionException(ex));
                return null;
            }
        }

        /// <summary>
        /// Handles a failed HW <c>Create&lt;HmiConnection&gt;</c>: compiles the HMI and the PLC station and tries Create
        /// once more. A user test failed 20 times until the project was compiled; live Create failed on a
        /// retrieved project until a compile and then worked, while new CPUs with open security settings integrated at
        /// once (the settings block the CPU compile, not Create). When the retry fails too, the compile errors and the
        /// PLC security gaps are reported as missing with options; the interface/subnet hint only when both are clean.
        /// Returns the connection or throws the guidance error.
        /// </summary>
        private static object RecoverFailedCreate(
            string message,
            Assembly asm,
            object project,
            object hmiDevice,
            string hmiDeviceName,
            object plcDevice,
            string plcDeviceName,
            object plcCpuItem,
            Func<object> retry,
            Func<IReadOnlyList<string>, string> interfaceHint,
            object context)
        {
            var compileErrors = new List<string>();
            var facts = TiaOpennessPlcSecurityProbe.Probe(asm, project, plcDevice, plcDeviceName, plcCpuItem);
            var compiled = TiaOpennessPlcSecurityProbe.CompileStations(
                asm,
                new[] { (hmiDevice, hmiDeviceName), (plcDevice, plcDeviceName) },
                facts,
                compileErrors);
            if (compiled.Count > 0)
            {
                var connection = retry();
                if (connection != null)
                {
                    TiaMcpCallContext.AddNotice("Create<HmiConnection> failed at first; integrate compiled " + string.Join(" and ", compiled)
                        + " and created the connection on the second attempt"
                        + (compileErrors.Count == 0 ? "." : " (the compile reported errors; see TiaProject(compile))."));
                    var open = PlcSecurityGuidancePlanner.Missing(facts);
                    if (open.Count > 0)
                    {
                        TiaMcpCallContext.AddNotice("Still open before the PLC compiles or downloads: " + string.Join(" ", open) + " "
                            + McpGuidance.Summarize(PlcSecurityGuidancePlanner.Options(facts)));
                    }

                    return connection;
                }
            }

            var missing = PlcSecurityGuidancePlanner.Missing(facts);
            var options = PlcSecurityGuidancePlanner.Options(facts);
            string hint;
            List<string> nextSteps;
            if (missing.Count > 0)
            {
                hint = "Create failed again after compiling " + (compiled.Count == 0 ? "nothing" : string.Join(" and ", compiled))
                    + ". The PLC does not compile until these prerequisites are met: " + string.Join(" ", missing) + " "
                    + McpGuidance.Summarize(options) + " The client decides with the user; then repeat "
                    + "TiaNetwork(hmiConnectionIntegrate) with the same arguments.";
                nextSteps = new List<string>
                {
                    "Run the operations of one option in details.options (ask the user which one).",
                    "TiaNetwork(hmiConnectionIntegrate) again with the same arguments."
                };
            }
            else
            {
                hint = (compiled.Count > 0 && compileErrors.Count == 0
                        ? "The PLC security settings are complete and " + string.Join(" and ", compiled) + " compiled without "
                          + "errors, but Create failed again on the second attempt. "
                        : string.Empty)
                    + interfaceHint(compileErrors) + IntegrateFailureHint;
                nextSteps = new List<string> { "TiaNetwork(interfacesDiscover)", "TiaNetwork(hmiConnectionManagementDiscover)" };
            }

            var details = McpGuidance.Build(
                missing,
                options,
                new
                {
                    connection = context,
                    plcSecurity = PlcSecurityGuidancePlanner.Context(facts),
                    compiled = compiled.Count == 0 ? null : compiled,
                    cpuCompileErrors = compileErrors.Count == 0 ? null : compileErrors
                },
                nextSteps);
            throw new TiaMcpException(McpErrorCodes.OpennessError, message, hint, details: details);
        }

        private static List<CommunicationManagementEntry> FindAllCommunicationManagement(Assembly asm, object device)
        {
            var cmType = asm.GetType(CommunicationManagementTypeName, throwOnError: false);
            if (cmType == null)
            {
                return new List<CommunicationManagementEntry>();
            }

            var containerType = asm.GetType(SoftwareContainerTypeName, throwOnError: false);
            var results = new List<CommunicationManagementEntry>();
            WalkDeviceItemsWithPath(device, (item, path) =>
            {
                var service = InvokeGetGenericService(item, cmType);
                if (service == null)
                {
                    return;
                }

                var connections = GetPropertyValue(service, "Connections");
                var ownedBy = GetPropertyValue(service, "OwnedBy") ?? item;
                var countObj = GetPropertyValue(connections, "Count");
                var count = countObj is int i ? i : 0;
                results.Add(new CommunicationManagementEntry
                {
                    Service = service,
                    Connections = connections,
                    OwnedByItem = ownedBy,
                    OwnedByPath = path,
                    ConnectionCount = count,
                    HostsHmiSoftware = DeviceItemHostsUnifiedHmiSoftware(item, containerType)
                });
            });
            return results;
        }

        private static void WalkDeviceItemsWithPath(object device, Action<object, string> visit)
        {
            if (GetPropertyValue(device, "DeviceItems") is not IEnumerable top)
            {
                return;
            }

            void Walk(object node, string currentPath)
            {
                if (node == null)
                {
                    return;
                }

                visit(node, currentPath);
                if (GetPropertyValue(node, "DeviceItems") is not IEnumerable children)
                {
                    return;
                }

                foreach (var child in AsEnumerable(children).OfType<object>())
                {
                    if (child == null)
                    {
                        continue;
                    }

                    var childName = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                    var childPath = DeviceItemPathHelper.BuildChildPath(currentPath, childName);
                    Walk(child, childPath);
                }
            }

            foreach (var item in AsEnumerable(top).OfType<object>())
            {
                if (item == null)
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
                Walk(item, name ?? "?");
            }
        }

        private static object GetFirstNetworkNode(Assembly asm, object interfaceDeviceItem)
        {
            if (GetNetworkInterface(asm, interfaceDeviceItem) is not { } networkInterface)
            {
                return null;
            }

            if (GetPropertyValue(networkInterface, "Nodes") is not IEnumerable nodes)
            {
                return null;
            }

            foreach (var node in AsEnumerable(nodes).OfType<object>())
            {
                if (node != null)
                {
                    return node;
                }
            }

            return null;
        }

        private static bool TryResolvePlcCpuDeviceItem(
            Assembly asm,
            object plcDevice,
            string plcDeviceKey,
            string explicitPath,
            NetworkInterfaceDiscoveryEntry plcInterfaceEntry,
            string method,
            out object plcCpuItem,
            out string resolvedPath,
            out string error)
        {
            plcCpuItem = null;
            resolvedPath = null;
            error = null;

            var deviceName = TiaOpennessProjectOperations.GetStringProperty(plcDevice, "Name") ?? plcDeviceKey.Trim();

            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                var trimmedExplicit = explicitPath.Trim();
                if (HmiConnectionPartnerTargetPlanner.IsStationRootPartnerPath(deviceName, trimmedExplicit))
                {
                    // Create<HmiConnection> takes a DeviceItem; the station itself is a Device and failed with "DeviceImpl
                    // cannot be converted to DeviceItem" (user test). The station name stands for its CPU.
                    var resolved = TryResolvePlcCpuDeviceItem(
                        asm, plcDevice, plcDeviceKey, null, plcInterfaceEntry, method, out plcCpuItem, out resolvedPath, out error);
                    if (resolved)
                    {
                        TiaMcpCallContext.AddNotice("plcCpuPath '" + trimmedExplicit + "' is the station; its CPU DeviceItem '"
                            + resolvedPath + "' was used.");
                    }

                    return resolved;
                }

                if (!TryFindDeviceItemInDevice(plcDevice, trimmedExplicit, out plcCpuItem, out var hint))
                {
                    error = "PLC CPU device item not found: " + trimmedExplicit + ". " + hint + " "
                        + HmiConnectionPartnerTargetPlanner.Et200SpPartnerHint;
                    return false;
                }

                resolvedPath = HmiConnectionPartnerTargetPlanner.ResolveCanonicalPartnerPath(deviceName, trimmedExplicit);
                return true;
            }

            if (plcInterfaceEntry?.DeviceItem != null
                && TryFindPlcCpuHostForDeviceItem(asm, plcDevice, deviceName, plcInterfaceEntry.DeviceItem, out plcCpuItem, out resolvedPath))
            {
                return true;
            }

            var cpuItems = TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(plcDevice, asm);
            if (cpuItems.Count == 1)
            {
                plcCpuItem = cpuItems[0];
                if (TryFindDeviceItemPath(plcDevice, plcCpuItem, out resolvedPath)
                    || TryResolvePartnerPathByDeviceItemName(plcCpuItem, out resolvedPath))
                {
                    return true;
                }
            }

            if (cpuItems.Count > 1)
            {
                error = "Multiple CPU DeviceItems under '" + plcDeviceKey + "'. Pass plcCpuPath explicitly. Required for "
                    + method + ".";
                return false;
            }

            var plcSoftwareHosts = CollectPlcSoftwareHostDeviceItems(plcDevice, asm);
            if (plcSoftwareHosts.Count == 1)
            {
                plcCpuItem = plcSoftwareHosts[0];
                if (TryResolvePartnerPathForHost(plcDevice, deviceName, plcCpuItem, plcSoftwareHosts.Count, out resolvedPath))
                {
                    return true;
                }
            }

            if (plcSoftwareHosts.Count > 1)
            {
                error = "Multiple PlcSoftware host DeviceItems under '" + plcDeviceKey
                    + "'. Pass plcCpuPath explicitly. Required for " + method + ".";
                return false;
            }

            error = "No CPU DeviceItem found under '" + plcDeviceKey + "'. Pass plcCpuPath explicitly. Required for "
                + method + ". " + HmiConnectionPartnerTargetPlanner.Et200SpPartnerHint;
            return false;
        }

        private static bool TryResolvePartnerPathForHost(
            object plcDevice,
            string deviceName,
            object host,
            int plcSoftwareHostCount,
            out string resolvedPath)
        {
            resolvedPath = null;
            if (HmiConnectionPartnerTargetPlanner.ShouldUseStationAsPartner(ReferenceEquals(host, plcDevice), plcSoftwareHostCount))
            {
                resolvedPath = HmiConnectionPartnerTargetPlanner.ResolveStationRootPartnerPath(deviceName);
                return !string.IsNullOrEmpty(resolvedPath);
            }

            if (TryFindDeviceItemPath(plcDevice, host, out resolvedPath))
            {
                return true;
            }

            return TryResolvePartnerPathByDeviceItemName(host, out resolvedPath);
        }

        private static bool TryResolvePartnerPathByDeviceItemName(object deviceItem, out string resolvedPath)
        {
            resolvedPath = TiaOpennessProjectOperations.GetStringProperty(deviceItem, "Name");
            return !string.IsNullOrWhiteSpace(resolvedPath);
        }

        private static bool TryFindPlcCpuHostForDeviceItem(
            Assembly asm,
            object plcDevice,
            string deviceName,
            object interfaceDeviceItem,
            out object plcCpuItem,
            out string resolvedPath)
        {
            plcCpuItem = null;
            resolvedPath = null;
            if (plcDevice == null || interfaceDeviceItem == null)
            {
                return false;
            }

            var plcSoftwareHosts = CollectPlcSoftwareHostDeviceItems(plcDevice, asm);
            var hosts = new List<object>();
            hosts.AddRange(TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(plcDevice, asm));
            foreach (var host in plcSoftwareHosts)
            {
                if (!hosts.Any(existing => ReferenceEquals(existing, host)))
                {
                    hosts.Add(host);
                }
            }

            foreach (var host in hosts)
            {
                if (!DeviceItemTreeContains(host, interfaceDeviceItem))
                {
                    continue;
                }

                plcCpuItem = host;
                return TryResolvePartnerPathForHost(plcDevice, deviceName, host, plcSoftwareHosts.Count, out resolvedPath);
            }

            return false;
        }

        private static void WalkDeviceItemSubtree(object node, Action<object> visit)
        {
            if (node == null)
            {
                return;
            }

            visit(node);
            if (GetPropertyValue(node, "DeviceItems") is not IEnumerable children)
            {
                return;
            }

            foreach (var child in AsEnumerable(children).OfType<object>())
            {
                WalkDeviceItemSubtree(child, visit);
            }
        }

        private static bool DeviceItemTreeContains(object ancestorItem, object targetItem)
        {
            if (ancestorItem == null || targetItem == null)
            {
                return false;
            }

            if (ReferenceEquals(ancestorItem, targetItem))
            {
                return true;
            }

            var found = false;
            WalkDeviceItemSubtree(ancestorItem, child =>
            {
                if (ReferenceEquals(child, targetItem))
                {
                    found = true;
                }
            });
            return found;
        }

        private static HmiConnectionIntegratePlanner.CommunicationManagementCandidate ToPlannerCandidate(
            CommunicationManagementEntry entry)
        {
            return new HmiConnectionIntegratePlanner.CommunicationManagementCandidate
            {
                OwnedByPath = entry.OwnedByPath,
                OwnedByName = HmiConnectionIntegratePlanner.ResolveOwnedByName(entry.OwnedByPath),
                ConnectionCount = entry.ConnectionCount,
                HostsHmiSoftware = entry.HostsHmiSoftware
            };
        }

        /// <summary>True when <c>SoftwareContainer.Software</c> on the item is the WinCC Unified HmiSoftware.</summary>
        private static bool DeviceItemHostsUnifiedHmiSoftware(object item, Type containerType)
        {
            if (containerType == null)
            {
                return false;
            }

            var container = InvokeGetGenericService(item, containerType);
            var software = container == null ? null : GetPropertyValue(container, "Software");
            var typeName = software?.GetType().FullName;
            return string.Equals(typeName, UnifiedHmiSoftwareTypeName, StringComparison.Ordinal)
                || string.Equals(typeName, TiaOpennessHmiClassicOperations.HmiTargetTypeName, StringComparison.Ordinal);
        }

        private static List<object> CollectPlcSoftwareHostDeviceItems(object device, Assembly asm)
        {
            var results = new List<object>();
            if (device == null)
            {
                return results;
            }

            var plcSoftwareType = asm.GetType(PlcSoftwareTypeName, throwOnError: false);
            if (plcSoftwareType == null)
            {
                return results;
            }

            var containerType = asm.GetType(SoftwareContainerTypeName, throwOnError: false);

            void Visit(object node)
            {
                if (node == null)
                {
                    return;
                }

                if (DeviceItemHostsPlcSoftware(node, plcSoftwareType, containerType))
                {
                    var duplicate = false;
                    for (var i = 0; i < results.Count; i++)
                    {
                        if (ReferenceEquals(results[i], node))
                        {
                            duplicate = true;
                            break;
                        }
                    }

                    if (!duplicate)
                    {
                        results.Add(node);
                    }
                }

                if (GetPropertyValue(node, "DeviceItems") is not IEnumerable children)
                {
                    return;
                }

                foreach (var child in AsEnumerable(children).OfType<object>())
                {
                    Visit(child);
                }
            }

            Visit(device);
            return results;
        }

        private static bool DeviceItemHostsPlcSoftware(object node, Type plcSoftwareType, Type containerType)
        {
            if (InvokeGetGenericService(node, plcSoftwareType) != null)
            {
                return true;
            }

            if (containerType == null)
            {
                return false;
            }

            var container = InvokeGetGenericService(node, containerType);
            if (container == null)
            {
                return false;
            }

            var software = GetPropertyValue(container, "Software");
            return software != null && plcSoftwareType.IsInstanceOfType(software);
        }

        /// <summary>
        /// Removes a non-integrated Unified shell after HW integrate succeeded; leaves integrated mirrors intact.
        /// </summary>
        private static void TryDeleteStaleUnifiedConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string hmiDeviceKey,
            string connectionName)
        {
            var snapshot = TryReadUnifiedConnectionSnapshotWithRetry(
                tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey, connectionName);
            if (snapshot != null && !string.IsNullOrEmpty(snapshot.Partner))
            {
                return;
            }

            TryDeleteUnifiedConnection(tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey, connectionName);
        }

        private static UnifiedConnectionSnapshot TryReadUnifiedConnectionSnapshotWithRetry(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string hmiDeviceKey,
            string connectionName)
        {
            UnifiedConnectionSnapshot snapshot = null;
            for (var attempt = 0; attempt < UnifiedMirrorRetryCount; attempt++)
            {
                snapshot = TryReadUnifiedConnectionSnapshot(
                    tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey, connectionName);
                if (snapshot != null && !string.IsNullOrEmpty(snapshot.Partner))
                {
                    return snapshot;
                }

                if (attempt < UnifiedMirrorRetryCount - 1)
                {
                    Thread.Sleep(UnifiedMirrorRetryDelayMs);
                }
            }

            return snapshot;
        }

        private static bool TryFindDeviceItemPath(object device, object targetItem, out string path)
        {
            path = null;
            if (device == null || targetItem == null)
            {
                return false;
            }

            var found = false;
            var resolvedPath = (string)null;
            WalkDeviceItemsWithPath(device, (item, itemPath) =>
            {
                if (found)
                {
                    return;
                }

                if (ReferenceEquals(item, targetItem))
                {
                    resolvedPath = itemPath;
                    found = true;
                }
            });
            path = resolvedPath;
            return found;
        }

        private static void DeleteExistingHwConnectionExcept(
            object hwConnections,
            string connectionName,
            object keepConnection)
        {
            foreach (var connection in AsEnumerable(hwConnections as IEnumerable).OfType<object>())
            {
                if (connection == null || ReferenceEquals(connection, keepConnection))
                {
                    continue;
                }

                var localName = TiaOpennessProjectOperations.GetStringProperty(connection, "LocalConnectionName");
                if (!string.Equals(localName, connectionName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                InvokeDelete(connection);
            }
        }

        private static void DeleteExistingHwConnection(object hwConnections, string connectionName, Assembly asm)
        {
            foreach (var connection in AsEnumerable(hwConnections as IEnumerable).OfType<object>())
            {
                if (connection == null)
                {
                    continue;
                }

                var localName = TiaOpennessProjectOperations.GetStringProperty(connection, "LocalConnectionName");
                if (!string.Equals(localName, connectionName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                InvokeDelete(connection);
            }
        }

        private static void TryDeleteUnifiedConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string hmiDeviceKey,
            string connectionName)
        {
            try
            {
                TiaOpennessHmiUnifiedOperations.DeleteConnection(
                    tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey, connectionName);
            }
            catch (InvalidOperationException)
            {
                // The connection does not exist (any more); there is nothing to clean up.
            }
        }

        private static UnifiedConnectionSnapshot TryReadUnifiedConnectionSnapshot(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string hmiDeviceKey,
            string connectionName)
        {
            try
            {
                var raw = TiaOpennessHmiUnifiedOperations.GetConnection(
                    tiaPortalInstance, tiaPortalType, projectKey, hmiDeviceKey, connectionName);
                if (raw is not Dictionary<string, object> dict)
                {
                    return null;
                }

                return new UnifiedConnectionSnapshot
                {
                    Partner = dict.TryGetValue("partner", out var partner) ? partner as string : null,
                    Node = dict.TryGetValue("node", out var node) ? node as string : null,
                    Station = dict.TryGetValue("station", out var station) ? station as string : null,
                    CommunicationDriver = dict.TryGetValue("communicationDriver", out var driver) ? driver as string : null,
                    Online = dict.TryGetValue("online", out var online) ? online as bool? : null
                };
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static object[] DescribeHwConnections(object hwConnections)
        {
            if (hwConnections == null)
            {
                return Array.Empty<object>();
            }

            return AsEnumerable(hwConnections as IEnumerable).OfType<object>().Select(connection => (object)new
            {
                localConnectionName = TiaOpennessProjectOperations.GetStringProperty(connection, "LocalConnectionName"),
                connectionType = Convert.ToString(GetPropertyValue(connection, "ConnectionType")),
                partnerTarget = ReadDeviceItemName(GetPropertyValue(connection, "PartnerTarget")),
                partnerInterface = ReadNodeName(GetPropertyValue(connection, "PartnerInterface")),
                localInterface = ReadNodeName(GetPropertyValue(connection, "LocalInterface"))
            }).ToArray();
        }

        private static string ReadDeviceItemName(object deviceItem)
        {
            return deviceItem == null
                ? null
                : TiaOpennessProjectOperations.GetStringProperty(deviceItem, "Name");
        }

        private static string ReadNodeName(object node)
        {
            return node == null ? null : TiaOpennessProjectOperations.GetStringProperty(node, "Name");
        }

        private static void SetStringProperty(object target, string propertyName, string value)
        {
            var property = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException("Property '" + propertyName + "' not found.");
            property.SetValue(target, value, null);
        }

        private static void InvokeDelete(object target)
        {
            var delete = target.GetType().GetMethod("Delete", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("Delete() not found on " + target.GetType().Name);
            delete.Invoke(target, null);
        }

        /// <summary>All distinct messages of an exception and its inner exceptions; TIA puts the reason in the inner ones.</summary>
        private static string DescribeExceptionChain(Exception ex)
        {
            var messages = new List<string>();
            for (var e = ex; e != null; e = e.InnerException)
            {
                var text = e.Message?.Trim();
                if (!string.IsNullOrEmpty(text) && !messages.Contains(text))
                {
                    messages.Add(text);
                }
            }

            return string.Join(" | ", messages);
        }

        private static Exception UnwrapReflectionException(Exception ex)
        {
            while (ex is TargetInvocationException tie && tie.InnerException != null)
            {
                ex = tie.InnerException;
            }

            return ex;
        }

        private static bool CoerceBool(object value)
        {
            return value is bool b && b;
        }

        private static void RequireNonEmpty(string value, string argName, string method)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(argName + " is required for " + method + ".");
            }
        }
    }
}
