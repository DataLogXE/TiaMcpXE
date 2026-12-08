// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: resource-first documentation prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildReadPlcSoftwareGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadPlcSoftwareGuide",
                "Load PLC SimaticML export/import and SCL rules.",
                McpServerInstructions.PlcSoftwareResourceUri,
                "Follow export-modify-import; never hand-author SimaticML from scratch.");
        }

        private static McpPromptDefinition BuildReadConnectionGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadConnectionGuide",
                "Load TIA session, instance lifecycle, reuse-before-start, and UI-default rules.",
                McpServerInstructions.ConnectionResourceUri,
                "Establish session yourself: list, attach matching mode, TiaProject(list) to reuse empty instances, start with UI by default.");
        }

        private static McpPromptDefinition BuildReadNetworkGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadNetworkGuide",
                "Load network discovery and subnet workflow.",
                McpServerInstructions.NetworkResourceUri,
                "Run TiaNetwork(interfacesDiscover) before subnet, node, or IO system tools.");
        }

        private static McpPromptDefinition BuildReadDeviceItemsGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadDeviceItemsGuide",
                "Load DeviceItem attributes, ET200SP potential groups, I/O addresses.",
                McpServerInstructions.DeviceItemResourceUri,
                "Use TiaDeviceItem(addressSetStart) for I/O start addresses, not setDetails.");
        }

        private static McpPromptDefinition BuildReadLibraryGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadLibraryGuide",
                "Load global vs project library workflow.",
                McpServerInstructions.LibraryResourceUri,
                "TiaLibraryContent ops need library key from TiaLibrary(list).");
        }

        private static McpPromptDefinition BuildReadHmiUnifiedGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadHmiUnifiedGuide",
                "Load WinCC Unified screens, tags, and alarm workflow.",
                McpServerInstructions.HmiUnifiedResourceUri,
                "Always set objectKind; requires HmiSoftware device and Unified license.");
        }

        private static McpPromptDefinition BuildReadHmiUnifiedRuntimeSettingsGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadHmiUnifiedRuntimeSettingsGuide",
                "Load WinCC Unified runtime settings and Language & font workflow.",
                McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri,
                "objectKind runtimeSetting or languageAndFont; scope table for nested settings.");
        }

        private static McpPromptDefinition BuildReadHmiUnifiedConnectionsGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadHmiUnifiedConnectionsGuide",
                "Load WinCC Unified connection CRUD, property, and validation rules.",
                McpServerInstructions.HmiUnifiedConnectionsResourceUri,
                "objectKind connection; partner, node, and station are read-only; validate after address changes.");
        }

        private static McpPromptDefinition BuildReadUmacGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadUmacGuide",
                "Load UMAC user, role, and anonymous user workflow.",
                McpServerInstructions.UmacResourceUri,
                "New V21 projects are UMAC-protected; older projects get project protection with TiaUmacUser(projectProtect).");
        }

        private static McpPromptDefinition BuildReadGettingStartedGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadGettingStartedGuide",
                "Load end-to-end getting started workflow.",
                McpServerInstructions.GettingStartedResourceUri,
                "Session → project → device → compile → PLC export-modify-import.");
        }

        private static McpPromptDefinition BuildReadDialogsGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadDialogsGuide",
                "Load Openness Confirmation auto-ack and dialog handling limits.",
                McpServerInstructions.DialogsResourceUri,
                "Check TiaInstance(info) confirmation fields; F-safety may need TiaProjectSecurity(safetySessionLogin).");
        }
    }
}
