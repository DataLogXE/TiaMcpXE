// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: PLC Master Secret (confidential CPU configuration) prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildDisableCpuConfidentialPlcConfigurationPrompt()
        {
            return Prompt(
                "DisableCpuConfidentialPlcConfiguration",
                "Disable Protect confidential PLC configuration data on a CPU station.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "CPU station name from TiaDevice(list).")
                },
                args => "Disable Protect confidential PLC configuration data on the CPU.\r\n\r\n"
                    + "This is the Master Secret / confidential PLC configuration checkbox, not UMAC or F-CPU safety.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaProjectSecurity", "plcMasterSecretGet") + " — path: "
                        + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".") + "\r\n"
                    + Step(2, "If masterSecretConfiguration is not None, call "
                        + RefTool("TiaProjectSecurity", "plcMasterSecretUnprotect")
                        + " — omit password for WithoutPassword; pass password for WithPassword or "
                        + "WithPasswordAllDataProtection.") + "\r\n"
                    + Step(3, RefTool("TiaProject", "save") + " — path: " + GetArg(args, "path") + ".") + "\r\n"
                    + Step(4, RefTool("TiaProjectSecurity", "plcMasterSecretGet") + " — verify None and "
                        + "protectConfidentialPlcConfigurationEnabled false.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcMasterSecretResourceUri));
        }

        private static McpPromptDefinition BuildReadPlcMasterSecretGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadPlcMasterSecretGuide",
                "Load CPU confidential PLC configuration (Master Secret) workflow.",
                McpServerInstructions.PlcMasterSecretResourceUri,
                "Use TiaProjectSecurity(plcMasterSecretGet) before plcMasterSecretUnprotect; save with TiaProject(save).");
        }
    }
}
