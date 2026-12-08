// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: hardware device prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildCreatePlcFromCatalogPrompt()
        {
            return Prompt(
                "CreatePlcFromCatalog",
                "Add a PLC station from catalog order number and firmware.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("orderNumber", "MLFB order number (e.g. 6ES7…)."),
                    Arg("firmwareVersion", "Firmware version string from catalog search.")
                },
                args => "Create a PLC device from the hardware catalog.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaDevice", "catalogSearch") + " or " + RefTool("TiaDevice", "typeSearch")
                        + " — confirm orderNumber: " + GetArg(args, "orderNumber") + ".") + "\r\n"
                    + Step(2, RefTool("TiaDevice", "create") + " — path: " + GetArg(args, "path")
                        + ", orderNumber: " + GetArg(args, "orderNumber")
                        + ", firmwareVersion: " + GetArg(args, "firmwareVersion")) + "\r\n"
                    + Step(3, RefTool("TiaProject", "compile") + " — required before PLC software export.") + "\r\n"
                    + Step(4, RefTool("TiaDevice", "list") + " — note device name for PLC tools."));
        }

        private static McpPromptDefinition BuildSetDeviceItemIoAddressPrompt()
        {
            return Prompt(
                "SetDeviceItemIoAddress",
                "Set I/O start address on a module DeviceItem.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Station name from TiaDevice(list)."),
                    Arg("deviceItemPath", "Slash-separated path from TiaDevice(getDetails)."),
                    Arg("startAddress", "Start address (integer as string).")
                },
                args => "Set I/O start address on a DeviceItem.\r\n\r\n"
                    + "Use " + RefTool("TiaDeviceItem", "addressSetStart") + ", not setDetails.\r\n\r\n"
                    + "Arguments:\r\n"
                    + "- path: " + GetArg(args, "path") + "\r\n"
                    + "- device: " + GetArg(args, "device") + "\r\n"
                    + "- deviceItemPath: " + GetArg(args, "deviceItemPath") + "\r\n"
                    + "- startAddress: " + GetArg(args, "startAddress") + "\r\n\r\n"
                    + "Optional: ioType (Input | Output), addressIndex for multiple Address rows.\r\n\r\n"
                    + RefResource(McpServerInstructions.DeviceItemResourceUri));
        }
    }
}
