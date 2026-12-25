// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaVersionControl (Version Control Interface workspaces and mapped objects).</summary>
    public static partial class McpToolRegistry
    {
        private const string VciPrefix = "tia.project.vci.";

        private const string PVciWorkspace = "Workspace name.";

        private const string PVciObjectType = "block, type, tagTable, watchTable, technologyObject, plcSoftware or device.";

        private const string PVciDevice = "Station or PLC; optional with one PLC.";

        private const string PVciName = "Object name (not for plcSoftware, device).";

        private const string PVciGroupPath = "Optional PLC folder of the object.";

        private static McpToolDefinition BuildTiaVersionControlTool()
        {
            return new McpToolDefinition(
                "TiaVersionControl",
                "Version Control Interface (VCI): map project objects to files in a workspace folder (e.g. a Git working copy), "
                + "compare and synchronize them. Guide: " + McpServerInstructions.PlcSoftwareResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "workspaceList",
                        VciPrefix + "workspace.list",
                        "list workspaces",
                        "List the VCI workspaces including those in user groups. Returns: workspaces[] (name, groupPath, rootPath, "
                        + "mappingCount).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "workspaceCreate",
                        VciPrefix + "workspace.create",
                        "create workspace",
                        "Create a workspace via WorkspaceComposition.Create(name, rootPath[, language]); the folder is created when "
                        + "missing. Returns: created, workspace.",
                        Req("workspace", "rootPath"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("rootPath", "Absolute workspace folder."),
                        Param("language", "Optional culture, e.g. en-US."),
                        Param("workspaceGroup", "Optional VCI user group path, created when missing.")),
                    Op(
                        "workspaceSet",
                        VciPrefix + "workspace.set",
                        "change workspace",
                        "Rename a workspace or change its RootPath or GlobalLibraryPath (empty string clears it). Returns: updated, "
                        + "workspace.",
                        Req("workspace"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("newName", "Optional new name."),
                        Param("rootPath", "Absolute workspace folder."),
                        Param("globalLibraryPath", "Optional .al* library the VCI library client uses.")),
                    DestructiveOp(
                        "workspaceDelete",
                        VciPrefix + "workspace.delete",
                        "delete workspace",
                        "Delete a workspace and all its mappings via Workspace.Delete(); the files on disk are kept. Returns: deleted, "
                        + "mappingsRemoved.",
                        Req("workspace"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace)),
                    Op(
                        "mappingList",
                        VciPrefix + "mapping.list",
                        "list mapped objects",
                        "List the MappedObjects of a workspace with file name, format and folder; withStatus adds the compare state of "
                        + "MappedObject.GetStatus() (Equal, or which side changed) and childStatus for the objects below a mapped PLC "
                        + "software or device. Returns: mappings[] (object, fileName, fileFormat, directory, status, childStatus).",
                        Req("workspace"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("withStatus", "Optional true adds the compare state.")),
                    Op(
                        "objectExport",
                        VciPrefix + "object.export",
                        "map object to files",
                        "Write an object to the workspace and map it (Workspace.ExportObject); know-how protected and inconsistent "
                        + "objects are refused, so compile first. With existingFiles true the object is mapped to files that already "
                        + "exist (Workspace.ConnectObject, e.g. after a clone) and nothing is written. An unsupported format is refused "
                        + "with the supported ones (Workspace.GetSupportedFileFormats). Returns: mapping (object, fileName, fileFormat, "
                        + "directory, status), format, formats.",
                        Req("workspace", "objectType"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("objectType", PVciObjectType),
                        Param("device", PVciDevice),
                        Param("name", PVciName),
                        Param("groupPath", PVciGroupPath),
                        Param("relativeDirectory", "Optional folder below the root, e.g. PLC_1/Blocks."),
                        Param("fileName", "Optional file name without extension."),
                        Param("format", "Optional file format, e.g. SimaticML."),
                        Param("existingFiles", "Optional true maps existing files, writes none.")),
                    DestructiveOp(
                        "sync",
                        VciPrefix + "object.sync",
                        "synchronize mapped objects",
                        "Synchronize mapped objects (MappedObject.Synchronize): projectToWorkspace writes the project state to the "
                        + "files, workspaceToProject imports the files and replaces the project objects (compile and save afterwards). "
                        + "Without objectType every mapping of the workspace is synchronized, each reported on its own. Returns: "
                        + "results[] (object, status, compare), failed.",
                        Req("workspace", "direction"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("direction", "projectToWorkspace or workspaceToProject."),
                        Param("objectType", PVciObjectType),
                        Param("device", PVciDevice),
                        Param("name", PVciName),
                        Param("groupPath", PVciGroupPath)),
                    Op(
                        "statusInit",
                        VciPrefix + "mapping.status_init",
                        "mark mapping as equal",
                        "TIA Portal V19 only: set a mapping whose compare state is unknown to Equal (IndividualObjectSynchronizationStatus."
                        + "InitializeStatus); only when neither file nor object changed. Returns: initialized, statusBefore, status.",
                        Req("workspace", "objectType"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("objectType", PVciObjectType),
                        Param("device", PVciDevice),
                        Param("name", PVciName),
                        Param("groupPath", PVciGroupPath)),
                    Op(
                        "groupSet",
                        VciPrefix + "group.set",
                        "rename workspace group",
                        "Rename a VCI user group (WorkspaceUserGroup.Name). Returns: updated, name.",
                        Req("workspaceGroup", "newName"),
                        Param("path", PProject),
                        Param("workspaceGroup", "VCI user group path."),
                        Param("newName", "Optional new name.")),
                    DestructiveOp(
                        "groupDelete",
                        VciPrefix + "group.delete",
                        "delete workspace group",
                        "Delete a VCI user group with its sub groups and workspaces (WorkspaceUserGroup.Delete); the files on disk "
                        + "are kept. Returns: deleted, workspacesRemoved.",
                        Req("workspaceGroup"),
                        Param("path", PProject),
                        Param("workspaceGroup", "VCI user group path.")),
                    DestructiveOp(
                        "mappingDelete",
                        VciPrefix + "mapping.delete",
                        "remove object mapping",
                        "Remove the mapping of an object from the workspace (MappedObject.Delete); project object and files stay. "
                        + "Returns: deleted.",
                        Req("workspace", "objectType"),
                        Param("path", PProject),
                        Param("workspace", PVciWorkspace),
                        Param("objectType", PVciObjectType),
                        Param("device", PVciDevice),
                        Param("name", PVciName),
                        Param("groupPath", PVciGroupPath))
                });
        }
    }
}
