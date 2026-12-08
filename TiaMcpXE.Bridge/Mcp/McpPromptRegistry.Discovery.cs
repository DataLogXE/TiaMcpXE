// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: project discovery and enumeration prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildListProjectDevicesPrompt()
        {
            return Prompt(
                "ListProjectDevices",
                "List hardware stations and device tree paths.",
                new[] { Arg("path", "Open project key from TiaProject(list).") },
                args => "List devices in the open project.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaDevice", "list") + " — path: " + GetArg(args, "path")) + "\r\n"
                    + Step(2, RefTool("TiaDevice", "getDetails") + " — device name; note deviceItemPath candidates.") + "\r\n\r\n"
                    + "Use device name as the device key for PLC, network, and HMI tools.");
        }

        private static McpPromptDefinition BuildSearchCatalogDevicePrompt()
        {
            return Prompt(
                "SearchCatalogDevice",
                "Search the TIA hardware catalog for a device type.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("query", "MLFB order number, fragment, or search text.")
                },
                args => "Search the hardware catalog.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaDevice", "catalogSearch")
                        + " — path: " + GetArg(args, "path")
                        + ", query: " + GetArg(args, "query")) + "\r\n"
                    + Step(2, "If exactly one hit with isCompleteForCreate, use with " + RefTool("TiaDevice", "create") + ".") + "\r\n"
                    + Step(3, "For a single exact MLFB, " + RefTool("TiaDevice", "typeSearch") + " is faster."));
        }

        private static McpPromptDefinition BuildDiscoverNetworkInterfacesPrompt()
        {
            return Prompt(
                "DiscoverNetworkInterfaces",
                "Discover network interfaces before subnet or node tools.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Station name from TiaDevice(list).")
                },
                args => "Discover network interfaces on a device.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaNetwork", "interfacesDiscover")
                        + " — path: " + GetArg(args, "path")
                        + ", device: " + GetArg(args, "device")) + "\r\n"
                    + Step(2, "Use items[].deviceItemPath where hasNetworkInterface is true.") + "\r\n"
                    + Step(3, "Do not use rail paths unless explain shows NetworkInterface there.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.NetworkResourceUri));
        }

        private static McpPromptDefinition BuildListPlcBlocksPrompt()
        {
            return Prompt(
                "ListPlcBlocks",
                "List PLC blocks with consistency flags.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name from TiaDevice(list).")
                },
                args => "List PLC program blocks.\r\n\r\n"
                    + "Call " + RefTool("TiaPlcSoftware", "list", "block") + " with:\r\n"
                    + "- path: " + GetArg(args, "path") + "\r\n"
                    + "- device: " + GetArg(args, "device") + "\r\n"
                    + "- objectKind: block\r\n\r\n"
                    + "Check isConsistent before export; compile if false.");
        }

        private static McpPromptDefinition BuildListPlcTagTablesPrompt()
        {
            return Prompt(
                "ListPlcTagTables",
                "List PLC tag tables in device PlcSoftware.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name from TiaDevice(list).")
                },
                args => "List PLC tag tables.\r\n\r\n"
                    + "Call " + RefTool("TiaPlcSoftware", "list", "tagTable") + " with:\r\n"
                    + "- path: " + GetArg(args, "path") + "\r\n"
                    + "- device: " + GetArg(args, "device") + "\r\n"
                    + "- objectKind: tagTable\r\n\r\n"
                    + "Note isDefault and tagCount; use export for tag addresses.");
        }

        private static McpPromptDefinition BuildListHmiScreensPrompt()
        {
            return Prompt(
                "ListHmiScreens",
                "List WinCC Unified HMI screens.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station (softwareKind HmiSoftware).")
                },
                args => "List HMI Unified screens.\r\n\r\n"
                    + "Prerequisite: device exposes HmiSoftware (" + RefTool("TiaDevice", "getDetails") + ").\r\n\r\n"
                    + "Call " + RefTool("TiaHmiUnified", "list", "screen") + " with:\r\n"
                    + "- path: " + GetArg(args, "path") + "\r\n"
                    + "- device: " + GetArg(args, "device") + "\r\n"
                    + "- objectKind: screen\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedResourceUri));
        }
    }
}
