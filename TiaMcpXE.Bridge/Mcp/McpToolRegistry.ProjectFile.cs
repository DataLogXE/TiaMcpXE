// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaProjectFile (reads TIA project files without TIA Portal through the OfflineReader process and
    /// the NuGet package OpenPEData; answered by the host).
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string ProjectFilePrefix = TiaProjectFileOperations.MethodPrefix;

        private const string PProjectFilePath =
            "Project or library folder, its .apNN/.alNN file, multiuser session (.amcNN/.alsNN) or .zapNN/.zalNN archive. Optional when the TIA instance has one open project.";

        private const string PProjectFileSaveFirst =
            "Optional true saves the project first when an attached TIA instance has it open with unsaved changes. Default false: nothing is saved.";

        private const string PProjectFileTimeout =
            "Optional time limit in seconds, 1 to 600, default 60 (OFFLINE_READER_TIMEOUT).";

        private const string PProjectFileAllowUnknown =
            "Optional true reads a TIA version the reader is not tested with.";

        private const string PProjectFileDevice = "Optional device, PLC or HMI name as filter.";

        private const string PProjectFileBlock = "Optional block: name, JSON array of names or wildcard (*).";

        private const string PProjectFileTagTable = "Optional PLC tag table, like block.";

        private const string PProjectFileDataType = "Optional PLC data type, like block.";

        private const string PProjectFileScreen = "Optional HMI screen, like block.";

        private const string PProjectFileKinds = "Optional kinds, comma-separated (see help).";

        private const string PProjectFileMaxItems = "Optional max. entries per page (xref 500, search 200, list 200, get 20, simaticMl 10).";

        private const string PProjectFileCursor = "Optional nextCursor of the last result.";

        private const string PProjectFileObjectKind =
            "Object kind such as faceplate, block, screen, hmiTag or discreteAlarm (see kinds).";

        private const string PProjectFileFormat = "Optional json (default) or text: the report as plain text in .text.";

        private const string PProjectFileFields =
            "Optional fields to keep: top-level names, paths such as version.scripts, or a name that occurs deeper.";

        /// <summary>Kinds of objects that TiaProjectFile reads and Openness does not offer, for the tool description.</summary>
        private const string ProjectFileOnlyFromFile =
            "Only here: faceplate types with scripts, memory per block, library type kinds, styles.";

        private static McpToolParameter[] ProjectFileParameters(params McpToolParameter[] own)
        {
            var parameters = new McpToolParameter[own.Length + 4];
            parameters[0] = Param("path", PProjectFilePath);
            own.CopyTo(parameters, 1);
            parameters[own.Length + 1] = Param("saveFirst", PProjectFileSaveFirst);
            parameters[own.Length + 2] = Param("timeoutSeconds", PProjectFileTimeout);
            parameters[own.Length + 3] = Param("allowUnknownVersion", PProjectFileAllowUnknown);
            return parameters;
        }

        private static McpToolDefinition BuildTiaProjectFileTool()
        {
            return new McpToolDefinition(
                "TiaProjectFile",
                "First choice for reading TIA project and library files (V19-V21, folders, archives) without TIA Portal, also "
                + "while open there. All Openness object kinds by objectKind: kinds, list, get, search. " + ProjectFileOnlyFromFile
                + " Reads the saved state only and never changes the files; change through the Openness tools. Every result "
                + "has readState (savedUtc, xrefCurrent, complete) and unsavedChanges (null when not known).",
                requiresAttachedSession: false,
                operations: new[]
                {
                    ReadOnlyOp(
                        "probe",
                        ProjectFilePrefix + "probe",
                        "what a path is",
                        "Tells from the file names what a path is, without loading it: project or global library, TIA version, "
                        + "archive or folder, and whether the reader supports the version (e.g. before TiaProject(retrieve) or "
                        + "TiaProject(open)). It loads nothing, so readState is null: the save time comes from readState or any other "
                        + "operation. For a path that is no TIA project or library, probe.reason says why. "
                        + "Returns: recognized, kind, version, isArchive, probe.versionSupported, probe.reason.",
                        Req(),
                        Param("path", PProjectFilePath),
                        Param("timeoutSeconds", PProjectFileTimeout)),
                    ReadOnlyOp(
                        "readState",
                        ProjectFilePrefix + "read_state",
                        "saved state and unsaved changes",
                        "Which saved state the files hold: time of the last save (savedUtc, changes with each save in TIA Portal), "
                        + "whether XRef.db belongs to it (xrefCurrent) and whether a save was in progress (complete false). With "
                        + "unsavedChanges it tells whether the files are current. Returns: readState.savedUtc, readState.xrefCurrent, "
                        + "readState.complete, unsavedChanges.",
                        Req(),
                        ProjectFileParameters()),
                    ReadOnlyOp(
                        "structure",
                        ProjectFilePrefix + "structure",
                        "compact project overview",
                        "Overview of the file: devices with their PLCs (blocks with type, number and language, tag tables, data "
                        + "types) and HMIs (connections, tag tables, screens), libraries with types, languages, statistics and the "
                        + "objects the reader could not read (issues). Names and counts only (itemCount per screen); the modules of a "
                        + "station, interfaces and all other details come from content (device, block, screen ...). "
                        + "format text returns the same as an indented text tree (structure.text), which also lists the modules. "
                        + "Returns: structure.devices[], structure.libraries[], structure.issues[].",
                        Req(),
                        ProjectFileParameters(Param("format", PProjectFileFormat))),
                    ReadOnlyOp(
                        "kinds",
                        ProjectFilePrefix + "kinds",
                        "object kinds with counts",
                        "Every objectKind with its count, area, Openness equivalent ('none' e.g. for faceplate) and description. "
                        + "Returns: kinds.kinds[].objectKind, .count, .area, .openness, .description.",
                        Req(),
                        ProjectFileParameters(Param("device", PProjectFileDevice))),
                    ReadOnlyOp(
                        "list",
                        ProjectFilePrefix + "list",
                        "objects of one kind",
                        "Objects of one objectKind as summaries: name, owner (PLC, HMI, library), folder, plain fields (e.g. "
                        + "triggerTag of a discreteAlarm, typeKind of a libraryType) and list counts. "
                        + "Returns: list.count, list.items[], list.nextCursor.",
                        Req("objectKind"),
                        ProjectFileParameters(
                            Param("objectKind", PProjectFileObjectKind),
                            Param("name", "Optional name, list or wildcard."),
                            Param("device", PProjectFileDevice),
                            Param("fields", PProjectFileFields),
                            Param("maxItems", PProjectFileMaxItems),
                            Param("cursor", PProjectFileCursor))),
                    ReadOnlyOp(
                        "get",
                        ProjectFilePrefix + "get",
                        "objects of any kind in detail",
                        "Objects of one objectKind by name (name, JSON array, wildcard). detail summary, interface (no networks or "
                        + "image data) or full. Every script has codeResolved (as the TIA editor shows it); code, the raw text, only "
                        + "where it differs. objectKind faceplate: one faceplate type in one answer (interface, local tags, items, "
                        + "scripts[] of the items and of the faceplate itself (source faceplate: OnLoaded, property dynamizations "
                        + "with triggeredBy) with scriptCount, layers in use, dependsOn/usedBy, instances); includeKeys adds the "
                        + "internal parts and all layers. NOT_FOUND names the kind that has the name. fields with names that match "
                        + "nothing returns unknownFields and validFields. "
                        + "Returns: get.count, get.items[], get.missing[], get.nextCursor, get.unknownFields[].",
                        Req("objectKind", "name"),
                        ProjectFileParameters(
                            Param("objectKind", PProjectFileObjectKind),
                            Param("name", "Name, JSON array of names or wildcard."),
                            Param("device", PProjectFileDevice),
                            Param("detail", "Optional summary, interface or full (default)."),
                            Param("fields", PProjectFileFields),
                            Param("include", "Optional (faceplate): instanceInterface."),
                            Param("includeKeys", "Optional true (faceplate): internal parts and all layers."),
                            Param("version", "Optional (faceplate): version or all."),
                            Param("maxInstances", "Optional (faceplate): default 50."),
                            Param("maxItems", PProjectFileMaxItems),
                            Param("cursor", PProjectFileCursor))),
                    ReadOnlyOp(
                        "render",
                        ProjectFilePrefix + "render",
                        "screen or faceplate as SVG image",
                        "Draws screens (WinCC Unified and Classic) or Unified faceplate types as SVG images from the saved project, "
                        + "with design-time values: one file per object in targetPath (default a new folder under "
                        + "%TEMP%\\TiaMcpXE\\render; a file of the same name is replaced). objectKind screen (device when "
                        + "several HMIs have the screen) or faceplate (version, else the default version). name: name, JSON "
                        + "array or wildcard, at most 50. Items that cannot be drawn become a frame and are named in "
                        + "notRendered[]; an object that fails is in failed[], the others are still drawn. inline true also "
                        + "returns the SVG text. elements true adds the item tree as placed: name, type, left, top, width, "
                        + "height, children; elementProperties true adds the effective properties of every item. "
                        + "Returns: render.targetPath, render.items[].file, .width, .height, .notRendered[], .elements[], "
                        + "render.failed[].",
                        Req("objectKind", "name"),
                        ProjectFileParameters(
                            Param("objectKind", "screen or faceplate."),
                            Param("name", "Name, JSON array of names or wildcard."),
                            Param("device", PProjectFileDevice),
                            Param("version", "Optional (faceplate): version."),
                            Param("scale", "Optional 0.1 to 8, default 1."),
                            Param("language", "Optional text language, e.g. en-US."),
                            Param("runtimeVisibility", "Optional true leaves out items with Visible false."),
                            Param("inScreenWindow", "Optional true draws a screen inside the screen window that shows it."),
                            Param("inline", "Optional true returns the SVG text as well."),
                            Param("elements", "Optional true adds the item tree with positions."),
                            Param("elementProperties", "Optional true (with elements): effective properties per item."),
                            Param("targetPath", "Optional folder outside the project for the SVG files."))),
                    ReadOnlyOp(
                        "content",
                        ProjectFilePrefix + "content",
                        "objects in detail, or everything",
                        "Detail as JSON. With block, tagTable, dataType or screen (one of them; a name, a JSON array "
                        + "such as [\"Main\",\"FB_Pump\"], or a wildcard such as FB_* or *): these objects as content.items[] "
                        + "(interface and networks of a block, tags, members, screen items with properties, dynamizations and "
                        + "events); names that do not exist are in content.missing[], NOT_FOUND only when nothing matches. "
                        + "detail limits the size: summary (header, network titles, member, tag and item names with "
                        + "counts), interface (a block without its networks), full (default). Screen "
                        + "scripts have codeResolved (as the TIA editor shows it). With device alone: hardware and all PLC or HMI content (HMI: MB, name a screen). Without selector: whole project "
                        + "(hardware, network, UMAC, alarms, libraries; several MB, delivered through fullResultPath). "
                        + "Returns: content.count, content.items[].device, content.items[].object, content.missing[].",
                        Req(),
                        ProjectFileParameters(
                            Param("device", PProjectFileDevice),
                            Param("block", PProjectFileBlock),
                            Param("tagTable", PProjectFileTagTable),
                            Param("dataType", PProjectFileDataType),
                            Param("screen", PProjectFileScreen),
                            Param("detail", "Optional summary, interface or full (default)."),
                            Param("includeKeys", "Optional true adds record keys (whole project only)."))),
                    ReadOnlyOp(
                        "search",
                        ProjectFilePrefix + "search",
                        "find text in the project",
                        "Finds a text in all object kinds (faceplates, alarms, text lists, library types included): names, comments, "
                        + "SCL/STL code by line, LAD/FBD operands, addresses, start values, texts, scripts. pattern is plain text; "
                        + "with regex true a .NET regex (case-insensitive). kinds limits the objectKinds; searchedKinds and "
                        + "notSearchedKinds (with reason) tell what was searched. Each hit has "
                        + "device, kind, object, the path inside the object (e.g. networks[2].scl, "
                        + "interface[Static].members[Speed].comment.en-US), line (counted within the code of that network, not "
                        + "in the file from sources) and text. hitCount "
                        + "counts all hits, hits[] holds at most maxItems (truncated true beyond). Read the object with "
                        + "content afterwards. "
                        + "Returns: search.hitCount, search.objectCount, search.hitsByKind, search.truncated, search.hits[].",
                        Req("pattern"),
                        ProjectFileParameters(
                            Param("pattern", "Text to find (regex with regex true)."),
                            Param("regex", "Optional true: pattern is a .NET regex."),
                            Param("kinds", PProjectFileKinds),
                            Param("device", PProjectFileDevice),
                            Param("maxItems", PProjectFileMaxItems),
                            Param("cursor", PProjectFileCursor))),
                    ReadOnlyOp(
                        "compare",
                        ProjectFilePrefix + "compare",
                        "differences between two project files",
                        "Compares the saved states of path and otherPath (folders, .apNN files or archives, e.g. the open "
                        + "project with an archive). Per PLC and HMI it lists the blocks, PLC tag tables, PLC data "
                        + "types, screens and HMI tag tables that exist only in path (onlyInPath), only in otherPath "
                        + "(onlyInOther) or in both with different content (changed), and the devices whose type or hardware "
                        + "differ (changed lines in devices.hardwareDiffs[]).With block, tagTable, dataType or screen only these objects are compared and diffs[] holds "
                        + "their changed lines: '- ' lines are in path only, '+ ' lines in otherPath only ('path = value', code "
                        + "as 'networks[n].scl | line'; at most 400 lines per object, 20 objects). readState, "
                        + "unsavedChanges and saveFirst refer to path; compare.other describes otherPath. "
                        + "Returns: compare.identical, compare.counts, compare.devices, compare.differences[], compare.diffs[], compare.other.",
                        Req("otherPath"),
                        ProjectFileParameters(
                            Param("otherPath", "Second project folder, file or archive."),
                            Param("device", PProjectFileDevice),
                            Param("block", PProjectFileBlock),
                            Param("tagTable", PProjectFileTagTable),
                            Param("dataType", PProjectFileDataType),
                            Param("screen", PProjectFileScreen))),
                    ReadOnlyOp(
                        "xref",
                        ProjectFilePrefix + "xref",
                        "cross references from XRef.db",
                        "Cross references as TIA Portal computed them (XRef\\XRef.db): which object uses which (tags, DB and UDT "
                        + "members, instances, HMI tags, also from STL and GRAPH), and the used inputs, outputs and memory bits "
                        + "(addresses[]). TIA Portal writes XRef.db on compile and save: check readState.xrefCurrent. Each list "
                        + "holds at most maxItems entries (default 500; truncated true beyond that, referencesMatched has the "
                        + "full count, nextCursor the next page): narrow with nameFilter (matches the using and the used name) and device. "
                        + "A screen item shows up as its screen (read the items with content screen). access is read, write, "
                        + "readWrite, call or instance (decoded from the raw usage and flags; null when unknown). "
                        + "Returns: xref.available, xref.references[], xref.referencesMatched, xref.addresses[], xref.truncated.",
                        Req(),
                        ProjectFileParameters(
                            Param("device", PProjectFileDevice),
                            Param("nameFilter", "Optional part of an object name (case-insensitive)."),
                            Param("maxItems", PProjectFileMaxItems),
                            Param("cursor", PProjectFileCursor))),
                    ReadOnlyOp(
                        "programInfo",
                        ProjectFilePrefix + "program_info",
                        "memory, call structure, assignment list",
                        "Program information per PLC as in TIA Portal: load and work memory per block type and block (resources), "
                        + "call structure, dependency structure and the assignment list of inputs, outputs and memory. Openness "
                        + "has no memory figures. resources.used is the sum of the rows, PLC tags included; a block row counts the "
                        + "block alone (its instance DB is its own row). callStructure lists per block the blocks it uses, data "
                        + "blocks included, as in TIA Portal; instructions such as TON or LIMIT are not listed. Needs the "
                        + "compiled and saved state (readState.xrefCurrent). "
                        + "Returns: programInfo.plcs[].resources, .callStructure[], .assignmentList[].",
                        Req(),
                        ProjectFileParameters(Param("device", PProjectFileDevice))),
                    ReadOnlyOp(
                        "communication",
                        ProjectFilePrefix + "communication",
                        "interfaces, access, OPC UA",
                        "Communication settings per PLC from the project: network interfaces (IP address, PROFINET name, subnet), "
                        + "access level and PUT/GET, OPC UA server and interfaces; with includeSymbols also the symbols a client "
                        + "can read (PLC tags, DB members with address and accessibility). Returns: communication.plcs[].interfaces[], "
                        + ".access, .opcUa, .symbolCount.",
                        Req(),
                        ProjectFileParameters(
                            Param("device", PProjectFileDevice),
                            Param("includeSymbols", "Optional true adds symbols[] per PLC (large)."))),
                    ReadOnlyOp(
                        "sources",
                        ProjectFilePrefix + "sources",
                        "block sources as text",
                        "Sources of blocks, PLC data types and tag tables as TIA Portal generates them: .scl, .awl, .db, .udt, and "
                        + "SimaticML .xml for LAD, FBD, GRAPH and tag tables. Without name and targetPath: the list. With name (exact name, JSON "
                        + "array or wildcard): the text of these sources. With targetPath: all sources written to "
                        + "targetPath\\<PLC>\\<program folder>\\ (outside the project folder; files of the same name are overwritten). "
                        + "kinds (comma-separated: block, dataType, tagTable) limits all three. Know-how protected and system blocks are in "
                        + "skipped[]. Returns: sources.count, "
                        + "sources.items[], sources.skipped[].",
                        Req(),
                        ProjectFileParameters(
                            Param("device", PProjectFileDevice),
                            Param("name", "Optional name, list or wildcard: returns the text."),
                            Param("kinds", PProjectFileKinds),
                            Param("targetPath", "Optional folder outside the project: writes the sources there."))),
                    ReadOnlyOp(
                        "simaticMl",
                        ProjectFilePrefix + "simatic_ml",
                        "LAD/FBD networks as SimaticML",
                        "LAD and FBD networks of code blocks as SimaticML, one FlgNet XML per network exactly as an Openness export "
                        + "holds it (parts, wires, operands): the form to copy into TiaPlcSoftware(networkWrite) or an import. block: "
                        + "name, JSON array or wildcard; without block all blocks that have LAD or FBD networks, 10 per page. "
                        + "Networks in other languages (SCL, STL, GRAPH) have no xml: read them with content or sources. Blocks of "
                        + "the same name in several PLCs: the first one. sources returns the whole block document instead. "
                        + "Returns: simaticMl.count, simaticMl.items[].block, .networkCount, .ladFbdNetworks, .networks[].number, "
                        + ".networks[].xml, simaticMl.nextCursor, simaticMl.missing[].",
                        Req(),
                        ProjectFileParameters(
                            Param("block", PProjectFileBlock),
                            Param("maxItems", PProjectFileMaxItems),
                            Param("cursor", PProjectFileCursor))),
                    ReadOnlyOp(
                        "verify",
                        ProjectFilePrefix + "verify",
                        "integrity check of the files",
                        "Integrity check without TIA Portal: header, record hashes, hash chain and signatures of the saves in "
                        + "System\\PEData.plf and the index PEData.idx, e.g. for an archive before TiaProject(retrieve) or after a "
                        + "crash. format text returns the report as text (verify.text) with verify.ok. "
                        + "Returns: verify.ok, verify.files[].problems[], verify.files[].commits[].",
                        Req(),
                        ProjectFileParameters(Param("format", PProjectFileFormat)))
                });
        }
    }
}
