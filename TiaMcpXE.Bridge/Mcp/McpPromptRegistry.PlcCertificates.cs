// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: PLC certificate and Web server certificate prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildEnsureWebserverCertificatePrompt()
        {
            return Prompt(
                "EnsureWebserverCertificate",
                "Create and assign a Web server certificate when compile fails for missing certificate.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "CPU station name from TiaDevice(list)."),
                    Arg("deviceItemPath", "Optional CPU DeviceItem path when the station has multiple CPUs.", required: false),
                    Arg(
                        "subjectAlternativeNamesJson",
                        "Optional SAN JSON array when creating, e.g. [{\"type\":\"IP\",\"value\":\"192.0.2.10\"}].",
                        required: false)
                },
                args => "Ensure a Web server certificate is assigned to the CPU so hardware compile succeeds.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaProjectSecurity", "webserverCertificateGet") + " — path: "
                        + GetArg(args, "path") + ", device: " + GetArg(args, "device")
                        + FormatOptionalArg(args, "deviceItemPath", ", deviceItemPath: ") + ".") + "\r\n"
                    + Step(2, "If assigned is false, call "
                        + RefTool("TiaProjectSecurity", "webserverCertificateEnsure")
                        + FormatOptionalArg(args, "subjectAlternativeNamesJson", " — subjectAlternativeNamesJson: ")
                        + ".") + "\r\n"
                    + Step(3, RefTool("TiaProject", "save") + " — path: " + GetArg(args, "path") + ".") + "\r\n"
                    + Step(4, RefTool("TiaProject", "compile") + " — path: " + GetArg(args, "path") + ".") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcCertificatesResourceUri));
        }

        private static McpPromptDefinition BuildReadPlcCertificatesGuidePrompt()
        {
            return MetaResourcePrompt(
                "ReadPlcCertificatesGuide",
                "Load PLC certificate and Web server certificate workflow.",
                McpServerInstructions.PlcCertificatesResourceUri,
                "Use TiaProjectSecurity(webserverCertificateEnsure) for compile fixes; save with TiaProject(save).");
        }

        private static string FormatOptionalArg(IDictionary<string, string> args, string key, string prefix)
        {
            var value = GetArg(args, key);
            if (string.IsNullOrEmpty(value) || value.StartsWith("<", System.StringComparison.Ordinal))
            {
                return string.Empty;
            }

            return prefix + value;
        }
    }
}
