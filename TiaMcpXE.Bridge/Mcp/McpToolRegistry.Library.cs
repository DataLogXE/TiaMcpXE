// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaLibrary (lifecycle), TiaLibraryContent (global library content), TiaProjectLibrary.</summary>
    public static partial class McpToolRegistry
    {
        private static McpToolDefinition BuildTiaLibraryTool()
        {
            return new McpToolDefinition(
                "TiaLibrary",
                "User global library (.al*) lifecycle in the attached session: enumerate open libraries, open, create, "
                + "save, close, archive (.zal*), and retrieve. Use TiaLibrary(archive/retrieve) for .zal* — not generic zip "
                + "unless explicitly requested. Content operations (types, master copies) live in TiaLibraryContent. "
                + "Guide: " + McpServerInstructions.LibraryResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        "tia.library.list",
                        "open libraries",
                        "List open global libraries in the TIA session with optional GetGlobalLibraryInfos() metadata.",
                        Req()),
                    Op(
                        "get",
                        "tia.library.get",
                        "resolve one library",
                        "Resolve one open user global library: name, path, index, and metadata.",
                        Req("library"),
                        Param("library", PLibrary)),
                    Op(
                        "open",
                        "tia.library.open",
                        "open .al* file",
                        "Open a user global library from an .al* file path. "
                        + "Fails before Openness if the .al* file does not exist on disk.",
                        Req("path"),
                        Param("path", "Full path to the global library file (.al*)."),
                        Param("upgrade", "Set true to use OpenWithUpgrade for older library versions; it takes no OpenMode, so the "
                            + "library opens ReadWrite and openMode ReadOnly is rejected."),
                        Param("openMode", "ReadWrite (default) or ReadOnly.")),
                    Op(
                        "create",
                        "tia.library.create",
                        "create library",
                        "Create a new user global library under a parent directory (a subfolder for the library is created).",
                        Req("directory", "name"),
                        Param("directory", "Parent directory for the new library folder."),
                        Param("name", "Library folder and file name base."),
                        Param("author", "Optional; used if a Create overload requires it."),
                        Param("comment", "Optional comment for extended Create signatures.")),
                    Op(
                        "save",
                        "tia.library.save",
                        "save library",
                        "Save an open user global library.",
                        Req("library"),
                        Param("library", PLibrary)),
                    Op(
                        "close",
                        "tia.library.close",
                        "close library",
                        "Close an open user global library.",
                        Req("library"),
                        Param("library", PLibrary)),
                    Op(
                        "archive",
                        "tia.library.archive",
                        "archive to .zal*",
                        "Archive an open and saved user global library to a compressed .zal* file. Preferred when the user asks "
                        + "to archive, compress, or pack a library — not generic zip tools unless explicitly requested.",
                        Req("archiveDirectory"),
                        Param("library", PLibrary),
                        Param("archiveDirectory", "Target directory for the archive file."),
                        Param("archiveName", "Output file name; for the Compressed modes without extension the matching .zal* "
                            + "suffix is appended (e.g. .al21 to .zal21); for None and DiscardRestorableData TIA picks the extension."),
                        Param("archivationMode", "Compressed (default), DiscardRestorableDataAndCompressed, None or "
                            + "DiscardRestorableData; only the Compressed modes write a retrievable .zal* archive.")),
                    Op(
                        "retrieve",
                        "tia.library.retrieve",
                        "retrieve from .zal*",
                        "Retrieve a compressed global library archive (.zal*) via GlobalLibraryComposition.Retrieve. Preferred when the user asks to "
                        + "unpack, extract, or restore — not generic zip tools unless explicitly requested. Before retrieve, "
                        + "reads the library Name from archive XML and fails if that folder already exists under targetDirectory. "
                        + "The library is opened by Retrieve. Waits briefly after success so filesystem writes settle. "
                        + "Returns: retrieved, targetDirectory, name, expectedFilePath, path, opened.",
                        Req("archivePath", "targetDirectory"),
                        Param("archivePath", "Path to the .zal* archive file."),
                        Param("targetDirectory", "Directory to retrieve the library into."),
                        Param("openMode", "ReadWrite (default) or ReadOnly for the retrieved library."),
                        Param("upgrade", "Set true to use RetrieveWithUpgrade if available."))
                });
        }

        private static McpToolDefinition BuildTiaLibraryContentTool()
        {
            return new McpToolDefinition(
                "TiaLibraryContent",
                "Content of an open user global library (Siemens.Engineering.Library.UserGlobalLibrary): type folders, library "
                + "types and versions, master copies, plus cleanup, harmonize, update, and compare against the project library. "
                + "Identify the library with the library argument; operations touching the open project also take path. "
                + "Guide: " + McpServerInstructions.LibraryResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "foldersList",
                        "tia.library.folders.list",
                        "type/master-copy folders",
                        "List type folders and/or master copy folders of the global library.",
                        Req("library"),
                        Param("library", PLibrary),
                        Param("root", "Which roots to list: types | master_copies | both (default both).")),
                    Op(
                        "languagesList",
                        "tia.library.languages.list",
                        "library languages",
                        "List available languages of the open global library (LanguageSettings).",
                        Req("library"),
                        Param("library", PLibrary)),
                    Op(
                        "typesList",
                        "tia.library.types.list",
                        "enumerate types",
                        "List library types under the TypeFolder.",
                        Req("library"),
                        Param("library", PLibrary),
                        Param("folderPath", "Optional subfolder path under TypeFolder, e.g. MyFolder/Sub."),
                        Param("maxItems", "Optional result cap; default 2000.")),
                    Op(
                        "typeGet",
                        "tia.library.type.get",
                        "one type",
                        "Get a single library type by name or by type/version Guid.",
                        Req("library", "typeName"),
                        Param("library", PLibrary),
                        Param("typeName", "Library type name."),
                        Param("typeGuid", "Type or type-version Guid string (alternative to typeName).")),
                    Op(
                        "typeVersionsList",
                        "tia.library.type.versions.list",
                        "versions of a type",
                        "List versions of a library type.",
                        Req("library", "typeName"),
                        Param("library", PLibrary),
                        Param("typeName", "Library type name."),
                        Param("typeGuid", "Type Guid (alternative to typeName).")),
                    Op(
                        "typeVersionGet",
                        "tia.library.type.version.get",
                        "one type version",
                        "Get one LibraryTypeVersion by version string, version index, or default.",
                        Req("library", "typeName"),
                        Param("library", PLibrary),
                        Param("typeName", "Library type name."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Type version, e.g. 1.0.0."),
                        Param("versionIndex", "0-based index into the Versions list (alternative to version).")),
                    Op(
                        "typeBase",
                        "tia.library.type.base",
                        "type base info",
                        "Type base info per version: namespace, minimum device version, dependencies.",
                        Req("library", "typeName"),
                        Param("library", PLibrary),
                        Param("typeName", "Library type name."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Optional version filter.")),
                    ReadOnlyOp(
                        "typeExport",
                        "tia.library.type.export",
                        "export type version",
                        "Export a LibraryTypeVersion to a file (Openness Export).",
                        Req("library", "targetPath", "typeName"),
                        Param("library", PLibrary),
                        Param("targetPath", "Output file path."),
                        Param("typeName", "Library type name."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Optional version; default per Openness."),
                        Param("exportMode", PExportMode)),
                    Op(
                        "typeCreateFromDocument",
                        "tia.library.type.create_from_document",
                        "type from documents",
                        "Create a new type, or add a version to an existing type, from document files (CreateFromDocuments).",
                        Req("library", "documentDirectory", "fileNameWithoutExtension"),
                        Param("library", PLibrary),
                        Param("documentDirectory", "Source folder containing the document files."),
                        Param("fileNameWithoutExtension", "Base name of the files in that folder."),
                        Param("importOptions", "LibraryImportOptions, e.g. None."),
                        Param("addVersionTypeName", "If set, adds a version to this existing type instead of creating a new one."),
                        Param("createOptions", "CreateOptions when adding a version, e.g. None or Override.")),
                    Op(
                        "masterCopiesList",
                        "tia.library.master_copies.list",
                        "enumerate master copies",
                        "List all master copies in the open global library (master copy folder, recursive). Returns: count, "
                        + "items[].name, items[].contents (best-effort MasterCopy.ContentDescriptions: contained object name "
                        + "and type, e.g. DeviceUserFolder for '8x ...' folder master copies).",
                        Req("library"),
                        Param("library", PLibrary),
                        Param("filter", "Optional name substring filter.")),
                    Op(
                        "masterCopyInstantiate",
                        "tia.library.master_copy.instantiate",
                        "copy into project library",
                        "Copy a master copy from the global library into the project library (CreateFrom). Use library for the "
                        + "global .al* and path for the open project. This only copies library content - it creates no hardware "
                        + "or blocks in the project; instantiate afterwards via TiaProjectLibrary(masterCopyInstantiate).",
                        Req("path", "masterCopyName"),
                        Param("library", PLibrary),
                        Param("path", PPath),
                        Param("masterCopyName", "Name of the master copy in the global library."),
                        Param("targetFolder", "Optional subfolder in the project master copies (path segments).")),
                    Op(
                        "masterCopyCreateFromDevice",
                        "tia.library.master_copy.create_from_device",
                        "master copy from device",
                        "Create a master copy in the open global library from a project hardware device. Save the library afterward "
                        + "via TiaLibrary(save).",
                        Req("library", "path", "device"),
                        Param("library", PLibrary),
                        Param("path", PPath),
                        Param("device", PDevice),
                        Param("targetFolder", "Optional subfolder in the global library master copies."),
                        Param("newName", "Optional master copy display name.")),
                    Op(
                        "masterCopyCreate",
                        "tia.library.master_copy.create",
                        "master copy from PLC object",
                        "Create a master copy in the open global library (opened ReadWrite) from a PLC object of the project via "
                        + "MasterCopyComposition.Create(IMasterCopySource): a code block (default), PLC data type, tag table, "
                        + "watch table or a whole PLC folder, as TiaProjectLibrary(masterCopyCreate) does for the project "
                        + "library. Missing target folders are created. Save the library afterwards via TiaLibrary(save). "
                        + "Returns: created, name, kind.",
                        Req("library", "path", "device", "blockName"),
                        Param("library", PLibrary),
                        Param("path", PPath),
                        Param("device", PDevice),
                        Param("blockName", "Name of the object to copy, searched in all folders, or its path (e.g. Motors/Pumps/Start); for a group source kind the folder path (e.g. Motors/Pumps)."),
                        Param("sourceKind", "Optional PlcCodeBlock (default), PlcType, PlcTagTable, PlcWatchTable, PlcBlockGroup, PlcTypeGroup, PlcTagTableGroup or PlcUnit (software unit)."),
                        Param("targetFolder", "Optional subfolder in the global library master copies, slash-separated.")),
                    Op(
                        "updateProject",
                        "tia.library.update_project",
                        "update project from library",
                        "Update the instances in the project to the default versions of the selected global library types via "
                        + "GlobalLibrary.UpdateProject(selection, scopes); scopes are the PLC or HMI software of the devices. "
                        + "Openness V21 accepts PLC software and classic HMI targets as scopes (WinCC Unified instances are not "
                        + "updated). Returns: updated, devices, selectedTypes, messages.",
                        Req("library", "path"),
                        Param("library", PLibrary),
                        Param("path", PPath),
                        Param("typeNameList", "Comma-separated global library type names (alternative to allTypesInLibrary)."),
                        Param("allTypesInLibrary", "Set true to select the whole global TypeFolder."),
                        Param("devices", "Optional comma-separated stations; default every device with PLC or HMI software.")),
                    DestructiveOp(
                        "masterCopyDelete",
                        "tia.library.master_copy.delete",
                        "delete master copy",
                        "Delete one master copy from the open global library (library must not be read-only). Save the library "
                        + "afterward via TiaLibrary(save).",
                        Req("masterCopyName"),
                        Param("library", PLibrary),
                        Param("masterCopyName", "Name of the master copy to delete."),
                        Param("targetFolder", "Optional subfolder containing the master copy.")),
                    DestructiveOp(
                        "cleanup",
                        "tia.library.cleanup",
                        "clean up types",
                        "Run UserGlobalLibrary.CleanUpLibrary for all types under the TypeFolder when allTypes is true.",
                        Req("library"),
                        Param("library", PLibrary),
                        Param("allTypes", "Set true to run over all types (destructive; use with care).")),
                    Op(
                        "harmonize",
                        "tia.library.harmonize",
                        "harmonize project instances",
                        "Harmonize project instances with types in the open global library (ILibrary.HarmonizeProject).",
                        Req("path", "library"),
                        Param("library", PLibrary),
                        Param("path", PPath),
                        Param("harmonizeMode", "Names | Paths | NamesAndPaths."),
                        Param("allTypesInLibrary", "Set true to select the entire global TypeFolder."),
                        Param("typeNameList", "Comma-separated type names (alternative to allTypesInLibrary).")),
                    Op(
                        "update",
                        "tia.library.update",
                        "sync types between libraries",
                        "ILibrary.UpdateLibrary: sync types from a source library to a target library (global or project scope each). "
                        + "Pass allTypesInLibrary: true or an explicit typeNameList.",
                        Req("path"),
                        Param("sourceScope", "global or project (default project)."),
                        Param("sourceLibrary", "Global library key when sourceScope is global."),
                        Param("sourcePath", "Project key when sourceScope is project; defaults to path."),
                        Param("targetScope", "global or project (default project)."),
                        Param("targetLibrary", "Global library key when targetScope is global."),
                        Param("targetPath", "Project key when targetScope is project; defaults to path."),
                        Param("path", "Fallback project key for sourcePath/targetPath. " + PPath),
                        Param("allTypesInLibrary", "Set true to select all types in the source library."),
                        Param("typeNameList", "Comma-separated type names (alternative to allTypesInLibrary)."),
                        Param("forceUpdateMode", "ForceUpdateMode name or hint (higher, any, none)."),
                        Param("deleteUnusedVersionsMode", "AutomaticallyDelete or DoNotDelete."),
                        Param("structureConflictResolutionMode", "UpdateStructure, RetainStructure, or CancelIfStructureConflicts.")),
                    Op(
                        "compare",
                        "tia.library.compare",
                        "compare with project library",
                        "Compare an open global library to the project library (GlobalLibrary.CompareToLibrary) and walk the whole "
                        + "result tree: every type, version, master copy and folder that differs, with its path, the comparison state "
                        + "(ObjectsDifferent, LeftMissing = only in the project library, RightMissing = only in the global library) and "
                        + "TIA's DetailedInformation text; for differing types, versions and master copies also the property "
                        + "differences of CompareTo. Returns: rootResult, counts per state, items[].path, items[].result, "
                        + "items[].detailedInformation, items[].differences[].property / left / right.",
                        Req("path", "library"),
                        Param("library", PLibrary),
                        Param("path", PPath),
                        Param("includeIdentical", "Optional true: list identical objects too (default only differences)."),
                        Param("maxItems", "Optional maximum number of items; default 500."))
                });
        }

        private static McpToolDefinition BuildTiaProjectLibraryTool()
        {
            return new McpToolDefinition(
                "TiaProjectLibrary",
                "Project library of the open project (ProjectLibrary, not a global .al* library): summary, types, master "
                + "copies, harmonize, cleanup, and type-version instance search. Guide: " + McpServerInstructions.LibraryResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "get",
                        "tia.project.library.get",
                        "library summary",
                        "Project library summary: TypeFolder and MasterCopyFolder counts.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "harmonize",
                        "tia.project.library.harmonize",
                        "harmonize instances",
                        "Harmonize project library types with project instances (PlcSoftware/HmiTarget scopes).",
                        Req(),
                        Param("path", PProject),
                        Param("harmonizeMode", "Names | Paths | NamesAndPaths."),
                        Param("allTypesInLibrary", "Set true to pass the project TypeFolder as selection."),
                        Param("typeNameList", "Comma-separated type names (alternative to allTypesInLibrary).")),
                    Op(
                        "masterCopyCreate",
                        "tia.project.library.master_copy.create",
                        "master copy from PLC object",
                        "Create a master copy in the project library from a PLC object (MasterCopyComposition.Create): a code block "
                        + "(default), PLC data type, tag table, watch table, a whole block, type or tag table folder, or a whole station. "
                        + "A master copy is an unversioned copy; for logic that is reused and maintained (e.g. one FB for many pumps) "
                        + "create a type with TiaProjectLibrary(typeCreateFromBlock). "
                        + "Returns: created, name, kind, device, blockName, masterCopyFolderPath.",
                        Req("device", "blockName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("sourceKind", "Optional PlcCodeBlock (default), PlcType, PlcTagTable, PlcWatchTable, PlcBlockGroup, PlcTypeGroup, PlcTagTableGroup, PlcUnit (software unit) or Device (a station with its modules and software)."),
                        Param("blockName", "Name of the object to copy, searched in all folders, or its path (e.g. Motors/Pumps/Start); for a group source kind the folder path (e.g. Motors/Pumps), for Device the station name."),
                        Param("masterCopyFolderPath", "Optional user folder path under the project master copy folder.")),
                    Op(
                        "typeCreateFromDocument",
                        "tia.project.library.type.create_from_document",
                        "type from documents",
                        "Create a new type, or add a version, in the project library from document files (CreateFromDocuments). "
                        + "PLC documents (S7DCL, SCL, SimaticML) need device: the PLC whose block folder (or type folder for a PLC "
                        + "data type) is the target environment; without it TIA answers \"The selected target is invalid\". "
                        + "A new type goes into folderPath (created when missing), else the type root folder. A PLC object with "
                        + "the same name blocks a new type; replaceExisting replaces it by the typed instance in the same folder. "
                        + "addVersionTypeName with createOptions Override replaces the content of the type's in-work version. "
                        + "Returns: created, mode, device, folderPath, replacedExisting, instanceGroupPath.",
                        Req("documentDirectory", "fileNameWithoutExtension"),
                        Param("path", PProject),
                        Param("device", "PLC station for PLC documents; omit for WinCC documents."),
                        Param("documentDirectory", "Source folder containing the document files."),
                        Param("fileNameWithoutExtension", "Base name of the files in that folder."),
                        Param("importOptions", "LibraryImportOptions, e.g. None."),
                        Param("addVersionTypeName", "If set, adds a version to this existing type."),
                        Param("createOptions", "CreateOptions when adding a version, e.g. None or Override."),
                        Param("folderPath", "Optional type folder for a new type, slash-separated (e.g. Motors/Pumps); missing folders are created."),
                        Param("replaceExisting", "Optional true with device: replace a PLC block or data type of the same name by the type's instance. If the type is refused, the object is restored.")),
                    Op(
                        "typeCreateFromBlock",
                        "tia.project.library.type.create_from_block",
                        "type from program block",
                        "Turn a block (FB, FC) or PLC data type of the program into a versioned library type, the TIA way to reuse "
                        + "logic; a master copy (masterCopyCreate) is only an unversioned copy. Openness has no direct call, so the "
                        + "object is exported as SIMATIC SD document, the type is created from it (CreateFromDocuments) and the "
                        + "program object becomes its instance in the same folder; the first version is released unless release is false. "
                        + "If TIA Portal refuses the type, the object is restored. Needs an "
                        + "SCL, LAD or FBD object that compiles. Returns: created, typeName, released, release.version.",
                        Req("device", "blockName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("blockName", "Name of the block or PLC data type in the program."),
                        Param("sourceKind", "Optional PlcCodeBlock (default) or PlcType."),
                        Param("folderPath", "Optional type folder, slash-separated (e.g. Motors/Pumps); missing folders are created."),
                        Param("release", "Optional; default true releases the first version, false leaves it in work."),
                        Param("versionNumber", "Optional version number of the release, e.g. 1.0.0; default per Openness (0.0.1)."),
                        Param("comment", "Optional version comment of the release.")),
                    Op(
                        "folderCreate",
                        "tia.project.library.folder.create",
                        "create library folder",
                        "Create a user folder in the project library, nested folders included (Folders.Create): folderKind types "
                        + "(type folders) or masterCopies. Types cannot be moved between folders in V21; create them in the folder "
                        + "with typeCreateFromDocument folderPath. Returns: created, folderKind, folderPath, createdFolders.",
                        Req("folderPath"),
                        Param("path", PProject),
                        Param("folderKind", "types (default) or masterCopies."),
                        Param("folderPath", "Folder path below the root, slash-separated, e.g. Motors/Pumps.")),
                    DestructiveOp(
                        "folderDelete",
                        "tia.project.library.folder.delete",
                        "delete library folder",
                        "Delete a user folder of the project library with its content (Delete). Returns: deleted, folderKind, folderPath.",
                        Req("folderPath"),
                        Param("path", PProject),
                        Param("folderKind", "types (default) or masterCopies."),
                        Param("folderPath", "Folder path below the root, slash-separated.")),
                    DestructiveOp(
                        "masterCopyMove",
                        "tia.project.library.master_copy.move",
                        "move master copy",
                        "Move a master copy to another master copy folder: copy with CreateFrom(MasterCopy) into targetFolder "
                        + "(created when missing), then delete the original. Returns: moved, masterCopyName, fromFolder, toFolder.",
                        Req("masterCopyName"),
                        Param("path", PProject),
                        Param("masterCopyName", "Name of the master copy."),
                        Param("sourceFolder", "Optional folder that holds the master copy (folderPath of masterCopiesList, "
                            + "with or without the leading Master copies); default: the one folder that holds a master copy of "
                            + "that name."),
                        Param("targetFolder", "Destination folder, slash-separated; empty for the root.")),
                    Op(
                        "typeCreateFromVersion",
                        "tia.project.library.type.create_from_version",
                        "type from version",
                        "Create a project library type from an existing type version (project or global source). Openness V21 "
                        + "has no such API (LibraryTypeComposition offers only CreateFromDocuments), so the call returns "
                        + "OPERATION_NOT_SUPPORTED and changes nothing; copy a global type with TiaLibraryContent(update) "
                        + "(sourceScope global, targetScope project) or import documents with TiaProjectLibrary(typeCreateFromDocument).",
                        Req("typeName"),
                        Param("path", PProject),
                        Param("typeName", "Source type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Source version; default per Openness."),
                        Param("newTypeName", "Name for the created type."),
                        Param("sourceTypeName", "Optional source type when different from typeName."),
                        Param("sourceTypeGuid", "Optional source type Guid."),
                        Param("sourceVersion", "Optional source version."),
                        Param("sourceScope", "project (default) or global."),
                        Param("globalLibrary", "Open global library key when sourceScope is global.")),
                    ReadOnlyOp(
                        "typeExport",
                        "tia.project.library.type.export",
                        "export type version",
                        "Export a released type version from the project library to a file; an in-work version must be released "
                        + "first (typeVersionRelease). Unified faceplates, graphics and text lists export as header only "
                        + "(contentAvailable false, suggestedCall TiaProjectFile(get, objectKind=faceplate)).",
                        Req("targetPath", "typeName"),
                        Param("path", PProject),
                        Param("targetPath", "Output file path."),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Optional version; default per Openness."),
                        Param("exportMode", PExportMode)),
                    Op(
                        "masterCopyInstantiate",
                        "tia.project.library.master_copy.instantiate",
                        "instantiate master copy",
                        "Instantiate a project library master copy into the project. targetKind selects the Openness target: "
                        + "PlcBlocks (default with device) creates PLC blocks; PlcUnit a software unit; Device (Project.Devices.CreateFrom) creates one "
                        + "station; DeviceUserGroup (DeviceUserGroupComposition.CreateFrom) is required for folder master copies "
                        + "(multi-device templates, e.g. '8x ...') and creates the folder plus all contained devices in one call; "
                        + "Auto (default without device) probes Subnet, DeviceUserGroup, DeviceItem, Device. Guide: "
                        + McpServerInstructions.LibraryResourceUri + ". "
                        + "Returns: created, targetKind, newObjectName; for DeviceUserGroup also deviceUserGroup, deviceCount, devices[].",
                        Req("masterCopyName"),
                        Param("path", PProject),
                        Param("masterCopyName", "Name of the project library master copy."),
                        Param("targetFolder", "Optional master copy subfolder to search in."),
                        Param(
                            "targetKind",
                            "Auto (default without device), PlcBlocks (default with device), PlcUnit (software unit), Device, DeviceUserGroup (alias "
                            + "DeviceGroup; use for folder master copies like '8x ...'), DeviceItem (needs parentDevice), Subnet."),
                        Param("device", "PLC device name; required for targetKind PlcBlocks and PlcUnit."),
                        Param("newName", "Optional new block, device, group, or subnet name."),
                        Param(
                            "targetGroup",
                            "Existing parent device user group path for targetKind Device or DeviceUserGroup; ignored by Auto. "
                            + "Folder master copies create their own folder - do not pre-create one via TiaDevice(groupCreate)."),
                        Param("parentDevice", "Host device; required for targetKind DeviceItem, optional probe input for Auto.")),
                    Op(
                        "masterCopiesList",
                        "tia.project.library.master_copies.list",
                        "enumerate master copies",
                        "List all master copies in the project library (recursive under MasterCopyFolder). Returns: count, "
                        + "items[].name, items[].contents (best-effort MasterCopy.ContentDescriptions: contained object name "
                        + "and type, e.g. DeviceUserFolder for '8x ...' folder master copies).",
                        Req(),
                        Param("path", PProject),
                        Param("filter", "Optional name substring filter.")),
                    DestructiveOp(
                        "masterCopyDelete",
                        "tia.project.library.master_copy.delete",
                        "delete master copy",
                        "Delete one master copy from the project library.",
                        Req("masterCopyName"),
                        Param("path", PProject),
                        Param("masterCopyName", "Name of the master copy to delete."),
                        Param("targetFolder", "Optional subfolder containing the master copy.")),
                    DestructiveOp(
                        "cleanup",
                        "tia.project.library.cleanup",
                        "clean up types",
                        "Remove unused type versions from the project library via ProjectLibrary.CleanUpLibrary(selection, "
                        + "CleanUpMode) for the whole TypeFolder or the given types. Returns: cleaned, mode, selectedTypes, "
                        + "unresolvedTypeGuids.",
                        Req(),
                        Param("path", PProject),
                        Param("cleanupMode", "Optional CleanUpMode: PreserveDefaultVersionOfUnusedTypes (default, keeps the default version of an unused type) or DeleteUnusedTypes."),
                        Param("allUnderTypeFolder", "Set true to select the entire TypeFolder."),
                        Param("typeGuids", "Comma-separated type Guids from TiaProjectLibrary(typesList) (alternative to allUnderTypeFolder).")),
                    Op(
                        "instancesList",
                        "tia.project.library.instances.list",
                        "type instances in project",
                        "List type-version instances in the project (FindInstances) - project library usages, not TIA Portal "
                        + "OS processes. Without version every version is searched, so instances of outdated versions show up. "
                        + "WinCC Unified software offers no instance search in Openness V21. Returns: count, versionsSearched, "
                        + "items[] (instanceName, instanceKind, version, isDefaultVersion), versionErrors.",
                        Req("typeName"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Optional version, e.g. 0.0.1; default all versions."),
                        Param("device", "Station/device name; required when no station named PLC_1 or Plc_1 exists (same key as TiaDevice(list))."),
                        Param("scopeKind", "PlcSoftware (default) or HmiTarget (Comfort/Advanced panels).")),
                    Op(
                        "typesList",
                        "tia.project.library.types.list",
                        "list types and versions",
                        "List the types of the project library (all type folders) with their versions: version, state (InWork = "
                        + "being edited or freshly created, not yet usable; Committed = released), isDefault, author, modified. "
                        + "kind LibraryType covers Unified faceplates, graphics, text lists and script modules alike: "
                        + "TiaProjectFile(list, objectKind=libraryType) gives typeKind. "
                        + "Returns: count, items[].name, folderPath, guid, kind, versions[], note.",
                        Req(),
                        Param("path", PProject),
                        Param("nameFilter", "Optional case-insensitive substring of the type name.")),
                    Op(
                        "typeVersionRelease",
                        "tia.project.library.type.version.release",
                        "release in-work version",
                        "Release the in-work version of a type (LibraryTypeVersion.Release) so it becomes Committed and can be "
                        + "exported, set as default and used by other projects. Returns: released, typeName, version, state.",
                        Req("typeName"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("versionNumber", "Optional version number, e.g. 1.0.1; default per Openness (next version)."),
                        Param("author", "Optional author."),
                        Param("comment", "Optional version comment."),
                        Param("dependencies", "Optional CreateOrReleaseDependenciesMode: AutomaticallyCreateOrReleaseDependenciesIfRequired "
                            + "(default) or DoNotAutomaticallyCreateOrReleaseDependencies.")),
                    DestructiveOp(
                        "typeVersionDiscard",
                        "tia.project.library.type.version.discard",
                        "discard in-work version",
                        "Discard the in-work version of a type (LibraryTypeVersion.Discard); its uses fall back to the last released "
                        + "version. Returns: discarded, typeName, version.",
                        Req("typeName"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName).")),
                    Op(
                        "updateProject",
                        "tia.project.library.update_project",
                        "update instances to default",
                        "Update the instances of the selected types in the project to the default version of each type "
                        + "(ProjectLibrary.UpdateProject with the PLC or HMI software of each device as scope). TIA removes instances of "
                        + "PLC data types that nothing in the device uses (live V21). Returns: updated, "
                        + "devices, selectedTypes, deleteUnusedVersions, messages.",
                        Req(),
                        Param("path", PProject),
                        Param("typeNameList", "Comma-separated type names (alternative to allTypesInLibrary)."),
                        Param("allTypesInLibrary", "Set true to update the instances of every type in the project library."),
                        Param("devices", "Optional comma-separated stations; default every device with PLC or HMI software."),
                        Param("deleteUnusedVersions", "Optional DeleteUnusedVersionsMode: DoNotDelete (default) or AutomaticallyDelete.")),
                    Op(
                        "typeSet",
                        "tia.project.library.type.set",
                        "mark type obsolete",
                        "Mark a project library type obsolete with doNotUse (LibraryType.SetAttribute). typesList shows doNotUse and "
                        + "setForUpdate (read-only in V21). Returns: updated, typeName, doNotUse, setForUpdate.",
                        Req("typeName", "doNotUse"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("doNotUse", "true or false: mark the type obsolete (do not use).")),
                    DestructiveOp(
                        "typeVersionDelete",
                        "tia.project.library.type.version.delete",
                        "delete type version",
                        "Delete one version of a type from the project library (LibraryTypeVersion.Delete); TIA refuses versions "
                        + "that instances still use. Returns: deleted, typeName, version.",
                        Req("typeName", "version"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Version to delete, e.g. 0.0.1 (TiaProjectLibrary(typesList)).")),
                    DestructiveOp(
                        "typeDelete",
                        "tia.project.library.type.delete",
                        "delete type",
                        "Delete a type with all its versions from the project library (LibraryType.Delete); TIA refuses types "
                        + "with instances in the project. Returns: deleted, typeName, versions.",
                        Req("typeName"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName).")),
                    Op(
                        "typeVersionEdit",
                        "tia.project.library.type.version.edit",
                        "open version for editing",
                        "Create an in-work version from a released one (LibraryTypeVersion.Edit). PLC types need device: the "
                        + "station whose instance of the type is edited; HMI types omit it. Release it afterwards with "
                        + "typeVersionRelease. Returns: edited, typeName, fromVersion, inWorkVersion, state, instance.",
                        Req("typeName"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Optional released version to edit; default the default version."),
                        Param("device", "Station with an instance of the PLC type; omit for HMI types."),
                        Param("scopeKind", "PlcSoftware (default) or HmiTarget.")),
                    Op(
                        "typeVersionSetDefault",
                        "tia.project.library.type.version.set_default",
                        "set default version",
                        "Make a released version the default version of the type (LibraryTypeVersion.SetAsDefault). "
                        + "Returns: isDefault, typeName, version.",
                        Req("typeName", "version"),
                        Param("path", PProject),
                        Param("typeName", "Type name (or use typeGuid)."),
                        Param("typeGuid", "Type Guid (alternative to typeName)."),
                        Param("version", "Released version, e.g. 1.0.1."))
                });
        }
    }
}
