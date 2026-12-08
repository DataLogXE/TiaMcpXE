// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: WinCC Unified HMI workflow prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildCreateHmiScreenWithLinePrompt()
        {
            return Prompt(
                "CreateHmiScreenWithLine",
                "Create a Unified HMI screen with a line item.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("name", "New screen name.")
                },
                args => "Create an HMI Unified screen with a line item.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaHmiUnified", "create", "screen") + " — name: "
                        + GetArg(args, "name") + ".") + "\r\n"
                    + Step(2, RefTool("TiaHmiUnified", "itemCreate", "screen") + " — screenName: "
                        + GetArg(args, "name") + ", itemType: HmiLine.") + "\r\n"
                    + Step(3, RefTool("TiaHmiUnified", "itemSet", "screen") + " — attribute Left/Top/Width/Height.") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + "Requires WinCC Unified license for create/delete.\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedResourceUri));
        }

        private static McpPromptDefinition BuildExportHmiTagTableXmlPrompt()
        {
            return Prompt(
                "ExportHmiTagTableXml",
                "Export an HMI tag table to custom XML.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("name", "Tag table name from TiaHmiUnified(list, tagTable)."),
                    Arg("exportDir", "Existing directory for the XML file.")
                },
                args => "Export HMI tag table to custom XML.\r\n\r\n"
                    + "Call " + RefTool("TiaHmiUnified", "exportXml", "tagTable") + " with objectKind: tagTable, name: "
                    + GetArg(args, "name") + ", exportDir: " + GetArg(args, "exportDir")
                    + ", path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedResourceUri));
        }

        private static McpPromptDefinition BuildImportHmiTagTableXmlPrompt()
        {
            return Prompt(
                "ImportHmiTagTableXml",
                "Import an HMI tag table from custom XML (destructive).",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("name", "Target tag table name."),
                    Arg("importDir", "Directory containing the XML from a prior exportXml.")
                },
                args => "Import HMI tag table from custom XML.\r\n\r\n"
                    + "Destructive: replaces the entire tag table.\r\n\r\n"
                    + "Call " + RefTool("TiaHmiUnified", "importXml", "tagTable") + " with objectKind: tagTable, name: "
                    + GetArg(args, "name") + ", importDir: " + GetArg(args, "importDir")
                    + ", path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedResourceUri));
        }

        private static McpPromptDefinition BuildConfigureHmiStatusLampPrompt()
        {
            return Prompt(
                "ConfigureHmiStatusLamp",
                "Configure a Unified HMI status lamp with singlebit BackColor dynamization.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("screenName", "Screen containing the indicator."),
                    Arg("itemName", "Screen item name (existing rectangle or new item to create)."),
                    Arg("tagName", "HMI tag name for the lamp state."),
                    Arg("colorFalse", "Color when bit is 0 (hex 0xAARRGGBB)."),
                    Arg("colorTrue", "Color when bit is 1 (hex 0xAARRGGBB)."),
                    Arg("tagTable", "Optional tag table name when tagName is not in the default table.", required: false)
                },
                args => "Configure an HMI status lamp with singlebit BackColor dynamization.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, "Ensure the indicator exists: "
                        + RefTool("TiaHmiUnified", "itemCreate", "screen")
                        + " with itemType HmiRectangle if needed (screenName: "
                        + GetArg(args, "screenName") + ", name: " + GetArg(args, "itemName") + ").") + "\r\n"
                    + Step(2, RefTool("TiaHmiUnified", "itemSet", "screen")
                        + " — set Left, Top, Width, Height for layout.") + "\r\n"
                    + Step(3, RefTool("TiaHmiUnified", "itemBindTag", "screen")
                        + " — binding: dynamization, propertyName: BackColor, evaluationType: singleBit, tagName: "
                        + GetArg(args, "tagName") + ", colorFalse: " + GetArg(args, "colorFalse")
                        + ", colorTrue: " + GetArg(args, "colorTrue") + ".") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device")
                    + ", screenName: " + GetArg(args, "screenName") + ".\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedResourceUri));
        }

        private static McpPromptDefinition BuildConfigureHmiRangeDynamizationPrompt()
        {
            return Prompt(
                "ConfigureHmiRangeDynamization",
                "Configure Unified HMI range MappingTable dynamization on a screen item property.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("screenName", "Screen containing the item."),
                    Arg("itemName", "Screen item name."),
                    Arg("tagName", "Analog or numeric HMI tag name."),
                    Arg("propertyName", "Target property (e.g. BackColor, Visible); this prompt uses BackColor when omitted."),
                    Arg("rangeEntries", "JSON array: [{\"from\":n,\"to\":n,\"value\":\"...\"}]. Touching boundaries are normalized (e.g. [0,25],[25,75] → [0,25],[26,75])."),
                    Arg("tagTable", "Optional tag table name.", required: false)
                },
                args => "Configure HMI range MappingTable dynamization.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, "Ensure the screen item exists ("
                        + RefTool("TiaHmiUnified", "itemCreate", "screen") + " if needed).") + "\r\n"
                    + Step(2, RefTool("TiaHmiUnified", "itemBindTag", "screen")
                        + " — binding: dynamization, propertyName: "
                        + (string.IsNullOrWhiteSpace(GetArg(args, "propertyName")) ? "BackColor" : GetArg(args, "propertyName"))
                        + ", evaluationType: range, tagName: "
                        + GetArg(args, "tagName") + ", rangeEntries: "
                        + GetArg(args, "rangeEntries") + ".") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device")
                    + ", screenName: " + GetArg(args, "screenName") + ", itemName: "
                    + GetArg(args, "itemName") + ".\r\n\r\n"
                    + "Color values use hex 0xAARRGGBB. True overlaps are rejected; touching boundaries are normalized like Openness v21.\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedResourceUri));
        }

        private static McpPromptDefinition BuildEnableHmiLanguageForLoggingPrompt()
        {
            return Prompt(
                "EnableHmiLanguageForLogging",
                "Enable a runtime language for alarm logging on a Unified HMI device.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("language", "Language display name or culture (e.g. en-US). Omit when index is set.", required: false),
                    Arg("index", "Zero-based LanguageAndFonts index from TiaHmiUnified(list, languageAndFont).", required: false)
                },
                args =>
                {
                    var selector = !string.IsNullOrWhiteSpace(GetArg(args, "index"))
                        ? "index: " + GetArg(args, "index")
                        : "language: " + GetArg(args, "language");
                    return "Enable alarm logging for one runtime language on a Unified HMI device.\r\n\r\n"
                        + "Steps:\r\n"
                        + Step(1, RefTool("TiaHmiUnified", "list", "languageAndFont")
                            + " — confirm the target row has enable true.") + "\r\n"
                        + Step(2, RefTool("TiaHmiUnified", "set", "languageAndFont")
                            + " — attribute: EnableForLogging, value: true, " + selector + ".") + "\r\n"
                        + Step(3, RefTool("TiaProject", "save", null) + " to persist.") + "\r\n\r\n"
                        + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                        + RefResource(McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri);
                });
        }

        private static McpPromptDefinition BuildConfigureHmiConnectionPrompt()
        {
            return Prompt(
                "ConfigureHmiConnection",
                "Integrate or configure a WinCC Unified PLC connection.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("name", "Connection name to create or update."),
                    Arg("plcDevice", "PLC station when integrating an in-project partner.", required: false),
                    Arg("communicationDriver", "Driver name for non-integrated shell only.", required: false),
                    Arg("initialAddress", "Driver address for non-integrated shell only.", required: false)
                },
                args =>
                {
                    var plcDevice = GetArg(args, "plcDevice");
                    var hasPlcPartner = !string.IsNullOrWhiteSpace(plcDevice);

                    if (hasPlcPartner)
                    {
                        return "Integrate a WinCC Unified HMI connection to an in-project PLC CPU.\r\n\r\n"
                            + "Steps:\r\n"
                            + Step(1, RefTool("TiaHmiUnified", "list", "connection")
                                + " — check whether the connection already exists.") + "\r\n"
                            + Step(2, RefTool("TiaNetwork", "hmiConnectionIntegrate") + " — path: "
                                + GetArg(args, "path") + ", hmiDevice: " + GetArg(args, "device")
                                + ", plcDevice: " + plcDevice + ", connectionName: " + GetArg(args, "name") + ".") + "\r\n"
                            + Step(3, RefTool("TiaHmiUnified", "get", "connection")
                                + " — partner must be set.") + "\r\n"
                            + Step(4, RefTool("TiaHmiUnified", "validate", "connection")
                                + " — expect valid true.") + "\r\n"
                            + Step(5, "Optional: " + RefTool("TiaHmiUnified", "set", "connection")
                                + " — Comment or Online (true or false); one property per call.") + "\r\n"
                            + Step(6, RefTool("TiaProject", "save", null) + " to persist.") + "\r\n\r\n"
                            + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device")
                            + ", plcDevice: " + plcDevice + ".\r\n\r\n"
                            + RefResource(McpServerInstructions.HmiUnifiedConnectionsResourceUri);
                    }

                    return "Create a non-integrated WinCC Unified connection shell (no project partner).\r\n\r\n"
                        + "Use this only when no in-project PLC partner is intended. For a CPU in the same project, "
                        + "pass plcDevice and prefer " + RefTool("TiaNetwork", "hmiConnectionIntegrate") + ".\r\n\r\n"
                        + "Steps:\r\n"
                        + Step(1, RefTool("TiaHmiUnified", "list", "connection")
                            + " — copy communicationDriver and initialAddress from a working entry.") + "\r\n"
                        + Step(2, RefTool("TiaHmiUnified", "create", "connection") + " — name: "
                            + GetArg(args, "name")
                            + (string.IsNullOrWhiteSpace(GetArg(args, "communicationDriver"))
                                ? "."
                                : ", communicationDriver: " + GetArg(args, "communicationDriver") + ".")) + "\r\n"
                        + Step(3, RefTool("TiaHmiUnified", "set", "connection")
                            + " — attribute: InitialAddress, value: "
                            + (string.IsNullOrWhiteSpace(GetArg(args, "initialAddress"))
                                ? "the driver address"
                                : GetArg(args, "initialAddress"))
                            + ". One property per call.") + "\r\n"
                        + Step(4, RefTool("TiaHmiUnified", "validate", "connection")
                            + " — expect valid true and an empty items list.") + "\r\n"
                        + Step(5, RefTool("TiaProject", "save", null) + " to persist.") + "\r\n\r\n"
                        + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                        + RefResource(McpServerInstructions.HmiUnifiedConnectionsResourceUri);
                });
        }

        private static McpPromptDefinition BuildExportHmiConnectionPrompt()
        {
            return Prompt(
                "ExportHmiConnection",
                "Export a WinCC Unified connection, with a property-based clone fallback.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("name", "Connection name from TiaHmiUnified(list, connection)."),
                    Arg("targetPath", "Target XML file or existing directory.")
                },
                args => "Export one WinCC Unified connection to XML.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaHmiUnified", "list", "connection")
                        + " — confirm the connection name.") + "\r\n"
                    + Step(2, RefTool("TiaHmiUnified", "export", "connection") + " — name: "
                        + GetArg(args, "name") + ", targetPath: " + GetArg(args, "targetPath")
                        + ". Uses targetPath, not exportDir.") + "\r\n"
                    + Step(3, "If the response reports notSupportedByOpenness true, clone instead: "
                        + RefTool("TiaHmiUnified", "get", "connection") + ", then "
                        + RefTool("TiaHmiUnified", "create", "connection") + " and "
                        + RefTool("TiaHmiUnified", "set", "connection")
                        + " for each writable property.") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + "Openness does not document Export for Unified connections, so availability depends on the "
                    + "installed WinCC Unified Openness version.\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedConnectionsResourceUri));
        }

        private static McpPromptDefinition BuildConfigureHmiRuntimeSettingPrompt()
        {
            return Prompt(
                "ConfigureHmiRuntimeSetting",
                "Set one WinCC Unified runtime setting property by scope.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "Unified HMI station name."),
                    Arg("scope", "Runtime settings section: root, opcUa, maxLogin, processDiagnostics, reporting, upss, unifiedTag, telemetry."),
                    Arg("attribute", "Property name (e.g. StartScreen, ActAsOPCServer, EnableProcessDiagnostics)."),
                    Arg("value", "String value coerced to the property type (true/false, enum name, screen name).")
                },
                args => "Configure one HmiSoftware.RuntimeSettings property.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaHmiUnified", "get", "runtimeSetting")
                        + " — scope: " + GetArg(args, "scope") + " (optional inspection).") + "\r\n"
                    + Step(2, RefTool("TiaHmiUnified", "set", "runtimeSetting")
                        + " — scope: " + GetArg(args, "scope")
                        + ", attribute: " + GetArg(args, "attribute")
                        + ", value: " + GetArg(args, "value") + ".") + "\r\n"
                    + Step(3, RefTool("TiaProject", "save", null) + " to persist.") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + "Use scope opcUa for ActAsOPCServer (OperateAsOpcServer on root is deprecated in v21).\r\n\r\n"
                    + RefResource(McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri));
        }
    }
}
