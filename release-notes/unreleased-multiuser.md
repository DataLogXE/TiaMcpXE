## Multiuser Engineering (for the next version)

Merge this section into `release-notes/<Version>.md` of the next release; this file has no version number on purpose,
so it neither changes the version nor starts a release.

### New
- **`TiaMultiuser`**: the Multiuser functions of TIA Portal Openness in one tool. Project server connections
  (`serverList`, `serverCreate`, `serverSet`, `serverDelete`), server groups and projects (`groupList`, `projectList`,
  `projectAdd`), the lock state (`lockState`), local sessions (`sessionList`, `sessionCreate`, `sessionDelete`,
  `sessionOpen`, `serverProjectOpen`, `sessionState`), markings (`markingList`, `markState`, `mark`, `unmark`) and
  `commit`.
- **Three ways of working**, described in the guide `tia-mcp://docs/multiuser` and in four prompts: exclusive session
  with commit, server project view with commit, Multiuser local session with marking.
- `commit` works in the server project view and in exclusive sessions; it refuses sessions that are not up to date,
  conflicting markings and PLCs that are online, and `deleteSession` releases the lock of an exclusive session.
- `mark` and `unmark` check every object first and list the ones that cannot be marked instead of failing.
- **Allowed project servers** in *Settings > Safety settings*: changes on a remote project server need the server
  ticked; reading and the local project server need no tick.
- A certificate confirmation or project server login that TIA Portal or Windows shows during a Multiuser call is
  reported in `blockedBy` of the waiting call, instead of a silent wait.
- Clear error codes for Multiuser: `MULTIUSER_LOGIN_REQUIRED`, `MULTIUSER_SERVER_UNREACHABLE`,
  `MULTIUSER_PROJECT_LOCKED`, `MULTIUSER_SESSION_OUTDATED`, `MULTIUSER_NOT_MARKABLE`,
  `MULTIUSER_SERVER_PROJECT_NOT_OPEN`.

### Changed
- `TiaProject(list)` shows the kind of every open Multiuser project (`localSession`, `exclusiveSession`,
  `serverProject`) and whether it is up to date.
- `TiaProject(save)` refuses the server project view (commit instead); `TiaProject(close)` closes it only with
  `discardChanges`.
- `TiaProject(open)` on a Multiuser file points to `TiaMultiuser(sessionOpen)`.
- Every change in a Multiuser session carries one uniform notice (local session: check in from TIA Portal; server
  project view or exclusive session: commit).

### Notes
- Logins to a project server are stored per TIA Portal version: connect once in the TIA Portal user interface of every
  version you use, and confirm the server certificate when Windows asks for it.
- Tested end to end with TIA Portal V19, V20 and V21 against a Multiuser project server.
- TIA Portal V19 offers no server groups and no `MarkObjects`/`UnmarkObjects`; the version table shows it.
- Openness has no check-in for local sessions and cannot delete server projects.
