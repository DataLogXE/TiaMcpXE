// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaMultiuser (Multiuser Engineering: project servers, sessions, markings, commit).</summary>
    public static partial class McpToolRegistry
    {
        private const string MuPrefix = "tia.multiuser.";

        private const string PMuServer = "Server alias (serverList) or host[:port].";

        private const string PMuServerProject = "Server project name (projectList).";

        private const string PMuSessionPath = "Open session (TiaProject(list) key); optional with one.";

        private const string PMuDeleteLocalFolder =
            "The user's decision: true deletes the local session folder after the session is removed from the server, false keeps "
            + "it (it is of no use afterwards). Required when the folder exists.";

        private const string PMuObjectType = "block, type, tag (needs tagTable), tagTable, watchTable, technologyObject or device.";

        private static McpToolParameter[] MuObjectParams()
        {
            return new[]
            {
                Param("path", PMuSessionPath),
                Param("objectType", PMuObjectType),
                Param("name", "Object name (tag name for objectType tag)."),
                Param("device", "Station or PLC; optional with one PLC."),
                Param("groupPath", "Optional PLC folder."),
                Param("tagTable", "PLC tag table of the tag (objectType tag)."),
                Param("objects", "JSON array of {objectType, name, device, groupPath, tagTable}.")
            };
        }

        private static McpToolDefinition BuildTiaMultiuserTool()
        {
            return new McpToolDefinition(
                "TiaMultiuser",
                "Multiuser Engineering: project servers, server projects, local/exclusive sessions, server project view, locks, "
                + "markings, commit. Login once per TIA version in the TIA UI; remote servers need the Read or Write tick in TiaMcpXE. "
                + "Save/close with TiaProject. Guide: " + McpServerInstructions.MultiuserResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "serverList",
                        MuPrefix + "server.list",
                        "list project servers",
                        "List the project server connections of this TIA Portal version (TiaPortal.ProjectServers), including the local "
                        + "project server. Returns: servers[] (alias, host, port, protocol, local, allowedRead, allowedWrite).",
                        Req()),
                    Op(
                        "serverCreate",
                        MuPrefix + "server.create",
                        "add server connection",
                        "Add a project server connection (ProjectServerComposition.Create). protocol defaults to Https; Http only on "
                        + "request. port defaults to 8735. Returns: created, server.",
                        Req("alias", "host"),
                        Param("alias", "Name of the connection, e.g. ProjectServer1."),
                        Param("host", "Host name of the server, e.g. server.example (an http(s):// prefix or :port is taken over)."),
                        Param("port", "Optional port, default 8735."),
                        Param("protocol", "Optional Https (default) or Http.")),
                    Op(
                        "serverSet",
                        MuPrefix + "server.set",
                        "edit server connection",
                        "Change host, port or protocol of a connection (SetHostName, SetPort, SetProtocol). Returns: updated, changed, server.",
                        Req("server"),
                        Param("server", PMuServer),
                        Param("host", "Optional new host name."),
                        Param("port", "Optional new port."),
                        Param("protocol", "Optional Https or Http.")),
                    DestructiveOp(
                        "serverDelete",
                        MuPrefix + "server.delete",
                        "delete server connection",
                        "Delete a project server connection of this TIA Portal version (ProjectServer.DeleteConnection); server projects "
                        + "and sessions on the server stay. Returns: deleted, server.",
                        Req("server"),
                        Param("server", PMuServer)),
                    Op(
                        "groupList",
                        MuPrefix + "group.list",
                        "list server groups",
                        "List the project server groups with their server projects (GetProjectServerGroups). Returns: groups[] (name, "
                        + "serverProjects).",
                        Req("server"),
                        Param("server", PMuServer)),
                    Op(
                        "projectList",
                        MuPrefix + "project.list",
                        "list server projects",
                        "List the server projects of a server or of one server group (GetServerProjects). Returns: serverProjects[] "
                        + "(name, serverAlias).",
                        Req("server"),
                        Param("server", PMuServer),
                        Param("group", "Optional server group.")),
                    Op(
                        "projectAdd",
                        MuPrefix + "project.add",
                        "add project to server",
                        "Upload a closed single-user project (.ap*) to the server or to a server group (AddProjectToServer); the "
                        + "local file stays. Openness cannot delete server projects. Needs the Write tick. Returns: added, serverProject.",
                        Req("server", "projectFile"),
                        Param("server", PMuServer),
                        Param("projectFile", "Absolute path of the closed .ap* project file."),
                        Param("group", "Optional server group.")),
                    ReadOnlyOp(
                        "lockState",
                        MuPrefix + "lock.get",
                        "lock state of server project",
                        "Whether a server project is locked and by whom (GetLockStateProvider, IsProjectLocked, GetLockOwner). An "
                        + "exclusive session holds the lock until it is deleted. Returns: isLocked, owner.",
                        Req("server", "serverProject"),
                        Param("server", PMuServer),
                        Param("serverProject", PMuServerProject)),
                    Op(
                        "sessionList",
                        MuPrefix + "session.list",
                        "list local sessions",
                        "List the local sessions of this Windows user on a server project (GetLocalSessions). Returns: sessions[] "
                        + "(sessionId, name, folder, mode, existsLocally).",
                        Req("server", "serverProject"),
                        Param("server", PMuServer),
                        Param("serverProject", PMuServerProject)),
                    Op(
                        "sessionCreate",
                        MuPrefix + "session.create",
                        "create local session",
                        "Create a local session in an existing folder (CreateLocalSession); it is written to <directory>\\<name>. "
                        + "mode Multiuser (default) works with markings and check-in from TIA Portal; Exclusive locks the whole server "
                        + "project and is committed with commit. Needs the Read tick, Exclusive the Write tick. Returns: created, session (sessionId, folder), "
                        + "lockState, next.",
                        Req("server", "serverProject", "name", "directory"),
                        Param("server", PMuServer),
                        Param("serverProject", PMuServerProject),
                        Param("name", "Session name (folder name)."),
                        Param("directory", "Existing local folder for the session."),
                        Param("mode", "Optional Multiuser (default) or Exclusive.")),
                    DestructiveOp(
                        "sessionDelete",
                        MuPrefix + "session.delete",
                        "delete local session",
                        "Remove a local session of this Windows user from the server (DeleteLocalSessionFromServer); changes that are "
                        + "not checked in (or committed) are lost, server data stays. Deleting an exclusive session releases the lock. "
                        + "The local folder cannot be connected again afterwards: without deleteLocalFolder the call changes nothing and "
                        + "returns USER_DECISION_REQUIRED; ask the user, never choose. Needs the Read tick, an exclusive session the "
                        + "Write tick. Returns: deleted, session, localFolderDeleted, localFolder, freedBytes, lockState, warning.",
                        Req("server", "serverProject", "session"),
                        Param("server", PMuServer),
                        Param("serverProject", PMuServerProject),
                        Param("session", "sessionId, session name or session folder (TiaMultiuser(sessionList))."),
                        Param("deleteLocalFolder", PMuDeleteLocalFolder)),
                    Op(
                        "sessionOpen",
                        MuPrefix + "session.open",
                        "open local or exclusive session",
                        "Open a local or exclusive session (LocalSessions.Open); TIA opens one project or session per instance. The "
                        + "other tools then work on it like on a project. Returns: opened, session (kind, upToDate, markingCount).",
                        Req("session"),
                        Param("session", "Session folder (from sessionCreate) or its .als* file.")),
                    Op(
                        "serverProjectOpen",
                        MuPrefix + "server_project.open",
                        "open server project view",
                        "Open the server project itself through a local session (LocalSessions.OpenServerProject); it locks the server "
                        + "project. Changes are committed with commit; TiaProject(save) is not possible there. Needs the Write tick. "
                        + "Returns: opened, session.",
                        Req("session"),
                        Param("session", "Folder of a local session of the server project, or its .als* file.")),
                    ReadOnlyOp(
                        "sessionState",
                        MuPrefix + "session.state",
                        "state of open session",
                        "State of the open Multiuser session: kind (localSession, exclusiveSession, serverProject), upToDate "
                        + "(IsUptoDate), modified, markingCount, conflictCount, canSave, canCommit.",
                        Req(),
                        Param("path", PMuSessionPath)),
                    Op(
                        "markingList",
                        MuPrefix + "marking.list",
                        "list markings",
                        "Markings of the open session (MarkingService.GetMarkings): AllMarkings and ConflictedMarkings with the "
                        + "MarkState of each object. Returns: markings[], conflicts[] (object, markState).",
                        Req(),
                        Param("path", PMuSessionPath),
                        Param("conflictsOnly", "Optional true lists only conflicts.")),
                    ReadOnlyOp(
                        "markState",
                        MuPrefix + "marking.state",
                        "mark state of objects",
                        "Whether objects are markable and their MarkState (GetMarkStateInfo): IsUptoDate, IsMarkedByMe, "
                        + "IsMarkedByOthers. Returns: items[] (object, isMarkable, markState).",
                        Req(),
                        MuObjectParams()),
                    Op(
                        "mark",
                        MuPrefix + "marking.mark",
                        "mark objects",
                        "Mark objects in a local session (MarkingService.MarkObjects) before changing them; every object is checked "
                        + "first and objects that are not markable are reported in refused instead of failing the call. Needs TIA "
                        + "Portal V20 or newer and the Write tick. Returns: marked, refused, upToDate.",
                        Req(),
                        MuObjectParams()),
                    Op(
                        "unmark",
                        MuPrefix + "marking.unmark",
                        "unmark objects",
                        "Remove markings of objects in a local session (MarkingService.UnmarkObjects); not markable objects are "
                        + "reported in refused. Needs TIA Portal V20 or newer and the Write tick. Returns: unmarked, refused, upToDate.",
                        Req(),
                        MuObjectParams()),
                    Op(
                        "commit",
                        MuPrefix + "commit",
                        "commit and close",
                        "Commit the server project view or an exclusive session to the server and close it (CloseAndCommit). Refused "
                        + "in a local session (check in from TIA Portal), when the session is not up to date, with conflicting "
                        + "markings or with a PLC online. An exclusive session is saved first; its lock stays until the session is "
                        + "deleted (deleteSession true deletes it right after the commit; then deleteLocalFolder is needed as in "
                        + "sessionDelete). Needs the Write tick. Returns: committed, revision, deletedSession, localFolderDeleted, lockState.",
                        Req("comment"),
                        Param("path", PMuSessionPath),
                        Param("comment", "Commit comment on the server."),
                        Param("deleteSession", "Optional true deletes an exclusive session after the commit (releases the lock)."),
                        Param("deleteLocalFolder", PMuDeleteLocalFolder + " Only with deleteSession true."))
                });
        }
    }
}
