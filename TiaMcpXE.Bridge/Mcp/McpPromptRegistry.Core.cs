// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: session and project lifecycle prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildEnsureTiaSessionPrompt()
        {
            return Prompt(
                "EnsureTiaSession",
                "Ensure an attached TIA session; reuse empty UI instance or start with UI.",
                NoArgs(),
                _ => "Ensure an attached TIA Portal session before project, library, or network tools.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaInstance", "info")
                        + " — if sessionConnected is true, skip to step 5 unless you need a different instance.") + "\r\n"
                    + Step(2, RefTool("TiaInstance", "list")
                        + " — note processId and mode (WithUserInterface / WithoutUserInterface).") + "\r\n"
                    + Step(3, "UI default: " + RefTool("TiaInstance", "attach")
                        + " on a WithUserInterface process (headless only if explicitly requested).") + "\r\n"
                    + Step(4, RefTool("TiaProject", "list")
                        + " — if count is 0, reuse this instance; otherwise "
                        + RefTool("TiaInstance", "start") + " with UI if no suitable process remains.") + "\r\n"
                    + Step(5, RefTool("TiaInstance", "info")
                        + " — confirm sessionConnected; check sessionGuidance and openProjectCount.") + "\r\n\r\n"
                    + "Do not ask the user to start TIA manually. At workflow end: "
                    + RefTool("TiaProject", "close") + " if needed, then "
                    + RefTool("TiaInstance", "disconnect") + " or " + RefTool("TiaInstance", "terminate")
                    + " on unused bridge-owned instances.\r\n\r\n"
                    + RefResource(McpServerInstructions.ConnectionResourceUri));
        }

        private static McpPromptDefinition BuildAttachToRunningTiaPrompt()
        {
            return Prompt(
                "AttachToRunningTia",
                "Attach the bridge to a running TIA Portal process.",
                new[] { Arg("processId", "Process id from TiaInstance(list) (integer as string).") },
                args => "Attach to a running TIA Portal instance.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaInstance", "list") + " — note processId.") + "\r\n"
                    + Step(2, RefTool("TiaInstance", "attach") + " — processId: " + GetArg(args, "processId")) + "\r\n"
                    + Step(3, RefTool("TiaInstance", "info") + " — confirm sessionConnected: true.") + "\r\n\r\n"
                    + "If bridgeReady is false, fix Openness/DLL in TiaMcpXE.UI first.\r\n"
                    + RefResource(McpServerInstructions.ConnectionResourceUri));
        }

        private static McpPromptDefinition BuildStartTiaWithUiPrompt()
        {
            return Prompt(
                "StartTiaWithUi",
                "Start a new TIA Portal instance with UI and attach.",
                NoArgs(),
                _ => "Start TIA Portal with user interface and attach the bridge.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaInstance", "start") + " — withUserInterface: true") + "\r\n"
                    + Step(2, RefTool("TiaInstance", "info") + " — confirm sessionConnected: true.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.ConnectionResourceUri));
        }

        private static McpPromptDefinition BuildCheckBridgeStatusPrompt()
        {
            return Prompt(
                "CheckBridgeStatus",
                "Check bridgeReady vs sessionConnected before other tools.",
                NoArgs(),
                _ => "Check bridge and session state.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaServer", "status") + " — bridgeReady, sessionConnected, processId.") + "\r\n"
                    + Step(2, RefTool("TiaInstance", "info") + " — same fields for confirmation.") + "\r\n\r\n"
                    + "bridgeReady: Openness loaded. sessionConnected: attached TiaPortal process.\r\n"
                    + "Project tools need sessionConnected.\r\n\r\n"
                    + RefResource(McpServerInstructions.ConnectionResourceUri));
        }

        private static McpPromptDefinition BuildOpenProjectPrompt()
        {
            return Prompt(
                "OpenProject",
                "Open an existing TIA project file in the attached session.",
                new[] { Arg("path", "Full path to the .ap* project file.") },
                args => "Open a TIA Portal project.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaProject", "open") + " — path: " + GetArg(args, "path")) + "\r\n"
                    + Step(2, RefTool("TiaProject", "list") + " — confirm the project appears.") + "\r\n\r\n"
                    + "Use path from list as the project key for all project-scoped tools.");
        }

        private static McpPromptDefinition BuildCreateAndOpenProjectPrompt()
        {
            return Prompt(
                "CreateAndOpenProject",
                "Create a new project on disk and open it.",
                new[]
                {
                    Arg("directory", "Parent directory for the new project folder."),
                    Arg("name", "Project name (folder and .ap* base name).")
                },
                args => "Create and open a new TIA project.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaProject", "create")
                        + " — directory: " + GetArg(args, "directory")
                        + ", name: " + GetArg(args, "name")) + "\r\n"
                    + Step(2, RefTool("TiaProject", "open") + " — path to the new .ap* file.") + "\r\n"
                    + Step(3, RefTool("TiaProject", "list") + " — store path for later tools.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.GettingStartedResourceUri));
        }

        private static McpPromptDefinition BuildSaveAndCloseProjectPrompt()
        {
            return Prompt(
                "SaveAndCloseProject",
                "Save and close the open project.",
                new[] { Arg("path", "Project key from TiaProject(list).") },
                args => "Save and close the TIA project.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaProject", "save") + " — path: " + GetArg(args, "path")) + "\r\n"
                    + Step(2, RefTool("TiaProject", "close") + " — path: " + GetArg(args, "path")) + "\r\n\r\n"
                    + "Destructive: unsaved changes are written on save.");
        }

        private static McpPromptDefinition BuildGettingStartedPrompt()
        {
            return Prompt(
                "GettingStarted",
                "End-to-end workflow: session, project, device, compile, PLC export.",
                NoArgs(),
                _ => "Getting started with TIA MCP.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaServer", "status") + " or " + RefTool("TiaInstance", "info")
                        + " — check bridgeReady and sessionConnected.") + "\r\n"
                    + Step(2, RefTool("TiaInstance", "list") + " then " + RefTool("TiaInstance", "attach")
                        + " with processId, or " + RefTool("TiaInstance", "start") + ".") + "\r\n"
                    + Step(3, RefTool("TiaProject", "list") + " / " + RefTool("TiaProject", "open")
                        + " — note path for all project tools.") + "\r\n"
                    + Step(4, RefTool("TiaDevice", "create") + " — add PLC from catalog orderNumber.") + "\r\n"
                    + Step(5, RefTool("TiaProject", "compile") + " — required before block export.") + "\r\n"
                    + Step(6, RefTool("TiaPlcSoftware", "export", "block") + " — export-modify-import pattern.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.GettingStartedResourceUri));
        }
    }
}
