// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: PLC export/import and compile workflow prompts.</summary>
    public static partial class McpPromptRegistry
    {
        private static McpPromptDefinition BuildExportPlcBlockPrompt()
        {
            return Prompt(
                "ExportPlcBlock",
                "Export a compiled PLC block as SimaticML XML.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name."),
                    Arg("name", "Block name from TiaPlcSoftware(list, block)."),
                    Arg("targetPath", "Target .xml file or directory.")
                },
                args => "Export a PLC block to SimaticML XML.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaPlcSoftware", "list", "block") + " — confirm isConsistent: true.") + "\r\n"
                    + Step(2, RefTool("TiaProject", "compile") + " if isConsistent is false.") + "\r\n"
                    + Step(3, RefTool("TiaPlcSoftware", "export", "block") + " with objectKind: block, name: "
                        + GetArg(args, "name") + ", targetPath: " + GetArg(args, "targetPath")
                        + ", path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device")) + "\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcSoftwareResourceUri));
        }

        private static McpPromptDefinition BuildImportPlcBlockPrompt()
        {
            return Prompt(
                "ImportPlcBlock",
                "Import a PLC block from SimaticML XML (destructive override).",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name."),
                    Arg("sourcePath", "Path to SimaticML XML from a prior export."),
                    Arg("groupPath", "Optional group path below root (slash-separated).", required: false)
                },
                args => "Import a PLC block from SimaticML XML.\r\n\r\n"
                    + "Destructive: importMode Override replaces the existing block.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, "Use XML exported from " + RefTool("TiaPlcSoftware", "export", "block")
                        + " in the same TIA version.") + "\r\n"
                    + Step(2, RefTool("TiaPlcSoftware", "import", "block") + " — objectKind: block, sourcePath: "
                        + GetArg(args, "sourcePath") + ", importMode: Override"
                        + (string.IsNullOrWhiteSpace(GetArg(args, "groupPath"))
                            ? "."
                            : ", groupPath: " + GetArg(args, "groupPath"))) + "\r\n"
                    + Step(3, RefTool("TiaProject", "compile") + " — import success does not mean compile success.") + "\r\n"
                    + Step(4, RefTool("TiaPlcSoftware", "export", "block") + " — re-export and verify NetworkSource.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcSoftwareResourceUri));
        }

        private static McpPromptDefinition BuildExportPlcTagTablePrompt()
        {
            return Prompt(
                "ExportPlcTagTable",
                "Export a PLC tag table as SimaticML XML template.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name."),
                    Arg("name", "Tag table name from TiaPlcSoftware(list, tagTable)."),
                    Arg("targetPath", "Target .xml file or directory.")
                },
                args => "Export a PLC tag table to SimaticML XML.\r\n\r\n"
                    + "Call " + RefTool("TiaPlcSoftware", "export", "tagTable") + " with objectKind: tagTable, name: "
                    + GetArg(args, "name") + ", targetPath: " + GetArg(args, "targetPath")
                    + ", path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + "Edit XML: set LogicalAddress on every tag before import.\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcSoftwareResourceUri));
        }

        private static McpPromptDefinition BuildImportPlcTagTablePrompt()
        {
            return Prompt(
                "ImportPlcTagTable",
                "Import a PLC tag table from SimaticML XML (destructive override).",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name."),
                    Arg("sourcePath", "Path to SimaticML XML with all tags included.")
                },
                args => "Import a PLC tag table from SimaticML XML.\r\n\r\n"
                    + "Destructive: importMode Override replaces the entire tag table.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaPlcSoftware", "import", "tagTable") + " — objectKind: tagTable, sourcePath: "
                        + GetArg(args, "sourcePath") + ", importMode: Override.") + "\r\n"
                    + Step(2, RefTool("TiaProject", "compile") + ".") + "\r\n"
                    + Step(3, RefTool("TiaPlcSoftware", "export", "tagTable") + " — verify LogicalAddress on disk.") + "\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcSoftwareResourceUri));
        }

        private static McpPromptDefinition BuildRetrofitPlcProgramPrompt()
        {
            return Prompt(
                "RetrofitPlcProgram",
                "Typical extension workflow: tags, new FC, call from Main OB.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name.")
                },
                args => "Retrofit PLC program (typical extension workflow).\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaPlcSoftware", "export", "tagTable") + " — add tags + LogicalAddress → import Override.") + "\r\n"
                    + Step(2, RefTool("TiaPlcSoftware", "export", "block") + " — new FC logic → import.") + "\r\n"
                    + Step(3, RefTool("TiaPlcSoftware", "export", "block") + " Main — add FC call from export template → import Override.") + "\r\n"
                    + Step(4, RefTool("TiaProject", "compile") + " — evaluate PLC device only.") + "\r\n"
                    + Step(5, RefTool("TiaPlcSoftware", "export", "block") + " Main — verify CallInfo in NetworkSource.") + "\r\n"
                    + Step(6, RefTool("TiaProject", "save") + " — path: " + GetArg(args, "path") + ".") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".\r\n\r\n"
                    + RefResource(McpServerInstructions.PlcSoftwareResourceUri));
        }

        private static McpPromptDefinition BuildCompileProjectPrompt()
        {
            return Prompt(
                "CompileProject",
                "Compile the open project before block export.",
                new[] { Arg("path", "Open project key from TiaProject(list).") },
                args => "Compile the TIA project.\r\n\r\n"
                    + "Call " + RefTool("TiaProject", "compile") + " with path: " + GetArg(args, "path") + ".\r\n\r\n"
                    + "Required when TiaPlcSoftware(list, block) shows isConsistent: false.");
        }

        private static McpPromptDefinition BuildExportAllConsistentBlocksPrompt()
        {
            return Prompt(
                "ExportAllConsistentBlocks",
                "Export every consistent PLC block to a directory.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list); omit when one project is open."),
                    Arg("device", "PLC station name; omit when the project has one PLC."),
                    Arg("targetPath", "Export directory; omit for the default under %TEMP%\\TiaMcpXE\\exports.")
                },
                args => "Export all consistent PLC blocks.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaPlcSoftware", "compile", "block") + " without name if any block is inconsistent.") + "\r\n"
                    + Step(2, "One bulk " + RefTool("TiaPlcSoftware", "export", "block")
                        + " without name (all blocks), targetPath: " + GetArg(args, "targetPath") + ".") + "\r\n"
                    + Step(3, "Check items[].status; skipped items carry a reason. If jobId is returned, use TiaJob(result).") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".");
        }

        private static McpPromptDefinition BuildExportDefaultTagTablePrompt()
        {
            return Prompt(
                "ExportDefaultTagTable",
                "Export the default PLC tag table as SimaticML XML.",
                new[]
                {
                    Arg("path", "Open project key from TiaProject(list)."),
                    Arg("device", "PLC station name."),
                    Arg("targetPath", "Target .xml file or directory.")
                },
                args => "Export the default PLC tag table.\r\n\r\n"
                    + "Steps:\r\n"
                    + Step(1, RefTool("TiaPlcSoftware", "list", "tagTable") + " — find isDefault: true.") + "\r\n"
                    + Step(2, RefTool("TiaPlcSoftware", "export", "tagTable") + " — name from list, targetPath: "
                        + GetArg(args, "targetPath") + ".") + "\r\n\r\n"
                    + "path: " + GetArg(args, "path") + ", device: " + GetArg(args, "device") + ".");
        }
    }
}
