// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: global library prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildOpenGlobalLibraryPrompt()
        {
            return Prompt(
                "OpenGlobalLibrary",
                "Open a global .al* library file.",
                new[] { Arg("library", "Full path to the .al* global library file.") },
                args => "Open a global TIA library.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaLibrary", "open") + " — library: " + GetArg(args, "library")) + "\r\n"
                    + Step(2, RefTool("TiaLibrary", "list") + " — note library key for content operations.") + "\r\n"
                    + Step(3, RefTool("TiaLibraryContent", "typesList") + " — browse library types.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.LibraryResourceUri));
        }

        private static McpPromptDefinition BuildInstantiateDeviceFolderMasterCopyPrompt()
        {
            return Prompt(
                "InstantiateDeviceFolderMasterCopy",
                "Instantiate a folder master copy (e.g. '8x ...') as a device user group with all contained devices.",
                new[]
                {
                    Arg("path", "Open project key: full path, project name, or list index."),
                    Arg("masterCopyName", "Folder master copy name in the project library, e.g. 8x Drive PN."),
                    Arg("count", "Optional total number of devices required; surplus devices are deleted afterwards.", required: false)
                },
                args =>
                {
                    var count = GetArg(args, "count");
                    var countHint = string.IsNullOrWhiteSpace(count)
                        ? "the required device count"
                        : count + " devices in total";
                    return "Instantiate the folder master copy '" + GetArg(args, "masterCopyName")
                        + "' into project " + GetArg(args, "path")
                        + " as a device user group. The master copy creates its folder and all contained devices in one call.\r\n\r\n"
                        + "Steps:\r\n"
                        + Step(1, RefTool("TiaProjectLibrary", "masterCopiesList") + " — confirm the master copy exists; "
                            + "items[].contents shows a DeviceUserFolder for folder master copies. If it is missing, copy it "
                            + "from an open global library via " + RefTool("TiaLibraryContent", "masterCopyInstantiate") + ".") + "\r\n"
                        + Step(2, RefTool("TiaProjectLibrary", "masterCopyInstantiate") + " — path: " + GetArg(args, "path")
                            + ", masterCopyName: " + GetArg(args, "masterCopyName")
                            + ", targetKind: DeviceUserGroup. Repeat until " + countHint + " is reached; "
                            + "the response reports deviceCount and devices[].") + "\r\n"
                        + Step(3, RefTool("TiaDevice", "list") + " — verify folder names and device count.") + "\r\n"
                        + Step(4, RefTool("TiaDevice", "delete") + " — remove surplus devices from the last folder.") + "\r\n\r\n"
                        + "Rules:\r\n"
                        + "- Do NOT substitute single-device master copies (e.g. '1x ...') for a folder master copy.\r\n"
                        + "- Do NOT pre-create an empty folder via " + RefTool("TiaDevice", "groupCreate") + ".\r\n"
                        + "- Do NOT use targetKind Device on folder master copies.\r\n\r\n"
                        + RefResource(McpServerInstructions.LibraryResourceUri);
                });
        }
    }
}
