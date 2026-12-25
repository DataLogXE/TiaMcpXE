// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaNetwork, TiaNetworkSubnet, TiaNetworkNode, TiaNetworkIoSystem, TiaNetworkProvision.</summary>
    public static partial class McpToolRegistry
    {
        private const string PProvisionController =
            "Controller station that owns the IO system (CPU), same key as TiaDevice(list).";

        private const string PProvisionControllerItem =
            "Controller interface that owns the IO system (e.g. PLC_1/PROFINET interface_1), from TiaNetwork(interfacesDiscover).";

        private const string PProvisionFilter =
            "Case-insensitive substring of the IO-device station names to provision (e.g. Drive). "
            + "Use this, groupFilter, or devicesJson; the controller station itself is always excluded.";

        private const string PProvisionGroupFilter =
            "Optional case-insensitive substring of the station group path (e.g. 8x Drive PN_3). "
            + "Selects every station whose group folder matches, without matching older groups by name alone.";

        private const string PProvisionPnFromIpOctet =
            "Optional true to set each station pnDeviceNumber to the last octet of its current IPv4 address "
            + "(requires addresses already assigned). Overrides are skipped when devicesJson supplies pnDeviceNumber.";

        private const string PProvisionDevicesJson =
            "Optional JSON array for full control, one object per station: "
            + "[{\"device\":\"8x Drives/Drive_1\",\"deviceItemPath\":\"Drive_1/Interface\",\"address\":\"198.18.10.40\","
            + "\"profinetName\":\"drive-one\",\"pnDeviceNumber\":1}]. Only device is mandatory; every other key "
            + "overrides the automatic value for that station. Works alone or together with deviceFilter.";

        private const string PProvisionStartAddress =
            "First IPv4 address of the automatic range (e.g. 198.18.10.40). Counts upwards in station order, "
            + "skipping addresses claimed by devicesJson plus the network and broadcast address of subnetMask.";

        private const string PProvisionSubnetMask =
            "IPv4 mask written to every station (e.g. 255.255.0.0); also bounds the automatic address range.";

        private const string NAttributesExample =
            "JSON object, written in key order. Ethernet node keys (V21): Address, SubnetMask, UseRouter, RouterAddress "
            + "(writable only after UseRouter is true), IpProtocolSelection (enum name, e.g. Project), PnDeviceNameAutoGeneration, "
            + "PnDeviceName; PnDeviceNumber is written to the IoConnector. Values are converted to the attribute type. "
            + "Example: {\"Address\":\"192.0.2.10\",\"SubnetMask\":\"255.255.255.0\",\"UseRouter\":true,"
            + "\"RouterAddress\":\"192.0.2.1\",\"PnDeviceNumber\":2}. "
            + "On some GSD devices SubnetMask is not writable; check with listAttributeInfos and set only working keys.";

        private const string NDefaultGateway =
            "Optional gateway, e.g. 192.0.2.1; written as UseRouter = true, then RouterAddress. "
            + "Empty or 0.0.0.0 sets UseRouter = false.";

        private static McpToolDefinition BuildTiaNetworkTool()
        {
            return new McpToolDefinition(
                "TiaNetwork",
                "Network discovery and diagnosis on a station: find interfaces and ports, inspect available network services "
                + "on a DeviceItem, and validate IP addresses. WinCC Unified HMI to in-project PLC links: prefer "
                + "hmiConnectionIntegrate over TiaHmiUnified(create, connection). Subnet, node, and IO-system changes live in "
                + "TiaNetworkSubnet, TiaNetworkNode, and TiaNetworkIoSystem. Workflow guide: "
                + McpServerInstructions.NetworkResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "interfacesDiscover",
                        "tia.network.interfaces.discover",
                        "find interfaces",
                        "List all DeviceItems under a device that expose NetworkInterface/NetworkPort (with node counts). "
                        + "Required first step: use items[].deviceItemPath where hasNetworkInterface is true for other network tools. "
                        + "Returns: count, items[].deviceItemPath, items[].connectedSubnetName, items[].address, "
                        + "items[].recommendedForIntegrate.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    Op(
                        "interfacesGet",
                        "tia.network.interfaces.get",
                        "one interface row",
                        "Get the TiaNetwork(interfacesDiscover) row of a single deviceItemPath: network features, node count, connected subnet "
                        + "and IPv4 address of the first node. Returns: ifRow.connectedSubnetName, ifRow.address, ifRow.nodeCount.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath)),
                    Op(
                        "portsDiscover",
                        "tia.network.ports.discover",
                        "find ports",
                        "List all NetworkPort deviceItemPath values under a device (topology / cable view).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    Op(
                        "validate",
                        "tia.network.validate",
                        "check duplicate IPs",
                        "Check duplicate IP addresses across discovered network interfaces of a device.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    Op(
                        "explain",
                        "tia.network.explain",
                        "services on item",
                        "Report which services (NetworkInterface, NetworkPort, IoController, IoConnector) exist on a DeviceItem.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath)),
                    Op(
                        "hmiConnectionIntegrate",
                        "tia.network.hmi_connection.integrate",
                        "integrate HMI PLC connection",
                        "Preferred way to link an HMI (WinCC Unified or a classic Comfort/Advanced panel) to a PLC CPU in the same project via "
                        + "CommunicationManagement.Connections.Create<HmiConnection>. Use this instead of "
                        + "TiaHmiUnified(create, connection) when the partner is a project station. When Create fails, integrate "
                        + "compiles the HMI and PLC station and tries once more; a remaining failure names what is missing "
                        + "(details.missing, details.options) — do not fall back to create. Returns: "
                        + "integrated, connectionName, partner, partnerAddress, subnet. Both interfaces end up on one subnet "
                        + "(see connectSubnet). Guide: " + McpServerInstructions.NetworkResourceUri + ".",
                        Req("hmiDevice", "plcDevice"),
                        Param("path", PProject),
                        Param("hmiDevice", PHmiDeviceIntegrate),
                        Param("plcDevice", PPlcDeviceIntegrate),
                        Param("connectionName", PConnectionNameIntegrate),
                        Param("hmiInterfacePath", PHmiInterfacePathIntegrate),
                        Param("plcCpuPath", PPlcCpuPathIntegrate),
                        Param("plcInterfacePath", PPlcInterfacePathIntegrate),
                        Param("communicationManagementOwnedBy", PCommunicationManagementOwnedByIntegrate),
                        Param("connectSubnet", PConnectSubnetIntegrate)),
                    Op(
                        "hmiConnectionManagementDiscover",
                        "tia.network.hmi_connection.management_discover",
                        "list HMI connection tables",
                        "Read-only: list CommunicationManagement instances on an HMI, Unified or classic (ownedByPath, "
                        + "connectionCount). Use before hmiConnectionIntegrate when integrate fails. Returns: count, "
                        + "recommendedOwnedByPath, items[]. Guide: " + McpServerInstructions.NetworkResourceUri + ".",
                        Req("hmiDevice"),
                        Param("path", PProject),
                        Param("hmiDevice", PHmiDeviceIntegrate)),
                    Op(
                        "connectionList",
                        "tia.hw.connection.list",
                        "list CPU connections",
                        "List the communication connections of a CPU (S7, TCP, UDP, ISO-on-TCP, ISO, FDL, PtP, HMI) via "
                        + "GetService<CommunicationManagement>().Connections with local/partner target and interface, IDs, "
                        + "names, ports or TSAPs. Returns: items[].index, items[].kind, items[].partnerTarget, items[].properties.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "connectionCreate",
                        "tia.hw.connection.create",
                        "create CPU connection",
                        "Create a configured connection via ConnectionComposition.Create<T>(local node, partner CPU, partner node); "
                        + "connectionType S7, TCP, UDP, ISOonTCP, ISO, FDL or PtP. Omit partnerDevice for an unspecified partner. "
                        + "Returns: connection.index, connection.properties.",
                        Req("device", "deviceItemPath", "connectionType", "localInterfacePath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Local CPU DeviceItem. " + PDeviceItemPath),
                        Param("connectionType", "S7, TCP, UDP, ISOonTCP, ISO, FDL or PtP."),
                        Param("localInterfacePath", "Local interface DeviceItem path, e.g. PLC_1/PROFINET interface_1."),
                        Param("partnerDevice", "Optional partner station; omit for an unspecified connection."),
                        Param("partnerDeviceItemPath", "Partner CPU DeviceItem path; required with partnerDevice."),
                        Param("partnerInterfacePath", "Optional partner interface DeviceItem path."),
                        Param("propertiesJson", "Optional JSON object of connection properties to set after creation, e.g. {\"LocalConnectionName\":\"S7_1\"}.")),
                    Op(
                        "connectionSet",
                        "tia.hw.connection.set",
                        "change CPU connection",
                        "Write properties (e.g. LocalConnectionName, LocalActiveEstablishment, LocalPort, PartnerAddress) and "
                        + "attributes of one connection selected by connectionIndex from connectionList. "
                        + "Returns: propertyResults, attributeResults, connection.",
                        Req("device", "deviceItemPath", "connectionIndex"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU DeviceItem. " + PDeviceItemPath),
                        Param("connectionIndex", "0-based index from connectionList (integer as string)."),
                        Param("propertiesJson", "Optional JSON object: connection property name to value."),
                        Param("attributesJson", "Optional JSON object: connection attribute name to value.")),
                    DestructiveOp(
                        "connectionDelete",
                        "tia.hw.connection.delete",
                        "delete CPU connection",
                        "Delete one connection selected by connectionIndex via Connection.Delete().",
                        Req("device", "deviceItemPath", "connectionIndex"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU DeviceItem. " + PDeviceItemPath),
                        Param("connectionIndex", "0-based index from connectionList (integer as string)."))
                });
        }

        private static McpToolDefinition BuildTiaNetworkSubnetTool()
        {
            return new McpToolDefinition(
                "TiaNetworkSubnet",
                "Logical project subnets (e.g. PN/IE_1) and their node memberships: enumerate, create, rename, delete, and "
                + "connect or disconnect interface nodes. The project Subnet is not the IPv4 SubnetMask of a node.",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        "tia.network.subnet.list",
                        "project subnets",
                        "List all subnets in the project (for attaching nodes). Returns: count, items[].name.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "get",
                        "tia.network.subnet.get",
                        "one subnet",
                        "Get one project subnet by name or index with its connected nodes (owner interface and IPv4 address) and IO systems. "
                        + "Returns: name, netType, nodes[].owner, nodes[].address, ioSystems.",
                        Req("subnet"),
                        Param("path", PProject),
                        Param("subnet", PSubnet)),
                    Op(
                        "create",
                        "tia.network.subnet.create",
                        "create subnet",
                        "Create a new project subnet, named subnetName or the first free PN/IE_n. Returns: created, name, "
                        + "subnetType.",
                        Req(),
                        Param("path", PProject),
                        Param("subnetType", "Optional subnet type, default Ethernet: PROFINET, Ethernet, PN/IE and Industrial Ethernet all map to System:Subnet.Ethernet; also Profibus, Mpi, Asi, or a full System:Subnet.* string."),
                        Param("subnetName", "Optional name of the new subnet; default the first free PN/IE_n (PROFIBUS_n, MPI_n or ASi_n per subnetType).")),
                    Op(
                        "setName",
                        "tia.network.subnet.set_name",
                        "rename subnet",
                        "Rename a project subnet.",
                        Req("subnet", "newName"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("newName", "New subnet name.")),
                    DestructiveOp(
                        "delete",
                        "tia.network.subnet.delete",
                        "delete subnet",
                        "Delete a project subnet.",
                        Req("subnet"),
                        Param("path", PProject),
                        Param("subnet", PSubnet)),
                    Op(
                        "nodeConnect",
                        "tia.network.node.connect_to_subnet",
                        "connect node",
                        "Connect an interface node to a project subnet (e.g. bind to PN/IE_1). For several stations "
                        + "use TiaNetworkProvision(apply), which also assigns IPv4 and the IO system in one call.",
                        Req("device", "deviceItemPath", "subnet"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("subnet", "Target project subnet. " + PSubnet)),
                    Op(
                        "nodeDisconnect",
                        "tia.network.node.disconnect_from_subnet",
                        "disconnect node",
                        "Disconnect an interface node from its project subnet.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex)),
                    Op(
                        "nodeCreateAndConnect",
                        "tia.network.node.create_and_connect_to_subnet",
                        "create subnet and connect",
                        "Create a new project subnet and connect this node to it in one step via "
                        + "Node.CreateAndConnectToSubnet(name); the subnet type follows from the node. When subnetName "
                        + "names an existing subnet, the node is connected to it as with TiaNetworkSubnet(nodeConnect) "
                        + "(created false, connectedToExisting true). Returns: created, subnet.name.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("subnetName", "Optional name of the new subnet (an existing subnet of that name is joined); default the first free PN/IE_n (PROFIBUS_n, MPI_n or ASi_n per subnetType)."),
                        Param("subnetType", "Optional naming hint for the default name: Profinet (default), Profibus, Mpi or Asi.")),
                    Op(
                        "mrpDomainList",
                        "tia.hw.mrp_domain.list",
                        "MRP domains",
                        "List the MRP (media redundancy) domains of a PROFINET subnet via Subnet.GetService<MrpDomainOwner>().MrpDomains "
                        + "with attributes (IsDefault, ManagerOutsideOfProjectActive) and participating interfaces. "
                        + "Returns: items[].name, items[].attributes, items[].participants.",
                        Req("subnet"),
                        Param("path", PProject),
                        Param("subnet", PSubnet)),
                    Op(
                        "mrpDomainCreate",
                        "tia.hw.mrp_domain.create",
                        "create MRP domain",
                        "Create an MRP domain on a PROFINET subnet via MrpDomainComposition.Create(name). Returns: domain.",
                        Req("subnet", "domain"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name.")),
                    Op(
                        "mrpDomainSet",
                        "tia.hw.mrp_domain.set",
                        "set MRP domain attributes",
                        "Write attributes of an MRP domain (attributesJson, e.g. {\"IsDefault\":true} or "
                        + "{\"ManagerOutsideOfProjectActive\":true}; Name renames). Returns: attributeResults, domain.",
                        Req("subnet", "domain", "attributesJson"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name."),
                        Param("attributesJson", "JSON object: domain attribute name to value.")),
                    DestructiveOp(
                        "mrpDomainDelete",
                        "tia.hw.mrp_domain.delete",
                        "delete MRP domain",
                        "Delete an MRP domain of a subnet via MrpDomain.Delete().",
                        Req("subnet", "domain"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name.")),
                    Op(
                        "mrpDomainParticipantAdd",
                        "tia.hw.mrp_domain.participant_add",
                        "add MRP participant",
                        "Add a PROFINET interface to an MRP domain via MrpDomain.DomainParticipants.Add(NetworkInterface); set its "
                        + "role with TiaNetworkNode(mrpInstanceSet). Returns: domain.participants.",
                        Req("subnet", "domain", "device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name."),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PROFINET interface DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "syncDomainList",
                        "tia.hw.sync_domain.list",
                        "sync domains",
                        "List the IRT sync domains of a PROFINET subnet via Subnet.GetService<SyncDomainOwner>().SyncDomains with "
                        + "attributes (IsDefault, HighPerformanceActive, FastForwardingActive) and participants. "
                        + "Returns: items[].name, items[].attributes, items[].participants.",
                        Req("subnet"),
                        Param("path", PProject),
                        Param("subnet", PSubnet)),
                    Op(
                        "syncDomainCreate",
                        "tia.hw.sync_domain.create",
                        "create sync domain",
                        "Create a sync domain on a PROFINET subnet via SyncDomainComposition.Create(name). Returns: domain.",
                        Req("subnet", "domain"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name.")),
                    Op(
                        "syncDomainSet",
                        "tia.hw.sync_domain.set",
                        "set sync domain attributes",
                        "Write attributes of a sync domain (attributesJson, e.g. {\"IsDefault\":true} or "
                        + "{\"HighPerformanceActive\":true}; Name renames). Returns: attributeResults, domain.",
                        Req("subnet", "domain", "attributesJson"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name."),
                        Param("attributesJson", "JSON object: domain attribute name to value.")),
                    DestructiveOp(
                        "syncDomainDelete",
                        "tia.hw.sync_domain.delete",
                        "delete sync domain",
                        "Delete a sync domain of a subnet via SyncDomain.Delete().",
                        Req("subnet", "domain"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name.")),
                    Op(
                        "syncDomainParticipantAdd",
                        "tia.hw.sync_domain.participant_add",
                        "add sync participant",
                        "Add a PROFINET interface to a sync domain via SyncDomain.DomainParticipants.Add(NetworkInterface). "
                        + "Returns: domain.participants.",
                        Req("subnet", "domain", "device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("subnet", PSubnet),
                        Param("domain", "Domain name."),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PROFINET interface DeviceItem. " + PDeviceItemPath))
                });
        }

        private static McpToolDefinition BuildTiaNetworkNodeTool()
        {
            return new McpToolDefinition(
                "TiaNetworkNode",
                "Interface nodes and ports of a station: read/write Openness node attributes (IP, PROFINET name and device "
                + "number), rename interface items, and connect or disconnect physical port-to-port topology.",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "getAttributes",
                        "tia.network.node.get_attributes",
                        "read node attributes",
                        "Read node attributes: attributes (Address, SubnetMask, UseRouter, RouterAddress, ...), connectedSubnetName "
                        + "(project subnet), pnDeviceNumber (IoConnector first), pnDeviceNumberMeta (sourceAttributeName, "
                        + "sourceObjectType). "
                        + "To write values, reuse the same Openness key names in setAttributes.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex)),
                    Op(
                        "setAttributes",
                        "tia.network.node.set_attributes",
                        "write node attributes",
                        "Write node attributes (Node.SetAttribute); PnDeviceNumber goes to the IoConnector, with node and NetworkInterface "
                        + "as fallbacks. "
                        + NAttributesExample,
                        Req("device", "deviceItemPath", "attributesJson"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("attributesJson", NAttributesExample)),
                    Op(
                        "listAttributeInfos",
                        "tia.network.node.list_attribute_infos",
                        "attribute introspection",
                        "List AttributeInfo (name, writable) for this specific node - introspection for the exact device/interface "
                        + "(keys vary by TIA version and GSD).",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex)),
                    Op(
                        "setProfinetName",
                        "tia.network.node.set_profinet_name",
                        "PROFINET device name",
                        "Convenience: set the PROFINET device name in one call: node attribute PnDeviceNameAutoGeneration = false, "
                        + "then PnDeviceName (node attribute Name is the interface label, e.g. X1).",
                        Req("device", "deviceItemPath", "profinetName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("profinetName", "PROFINET device name to set.")),
                    Op(
                        "setProfinetDeviceNumber",
                        "tia.network.node.set_profinet_device_number",
                        "PROFINET device number",
                        "Convenience: set the PROFINET device number (IoConnector attribute PnDeviceNumber) without building attributesJson.",
                        Req("device", "deviceItemPath", "pnDeviceNumber"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("pnDeviceNumber", "PROFINET device number (integer as string).")),
                    Op(
                        "setIpv4",
                        "tia.network.node.set_ipv4",
                        "IPv4 settings",
                        "Convenience: set IPv4 node attributes; pass at least one of address, subnetMask, defaultGateway "
                        + "(mapped to Address, SubnetMask, and UseRouter plus RouterAddress; V21 has no DefaultGateway attribute).",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("address", "IPv4 address, e.g. 192.0.2.10."),
                        Param("subnetMask", "IPv4 mask, e.g. 255.255.255.0."),
                        Param("defaultGateway", NDefaultGateway)),
                    Op(
                        "interfaceSetItemName",
                        "tia.network.interface.set_item_name",
                        "rename interface item",
                        "Rename a hardware DeviceItem (e.g. interface folder) under a device.",
                        Req("device", "deviceItemPath", "newName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Item to rename. " + PDeviceItemPath),
                        Param("newName", "New DeviceItem name.")),
                    Op(
                        "portConnect",
                        "tia.network.port.connect_to_port",
                        "connect two ports",
                        "Connect two NetworkPorts (A to B) for physical topology. Find port paths via TiaNetwork(portsDiscover).",
                        Req("deviceA", "deviceItemPathA", "deviceB", "deviceItemPathB"),
                        Param("path", PProject),
                        Param("deviceA", "Device key for end A."),
                        Param("deviceItemPathA", "Port DeviceItem path for end A."),
                        Param("deviceB", "Device key for end B."),
                        Param("deviceItemPathB", "Port DeviceItem path for end B.")),
                    Op(
                        "portDisconnect",
                        "tia.network.port.disconnect",
                        "disconnect port",
                        "Disconnect a NetworkPort from every partner port in ConnectedPorts via "
                        + "NetworkPort.DisconnectFromPort(partner). Returns: disconnected, count, partners[].partner, partners[].ok.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Path to the port DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "mrpInstanceList",
                        "tia.hw.mrp_instance.list",
                        "MRP instances",
                        "List the MRP settings of a PROFINET interface: the MrpInstances of interfaces with several rings "
                        + "(GetService<MrpInstancesOwner>) with ring ports, or for a normal interface its MediaRedundancyRole "
                        + "attribute and the MRP domain listing it. Returns: multipleInstances, items[].connectedMrpDomain, "
                        + "items[].attributes.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PROFINET interface DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "mrpInstanceSet",
                        "tia.hw.mrp_instance.set",
                        "set MRP role and domain",
                        "Set the MRP role (attributesJson, e.g. {\"MediaRedundancyRole\":\"Manager\"}; NotInRing, Manager, Client, "
                        + "ManagerAuto) of a PROFINET interface, or of one of its MRP instances, and optionally add it to an MRP "
                        + "domain of a subnet. Returns: attributeResults, instance.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PROFINET interface DeviceItem. " + PDeviceItemPath),
                        Param("instanceIndex", "Optional 0-based MRP instance index (integer as string); default 0."),
                        Param("attributesJson", "Optional JSON object: MRP instance attribute name to value."),
                        Param("domain", "Optional MRP domain name to connect; requires subnet."),
                        Param("subnet", "Subnet of the MRP domain (name or index).")),
                    Op(
                        "transferAreaList",
                        "tia.hw.transfer_area.list",
                        "transfer areas",
                        "List the transfer areas of an I-device or PN/PN coupler interface (NetworkInterface.TransferAreas) with "
                        + "type, direction, position, lengths, local/partner addresses and mapping rules, plus multicastable "
                        + "transfer areas. Returns: items[].positionNumber, items[].type, items[].localAddresses.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I-device or coupler interface DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "transferAreaCreate",
                        "tia.hw.transfer_area.create",
                        "create transfer area",
                        "Create a transfer area via TransferAreaComposition.Create(name, type[, positionNumber]); the interface "
                        + "must be an I-device (IsIoDevice) or a PN/PN coupler. Returns: transferArea.",
                        Req("device", "deviceItemPath", "name", "transferAreaType"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I-device or coupler interface DeviceItem. " + PDeviceItemPath),
                        Param("name", "Transfer area name."),
                        Param("transferAreaType", "TransferAreaType: CD for an I-device; IN, OUT, IN_OUT, MSI, MSO, RECORD_WRITE_STO for a PN/PN coupler."),
                        Param("positionNumber", "Optional slot (integer as string); default next free.")),
                    Op(
                        "transferAreaSet",
                        "tia.hw.transfer_area.set",
                        "change transfer area",
                        "Write properties (Name, LocalToPartnerLength, PartnerToLocalLength, Direction) and attributes (Comment, "
                        + "UpdateAlarm, RecordIndex, ...) of the transfer area at positionNumber. Returns: propertyResults, transferArea.",
                        Req("device", "deviceItemPath", "positionNumber"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I-device or coupler interface DeviceItem. " + PDeviceItemPath),
                        Param("positionNumber", "Transfer area slot from transferAreaList (integer as string)."),
                        Param("extendedPositionNumber", "Optional subslot for areas with several submodules (e.g. MSI)."),
                        Param("propertiesJson", "Optional JSON object: transfer area property name to value, e.g. {\"LocalToPartnerLength\":8}."),
                        Param("attributesJson", "Optional JSON object: transfer area attribute name to value.")),
                    DestructiveOp(
                        "transferAreaDelete",
                        "tia.hw.transfer_area.delete",
                        "delete transfer area",
                        "Delete the transfer area at positionNumber via TransferArea.Delete().",
                        Req("device", "deviceItemPath", "positionNumber"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I-device or coupler interface DeviceItem. " + PDeviceItemPath),
                        Param("positionNumber", "Transfer area slot from transferAreaList (integer as string)."),
                        Param("extendedPositionNumber", "Optional subslot for areas with several submodules (e.g. MSI).")),
                    Op(
                        "imPortGet",
                        "tia.hw.im_port.get",
                        "extension rack link",
                        "Read the partner port of an interface module (IM) port of an extension rack via "
                        + "GetService<ImConnection>().GetPartnerPort(). Returns: connected, partnerPort.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "IM port DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "imPortConnect",
                        "tia.hw.im_port.connect",
                        "connect extension rack",
                        "Connect an IM port to the IM port of another rack via ImConnection.Connect(partnerPort). "
                        + "Returns: connected, partnerPort.",
                        Req("device", "deviceItemPath", "partnerDevice", "partnerDeviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "IM port DeviceItem. " + PDeviceItemPath),
                        Param("partnerDevice", "Station of the partner IM port."),
                        Param("partnerDeviceItemPath", "Partner IM port DeviceItem path.")),
                    Op(
                        "imPortDisconnect",
                        "tia.hw.im_port.disconnect",
                        "disconnect extension rack",
                        "Disconnect an IM port from its partner via ImConnection.Disconnect(). Returns: disconnected.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "IM port DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "multicastTransferAreaCreate",
                        "tia.hw.multicast_transfer_area.create",
                        "create multicast transfer area",
                        "Create a CCDX transfer area (type DDX; CP 1604/1616/1626, or two S7-1500 with IRT) on the sender interface for a receiver "
                        + "interface of an existing CCDX connection via MulticastableTransferAreaComposition.Create(receiver, type, "
                        + "name[, length]); PN/PN couplers and I-devices use transferAreaCreate. Returns: name, type, dataLength.",
                        Req("device", "deviceItemPath", "name", "transferAreaType", "receiverDevice", "receiverDeviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Sender CP interface DeviceItem. " + PDeviceItemPath),
                        Param("name", "Transfer area name."),
                        Param("transferAreaType", "TransferAreaType, usually DDX."),
                        Param("length", "Optional data length in bytes (integer as string)."),
                        Param("receiverDevice", "Station of the receiver interface."),
                        Param("receiverDeviceItemPath", "Receiver CP interface DeviceItem path.")),
                    DestructiveOp(
                        "multicastTransferAreaDelete",
                        "tia.hw.multicast_transfer_area.delete",
                        "delete multicast transfer area",
                        "Delete a multicastable transfer area found by name via MulticastableTransferArea.Delete().",
                        Req("device", "deviceItemPath", "name"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Sender CP interface DeviceItem. " + PDeviceItemPath),
                        Param("name", "Transfer area name."))
                });
        }

        private static McpToolDefinition BuildTiaNetworkIoSystemTool()
        {
            return new McpToolDefinition(
                "TiaNetworkIoSystem",
                "PROFINET IO systems (and PROFIBUS DP master systems) on controller interfaces: enumerate, create, rename, delete, connect or disconnect "
                + "IO devices (field devices) to a controller IO system, and read or write the IRT and isochronous attributes "
                + "of IoController, IoConnector and IO system.",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        "tia.network.iosystem.list",
                        "IO systems",
                        "List the IO systems a network interface owns as IO controller (IoController.IoSystem); "
                        + "connectedIoSystems lists the ones it is an IO device of (IoConnector.ConnectedToIoSystem). "
                        + "Returns: count, items[].name, connectedIoSystems[].name.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Controller side interface. " + PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex)),
                    Op(
                        "get",
                        "tia.network.iosystem.get",
                        "one IO system",
                        "Get one IO system on a controller interface with its number, subnet and connected IO devices. "
                        + "Returns: name, number, subnet, connectedIoDevices.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("ioSystem", PIoSystem)),
                    Op(
                        "create",
                        "tia.network.iosystem.create",
                        "create IO system",
                        "Create an IO system on a controller interface with IoController via IoController.CreateIoSystem(name). "
                        + "TiaNetworkProvision(apply) creates it automatically when the controller has none. Returns: created, name.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Controller side interface with IoController. " + PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("ioSystem", "Optional name for the new IO system; default PROFINET IO-System, on a PROFIBUS interface DP master system.")),
                    Op(
                        "setName",
                        "tia.network.iosystem.set_name",
                        "rename IO system",
                        "Rename an IO system the controller interface owns (IoController.IoSystem).",
                        Req("device", "deviceItemPath", "newName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("ioSystem", PIoSystem),
                        Param("newName", "New IO system name.")),
                    DestructiveOp(
                        "delete",
                        "tia.network.iosystem.delete",
                        "delete IO system",
                        "Delete an IO system the controller interface owns (IoController.IoSystem); never the one it is an IO device of.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex),
                        Param("ioSystem", "IO system to delete. " + PIoSystem)),
                    Op(
                        "ioConnect",
                        "tia.network.io.connect_to_io_system",
                        "connect IO device",
                        "Connect an IO device (field device) to a controller IO system: device/deviceItemPath is the IO-device "
                        + "connector side, targetDevice/targetDeviceItemPath the CPU interface that owns the IO system. "
                        + "V21 preconditions: the connector is on no IO system yet (else TiaNetworkIoSystem(ioDisconnect) first) "
                        + "and on the IO system's subnet. For several stations use TiaNetworkProvision(apply), which also "
                        + "handles subnet and IPv4.",
                        Req("device", "deviceItemPath", "targetDevice", "targetDeviceItemPath"),
                        Param("path", PProject),
                        Param("device", "IO-device station key."),
                        Param("deviceItemPath", "IO-device interface (connector side). " + PDeviceItemPath),
                        Param("nodeIndex", "Node index on the IO device; default 0."),
                        Param("targetDevice", "Controller device name."),
                        Param("targetDeviceItemPath", "Controller side interface that owns the IO system."),
                        Param("targetNodeIndex", "Optional controller node index; default 0."),
                        Param("ioSystem", PIoSystem)),
                    Op(
                        "ioDisconnect",
                        "tia.network.io.disconnect",
                        "disconnect IO device",
                        "Disconnect an IO device from its IO system.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "IO-device side. " + PDeviceItemPath),
                        Param("nodeIndex", PNodeIndex)),
                    Op(
                        "attributesGet",
                        "tia.network.io.attributes.get",
                        "IRT and isochronous attributes",
                        "Read the dynamic attributes of the IoController (target ioController: SyncRole, PnDeviceNumber) or IoConnector "
                        + "(target ioConnector: RtClass, SyncRole, PnUpdateTime, PnUpdateTimeAutoCalculation, PnWatchdogFactor, "
                        + "PnDeviceNumber, ...) of a PROFINET interface, or of the IO system it owns (target ioSystem: "
                        + "IsochronousTiToAutoCalculation, IsochronousTi, IsochronousTo). Attributes of the interface itself "
                        + "(PnSendClock, IsochronousMode, IsochronousTiToCalculationMode) are DeviceItem attributes: "
                        + "TiaDeviceItem(getDetails/setDetails). Returns: target, name, attributes[].name, attributes[].value, "
                        + "attributes[].writable.",
                        Req("device", "deviceItemPath", "target"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PROFINET interface (controller side for ioController/ioSystem, IO device side for ioConnector). " + PDeviceItemPath),
                        Param("target", "ioController, ioConnector or ioSystem."),
                        Param("index", "Optional 0-based IoController/IoConnector index; default 0."),
                        Param("ioSystem", "Only for target ioSystem: " + PIoSystem),
                        Param("nodeIndex", PNodeIndex),
                        Param("attributeNames", "Optional list of attribute names (JSON array or comma separated); only these are read.")),
                    Op(
                        "attributesSet",
                        "tia.network.io.attributes.set",
                        "write IRT and isochronous attributes",
                        "Write dynamic attributes of the IoController, IoConnector or IO system of a PROFINET interface (targets as in "
                        + "attributesGet), e.g. {\"SyncRole\":\"SyncMaster\"} on the controller, {\"RtClass\":\"IRT\"} on the IO device, "
                        + "{\"IsochronousTiToAutoCalculation\":true} on the IO system. Values are coerced to the type from "
                        + "GetAttributeInfos, enum values by name; the PLC must be offline. Returns: target, attributeResults[].name, "
                        + "attributeResults[].ok, attributeResults[].error.",
                        Req("device", "deviceItemPath", "target", "attributesJson"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PROFINET interface. " + PDeviceItemPath),
                        Param("target", "ioController, ioConnector or ioSystem."),
                        Param("index", "Optional 0-based IoController/IoConnector index; default 0."),
                        Param("ioSystem", "Only for target ioSystem: " + PIoSystem),
                        Param("nodeIndex", PNodeIndex),
                        Param("attributesJson", "JSON object string: attribute name to value."))
                });
        }

        private static McpToolDefinition BuildTiaNetworkProvisionTool()
        {
            const string stationSelectionDocs =
                "Select stations with deviceFilter, groupFilter, devicesJson, or any combination; interface paths are "
                + "detected automatically. Device keys match TiaDevice(list).";
            const string selectionDocs =
                "Select stations with deviceFilter, groupFilter, devicesJson, or any combination; interface paths are "
                + "detected automatically. subnet defaults to the controller's subnet, ioSystem to the only IO system it "
                + "owns (else apply creates one named ioSystem or PROFINET IO-System). A controller on no subnet joins "
                + "subnet first; on another subnet it is a conflict. Stations on another IO system leave it first. "
                + "Automatic addresses skip addresses already used on the subnet. Device keys match TiaDevice(list).";

            return new McpToolDefinition(
                "TiaNetworkProvision",
                "Bulk PROFINET provisioning: attaches many IO devices to a subnet, assigns consecutive IPv4 "
                + "addresses, and connects them to a controller IO system in one call. Use this instead of "
                + "repeating TiaNetworkSubnet(nodeConnect), TiaNetworkNode(setIpv4), and "
                + "TiaNetworkIoSystem(ioConnect) per station. Workflow: preview, then apply, then status. "
                + "Guide: " + McpServerInstructions.NetworkResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "preview",
                        "tia.network.provision.preview",
                        "plan bulk networking",
                        "Read-only plan for a bulk run: resolves every selected station, shows the IPv4 address it "
                        + "would receive and which of connectSubnet, setIpv4, and connectIoSystem are still missing. "
                        + "Writes nothing, so this is the safe first step. " + selectionDocs
                        + " Returns: count, items[].device, items[].address, items[].actions, conflicts[], ready.",
                        Req("controllerDevice", "controllerDeviceItemPath"),
                        Param("path", PProject),
                        Param("controllerDevice", PProvisionController),
                        Param("controllerDeviceItemPath", PProvisionControllerItem),
                        Param("deviceFilter", PProvisionFilter),
                        Param("groupFilter", PProvisionGroupFilter),
                        Param("devicesJson", PProvisionDevicesJson),
                        Param("startAddress", PProvisionStartAddress),
                        Param("subnetMask", PProvisionSubnetMask),
                        Param("defaultGateway", "Per station: " + NDefaultGateway),
                        Param("subnet", "Optional target subnet; default is the subnet of the controller interface, else the only project subnet, "
                            + "else a new PN/IE_n that apply creates (preview: subnetCreate); a name that does not exist yet is created. " + PSubnet),
                        Param("ioSystem", "Optional " + PIoSystem),
                        Param("skipExisting", "Optional true to leave stations that already match the target state untouched.")),
                    Op(
                        "apply",
                        "tia.network.provision.apply",
                        "run bulk networking",
                        "Executes the plan from TiaNetworkProvision(preview) with the same arguments in one Openness "
                        + "transaction; writes nothing while the plan reports conflicts. Failed stations are listed per "
                        + "item; if TIA then refuses the commit, nothing is kept and the error says so. Repeating "
                        + "the call skips stations that already match. " + selectionDocs
                        + " Returns: count, applied, failed, partial, items[].ok, items[].error, nextAddress.",
                        Req("controllerDevice", "controllerDeviceItemPath"),
                        Param("path", PProject),
                        Param("controllerDevice", PProvisionController),
                        Param("controllerDeviceItemPath", PProvisionControllerItem),
                        Param("deviceFilter", PProvisionFilter),
                        Param("groupFilter", PProvisionGroupFilter),
                        Param("devicesJson", PProvisionDevicesJson),
                        Param("startAddress", PProvisionStartAddress),
                        Param("subnetMask", PProvisionSubnetMask),
                        Param("defaultGateway", "Per station: " + NDefaultGateway),
                        Param("subnet", "Optional target subnet; default is the subnet of the controller interface, else the only project subnet, "
                            + "else a new PN/IE_n that apply creates (preview: subnetCreate); a name that does not exist yet is created. " + PSubnet),
                        Param("ioSystem", "Optional " + PIoSystem),
                        Param("skipExisting", "Optional true to leave stations that already match the target state untouched.")),
                    Op(
                        "status",
                        "tia.network.provision.status",
                        "bulk networking state",
                        "Reads subnet, IPv4 address, mask, PROFINET name, and IO system of a whole station selection "
                        + "in one call - the verification counterpart to apply, instead of one "
                        + "TiaNetworkNode(getAttributes) per station. Without deviceFilter, groupFilter, and devicesJson "
                        + "it lists every station of the project. "
                        + "Returns: count, items[].device, items[].address, items[].subnet, items[].ioSystem.",
                        Req(),
                        Param("path", PProject),
                        Param("deviceFilter", PProvisionFilter),
                        Param("groupFilter", PProvisionGroupFilter),
                        Param("devicesJson", PProvisionDevicesJson)),
                    Op(
                        "setPnDeviceNumbers",
                        "tia.network.provision.set_pn_device_numbers",
                        "set PROFINET device numbers in bulk",
                        "Sets pnDeviceNumber on a station selection without subnet, IPv4, or IO-system changes. "
                        + "Uses a two-phase write (temporary numbers, then targets) inside one Openness transaction "
                        + "to avoid PN collisions within the IO system. " + stationSelectionDocs
                        + " Pass pnDeviceNumberFromIpOctet: true to derive each number from the last IPv4 octet, "
                        + "or supply explicit pnDeviceNumber values in devicesJson. "
                        + "Returns: count, ok, failed, items[].pnDeviceNumber, items[].error.",
                        Req(),
                        Param("path", PProject),
                        Param("deviceFilter", PProvisionFilter),
                        Param("groupFilter", PProvisionGroupFilter),
                        Param("devicesJson", PProvisionDevicesJson),
                        Param("pnDeviceNumberFromIpOctet", PProvisionPnFromIpOctet))
                });
        }
    }
}
