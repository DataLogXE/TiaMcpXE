// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: UMAC user management prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildAddTestUmacUserPrompt()
        {
            return Prompt(
                "AddTestUmacUser",
                "Add a test UMAC user and assign a role.",
                new[]
                {
                    Arg("path", "Open UMAC-enabled project key from TiaProject(list)."),
                    Arg("user", "New user name."),
                    Arg("password", "User password."),
                    Arg("role", "Role name from TiaUmacRole(systemRolesList) or custom roles.")
                },
                args => "Add a test UMAC user.\r\n\r\n"
                    + "Prerequisite: a UMAC-protected project (default for new V21 projects; other projects get it with " + RefTool("TiaUmacUser", "projectProtect") + ").\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaUmacUser", "usersList") + " — path: " + GetArg(args, "path") + ".") + "\r\n"
                    + Step(2, RefTool("TiaUmacUser", "userAdd") + " — user: " + GetArg(args, "user")
                        + ", password: (provided).") + "\r\n"
                    + Step(3, RefTool("TiaUmacUser", "userRoleAssign") + " — role: " + GetArg(args, "role") + ".") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.UmacResourceUri));
        }

        private static McpPromptDefinition BuildEnableAnonymousUserPrompt()
        {
            return Prompt(
                "EnableAnonymousUser",
                "Activate the anonymous UMAC user on a protected project.",
                new[] { Arg("path", "Open UMAC-enabled project key from TiaProject(list).") },
                args => "Enable the anonymous UMAC user.\r\n\r\n"
                    + "Prerequisite: a UMAC-protected project (default for new V21 projects; other projects get it with " + RefTool("TiaUmacUser", "projectProtect") + ").\r\n\r\n"
                    + "Call " + RefTool("TiaUmacUser", "anonymousActivate") + " with path: "
                    + GetArg(args, "path") + ".\r\n\r\n"
                    + "Status: " + RefTool("TiaUmacUser", "anonymousGet") + ".\r\n"
                    + "Disable: " + RefTool("TiaUmacUser", "anonymousDeactivate") + ".\r\n\r\n"
                    + RefResource(McpServerInstructions.UmacResourceUri));
        }
    }
}
