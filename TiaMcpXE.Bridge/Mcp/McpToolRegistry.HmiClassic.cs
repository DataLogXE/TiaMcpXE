// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaHmiClassic (classic WinCC Basic/Comfort/Advanced, HmiTarget; objectKind x operation).</summary>
    public static partial class McpToolRegistry
    {
        private const string PHmiClassicDevice =
            "Classic HMI station (Basic/Comfort/Advanced panel or WinCC RT Advanced), same key as TiaDevice(list).";

        private const string PHmiClassicTagTable = "Tag table that holds the tag (TiaHmiClassic(list, tagTable)).";

        private const string PHmiClassicFolderPath =
            "Optional user folder, slash-separated (e.g. Line1/Pumps), as in folders[] of TiaHmiClassic(list); default the root folder.";

        private const string PHmiClassicName =
            "Object name from TiaHmiClassic(list); for objectKind screenSlidein the SlideinType (Top, Bottom, Left or Right).";

        private static McpToolDefinition BuildTiaHmiClassicTool()
        {
            var operations = new List<McpToolOperation>
            {
                KindOp(
                    "get",
                    "software",
                    "tia.project.hmi_classic.software.get",
                    "read HMI software summary",
                    "Read the HmiTarget of a classic HMI device: name, author and the number of screens, templates, pop-ups, "
                    + "slide-ins, tag tables, tags, connections, cycles, text and graphic lists and VB scripts. Returns: device, "
                    + "name, counts.",
                    Req("device"),
                    new[] { Param("path", PProject), Param("device", PHmiClassicDevice) }),
                KindOp(
                    "download",
                    "software",
                    "tia.project.hmi_classic.software.download",
                    "download to the panel",
                    "Download the classic HMI device via DownloadProvider.Download(target, pre, post, DownloadOptions) of its HMI "
                    + "device item. As for TiaDevice(download), expectedAddress must be one of the target addresses (or the panel's "
                    + "project addresses when the target interface lists none) and addresses that are not allowed are refused. dryRun (default "
                    + "true) only resolves mode, PG/PC interface and target and lists the alternatives. Returns: planned, state, "
                    + "errorCount, messages[].",
                    Req("device", "pcInterface", "expectedAddress"),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PHmiClassicDevice),
                        Param("pcInterface", "PG/PC interface name, e.g. a network adapter; TiaDevice(connectionTargetsList) of a PLC in the project lists them (HMI devices have no list)."),
                        Param("expectedAddress", "IP address of the panel the download must go to (safety check; anything else is refused)."),
                        Param("mode", "Optional connection mode; default PN/IE."),
                        Param("targetInterface", "Optional target interface name; default the first one."),
                        Param("options", "Optional DownloadOptions: Software (default), Hardware, SoftwareOnlyChanges, comma separated."),
                        Param("dryRun", "Optional; default true only resolves the target. Set false to download.")
                    },
                    destructive: true)
            };

            foreach (var kind in TiaOpennessHmiClassicOperations.Kinds)
            {
                operations.AddRange(BuildHmiClassicKindOperations(kind));
            }

            return new McpToolDefinition(
                "TiaHmiClassic",
                "Classic WinCC HMI software (HmiTarget) of Basic/Comfort/Advanced panels and WinCC RT Advanced: screens, "
                + "screen templates, pop-up and slide-in screens, global screen elements, screen overview, tag tables and "
                + "tags, connections, cycles, text and graphic lists, VB scripts. Openness has no Create for these objects: "
                + "new ones come from XML import or a project library master copy, content changes from export, an edited "
                + "XML file and import; simple attributes through set. Alarms, recipes, logs, user administration and "
                + "runtime settings of classic HMI are not in Openness. WinCC Unified devices use TiaHmiUnified. Guide: "
                + McpServerInstructions.HmiClassicResourceUri + ".",
                requiresAttachedSession: true,
                operations: operations.ToArray());
        }

        private static IEnumerable<McpToolOperation> BuildHmiClassicKindOperations(TiaOpennessHmiClassicOperations.ClassicKind kind)
        {
            var prefix = TiaOpennessHmiClassicOperations.MethodPrefix + kind.Segment + ".";
            var scope = new List<McpToolParameter> { Param("path", PProject), Param("device", PHmiClassicDevice) };
            if (kind.InTagTable)
            {
                scope.Add(Param("tagTable", PHmiClassicTagTable));
            }

            var scopeRequired = kind.InTagTable ? new[] { "device", "tagTable" } : new[] { "device" };
            var named = scope.Concat(kind.Singleton ? new McpToolParameter[0] : new[] { Param("name", PHmiClassicName) }).ToArray();
            var namedRequired = kind.Singleton ? scopeRequired : scopeRequired.Concat(new[] { "name" }).ToArray();
            var folder = kind.HasFolders ? new[] { Param("folderPath", PHmiClassicFolderPath) } : new McpToolParameter[0];

            if (!kind.Singleton)
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list " + kind.Label + "s",
                    "List the " + kind.Label + "s of a classic HMI device"
                    + (kind.HasFolders ? " in the root folder and all user folders (or below folderPath)" : string.Empty)
                    + (kind.InTagTable ? " in one tag table" : string.Empty) + ". Returns: count, items[].name"
                    + (kind.HasFolders ? ", items[].folderPath, folders[]." : "."),
                    scopeRequired,
                    scope.Concat(folder).Concat(new[]
                    {
                        Param("nameFilter", PNameFilter),
                        Param("recursive", "Optional; default true includes user folders below folderPath.")
                    }).ToArray());
            }

            yield return KindOp(
                "get",
                kind.Kind,
                prefix + "get",
                "read " + kind.Label + " attributes",
                "Read every Openness attribute of " + (kind.Singleton ? "the " : "one ") + kind.Label
                + " (GetAttributeInfos, GetAttribute) and which ones are writable. Screen items, events and links are not "
                + "attributes; read them from TiaHmiClassic(export). Returns: name, attributes, writable[].",
                namedRequired,
                named);

            yield return KindOp(
                "set",
                kind.Kind,
                prefix + "set",
                "write one attribute",
                "Write one attribute of " + (kind.Singleton ? "the " : "a ") + kind.Label + " via SetAttribute, typed from "
                + "GetAttributeInfos. In V21 most classic HMI attributes, Name included, are read-only (live check on a TP700 "
                + "Comfort); rename and change content through TiaHmiClassic(export) and TiaHmiClassic(import) instead. "
                + "Returns: attribute, before, after.",
                namedRequired.Concat(new[] { "attribute", "value" }).ToArray(),
                named.Concat(new[]
                {
                    Param("attribute", "Attribute name from writable[] of TiaHmiClassic(get)."),
                    Param("value", "New value as text; numbers invariant, booleans true/false, enums by member name.")
                }).ToArray());

            yield return KindOp(
                "export",
                kind.Kind,
                prefix + "export",
                "export as XML",
                (kind.Singleton
                    ? "Export the " + kind.Label + " to an XML file via Export(FileInfo, ExportOptions)."
                    : "Export one " + kind.Label + " (name) to an XML file, or without name every " + kind.Label
                      + (kind.HasFolders ? " below folderPath to a directory tree mirroring the folders" : " to a directory")
                      + " via Export(FileInfo, ExportOptions); objects Openness cannot export are listed in failed[].")
                + (kind.Kind.StartsWith("screen") ? " Alarm, trend and recipe views, screen windows and other objects "
                        + "outside the manual's exportable list fail or are missing in the file (see note)." : string.Empty)
                + " Existing files are kept unless overwrite is true. Returns: exported, files[].",
                scopeRequired.Concat(new[] { "targetPath" }).ToArray(),
                named.Concat(folder).Concat(new[]
                {
                    Param("targetPath", "Absolute .xml file (single object) or directory (all objects); directories are created."),
                    Param("exportMode", "Optional Siemens.Engineering.ExportOptions: WithDefaults (default), WithReadOnly, None, or both flags."),
                    Param("overwrite", "Optional true replaces existing files; default false refuses them.")
                }).ToArray(),
                readOnly: true);

            yield return KindOp(
                "import",
                kind.Kind,
                prefix + "import",
                "import from XML",
                (kind.Singleton
                    ? "Import the " + kind.Label + " from an XML file via HmiTarget." + kind.SingletonImportMethod + "(FileInfo, ImportOptions)."
                    : "Import " + kind.Label + "s from an XML file (e.g. an edited TiaHmiClassic(export)) into "
                      + (kind.InTagTable ? "a tag table" : kind.HasFolders ? "the root folder or folderPath" : "the HMI device")
                      + " via Import(FileInfo, ImportOptions); this is how Openness creates and changes classic HMI objects.")
                + (kind.Kind == "tag" || kind.Kind == "tagTable"
                    ? " External tags need the PLC, the PLC tag and the integrated connection in the project first."
                    : string.Empty)
                + " Returns: imported, names[].",
                scopeRequired.Concat(new[] { "sourcePath" }).ToArray(),
                scope.Concat(folder).Concat(new[]
                {
                    Param("sourcePath", "Absolute path of the XML file."),
                    Param("importMode", "Optional Siemens.Engineering.ImportOptions: Override (default, replaces objects of the same name) or None (fails on an existing name)."),
                    Param("saveFirst", "Optional; default true saves the project before the import, because an error while TIA creates an "
                        + "imported object ends the TIA Portal process. false skips the save.")
                }).ToArray(),
                destructive: true);

            if (kind.Deletable)
            {
                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete " + kind.Label,
                    "Delete one " + kind.Label + " via Delete(). Returns: deleted, name.",
                    namedRequired,
                    named,
                    destructive: true);
            }

            if (kind.HasFolders)
            {
                yield return KindOp(
                    "folderCreate",
                    kind.Kind,
                    prefix + "folder_create",
                    "create user folder",
                    "Create a user folder for " + kind.Label + "s via Folders.Create(name); missing parent folders of the path "
                    + "are created too, existing ones are kept. Returns: created, folderPath.",
                    Req("device", "folderPath"),
                    scope.Concat(new[] { Param("folderPath", "User folder path, slash-separated (e.g. Line1/Pumps).") }).ToArray());

                yield return KindOp(
                    "folderDelete",
                    kind.Kind,
                    prefix + "folder_delete",
                    "delete user folder",
                    "Delete a user folder with everything in it via Delete(). Returns: deleted, folderPath, deletedItems.",
                    Req("device", "folderPath"),
                    scope.Concat(new[] { Param("folderPath", "User folder path, slash-separated (e.g. Line1/Pumps).") }).ToArray(),
                    destructive: true);
            }

            if (kind.LibraryType)
            {
                yield return KindOp(
                    "createFromLibraryType",
                    kind.Kind,
                    prefix + "create_from_library_type",
                    "create from library type",
                    "Create a " + kind.Label + " instance from a type version of the project library via "
                    + "CreateFrom(" + (kind.Kind == "screen" ? "Screen" : "VBScript") + "LibraryTypeVersion), in the root folder or "
                    + "folderPath. Without version the default version is used, otherwise the newest released one. Returns: "
                    + "created, name, typeName, version.",
                    Req("device", "typeName"),
                    scope.Concat(folder).Concat(new[]
                    {
                        Param("typeName", "Type name in the project library (TiaProjectLibrary(typesList))."),
                        Param("version", "Optional version number, e.g. 1.0.0; default the default version.")
                    }).ToArray());
            }

            if (kind.TypeInstanceInfo)
            {
                yield return KindOp(
                    "libraryTypeGet",
                    kind.Kind,
                    prefix + "library_type_get",
                    "read library type link",
                    "Read which project library type version one " + kind.Label + " is an instance of, via "
                    + "GetService<LibraryTypeInstanceInfo>().LibraryTypeVersion. Classic HMI objects register no cross-reference "
                    + "service in V21, so this is the only link Openness reports. Returns: isTypeInstance, typeName, version.",
                    namedRequired,
                    named);
            }

            if (kind.MasterCopy)
            {
                yield return KindOp(
                    "createFromMasterCopy",
                    kind.Kind,
                    prefix + "create_from_master_copy",
                    "create from master copy",
                    "Create a " + kind.Label + " from a master copy of the project library via CreateFrom(MasterCopy), in "
                    + (kind.InTagTable ? "a tag table." : "the root folder or folderPath.")
                    + " The master copy must hold a " + kind.Label + ". Returns: created, name.",
                    scopeRequired.Concat(new[] { "masterCopyName" }).ToArray(),
                    scope.Concat(folder).Concat(new[]
                    {
                        Param("masterCopyName", "Master copy name in the project library (TiaProjectLibrary(masterCopiesList)).")
                    }).ToArray());
            }
        }
    }
}
