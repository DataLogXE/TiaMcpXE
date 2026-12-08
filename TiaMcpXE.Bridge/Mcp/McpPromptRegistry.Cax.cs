// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: CAx / AutomationML hardware exchange prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildExchangeHardwareViaAmlPrompt()
        {
            return Prompt(
                "ExchangeHardwareViaAml",
                "Export, check and import the hardware configuration as AutomationML (CAx).",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list).", required: false),
                    Arg("amlFile", "Absolute path of the .aml file to write or read."),
                    Arg("direction", "export (project or station to AML) or import (AML into the project)."),
                    Arg("device", "Optional station to export alone.", required: false),
                    Arg("importOption", "Optional for import: RetainTiaDevice (default), MoveToParkingLot or OverwriteTiaDevice.", required: false)
                },
                args => RenderExchangeHardwareViaAml(args));
        }

        private static string RenderExchangeHardwareViaAml(IDictionary<string, string> args)
        {
            var path = GetArg(args, "path");
            var amlFile = GetArg(args, "amlFile");
            var head = "Exchange hardware data as AutomationML (direction: " + GetArg(args, "direction") + ", file: " + amlFile + ").\r\n\r\n"
                + "AML carries stations, modules, subnets, IO systems, addresses, channels, PLC tags and topology; no blocks, "
                + "no HMI screens, no view positions.\r\n\r\n";
            var export = "Export:\r\n"
                + Step(1, RefTool("TiaProject", "list") + " — confirm the project (path: " + path + ").") + "\r\n"
                + Step(2, RefTool("TiaCax", "export") + " — path: " + path + ", targetPath: " + amlFile
                    + (string.IsNullOrEmpty(GetArg(args, "device")) ? string.Empty : ", device: " + GetArg(args, "device"))
                    + "; read state and messages[] (Warning and Error entries name the objects).") + "\r\n"
                + Step(3, RefTool("TiaCax", "inspect") + " — sourcePath: " + amlFile + "; report devices, subnets and tag tables.") + "\r\n\r\n";
            var import = "Import:\r\n"
                + Step(1, RefTool("TiaCax", "inspect") + " — sourcePath: " + amlFile + "; compare devices[] with "
                    + RefTool("TiaDevice", "list") + " to find stations whose names already exist.") + "\r\n"
                + Step(2, "Choose importOption with the user for those conflicts (requested: "
                    + (string.IsNullOrEmpty(GetArg(args, "importOption")) ? "RetainTiaDevice" : GetArg(args, "importOption"))
                    + "); OverwriteTiaDevice replaces stations. The import has no undo step: " + RefTool("TiaProject", "archive")
                    + " first when it may need to be rolled back.") + "\r\n"
                + Step(3, RefTool("TiaCax", "import") + " — path: " + path + ", sourcePath: " + amlFile
                    + "; check state, messages[], devicesAdded and devicesRemoved.") + "\r\n"
                + Step(4, RefTool("TiaDevice", "getDetails") + " on the new stations, then " + RefTool("TiaProject", "compile")
                    + " and " + RefTool("TiaProject", "save") + ".") + "\r\n\r\n";
            var direction = GetArg(args, "direction").Trim().ToLowerInvariant();
            return head
                + (direction == "import" ? string.Empty : export)
                + (direction == "export" ? string.Empty : import)
                + RefResource(McpServerInstructions.CaxResourceUri);
        }

        private static McpPromptDefinition BuildReadCaxGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadCaxGuide",
                "Load the CAx / AutomationML hardware exchange workflow.",
                McpServerInstructions.CaxResourceUri,
                "Use TiaCax(inspect) before TiaCax(import); pick importOption for existing station names.");
        }
    }
}
