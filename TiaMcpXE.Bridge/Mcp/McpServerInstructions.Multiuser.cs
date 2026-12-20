// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Instructions partial: the guide for TiaMultiuser (Multiuser Engineering with a project server).</summary>
    public static partial class McpServerInstructions
    {
        public const string MultiuserResourceUri = "tia-mcp://docs/multiuser";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="MultiuserResourceUri"/>.</summary>
        public const string MultiuserGuideMarkdown =
            "## TiaMultiuser: Multiuser Engineering with a project server\r\n\r\n"
            + "A **project server** holds **server projects**. Engineers work in **local sessions** (copies of the server project in a "
            + "local folder) and check their changes in; an **exclusive session** locks the whole server project; the **server "
            + "project view** opens the server project itself through a local session. TiaMultiuser offers the Multiuser functions "
            + "of TIA Portal Openness (V19 to V21); every other tool works on an open session like on a project.\r\n\r\n"
            + "### Before you start\r\n\r\n"
            + "- **Connections are per TIA Portal version**: TiaMultiuser(serverList) shows those of the bound instance's version, "
            + "TiaMultiuser(serverCreate) adds one (Https and port 8735 by default).\r\n"
            + "- **Login**: Openness uses the login that the Windows user stored in the TIA Portal UI. Without it every server call "
            + "fails with MULTIUSER_LOGIN_REQUIRED: ask the user to connect to the server once in the TIA Portal UI of this version "
            + "and save the login. The server never enters credentials.\r\n"
            + "- **Allow list**: a remote server needs a tick in the TiaMcpXE window (settings menu, Project servers): Read for "
            + "groupList, projectList, lockState, sessionList, markings, markState and sessionCreate of a Multiuser session; "
            + "Write for projectAdd, sessionCreate Exclusive, serverProjectOpen, mark, unmark and commit; Delete for sessionDelete. serverList needs none, nor does the local project "
            + "server. Never edit the allow list for the user.\r\n"
            + "- **One project or session per TIA Portal instance**: close the open project first (TiaProject(close)) or use another "
            + "instance.\r\n"
            + "- **Certificate**: the first server call of a TIA Portal version can show the Windows dialog \"Confirm certificate\" (also for an "
            + "instance without user interface). The call waits until the user confirms the project server's own certificate; "
            + "waiting jobs report it in blockedBy. Confirming it once in the TIA Portal user interface of that version avoids it.\r\n"
            + "- An unreachable server blocks a call for about four minutes before MULTIUSER_SERVER_UNREACHABLE; long calls continue "
            + "as a job (TiaJob).\r\n\r\n"
            + "### The three ways of working\r\n\r\n"
            + "| Way | Open with | Change | Finish |\r\n"
            + "|---|---|---|---|\r\n"
            + "| Exclusive session (whole project locked for you) | sessionCreate mode Exclusive, sessionOpen | any tool, no marking | TiaProject(save), commit with comment (deleteSession true releases the lock) |\r\n"
            + "| Server project view (lock while open) | serverProjectOpen with a local session folder | any tool | commit with comment; TiaProject(save) is not possible |\r\n"
            + "| Multiuser local session (team work) | sessionCreate (mode Multiuser), sessionOpen | mark, then any tool | TiaProject(save); check in from TIA Portal (no Openness check-in) |\r\n\r\n"
            + "### Kinds and state\r\n\r\n"
            + "TiaProject(list) shows each open project with kind (project for single-user projects, localSession, exclusiveSession, serverProject) and "
            + "upToDate. TiaMultiuser(sessionState) adds modified, markingCount, conflictCount, canSave and canCommit. A session is "
            + "a folder <directory>\\<name> with a .als* file and the subfolders LS (local session) and SV (server project).\r\n\r\n"
            + "### Markings (local sessions)\r\n\r\n"
            + "- Markable: blocks, PLC data types, single PLC tags. Not markable: tag tables, folders, PLC software, devices and "
            + "device items. TiaMultiuser(mark) checks every object and reports the rest in refused.\r\n"
            + "- Changing an object marks it automatically; markings survive closing the session.\r\n"
            + "- Other sessions see markings only after the check-in in TIA Portal. Conflicts: markingList with conflictsOnly true.\r\n"
            + "- V19 has no MarkObjects, UnmarkObjects or IsMarkable (markState still works); V19 has no server groups.\r\n\r\n"
            + "### Commit\r\n\r\n"
            + "TiaMultiuser(commit) runs CloseAndCommit with a comment and returns the server revision. It is refused in a local "
            + "session, when the session is not up to date (MULTIUSER_SESSION_OUTDATED), with conflicting markings and with a PLC "
            + "online. The session is closed afterwards. An exclusive session keeps its lock until it is deleted: pass "
            + "deleteSession true or call sessionDelete.\r\n\r\n"
            + "### Closing and saving\r\n\r\n"
            + "- TiaProject(close) of a session with unsaved changes needs save true or discardChanges true; closing the server "
            + "project view without commit discards its changes and needs discardChanges true.\r\n"
            + "- TiaProject(save) saves a local or exclusive session; in the server project view use commit.\r\n\r\n"
            + "### Errors\r\n\r\n"
            + "| Code | Meaning | Way out |\r\n"
            + "|---|---|---|\r\n"
            + "| MULTIUSER_LOGIN_REQUIRED | no stored login for this server and version | the user logs in once in the TIA Portal UI |\r\n"
            + "| MULTIUSER_SERVER_UNREACHABLE | host, port, network or service | check the connection with serverList |\r\n"
            + "| MULTIUSER_PROJECT_LOCKED | exclusive session of someone, or conflicting markings | lockState shows the owner |\r\n"
            + "| MULTIUSER_SESSION_OUTDATED | the session lags behind the server | update it in TIA Portal |\r\n"
            + "| MULTIUSER_NOT_MARKABLE | the object cannot be marked | markState; mark the objects inside |\r\n"
            + "| MULTIUSER_SERVER_PROJECT_NOT_OPEN | commit in a local session | serverProjectOpen or check in from TIA Portal |\r\n"
            + "| PERMISSION_DENIED | remote server not ticked for Read, Write or Delete | ask the user to tick it |\r\n\r\n"
            + "Openness cannot delete server projects or check in local sessions; both stay manual in TIA Portal or on the server.\r\n";
    }
}
