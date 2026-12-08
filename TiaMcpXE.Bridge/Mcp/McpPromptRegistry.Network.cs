// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: network configuration prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildIntegrateHmiConnectionPrompt()
        {
            return Prompt(
                "IntegrateHmiConnection",
                "Integrate a WinCC Unified HMI–PLC connection (preferred over create).",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("hmiDevice", "WinCC Unified HMI station name."),
                    Arg("plcDevice", "PLC CPU station name in the same project."),
                    Arg("connectionName", "Local connection name on the HMI."),
                    Arg("hmiInterfacePath", "From TiaNetwork(interfacesDiscover); required when several interfaces exist.", required: false),
                    Arg("plcCpuPath", "Optional partner path: CPU DeviceItem or station root for ET200SP distributed I/O.", required: false),
                    Arg("plcInterfacePath", "Subnet-connected PLC interface from interfacesDiscover; required when ambiguous.", required: false),
                    Arg("communicationManagementOwnedBy", "From hmiConnectionManagementDiscover recommendedOwnedByPath; Comfort panels.", required: false)
                },
                args => "Integrate a WinCC Unified HMI connection to an in-project PLC CPU.\r\n\r\n"
                    + "Default: use this workflow for any HMI-to-PLC link inside the project. Do not use "
                    + RefTool("TiaHmiUnified", "create", "connection") + " for that case. If integrate fails, diagnose "
                    + "interface paths or communicationManagementOwnedBy — do not fall back to create.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaNetwork", "interfacesDiscover")
                        + " on the HMI and PLC — pick items[].recommendedForIntegrate or connectedSubnetName.") + "\r\n"
                    + Step(2, RefTool("TiaNetwork", "hmiConnectionIntegrate") + " — path: "
                        + GetArg(args, "path") + ", hmiDevice: " + GetArg(args, "hmiDevice")
                        + ", plcDevice: " + GetArg(args, "plcDevice") + ", connectionName: "
                        + GetArg(args, "connectionName") + ".") + "\r\n"
                    + Step(3, RefTool("TiaHmiUnified", "get", "connection") + " — hmiDevice: "
                        + GetArg(args, "hmiDevice") + ", name: " + GetArg(args, "connectionName")
                        + "; partner set and address matches integrate partnerAddress.") + "\r\n"
                    + Step(4, RefTool("TiaHmiUnified", "validate", "connection")
                        + " — expect valid true.") + "\r\n"
                    + Step(5, RefTool("TiaProject", "save", null) + " to persist.") + "\r\n\r\n"
                    + "If integrate fails on a Comfort panel, run "
                    + RefTool("TiaNetwork", "hmiConnectionManagementDiscover")
                    + " and confirm recommendedOwnedByPath (panel module, not PROFINET interface).\r\n\r\n"
                    + RefResource(McpServerInstructions.NetworkResourceUri));
        }

        private static McpPromptDefinition BuildConfigureProfinetNodePrompt()
        {
            return Prompt(
                "ConfigureProfinetNode",
                "Set PROFINET device name and IPv4 on a network node.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Station name."),
                    Arg("deviceItemPath", "From TiaNetwork(interfacesDiscover)."),
                    Arg("profinetName", "PROFINET device name."),
                    Arg("address", "IPv4 address.")
                },
                args => "Configure PROFINET node addressing.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaNetwork", "interfacesDiscover") + " — confirm deviceItemPath.") + "\r\n"
                    + Step(2, RefTool("TiaNetworkNode", "setProfinetName") + " — profinetName: "
                        + GetArg(args, "profinetName") + ".") + "\r\n"
                    + Step(3, RefTool("TiaNetworkNode", "setIpv4") + " — address: "
                        + GetArg(args, "address") + ".") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device")
                    + ", deviceItemPath: " + GetArg(args, "deviceItemPath") + ".\r\n\r\n"
                    + RefResource(McpServerInstructions.NetworkResourceUri));
        }

        private static McpPromptDefinition BuildCreateProfinetSubnetPrompt()
        {
            return Prompt(
                "CreateProfinetSubnet",
                "Create a PROFINET/Ethernet subnet in the project.",
                new[] { Arg("path", "Open project key from TiaProject(list).") },
                args => "Create a PROFINET subnet.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaNetworkSubnet", "create") + " — path: " + GetArg(args, "path")
                        + ", subnetType: Profinet.") + "\r\n"
                    + Step(2, RefTool("TiaNetworkSubnet", "list") + " — note the assigned subnet name.") + "\r\n"
                    + Step(3, "Optional: " + RefTool("TiaNetworkSubnet", "setName") + " to rename.") + "\r\n\r\n"
                    + "Subnet (project object) is not the same as SubnetMask on a node.\r\n\r\n"
                    + RefResource(McpServerInstructions.NetworkResourceUri));
        }

        private static McpPromptDefinition BuildProvisionProfinetDevicesPrompt()
        {
            return Prompt(
                "ProvisionProfinetDevices",
                "Network many PROFINET IO devices at once: subnet, IPv4, IO system.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("controllerDevice", "CPU station that owns the IO system."),
                    Arg("controllerDeviceItemPath", "CPU interface from TiaNetwork(interfacesDiscover)."),
                    Arg("deviceFilter", "Substring of the IO-device station names (e.g. Drive)."),
                    Arg("groupFilter", "Optional group path substring to limit a batch to new folders (e.g. 8x Drive PN_3)."),
                    Arg("startAddress", "First IPv4 address of the range (e.g. 198.18.10.40)."),
                    Arg("subnetMask", "IPv4 mask for every station (e.g. 255.255.0.0).")
                },
                args =>
                {
                    var shared = "path: " + GetArg(args, "path")
                        + ", controllerDevice: " + GetArg(args, "controllerDevice")
                        + ", controllerDeviceItemPath: " + GetArg(args, "controllerDeviceItemPath")
                        + ", deviceFilter: " + GetArg(args, "deviceFilter")
                        + ", startAddress: " + GetArg(args, "startAddress")
                        + ", subnetMask: " + GetArg(args, "subnetMask");

                    return "Network several PROFINET IO devices in one pass.\r\n\r\n"
                        + "Use " + RefTool("TiaNetworkProvision", "apply") + " instead of calling "
                        + RefTool("TiaNetworkSubnet", "nodeConnect") + ", "
                        + RefTool("TiaNetworkNode", "setIpv4") + ", and "
                        + RefTool("TiaNetworkIoSystem", "ioConnect") + " once per station.\r\n\r\n"
                        + "Steps:\r\n"
                        + Step(1, "If devices are not in the project yet: instantiate master copies with "
                            + RefTool("TiaProjectLibrary", "masterCopyInstantiate") + " into a dedicated group folder.") + "\r\n"
                        + Step(2, RefTool("TiaNetwork", "interfacesDiscover")
                            + " on the CPU — confirm controllerDeviceItemPath.") + "\r\n"
                        + Step(3, RefTool("TiaNetworkProvision", "preview")
                            + " — read-only plan; check items[].address and conflicts[] before writing.") + "\r\n"
                        + Step(4, RefTool("TiaNetworkProvision", "apply")
                            + " — same arguments; only run this when preview reports ready: true. Use skipExisting: true "
                            + "when adding stations to an already provisioned project; prefer groupFilter for new folders.") + "\r\n"
                        + Step(5, RefTool("TiaNetworkProvision", "setPnDeviceNumbers")
                            + " with pnDeviceNumberFromIpOctet: true — set PN = last IPv4 octet after addresses exist.") + "\r\n"
                        + Step(6, RefTool("TiaNetworkProvision", "status")
                            + " — verify subnet, address, pnDeviceNumber, and ioSystemConnected of the whole selection.") + "\r\n\r\n"
                        + "Arguments for steps 3 and 4: " + shared + ".\r\n\r\n"
                        + "Device keys match TiaDevice(list) (groupPath/stationName). subnet and ioSystem may be omitted; "
                        + "the subnet of the controller interface and its only IO system are used. For per-station values "
                        + "use devicesJson. After updating TiaMcpXE, reconnect the MCP client so "
                        + "TiaNetworkProvision operations are visible.\r\n\r\n"
                        + RefResource(McpServerInstructions.NetworkResourceUri);
                });
        }
    }
}
