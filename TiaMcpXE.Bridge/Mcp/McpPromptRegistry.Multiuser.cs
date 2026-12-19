// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: Multiuser Engineering prompts (exclusive session, server project view, local session).</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildMultiuserExclusiveSessionPrompt()
        {
            return Prompt(
                "MultiuserExclusiveSession",
                "Change a Multiuser server project in an exclusive session and commit it.",
                new[]
                {
                    Arg("server", "Project server alias from TiaMultiuser(serverList)."),
                    Arg("serverProject", "Server project name from TiaMultiuser(projectList)."),
                    Arg("directory", "Existing local folder for the session.")
                },
                args => "Change the server project in an exclusive session (the whole project is locked for you).\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaMultiuser", "lockState") + " - server: " + GetArg(args, "server") + ", serverProject: "
                        + GetArg(args, "serverProject") + ". Stop when it is locked by someone else.") + "\r\n"
                    + Step(2, RefTool("TiaMultiuser", "sessionCreate") + " - mode Exclusive, directory: " + GetArg(args, "directory")
                        + ", a short name.") + "\r\n"
                    + Step(3, RefTool("TiaMultiuser", "sessionOpen") + " with the session folder from step 2.") + "\r\n"
                    + Step(4, "Make the changes with the other tools; no marking is needed.") + "\r\n"
                    + Step(5, RefTool("TiaProject", "save") + ", then " + RefTool("TiaMultiuser", "commit")
                        + " with a comment and deleteSession true (releases the lock).") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.MultiuserResourceUri));
        }

        private static McpPromptDefinition BuildMultiuserServerProjectCommitPrompt()
        {
            return Prompt(
                "MultiuserServerProjectCommit",
                "Change the Multiuser server project directly in the server project view and commit it.",
                new[]
                {
                    Arg("session", "Folder of a local session of the server project (TiaMultiuser(sessionList)).")
                },
                args => "Change the server project itself through the server project view.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaMultiuser", "serverProjectOpen") + " - session: " + GetArg(args, "session")
                        + ". It locks the server project while it is open.") + "\r\n"
                    + Step(2, "Make the changes with the other tools. TiaProject(save) is not possible here.") + "\r\n"
                    + Step(3, RefTool("TiaMultiuser", "commit") + " with a comment; it returns the server revision and closes the view.")
                    + "\r\n"
                    + Step(4, "To drop the changes instead: " + RefTool("TiaProject", "close") + " with discardChanges true.")
                    + "\r\n\r\n"
                    + RefResource(McpServerInstructions.MultiuserResourceUri));
        }

        private static McpPromptDefinition BuildMultiuserLocalSessionPrompt()
        {
            return Prompt(
                "MultiuserLocalSession",
                "Work in a Multiuser local session: mark objects, change them, save, check in from TIA Portal.",
                new[]
                {
                    Arg("session", "Local session folder (TiaMultiuser(sessionCreate) or sessionList)."),
                    Arg("objects", "Objects to change, e.g. blocks and PLC tags.")
                },
                args => "Work in a Multiuser local session together with other engineers.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaMultiuser", "sessionOpen") + " - session: " + GetArg(args, "session") + ".") + "\r\n"
                    + Step(2, RefTool("TiaMultiuser", "sessionState") + " - stop when upToDate is false (update in TIA Portal).")
                    + "\r\n"
                    + Step(3, RefTool("TiaMultiuser", "mark") + " for " + GetArg(args, "objects")
                        + "; check refused (tag tables, folders and devices are not markable).") + "\r\n"
                    + Step(4, "Change the objects with the other tools, then " + RefTool("TiaProject", "save") + ".") + "\r\n"
                    + Step(5, RefTool("TiaMultiuser", "markingList") + " with conflictsOnly true; then ask the user to check in "
                        + "from TIA Portal (Openness has no check-in for local sessions).") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.MultiuserResourceUri));
        }

        private static McpPromptDefinition BuildReadMultiuserGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadMultiuserGuide",
                "Load the Multiuser Engineering guide (project servers, sessions, markings, commit).",
                McpServerInstructions.MultiuserResourceUri,
                "Start with TiaMultiuser(serverList); log in to the server once in the TIA Portal UI of the version.");
        }
    }
}
