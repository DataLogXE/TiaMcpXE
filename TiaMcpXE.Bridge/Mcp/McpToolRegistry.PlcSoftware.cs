// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaPlcSoftware (blocks, tag tables, PLC data types; objectKind x operation).</summary>
    public static partial class McpToolRegistry
    {
        private sealed class PlcKind
        {
            public string Kind;            // objectKind value, e.g. "block"
            public string BridgeSegment;   // bridge method segment, e.g. "block"
            public string Label;           // prose label, e.g. "PLC block (OB/FB/FC/DB)"
            public string FolderLabel;     // prose label for user folders
            public string RootGroup;       // PlcSoftware root group property
            public string OpennessType;    // Openness type for export/import/delete prose
            public string ListReturns;     // list operation return fields
        }

        private static McpToolDefinition BuildTiaPlcSoftwareTool()
        {
            var kinds = new[]
            {
                new PlcKind
                {
                    Kind = "block",
                    BridgeSegment = "block",
                    Label = "PLC block (OB/FB/FC/DB)",
                    FolderLabel = "block folder",
                    RootGroup = "BlockGroup",
                    OpennessType = "PlcBlock",
                    ListReturns = "name, groupPath, blockType, number, programmingLanguage, isConsistent, isKnowHowProtected "
                        + "- check isConsistent before export (know-how protected blocks export only their interface)"
                },
                new PlcKind
                {
                    Kind = "tagTable",
                    BridgeSegment = "tag_table",
                    Label = "PLC tag table",
                    FolderLabel = "tag table folder",
                    RootGroup = "TagTableGroup",
                    OpennessType = "PlcTagTable",
                    ListReturns = "name, groupPath, isDefault, tagCount, userConstantCount"
                },
                new PlcKind
                {
                    Kind = "type",
                    BridgeSegment = "type",
                    Label = "PLC data type (UDT)",
                    FolderLabel = "PLC type folder",
                    RootGroup = "TypeGroup",
                    OpennessType = "PlcType",
                    ListReturns = "name, groupPath, isConsistent, isKnowHowProtected - check isConsistent before export"
                }
            };

            var operations = new List<McpToolOperation>();
            foreach (var kind in kinds)
            {
                operations.AddRange(BuildPlcKindOperations(kind));
            }

            operations.AddRange(BuildPlcEditOperations());
            operations.AddRange(BuildPlcFeatureOperations());
            operations = operations.Select(WithExpectedContentHash).Select(WithUnit).ToList();

            return new McpToolDefinition(
                "TiaPlcSoftware",
                "PLC software content of a device's PlcSoftware: blocks (OB/FB/FC/DB), tag tables with tags and constants, PLC "
                + "data types (UDTs), watch and force tables, and technology objects; objectKind block also carries program services "
                + "(alarm texts and text lists as XLSX, ProDiag supervisions, OPC UA server interfaces, DB snapshots, loadable files, "
                + "software units). Select the family with objectKind; each "
                + "family supports listing, SimaticML XML export/import, deletion, and user folder management. Only consistent "
                + "(compiled) objects can be exported; know-how protected objects export only their public interface. Guide: "
                + McpServerInstructions.PlcSoftwareResourceUri + ".",
                requiresAttachedSession: true,
                operations: operations.ToArray());
        }

        /// <summary>Writes that take expectedContentHash (checked in the same TIA call before the write).</summary>
        private static readonly HashSet<string> ContentHashGuardedOperations = new HashSet<string>(StringComparer.Ordinal)
        {
            "import", "sourceImport", "delete", "create", "setText", "textEdit", "attributeSet", "documentWrite", "documentImport",
            "networkWrite", "protection", "memberSet", "tagCreate", "tagSet", "tagDelete", "constantCreate", "constantSet",
            "constantDelete", "entryAdd", "entryDelete"
        };

        private static readonly HashSet<string> ContentHashKinds = new HashSet<string>(StringComparer.Ordinal)
        {
            "block", "type", "tagTable", "watchTable"
        };

        internal const string ExpectedContentHashDescription =
            "Optional contentHash from get/attributeGet; refused with CONTENT_CHANGED if changed. Other objects: JSON "
            + "{name: hash}; \"absent\" = must not exist.";

        /// <summary>Adds <c>unit</c> to every operation that also works on the content of a software unit.</summary>
        private static McpToolOperation WithUnit(McpToolOperation op)
        {
            if (!TiaOpennessPlcSoftwareOperations.SupportsUnitScope(op.BridgeMethod))
            {
                return op;
            }

            return new McpToolOperation(
                op.Operation, op.ObjectKind, op.BridgeMethod, op.Summary, op.Description, op.Required,
                op.Parameters.Concat(new[] { Param("unit", PUnit) }).ToArray(), op.Destructive, op.ReadOnlyOverride);
        }

        private static McpToolOperation WithExpectedContentHash(McpToolOperation op)
        {
            if (!ContentHashGuardedOperations.Contains(op.Operation) || !ContentHashKinds.Contains(op.ObjectKind ?? string.Empty)
                || op.ReadOnly)
            {
                return op;
            }

            return new McpToolOperation(
                op.Operation,
                op.ObjectKind,
                op.BridgeMethod,
                op.Summary,
                op.Description,
                op.Required,
                op.Parameters.Concat(new[] { Param("expectedContentHash", ExpectedContentHashDescription) }).ToArray(),
                op.Destructive,
                op.ReadOnlyOverride);
        }

        private static IEnumerable<McpToolOperation> BuildPlcKindOperations(PlcKind kind)
        {
            var prefix = "tia.project.plc." + kind.BridgeSegment + ".";

            yield return KindOp(
                "list",
                kind.Kind,
                prefix + "list",
                "enumerate objects",
                PlcListDescription(kind),
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("groupPath", PGroupPath),
                    Param("nameFilter", PNameFilter)
                }.Concat(string.Equals(kind.Kind, "block", StringComparison.Ordinal)
                    ? new[] { Param("includeSystemBlocks", "Optional; true also lists the system blocks (e.g. PID_Compact) as systemBlocks[].") }
                    : string.Equals(kind.Kind, "type", StringComparison.Ordinal)
                        ? new[] { Param("includeSystemTypes", "Optional; true also lists the system data types TIA generated (e.g. for technology objects) as systemTypes[].") }
                        : new McpToolParameter[0]).ToArray());

            yield return KindOp(
                "export",
                kind.Kind,
                prefix + "export",
                "export SimaticML XML files",
                PlcExportDescription(kind),
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Single object name (searched recursively below groupPath); omit for a bulk export."),
                    Param("names", PNames),
                    Param("groupPath", PGroupPath),
                    Param("nameFilter", PNameFilter),
                    Param("recursive", PRecursive),
                    Param("targetPath", PPlcExportTargetPath),
                    Param("overwrite", "Optional; default true replaces existing .xml files, false skips them."),
                    Param("exportMode", PExportMode),
                    Param("summaryOnly", PSummaryOnly)
                },
                readOnly: true);

            var isBlock = string.Equals(kind.Kind, "block", StringComparison.Ordinal);
            var getParameters = new List<McpToolParameter>
            {
                Param("path", PProject),
                Param("device", PPlcDevice),
                Param("name", "Single object name (searched recursively below groupPath); omit to read several objects."),
                Param("names", PNames),
                Param("groupPath", PGroupPath + " Without name: read every object below it."),
                Param("nameFilter", PNameFilter),
                Param("recursive", PRecursive),
                Param("detail", "Optional: summary (header, block and network titles and comments, counts), interface (+ members), or full (default; + network code)."),
                Param("culture", PCulture)
            };
            if (isBlock)
            {
                getParameters.Add(Param("includeInstanceDbs", "Optional true to also read instance DBs when reading several blocks without names; default false."));
                getParameters.Add(Param("network", "Optional 1-based network number to return only that network."));
            }

            getParameters.Add(Param("refresh", "Optional true to bypass the cache and export again."));
            yield return KindOp(
                "get",
                kind.Kind,
                prefix + "get",
                "read objects as JSON",
                PlcGetDescription(kind),
                Req(),
                getParameters.ToArray());

            yield return KindOp(
                "editorOpen",
                kind.Kind,
                prefix + "editor.open",
                "open in TIA editor",
                "Open one " + kind.Label + " in its editor of the TIA Portal user interface (" + kind.OpennessType
                + ".ShowInEditor); needs an instance with user interface. Returns: opened, name, groupPath.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Object name (searched recursively below groupPath)."),
                    Param("groupPath", PGroupPath)
                },
                readOnly: true);

            if (isBlock)
            {
                yield return KindOp(
                    "codeSearch",
                    kind.Kind,
                    prefix + "code.search",
                    "find operand uses in code",
                    "Cross reference over the network code of many OBs, FBs and FCs: where a variable, constant, or block is read, "
                    + "written, or called (LAD/FBD, SCL and STL; GRAPH networks are not indexed). operand matches the operand and "
                    + "its members or elements (quotes and case ignored, e.g. \"Data_DB\".cfg matches \"Data_DB\".cfg.limit and "
                    + "\"Data_DB\".cfg[#i]) plus accesses to an enclosing structure (via enclosing, e.g. a MOVE of \"Data_DB\" "
                    + "itself); pattern is a regular expression on the operand text instead. Access per hit: read, write, "
                    + "readWrite (InOut, Inc), arg (actual parameter of a block call passed with :=, Input or InOut), call (called "
                    + "block or instance). Data blocks have no code and are not scanned. Uses the same cache as get; long runs "
                    + "return jobId (TiaJob). Returns: hitCount, accessCounts, writers, results[].hits[] (network, line, access, "
                    + "operand, code).",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("operand", "Operand in TIA notation, e.g. \"GB\".static.flag, #statTrig, or \"MAX_RECIPES\"; also matches its members and elements. Required unless pattern is set."),
                        Param("pattern", "Optional regular expression (.NET syntax) on the operand text, e.g. Recipe-DB\".data.parameter\\[0\\]; alternative or addition to operand."),
                        Param("ignoreCase", "Optional; default true (pattern only)."),
                        Param("access", "Optional filter: any (default), read (read, readWrite, arg), write (write, readWrite, arg), or call."),
                        Param("names", PNames),
                        Param("groupPath", PGroupPath),
                        Param("nameFilter", PNameFilter),
                        Param("recursive", PRecursive),
                        Param("maxHits", "Optional hit limit; default 500 (truncated true when reached).")
                    });

                yield return KindOp(
                    "callTree",
                    kind.Kind,
                    prefix + "call.tree",
                    "show OB call structure",
                    "Call structure of the PLC program from the network code: every OB with its secondaryType (e.g. "
                    + "ProgramCycle) and, recursively in program order, the FBs and FCs it calls with instance (instanceDb or "
                    + "multiInstance) and networks, plus the selected FBs and FCs that no read block calls (notCalled; complete "
                    + "only for the whole program). Callees outside names / groupPath are read too. Within one OB a block already "
                    + "expanded is marked repeated, a call cycle recursive; blocks that cannot be read carry notRead (e.g. "
                    + "KNOW_HOW_PROTECTED). Instructions such as TON are not listed. Uses the same cache as get; long runs return "
                    + "jobId (TiaJob). For call structure, memory per block and assignment list of the saved project in seconds, "
                    + "use TiaProjectFile(programInfo); for who uses a tag or member, "
                    + "TiaProjectFile(xref). Returns: obs[].calls[], notCalled[], skipped, cache.",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("names", PNames),
                        Param("groupPath", PGroupPath),
                        Param("nameFilter", PNameFilter),
                        Param("recursive", PRecursive)
                    },
                    readOnly: true);
            }

            var searchParameters = new List<McpToolParameter>
            {
                Param("path", PProject),
                Param("device", PPlcDevice),
                Param("pattern", "Regular expression searched in the texts (.NET syntax), e.g. Recipe."),
                Param("ignoreCase", "Optional; default true."),
                Param("culture", PCulture),
                Param("scopes", "Optional list (JSON array or comma separated) of: " + string.Join(", ", SimaticMlTextIndex.AllScopes)
                    + ". Default: all except startValue."),
                Param("names", PNames),
                Param("groupPath", PGroupPath),
                Param("nameFilter", PNameFilter),
                Param("recursive", PRecursive)
            };
            if (isBlock)
            {
                searchParameters.Add(Param("includeInstanceDbs", "Optional true to also search instance DBs (copies of FB texts); default false."));
            }

            searchParameters.Add(Param("maxHits", "Optional hit limit; default 500 (truncated true when reached)."));
            yield return KindOp(
                "textSearch",
                kind.Kind,
                prefix + "text.search",
                "search texts across objects",
                "Search titles, comments, interface comments, SCL code comments and string constants of many "
                + kind.Label + "s in one call (regular expression), e.g. to find wording to replace. Parses the "
                + "SimaticML export of each object (cached until it changes); inconsistent objects are listed in skipped, "
                + "know-how protected ones are searched in their public interface only (knowHowProtected). Long runs return jobId (TiaJob). "
                + "TiaProjectFile(search) searches the saved project in seconds, also in code, addresses and HMI screens, "
                + "and while TIA Portal is busy; use it to find, and this operation before textEdit. Returns: scanned, matchedObjects, hitCount, "
                + "results[].hits[] (scope, location, culture, text, match).",
                Req("pattern"),
                searchParameters.ToArray());

            if (isBlock)
            {
                yield return KindOp(
                    "compile",
                    kind.Kind,
                    prefix + "compile",
                    "compile PLC software scope",
                    "Compile only PLC software via Openness ICompilable: the whole PLC program (no name or groupPath), one block "
                    + "folder (groupPath), or one block (name; falls back to the whole program when the block offers no "
                    + "ICompilable, reported as fallbackFrom). Much faster than TiaProject(compile), which compiles every device; "
                    + "the hardware configuration of the CPU (users, IP addresses, protection) is checked only there. "
                    + "Long runs return jobId (TiaJob). Returns: scope, target, state, errorCount, warningCount, messages[] "
                    + "(path, state, description).",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("name", "Optional block name to compile only that block."),
                        Param("groupPath", PGroupPath + " Without name: compile that block folder.")
                    });
            }

            var isTagTable = string.Equals(kind.Kind, "tagTable", StringComparison.Ordinal);
            var setTextParameters = new List<McpToolParameter>
            {
                Param("path", PProject),
                Param("device", PPlcDevice),
                Param("name", "Object name; searched recursively below groupPath."),
                Param("groupPath", PGroupPath)
            };
            setTextParameters.Add(isTagTable
                ? Param("tagName", "Tag whose comment is set.")
                : Param("field", "title or comment."));
            setTextParameters.Add(Param("text", "New plain text (empty string clears it)."));
            setTextParameters.Add(Param("culture", "Optional project language, e.g. de-DE; default: project editing language."));
            setTextParameters.Add(Param("dryRun", "Optional true to only return old and new text."));
            yield return KindOp(
                "setText",
                kind.Kind,
                prefix + "text.set",
                isTagTable ? "set tag comment" : "set title or comment",
                (isTagTable
                    ? "Set the comment of one PLC tag via PlcTag.Comment (MultilingualText item of one language)"
                    : "Set the title or comment of one " + kind.Label + " via " + kind.OpennessType
                        + ".Title / .Comment (MultilingualText item of one language)")
                + " without export or import, so the object keeps its compile state. Network and interface comments: "
                + "use textReplace. Returns: oldText, newText, changed, culture, isConsistentBefore, isConsistentAfter.",
                isTagTable ? Req("name", "tagName", "text") : Req("name", "field", "text"),
                setTextParameters.ToArray());

            if (isBlock || isTagTable)
            {
                var editParameters = new List<McpToolParameter>
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("edits", "JSON array of {object, location, culture, before, after}: object, location and culture from "
                        + "textSearch hits, before = the exact current text (for hits with textShortened read it with get), after = "
                        + "the complete new text formulated in context."),
                    Param("dryRun", "Optional; default true only checks the edits. Set false after approval to apply.")
                };
                if (isBlock)
                {
                    editParameters.Add(Param("compileAfter", "Optional; default true compiles the PLC program after imports."));
                }

                yield return KindOp(
                    "textEdit",
                    kind.Kind,
                    prefix + "text.edit",
                    "apply reviewed text edits",
                    "Apply explicit text edits to many " + kind.Label + "s. There is no pattern replacement: formulate every "
                    + "new text in context (grammar, plural, compounds) from textSearch hits and get, then pass before and "
                    + "after per location. A location whose current text differs from before is reported as mismatch and not "
                    + "changed. Dry run by default."
                    + (isBlock
                        ? " Block title/comment go through the API; network and interface texts through a SimaticML round trip "
                            + "(backup export, import Override into the same folder, compile). Skips know-how protected, "
                            + "inconsistent, instance DB, F- and library-typed blocks."
                        : " Tag comments are written through PlcTag.Comment.")
                    + " Returns: planned, applied, mismatch, notFound, objects[].edits[].status, backupDirectory.",
                    Req("edits"),
                    editParameters.ToArray(),
                    destructive: true);
            }

            yield return KindOp(
                "import",
                kind.Kind,
                prefix + "import",
                "import SimaticML XML",
                PlcImportDescription(kind),
                Req("sourcePath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("groupPath", PGroupPath),
                    Param("sourcePath", PImportSourcePath),
                    Param("importMode", PImportMode)
                },
                destructive: true);

            if (isBlock)
            {
                yield return KindOp(
                    "sourceImport",
                    kind.Kind,
                    prefix + "source.import",
                    "generate blocks from sources",
                    "Import external source files (.scl, .db, .udt, .awl) via PlcExternalSourceComposition.CreateFromFile and "
                    + "generate the blocks with PlcExternalSource.GenerateBlocksFromSource; existing blocks of the same name are "
                    + "replaced. Pass sourcePath (one file or a directory) or the source texts inline (sources, or sourceText "
                    + "with fileName), which are written to a temporary folder and deleted afterwards; sources that depend on "
                    + "each other are generated in passes, so order does not matter. The external sources are deleted from the "
                    + "project afterwards unless keepSources. Generated blocks are not compiled: run TiaPlcSoftware(compile) next. "
                    + "Returns: generatedCount, errorCount, items[].status, items[].blocks, items[].message.",
                    new string[0],
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("sourcePath", "Source file (.scl, .db, .udt, .awl) or a directory with such files (not recursive); "
                            + "not together with sources or sourceText."),
                        Param("sources", "Inline sources as JSON array of {name, text}, e.g. "
                            + "[{\"name\":\"PumpControl.scl\",\"text\":\"FUNCTION_BLOCK ...\"}]; name is a plain file name with "
                            + ".scl, .db, .udt or .awl."),
                        Param("sourceText", "One inline source text; needs fileName."),
                        Param("fileName", "File name of sourceText, e.g. PumpControl.scl (.scl, .db, .udt or .awl)."),
                        Param("groupPath", PGroupPath + " Target block folder for the generated blocks; .udt sources go to the type folder of the same path when it exists."),
                        Param("keepSources", "Optional true keeps the imported files under External source files; default false.")
                    },
                    destructive: true);

                yield return KindOp(
                    "sourceExport",
                    kind.Kind,
                    prefix + "source.export",
                    "generate source files",
                    "Generate one external source file per block via PlcExternalSourceSystemGroup.GenerateSource(blocks, "
                    + "FileInfo, GenerateOptions): .db for data blocks, .awl for STL, .scl otherwise. Openness rejects LAD/FBD "
                    + "blocks and know-how protected blocks (reported per item). Select with name, names, or everything below "
                    + "groupPath matching nameFilter. Returns: targetDirectory, exportedCount, errorCount, items[].path.",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("name", "Optional single block name."),
                        Param("names", PNames),
                        Param("groupPath", PGroupPath),
                        Param("nameFilter", PNameFilter),
                        Param("recursive", PRecursive),
                        Param("targetPath", "Optional target directory (created when missing); default %TEMP%\\TiaMcpXE\\exports\\tia<TIA process id>\\<project>\\<device>\\sources."),
                        Param("withDependencies", "Optional true uses GenerateOptions.WithDependencies (also writes used UDTs and called blocks into the file); default false."),
                        Param("overwrite", "Optional; default true replaces existing files, false skips them.")
                    },
                    readOnly: true);
            }

            yield return KindOp(
                "delete",
                kind.Kind,
                prefix + "delete",
                "delete object",
                "Delete one " + kind.Label + " via Openness " + kind.OpennessType + ".Delete(). Find objects via the list operation. "
                + "Know-how-protected, default, or system objects may fail at runtime.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Object name; searched recursively below groupPath."),
                    Param("groupPath", PGroupPath)
                },
                destructive: true);

            yield return KindOp(
                "groupList",
                kind.Kind,
                prefix + "group.list",
                "enumerate folders",
                "List user " + kind.FolderLabel + "s under PlcSoftware." + kind.RootGroup + " recursively (includes empty folders). "
                + "Returns groupPath, name, itemCount, childGroupCount. Use before folder create/delete/rename.",
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("groupPath", PGroupPath + " Optional subtree root."),
                    Param("nameFilter", PNameFilter)
                });

            yield return KindOp(
                "groupCreate",
                kind.Kind,
                prefix + "group.create",
                "create folder",
                "Create a user " + kind.FolderLabel + " under PlcSoftware." + kind.RootGroup + " via Groups.Create.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "New user folder name."),
                    Param("parentGroupPath", "Optional parent folder under the root group; default root.")
                });

            yield return KindOp(
                "groupDelete",
                kind.Kind,
                prefix + "group.delete",
                "delete folder",
                "Delete a user " + kind.FolderLabel + " under PlcSoftware." + kind.RootGroup + ". Non-empty folders may be rejected "
                + "by Openness; the root " + kind.RootGroup + " cannot be deleted.",
                Req("groupPath"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("groupPath", "User folder path below the root group, slash-separated (e.g. MyFolder/Sub).")
                },
                destructive: true);

            yield return KindOp(
                "groupRename",
                kind.Kind,
                prefix + "group.rename",
                "rename folder",
                "Rename a user " + kind.FolderLabel + " under PlcSoftware." + kind.RootGroup + ". The root " + kind.RootGroup
                + " cannot be renamed.",
                Req("groupPath", "newName"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("groupPath", "User folder path below the root group, slash-separated."),
                    Param("newName", "New folder name.")
                });
        }

        private static string PlcListDescription(PlcKind kind)
        {
            var baseText = "List " + kind.Label + "s of a device's PlcSoftware, recursively including subgroups. Returns "
                + kind.ListReturns + ".";
            if (string.Equals(kind.Kind, "tagTable", StringComparison.Ordinal))
            {
                return baseText + " Does not return tag addresses; use export to verify LogicalAddress.";
            }

            if (string.Equals(kind.Kind, "block", StringComparison.Ordinal))
            {
                return baseText + " System blocks (Program blocks > System blocks, PlcBlockSystemGroup.SystemBlockGroups) "
                    + "only with includeSystemBlocks, as systemBlocks[].";
            }

            return baseText + " documents[] lists the named value types (from V20), which are documents without a PLC data type.";
        }

        private static string PlcExportDescription(PlcKind kind)
        {
            var baseText = "Export " + kind.Label + "s as SimaticML XML via " + kind.OpennessType
                + ".Export(FileInfo, ExportOptions): one object with name, or many in one call (names, or everything below "
                + "groupPath matching nameFilter). Inconsistent objects are skipped with a reason; compile first via "
                + "TiaProject(compile). Know-how protected objects are exported with their public interface only "
                + "(knowHowProtected). An unknown exportMode is rejected. With the default exportMode the exported files are also parsed into "
                + "the cache of get" + (string.Equals(kind.Kind, "block", StringComparison.Ordinal) ? ", textSearch and codeSearch" : " and textSearch")
                + ", so read them with those operations instead of parsing XML. Returns single: exported, path, cached; bulk: "
                + "targetDirectory, exportedCount, cachedCount, items[].status.";
            if (string.Equals(kind.Kind, "block", StringComparison.Ordinal))
            {
                return baseText + " Use the exported file as the only reliable SCL/LAD XML template; after adding one FC/FB "
                    + "call in TIA, export Main as the call XML template (see "
                    + McpServerInstructions.PlcSoftwareResourceUri + ").";
            }

            if (string.Equals(kind.Kind, "tagTable", StringComparison.Ordinal))
            {
                return baseText + " Use export as the tag table XML template before adding tags and LogicalAddress values.";
            }

            return baseText;
        }

        private static string PlcGetDescription(PlcKind kind)
        {
            var isBlock = string.Equals(kind.Kind, "block", StringComparison.Ordinal);
            var content = isBlock
                ? "header, title and comment, interface members with comments and start values, and per network title, "
                    + "comment, SCL/STL source or LAD/FBD statements (operand form, e.g. S #x IF P_TRIG(#cmd); jump labels as "
                    + "LABEL x, jumps as JMP x IF #c, returns as RETURN IF #c; empty ones flagged empty, statements behind "
                    + "a constant FALSE condition listed in warnings)"
                : string.Equals(kind.Kind, "tagTable", StringComparison.Ordinal)
                    ? "tags with data type, logical address and comment, and user constants"
                    : "title, comment and members with data types, start values and comments";
            return "Read " + kind.Label + "s as compact JSON without handling XML: " + content + ". One object with name, "
                + "or several in one call with names or everything below groupPath / matching nameFilter"
                + (isBlock ? " (instance DBs only with includeInstanceDbs)" : string.Empty) + "; prefer one bulk get over "
                + "repeated calls. Parsed from a temporary SimaticML export and cached until the object changes (export fills "
                + "the same cache). Requires isConsistent true (compile first); know-how protected: interfaceOnly. "
                + "Returns single: name, interface or tags, "
                + "networks[], source.cache; bulk: count, objects[], skipped.";
        }

        private static string PlcImportDescription(PlcKind kind)
        {
            var baseText = "Import " + kind.Label + "s from a SimaticML XML file via " + kind.OpennessType
                + "Composition.Import(FileInfo, ImportOptions). Returns: imported, count, items[].name.";
            if (string.Equals(kind.Kind, "tagTable", StringComparison.Ordinal))
            {
                return baseText + " Set LogicalAddress on every PlcTag (%M… / %MD…); use importMode Override to replace "
                    + "an existing table. Guide: " + McpServerInstructions.PlcSoftwareResourceUri + ".";
            }

            if (string.Equals(kind.Kind, "block", StringComparison.Ordinal))
            {
                return baseText + " For SCL, base XML on export from the same TIA version; import success does not "
                    + "guarantee compile success - run TiaProject(compile). For FC calls see "
                    + McpServerInstructions.PlcSoftwareResourceUri + "; re-export Main after import to verify CallInfo.";
            }

            return baseText + " Prefer XML from TiaPlcSoftware(export) in the same TIA version.";
        }
    }
}
