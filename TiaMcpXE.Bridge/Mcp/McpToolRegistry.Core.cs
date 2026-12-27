// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaServer, TiaInstance, TiaProject, TiaProjectSecurity.</summary>
    public static partial class McpToolRegistry
    {
        /// <summary>Dispatcher-native method of TiaServer(docs): documentation guides without resources/read.</summary>
        public const string DocsMethod = DispatcherMethodPrefix + "docs";

        private static McpToolDefinition BuildTiaServerTool()
        {
            return new McpToolDefinition(
                "TiaServer",
                "Bridge diagnostics without a TIA Portal process: liveness, status snapshot, Openness version.",
                requiresAttachedSession: false,
                operations: new[]
                {
                    ReadOnlyOp(
                        "transcriptExport",
                        "server.transcript.export",
                        "export call transcript",
                        "Write every recorded call of one MCP client on one TIA instance into one JSON file (oldest first): tool, "
                        + "operation, arguments (secrets redacted), the result text the client received, error, defaults, "
                        + "notices and timings, to review and optimize the work. The server records all calls continuously "
                        + "under %LOCALAPPDATA%\\DataLogXE\\TiaMcpXE\\logs\\transcripts (one file per client and instance and day). "
                        + "Returns: path, callCount, sourceFiles.",
                        Req(),
                        Param("client", "Optional client: self (default, the calling client), all, or part of a client name as shown in the activity log."),
                        Param("processId", "Optional TIA Portal process id or label; default the instance this client is bound to; all for every instance."),
                        Param("days", "Optional number of days back, default 7.")),
                    ReadOnlyOp(
                        "callStats",
                        "server.call.stats",
                        "evaluate recorded calls",
                        "Evaluate the recorded calls (the same records as transcriptExport): error rate, errors the client "
                        + "corrected (same tool and operation succeeded within the next " + McpCallStatistics.CorrectionWindow
                        + " calls of that client), errors not retried, INTERNAL_ERROR occurrences, error codes, the most failing "
                        + "operations, and per operation class (read, write, destructive) the median, p95 and maximum duration "
                        + "with the server's own share (duration minus TIA execution and queue time). Calls that became jobs "
                        + "are counted but left out of the timings. Returns: callCount, errorRatePercent, correctionRatePercent, "
                        + "internalErrorCount, timings[].",
                        Req(),
                        Param("client", "Optional client: self (default, the calling client), all, or part of a client name as shown in the activity log."),
                        Param("processId", "Optional TIA Portal process id or label; default all instances."),
                        Param("days", "Optional number of days back, default 7.")),
                    ReadOnlyOp(
                        "diagnosticsPackage",
                        "server.diagnostics.package",
                        "write diagnostics ZIP",
                        "Write the server log, the worker logs and the call transcripts (secrets redacted) of the last minutes "
                        + "into one ZIP file under %TEMP%\\TiaMcpXE\\diagnostics, each file cut to the window, with manifest.json "
                        + "(server version, machine, installed TIA versions, instances with clients and workers). For bug reports; "
                        + "works without a TIA session. Returns: path, bytes, windowStart, files[].name, files[].lines, skipped.",
                        Req(),
                        Param("minutes", "Optional time window in minutes, default 60, at most 10080 (7 days).")),
                    Op(
                        "ping",
                        "server.ping",
                        "liveness check",
                        "Lightweight liveness check; returns a small pong payload. Does not require a TIA Portal process or attach.",
                        Req()),
                    Op(
                        "status",
                        "server.status",
                        "bridge status snapshot",
                        "Bridge and TIA session snapshot: state, bridgeReady, sessionConnected, processId, sessionGuidance, "
                        + "openProjectCount, opennessGroupMember (false: the Windows user is not in the group Siemens TIA Openness; "
                        + "opennessGroupGuidance says what to do), dialog handler fields "
                        + "(confirmationHandlerAttached, confirmationAutoAcknowledge, confirmationPreferredResult, "
                        + "confirmationEventsHandled for Confirmation and Notification auto-ack, opennessAccessDialogWatcherActive), "
                        + "and related fields. "
                        + "Works without an attached portal session. Dialog guide: "
                        + McpServerInstructions.DialogsResourceUri + ".",
                        Req()),
                    Op(
                        "versionInfo",
                        "tia.version.info",
                        "Openness version",
                        "Openness assembly version, activeDll, bridgeReady, sessionConnected. Needs bridgeReady (Openness loaded) "
                        + "but no attached TIA process.",
                        Req()),
                    ReadOnlyOp(
                        "docs",
                        DocsMethod,
                        "read documentation guide",
                        "Returns the Markdown of a documentation guide (the same text as resources/read on tia-mcp://docs/...), "
                        + "for clients that cannot read MCP resources. Without uri it lists every guide with uri, name and "
                        + "description. Works without Openness and without a TIA process. Returns: uri, markdown (or count, "
                        + "items[].uri).",
                        Req(),
                        Param("uri", "Optional guide URI such as tia-mcp://docs/hmi-unified, or its last segment (hmi-unified); omit to list the guides."))
                });
        }

        private static McpToolDefinition BuildTiaInstanceTool()
        {
            return new McpToolDefinition(
                "TiaInstance",
                "TIA Portal OS process control (Openness TiaPortal) per MCP client: discover running instances, bind this "
                + "client to one (attach, acquire a free one, start, use), inspect, release, lock or end it. Several clients "
                + "may work at the same time, each on its own instance; calls on different instances run in parallel. "
                + "Guide: " + McpServerInstructions.ConnectionResourceUri + ".",
                requiresAttachedSession: false,
                operations: new[]
                {
                    Op(
                        "list",
                        "tia.instance.list",
                        "running TIA processes",
                        "List running Siemens TIA Portal processes of all installed versions (no attach): processId, version "
                        + "(e.g. V21, from the executable), mode, projectPath (Openness process ProjectPath), boundClients, isMine, "
                        + "free (no project, no client), otherOpennessClients, queueDepth, status (idle | busy | notResponding | "
                        + "released | notAttached), lease, label, orphaned (instance the server started whose client vanished without release while "
                        + "a project had unsaved changes: take it over with attach, then release with save). "
                        + "Returns: count, items[].processId, items[].version, items[].free, items[].status, items[].workerState, boundProcessId, restoredBindingProcessId (binding from before a server restart).",
                        Req()),
                    ReadOnlyOp(
                        "versions",
                        "tia.instance.versions",
                        "installed TIA versions",
                        "Installed TIA Portal versions with Openness, the default version of this server and the running "
                        + "processes per version (no Openness call, no attach). Every TIA session runs in its own worker process "
                        + "with the Openness of its version, so instances of different versions work side by side. "
                        + "Returns: defaultVersion, preferredVersion, items[].version, items[].layout, items[].isDefault, "
                        + "items[].runningProcessIds, items[].capabilities (what the version can do, one sentence).",
                        Req()),
                    ReadOnlyOp(
                        "capabilities",
                        "tia.instance.capabilities",
                        "what a TIA version can do",
                        "What this server can do with one TIA Portal version, measured against the Openness API of that version: "
                        + "per tool level full or partial; partial tools list under unavailable the operations (or the part of "
                        + "them, see scope) the version lacks and the version that has them; all other operations work. "
                        + "Without version: the version of the bound instance, else the preferred (highest installed) one. "
                        + "No TIA process needed. Returns: version, summary, tools[].tool, tools[].level, tools[].unavailable[], "
                        + "features[].id, features[].available, features[].since.",
                        Req(),
                        Param("version", "Optional TIA Portal version, e.g. V20.")),
                    Op(
                        "attach",
                        "tia.instance.attach",
                        "bind to process",
                        "Attach to a running TIA Portal process and bind this client to it; other clients keep their own "
                        + "instance. Clients attached to the same process share it. May show the Openness access dialog on the "
                        + "first attach. After success, info shows sessionConnected: true.",
                        Req(),
                        Param("processId", "Process id from the list operation (integer as string), or a label set earlier; required unless label names a labeled process."),
                        Param("timeoutMs", "Optional attach timeout in milliseconds; default 5000."),
                        Param("label", "Optional name for this TIA process (not a number), shown in list; any client can then pass it instead of the process id (processId, instance), e.g. to bind again after a reconnect.")),
                    Op(
                        "acquire",
                        "tia.instance.acquire",
                        "bind free or new instance",
                        "Bind this client to a free TIA Portal instance (no open project, no other client, no other Openness "
                        + "client; Openness process ProjectPath and AttachedSessions; no label, since a labelled instance belongs "
                        + "to whoever named it and is reached by its label with attach), or start a new one when none is free. "
                        + "Preferred way to get an own instance when several clients work at the same time.",
                        Req(),
                        Param("version", "TIA Portal version, e.g. V21 (TiaInstance(versions); preferredVersion is the highest installed). Without it the call fails with VERSION_REQUIRED and lists the options."),
                        Param("withUserInterface", "Optional: true (default) for an instance with UI, false for headless."),
                        Param("label", "Optional name for this TIA process (not a number), shown in list; any client can then pass it instead of the process id (processId, instance), e.g. to bind again after a reconnect.")),
                    Op(
                        "start",
                        "tia.instance.start",
                        "start new instance",
                        "Start a new TIA Portal instance via Openness (new TiaPortal with a portal mode) and bind this client to it. "
                        + "Prefer acquire, which reuses free instances. Default withUserInterface true (UI); set false only when "
                        + "headless is explicitly requested.",
                        Req(),
                        Param("version", "TIA Portal version, e.g. V21 (TiaInstance(versions); preferredVersion is the highest installed). Without it the call fails with VERSION_REQUIRED and lists the options."),
                        Param("withUserInterface", "Optional: true (default) starts with UI, false without."),
                        Param("label", "Optional name for this TIA process (not a number), shown in list; any client can then pass it instead of the process id (processId, instance), e.g. to bind again after a reconnect.")),
                    ReadOnlyOp(
                        "use",
                        "tia.instance.use",
                        "switch bound instance",
                        "Bind this client to a TIA Portal process the server is already attached to (see list, attachedByServer), "
                        + "without a new Openness attach. Use attach for processes the server does not hold yet.",
                        Req(),
                        Param("processId", "Process id from the list operation (integer as string), or a label set earlier; required unless label names a labeled process."),
                        Param("label", "Optional name for this TIA process (not a number), shown in list; any client can then pass it instead of the process id (processId, instance), e.g. to bind again after a reconnect.")),
                    Op(
                        "disconnect",
                        "tia.instance.disconnect",
                        "release binding",
                        "Release this client's binding; the TIA process keeps running. The server detaches only when no other "
                        + "client uses the instance; an instance the server started stays running as a free instance for acquire. "
                        + "Auto-attach stays off for this client until it binds again.",
                        Req()),
                    Op(
                        "release",
                        "tia.instance.release",
                        "finish work on instance",
                        "End this client's work on its bound instance. An instance the server started and no other client uses "
                        + "is closed: its projects are saved (save true) or their changes discarded (save false), then TIA Portal "
                        + "ends. With unsaved changes and no save, PROJECT_UNSAVED and nothing is released. An instance shared "
                        + "with other clients or not started by the server stays open; only the binding ends (like disconnect). "
                        + "Returns: released, processId, closed, projects[].path, projects[].saved, projects[].discarded.",
                        Req(),
                        Param("save", "true saves, false discards unsaved changes of an instance the server started; needed only when there are unsaved changes.")),
                    DestructiveOp(
                        "terminate",
                        "tia.instance.terminate",
                        "end TIA process",
                        "End the bound (or given) TIA Portal process. Refused with SESSION_IN_USE while other clients are bound "
                        + "unless force is true; sessions with the caller's client name that made no call for two minutes (earlier "
                        + "sessions of a script) do not count. Refused with PROJECT_UNSAVED while a project has unsaved changes, unless "
                        + "force is true. Foreign (not server-started) instances require force: true.",
                        Req(),
                        Param("processId", "Optional process id; default: the instance bound to this client."),
                        Param("force", "Set true to end an instance other clients use, or to force-kill a foreign instance.")),
                    Op(
                        "lock",
                        "tia.instance.lock",
                        "take write lease",
                        "Take the write lease of the bound (or given) instance: changes of other clients on it fail with "
                        + "LEASE_HELD (reads stay allowed) until unlock, expiry, or this client ends. Every call of the holder "
                        + "renews it. Use before longer edit sequences when other clients share the instance.",
                        Req(),
                        Param("processId", "Optional process id; default: the instance bound to this client."),
                        Param("ttlSeconds", "Optional lease lifetime in seconds without calls; default 600, max 14400.")),
                    Op(
                        "unlock",
                        "tia.instance.unlock",
                        "release write lease",
                        "Release this client's write lease (of one instance, or all of its leases when processId is omitted). "
                        + "With force and processId it also releases another client's lease whose holder made no call for 5 "
                        + "minutes, e.g. this session's own lease from before a reconnect. Returns: unlocked, processIds, "
                        + "releasedFromOtherClients.",
                        Req(),
                        Param("processId", "Optional process id; default: all leases of this client."),
                        Param("force", "Optional true with processId: also release another client's lease that has been idle for 5 minutes.")),
                    Op(
                        "info",
                        "tia.instance.info",
                        "session state",
                        "Bridge and session state: state, activeDll, bridgeReady, sessionConnected, processId, ownedByBridge, mode, "
                        + "sessionGuidance, openProjectCount, confirmationHandlerAttached, confirmationAutoAcknowledge, "
                        + "confirmationPreferredResult, confirmationEventsHandled (Confirmation and Notification auto-ack count), "
                        + "opennessAccessDialogWatcherActive, opennessAccessDialogAutoConfirm (development switch only), tiaStatus (state notAttached | idle | busy | released | notResponding, summary, projects, busyOperation, lastCall; read without a TIA call, check it before starting work). "
                        + "Returns: bridgeReady, sessionConnected, sessionGuidance, openProjectCount. Dialog guide: "
                        + McpServerInstructions.DialogsResourceUri + ".",
                        Req())
                });
        }

        private static McpToolDefinition BuildTiaProjectTool()
        {
            return new McpToolDefinition(
                "TiaProject",
                "TIA project lifecycle in the attached session: enumerate open projects, create, open, save, close, "
                + "compile, archive (.zap*), and retrieve. Use TiaProject(archive/retrieve) for .zap* â€” not generic zip "
                + "unless explicitly requested. Workflow guide: " + McpServerInstructions.GettingStartedResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        "tia.project.list",
                        "open projects",
                        "List projects currently open in the attached TIA Portal (index, name, path per item), including "
                        + "Multiuser local sessions (TiaPortal.LocalSessions) after single-user projects. "
                        + "Use path or index as the project key for other tools; save/close act on the local session. "
                        + "Returns: count, items[].path, items[].name, items[].kind (project | localSession | exclusiveSession | serverProject), items[].upToDate (Multiuser sessions: IsUptoDate), "
                        + "items[].unsavedChanges (ProjectBase.IsModified; null when TIA does not report it). When the project was last "
                        + "saved and what the saved files hold: TiaProjectFile(readState) with items[].path.",
                        Req()),
                    Op(
                        "create",
                        "tia.project.create",
                        "create project",
                        "Create a new TIA project on disk (Openness ProjectComposition).",
                        Req("directory", "name"),
                        Param("directory", "Parent directory for the new project folder."),
                        Param("name", "Project name (folder and .ap* base name).")),
                    Op(
                        "open",
                        "tia.project.open",
                        "open project file",
                        "Open a TIA project from its .ap* file; afterwards it appears in the list operation. "
                        + "Fails before Openness if the .ap* file does not exist on disk. A protected project (UMAC) needs user and "
                        + "password: they go to Open(FileInfo, UmacDelegate). TiaProjectFile(probe) tells the TIA version of a file "
                        + "before it is opened (upgrade needed or not), and TiaProjectFile(structure | content | search) answers "
                        + "questions about a project without opening it. Returns: opened, path, usedUpgrade, credentialsRequested.",
                        Req("path"),
                        Param("path", "Full path to the project .ap* file."),
                        Param("upgrade", "Set true to use OpenWithUpgrade for older project versions."),
                        Param("user", "Optional UMAC user for a protected project, e.g. the user of TiaUmacUser(projectProtect)."),
                        Param("password", "Password of user."),
                        Param("userType", "Optional Project (project user, default) or Global (UMC user).")),
                    ReadOnlyOp(
                        "compatibility",
                        "tia.project.compatibility",
                        "check another TIA version",
                        "Could the open project be built in another TIA Portal version? Lists every station with the catalog types "
                        + "(order number and firmware) of its modules, the operations of this server the target version lacks "
                        + "(e.g. TiaNetwork(hmiConnectionIntegrate) needs V21), and whether a project file can be opened there. When "
                        + "an instance of the target version is attached (TiaInstance(start) with version, no project needed) its "
                        + "hardware catalog is asked for every type: known, or alternatives with another firmware; about 20 s per "
                        + "type, long runs return jobId (TiaJob). Returns: projectVersion, stations[].types[], "
                        + "unavailableOperations[], hardwareCatalog.types[].known.",
                        Req("targetVersion"),
                        Param("path", PProject),
                        Param("targetVersion", "TIA Portal version to check against, e.g. V20 (TiaInstance(versions))."),
                        Param("maxTypes", "Optional maximum number of module types asked in the target catalog; default 40, 0 skips the catalog.")),
                    ReadOnlyOp(
                        "settingsGet",
                        "tia.project.portal_settings.get",
                        "TIA Portal settings",
                        "Read the TIA Portal settings Openness offers (TiaPortal.SettingsFolders), e.g. General (SearchInProject, "
                        + "UserInterfaceLanguage) and VCI (ProjectLanguageImportOptions). Returns: folders[].settings[] (name, value, writable).",
                        Req(),
                        Param("folder", "Optional folder name, e.g. General or VCI.")),
                    Op(
                        "settingSet",
                        "tia.project.portal_settings.set",
                        "change TIA Portal setting",
                        "Change one TIA Portal setting of this user's installation (not of the project); value is converted to the "
                        + "setting's type (true/false, culture such as en-US, number or enum name such as ActivateInactiveCultures). "
                        + "Returns: changed, previousValue, value.",
                        Req("folder", "setting", "value"),
                        Param("folder", "Settings folder, e.g. General or VCI."),
                        Param("setting", "Setting name from settingsGet."),
                        Param("value", "New value.")),
                    Op(
                        "languageGet",
                        "tia.project.language.get",
                        "project languages",
                        "Read the project languages (Project.LanguageSettings). Returns: activeLanguages, editingLanguage, "
                        + "referenceLanguage, availableLanguageCount.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "languageSet",
                        "tia.project.language.set",
                        "change project languages",
                        "Add or remove active project languages (ActiveLanguages.Add/Remove) and set the editing or reference "
                        + "language; an inactive editing or reference language becomes active (listed in added). A removal "
                        + "TIA declines (Remove returns false) is listed in notRemoved. Texts in a new "
                        + "language start empty. Returns: activeLanguages, editingLanguage, referenceLanguage, added, removed.",
                        Req(),
                        Param("path", PProject),
                        Param("add", "Optional cultures to add, comma-separated, e.g. de-DE."),
                        Param("remove", "Optional active cultures to remove, comma-separated."),
                        Param("editingLanguage", "Optional culture for the editing language, e.g. de-DE."),
                        Param("referenceLanguage", "Optional culture for the reference language.")),
                    ReadOnlyOp(
                        "textsExport",
                        "tia.project.texts.export",
                        "export project texts",
                        "Export the project texts (every multilingual text: comments, titles, alarm texts, text list entries, "
                        + "...) to an .xlsx file for translation via ProjectBase.ExportProjectTexts, one target language per file. Edit "
                        + "the target language column and bring them back with textsImport. Returns: exported, path, "
                        + "sourceLanguage, targetLanguage.",
                        Req("targetPath"),
                        Param("path", PProject),
                        Param("targetPath", "Absolute path of the .xlsx file to write."),
                        Param("sourceLanguage", "Optional source culture; default the reference language."),
                        Param("targetLanguage", "Optional target culture; default the only other active language, in a one-language project the source language."),
                        Param("overwrite", "Optional true replaces an existing file.")),
                    Op(
                        "textsImport",
                        "tia.project.texts.import",
                        "import project texts",
                        "Import project texts from an .xlsx file in the textsExport layout (ProjectBase.ImportProjectTexts); "
                        + "texts are matched by the file's reference column. Returns: imported, state (Info, Warning, Error), "
                        + "logPath (TIA's import log), updateSourceLanguage.",
                        Req("sourcePath"),
                        Param("path", PProject),
                        Param("sourcePath", "Absolute path of the .xlsx file."),
                        Param("updateSourceLanguage", "Optional true also writes the source language column.")),
                    Op(
                        "save",
                        "tia.project.save",
                        "save project",
                        "Save an open project to disk (Openness Project.Save).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "close",
                        "tia.project.close",
                        "close project",
                        "Close an open project. Openness itself drops unsaved changes without asking, so a project with "
                        + "unsaved changes (ProjectBase.IsModified) is refused with PROJECT_UNSAVED unless save or "
                        + "discardChanges says what to do. Returns: closed, unsavedChanges, saved, discardedChanges.",
                        Req("path"),
                        Param("path", PPath),
                        Param("save", "Optional true saves unsaved changes before closing."),
                        Param("discardChanges", "Optional true closes and drops unsaved changes.")),
                    Op(
                        "compile",
                        "tia.project.compile",
                        "compile project",
                        "Compile/build the open project in the attached session. The bridge auto-acknowledges Openness Confirmation "
                        + "and Notification events when enabled (see " + McpServerInstructions.DialogsResourceUri + "). F-CPU safety errors may still "
                        + "require TiaProjectSecurity(safetySessionLogin). For PLC programs only prefer TiaPlcSoftware(compile). Returns: state, "
                        + "errorCount, warningCount, items[].device, items[].messages[] (path, state, description).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "archive",
                        "tia.project.archive",
                        "archive to file",
                        "Archive an open project to a compressed .zap* file via Openness. Preferred when the user asks to "
                        + "archive, compress, or pack a project â€” not generic zip tools unless explicitly requested. An "
                        + "existing archive file is ALREADY_EXISTS (overwrite replaces it); a project with unsaved changes is "
                        + "PROJECT_UNSAVED, because TIA archives only saved projects (save saves it first). Returns: archived, "
                        + "sourcePath, archivePath, saved (true when this call saved the project first; false when nothing was "
                        + "to save).",
                        Req("archivePath"),
                        Param("path", PProject),
                        Param("archivePath", "Output .zap* archive file path."),
                        Param("overwrite", "Optional true replaces an existing archive file."),
                        Param("save", "Optional true saves unsaved changes before archiving.")),
                    Op(
                        "retrieve",
                        "tia.project.retrieve",
                        "retrieve from .zap*",
                        "Retrieve a compressed project archive (.zap*) via ProjectComposition.Retrieve. Preferred when the user "
                        + "asks to unpack, extract, or restore â€” not generic zip tools unless explicitly requested. Before retrieve, "
                        + "reads the project Name from archive XML and fails if that folder already exists under targetDirectory. "
                        + "Waits briefly after success so filesystem writes settle. To check an archive first, or to read it without "
                        + "retrieving, TiaProjectFile(probe | verify | structure | compare) takes the .zap* file directly. "
                        + "Returns: retrieved, targetDirectory, name, expectedFilePath, path.",
                        Req("archivePath", "targetDirectory"),
                        Param("archivePath", "Path to the .zap* project archive file."),
                        Param("targetDirectory", "Directory to retrieve the project into."),
                        Param("name", "Optional; Openness Retrieve keeps the project name stored in the archive, so another name is rejected with OPERATION_NOT_SUPPORTED."),
                        Param("user", "Optional UMAC user for a protected project (Retrieve with UmacDelegate)."),
                        Param("password", "Password of user."),
                        Param("userType", "Optional Project (project user, default) or Global (UMC user).")),
                    ReadOnlyOp(
                        "systemDiagnosticsExport",
                        "tia.hw.system_diagnostics.export",
                        "export system diagnostics settings",
                        "Export the project's system diagnostics settings (alarm categories and texts) to a new .dat file via "
                        + "GetService<SystemdiagnosticsSettingsDataProvider>().Export; existing files are not overwritten. "
                        + "Returns: path, state.",
                        Req("targetPath"),
                        Param("path", PProject),
                        Param("targetPath", "Absolute path of the new .dat file.")),
                    DestructiveOp(
                        "systemDiagnosticsImport",
                        "tia.hw.system_diagnostics.import",
                        "import system diagnostics settings",
                        "Import system diagnostics settings from a .dat file via SystemdiagnosticsSettingsDataProvider.Import, "
                        + "replacing the project settings. Returns: path, state.",
                        Req("sourcePath"),
                        Param("path", PProject),
                        Param("sourcePath", "Absolute path of the .dat file.")),
                    ReadOnlyOp(
                        "graphicList",
                        "tia.project.graphic.list",
                        "list project graphics",
                        "List the project graphics (GraphicsProvider.Graphics from V21, Project.Graphics in V19 and V20), the images that "
                        + "WinCC screens, graphic views, buttons and graphic lists reference by name. Returns: count, items[].name.",
                        Req(),
                        Param("path", PProject),
                        Param("nameFilter", PNameFilter)),
                    ReadOnlyOp(
                        "graphicExport",
                        "tia.project.graphic.export",
                        "export project graphics",
                        "Export one project graphic (name) or all via MultiLingualGraphic.Export: <name>.xml per graphic plus "
                        + "the image of every language in the \"<name>.xml files\" folder TIA creates next to it, unchanged in "
                        + "format and resolution. A previous export of the same name is replaced. Returns: exportDir, "
                        + "items[].xmlPath, items[].files[].",
                        Req("exportDir"),
                        Param("path", PProject),
                        Param("name", "Optional graphic name; default all graphics."),
                        Param("exportDir", "Target directory; created if missing."),
                        Param("exportMode", PExportMode)),
                    Op(
                        "graphicImport",
                        "tia.project.graphic.import",
                        "import project graphic",
                        "Import a project graphic via MultiLingualGraphicComposition.Import(FileInfo, ImportOptions): either an "
                        + "XML file from graphicExport (with its files folder) or a plain image (png, jpg, bmp, gif, ico, svg, "
                        + "emf, wmf, tif), for which the server writes the XML with the image as default image (all languages). "
                        + "Afterwards the name can be used, e.g. in a Unified graphic view or graphic list. ImportOptions "
                        + "Override (default) replaces a graphic of the same name. Returns: imported, count, names[].",
                        Req("sourcePath"),
                        Param("path", PProject),
                        Param("sourcePath", "Absolute path of the .xml file from graphicExport or of an image file."),
                        Param("name", "Optional graphic name for an image file; default the file name without extension."),
                        Param("importMode", PImportMode)),
                    DestructiveOp(
                        "graphicDelete",
                        "tia.project.graphic.delete",
                        "delete project graphic",
                        "Delete one project graphic with all its language versions via MultiLingualGraphic.Delete(). Screens "
                        + "and lists that reference it lose the image. Returns: deleted, name.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", "Project graphic name (graphicList)."))
                });
        }

        private const string WebserverPermissionsDescription =
            "Optional WebserverUserPermissions flags, comma-separated, e.g. ReadTag, ModifyTag, DoDiagnosis, "
            + "ChangeOperatingMode, ReadFiles; default None.";

        private static McpToolDefinition BuildTiaProjectSecurityTool()
        {
            const string safetyResolution =
                "Resolution: PlcSoftware.GetService SafetyAdministration, else PlcSafetyUnit via PlcUnitProvider/UnitGroup.SafetyUnits; "
                + "fails if the device has no fail-safe PLC software. Offline project protection only, not online F-CPU protection.";

            const string masterSecretGuide = McpServerInstructions.PlcMasterSecretResourceUri;
            const string certificatesGuide = McpServerInstructions.PlcCertificatesResourceUri;

            return new McpToolDefinition(
                "TiaProjectSecurity",
                "Project security: CPU confidential PLC configuration (Master Secret, checkbox Protect confidential PLC "
                + "configuration data; guide: " + masterSecretGuide + "), CPU certificates via LocalCertificateManager "
                + "and WebserverCertificate assignment (guide: " + certificatesGuide + "; not OPC-UA server certificates), "
                + "password policy (PasswordPolicyConfigurator), and fail-safe offline safety program administration "
                + "(SafetyAdministration). Safety ops require an F-CPU / fail-safe PlcSoftware on the device; call "
                + "safetySessionLogin before hardware edits when the project is safety-protected.",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "passwordPolicyGet",
                        "tia.project.password_policy.get",
                        "read password policy",
                        "Read the project password policy: complexity, aging, reuse. Requires a UMAC/password-policy context "
                        + "where Openness exposes this service.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "passwordPolicySet",
                        "tia.project.password_policy.set",
                        "update password policy",
                        "Apply partial updates to the password policy: only passed fields are set; at least one policy field is required. "
                        + "Invalid ranges surface PasswordPolicySettingsException as error text.",
                        Req(),
                        Param("path", PProject),
                        Param("includesLowerCaseAndUpperCaseCharacters", "Require upper and lower case: true/false."),
                        Param("minimumLength", "Minimum password length (integer as string)."),
                        Param("minimumNumericCharacterLength", "Minimum count of numeric characters."),
                        Param("minimumSpecialCharacterLength", "Minimum count of special characters."),
                        Param("enablePasswordAging", "Enable password expiry: true/false."),
                        Param("passwordValidity", "Password validity period in days."),
                        Param("passwordValidityPrewarningTime", "Days before expiry to warn."),
                        Param("minimumUserPasswordsBlockedForReuse", "Number of prior passwords blocked for reuse.")),
                    Op(
                        "safetyPasswordIsSet",
                        "tia.project.safety.offline_program.password.is_set",
                        "safety password status",
                        "Read whether an offline safety program password is set (IsSafetyOfflineProgramPasswordSet). " + safetyResolution,
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist; omit for a single unit.")),
                    Op(
                        "safetyPasswordSet",
                        "tia.project.safety.offline_program.password.set",
                        "set safety password",
                        "Set the offline safety program password (SetSafetyOfflineProgramPassword with SecureString). " + safetyResolution,
                        Req("device", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist."),
                        Param("password", "New password; forwarded to TIA as SecureString.")),
                    DestructiveOp(
                        "safetyPasswordRevoke",
                        "tia.project.safety.offline_program.password.revoke",
                        "revoke safety password",
                        "Revoke the offline safety program password (RevokeSafetyOfflineProgramPassword). " + safetyResolution,
                        Req("device", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist."),
                        Param("password", "Current password; forwarded to TIA as SecureString.")),
                    Op(
                        "safetyRuntimeGroupList",
                        "tia.project.safety.runtime_group.list",
                        "list F-runtime groups",
                        "List the F-runtime groups of the safety program (SafetyAdministration.RuntimeGroups): main safety block "
                        + "and its instance DB, F-OB, maximum and warning cycle time (maximumCycleTimeUs, warnCycleTimeUs in microseconds), "
                        + "pre-/post-processing. An empty mainSafetyBlock "
                        + "explains the compile error \"does not have a valid main safety block\". Returns: count, runtimeGroups[].",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist.")),
                    Op(
                        "safetyRuntimeGroupCreate",
                        "tia.project.safety.runtime_group.create",
                        "create F-runtime group",
                        "Create an F-runtime group via SafetyAdministration.RuntimeGroups.Create: without mainSafetyBlock TIA "
                        + "creates the main safety FB and its instance DB; with mainSafetyBlock an existing F-FC, or an F-FB plus "
                        + "mainSafetyBlockInstanceDb, becomes the main safety block. Needs the Safety license and, with an "
                        + "F-password, TiaProjectSecurity(safetySessionLogin). Returns: created, runtimeGroup.",
                        Req("device", "name"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("name", "New F-runtime group name."),
                        Param("mainSafetyBlock", "Optional existing F-FC or F-FB that becomes the main safety block."),
                        Param("mainSafetyBlockInstanceDb", "Instance DB of the F-FB; required with an F-FB.")),
                    DestructiveOp(
                        "safetyRuntimeGroupDelete",
                        "tia.project.safety.runtime_group.delete",
                        "delete F-runtime group",
                        "Delete an F-runtime group via RuntimeGroup.Delete(); its main safety block, instance DB and F-OB stay in "
                        + "the program. Returns: deleted, name.",
                        Req("device", "name"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("name", "F-runtime group name.")),
                    Op(
                        "safetyRuntimeGroupSet",
                        "tia.project.safety.runtime_group.set",
                        "set F-runtime group",
                        "Set F-runtime group values from a JSON object: MaximumCycleTime and WarnCycleTime (microseconds), "
                        + "InfoDbName (existing RTGSysInfo DB), PreProcessingName, PostProcessingName (empty resets) and the F-OB "
                        + "attributes FOBNumber, FOBCycleTime, FOBPhaseShift, FOBPriority. Each value is reported on its own. "
                        + "Returns: setCount, results[], runtimeGroup.",
                        Req("device", "name", "attributes"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("name", "F-runtime group name."),
                        Param("attributes", "JSON object, e.g. {\"MaximumCycleTime\": 120000, \"WarnCycleTime\": 110000, \"FOBCycleTime\": 50000}.")),
                    ReadOnlyOp(
                        "safetySettingsGet",
                        "tia.project.safety.settings.get",
                        "read safety settings",
                        "Read the SafetySettings of an F-CPU: safety system version and the applicable ones, F-block number "
                        + "management and ranges (FromFB..ToDB), SafetyModeCanBeDisabled, ActivationOfFChangeHistory, "
                        + "CreateDriverInstanceDataBlocksWithoutPrefix, EnableConsistentUploadFromFCpu, EnableFCommunicationIdTag. The F-capability "
                        + "of the CPU itself is the attribute Failsafe_FCapabilityActivated: TiaDeviceItem(getDetails/setDetails).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    Op(
                        "safetySettingsSet",
                        "tia.project.safety.settings.set",
                        "set safety settings",
                        "Set SafetySettings of an F-CPU from a JSON object: SafetySystemVersion (one of the applicable versions, "
                        + "e.g. V1.6), BlockNumbersManagementMode (FSystemManaged | FixedRange; applied in the right order, numbers need "
                        + "FixedRange), FromFB, ToFB, FromFC, ToFC, FromDB, ToDB, SafetyModeCanBeDisabled, "
                        + "ActivationOfFChangeHistory, CreateDriverInstanceDataBlocksWithoutPrefix, EnableConsistentUploadFromFCpu, "
                        + "EnableFCommunicationIdTag. Returns: setCount, results[], settings.",
                        Req("device", "attributes"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("attributes", "JSON object of setting name to value, e.g. {\"SafetyModeCanBeDisabled\": true}.")),
                    ReadOnlyOp(
                        "safetySignatureGet",
                        "tia.project.safety.signature.get",
                        "read F-signatures",
                        "Read the F-signatures of the safety program (collective, software, hardware, communication address) or, "
                        + "with block, of one F-block via PlcBlock.GetService<SafetySignatureProvider>(). A value 0 means missing "
                        + "or invalidated by a change (compile again). Returns: signatures[].type, value.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("block", "Optional F-block name; default the program signatures.")),
                    ReadOnlyOp(
                        "safetyPrint",
                        "tia.project.safety.print",
                        "write safety printout",
                        "Write the safety printout of an F-CPU (S7-1200/1500) as PDF or XPS file via SafetyPrintout.Print; compile first. "
                        + "TIA Portal uses the Windows printer Microsoft Print to PDF or XPS Document Writer. Returns: file, size.",
                        Req("device", "targetPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("targetPath", "New file ending with .pdf, .xps or .oxps."),
                        Param("content", "Optional: All (default) or Compact."),
                        Param("layout", "Optional document layout; default DocuInfo_ISO_A4_Portrait.")),
                    Op(
                        "safetyBaseIdGenerate",
                        "tia.project.safety.base_id.generate",
                        "generate F-base ID",
                        "Generate a new F-base ID for the F-CPU via SafetyBaseIdProvider.GenerateBaseId() (S7-1500 and S7-1200 G2 "
                        + "F-CPUs from firmware V4.1; refused while manual assignment or delayed transfer of the base ID is "
                        + "active). Returns: generated, cpu.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    ReadOnlyOp(
                        "safetyGlobalSettingsGet",
                        "tia.project.safety.global_settings.get",
                        "read safety global settings",
                        "Read the TIA Portal GlobalSettings of the safety program: SafetyModificationsPossible, "
                        + "UsernameForFChangeHistory, GenerationOfDefaultFailsafeProgram, "
                        + "ManagementOfFailsafeInSoftwareUnitsEnvironment. No project needed.",
                        Req()),
                    Op(
                        "safetyGlobalSettingsSet",
                        "tia.project.safety.global_settings.set",
                        "set safety global settings",
                        "Set TIA Portal GlobalSettings of the safety program from a JSON object: SafetyModificationsPossible (false "
                        + "locks every F-program change), UsernameForFChangeHistory (max 256 characters, empty resets), "
                        + "GenerationOfDefaultFailsafeProgram, ManagementOfFailsafeInSoftwareUnitsEnvironment (true: a new F-CPU "
                        + "gets a safety unit for its F-program). Returns: setCount, results[], settings.",
                        Req("attributes"),
                        Param("attributes", "JSON object, e.g. {\"UsernameForFChangeHistory\": \"Operator\"}.")),
                    Op(
                        "safetySessionIsLoggedOn",
                        "tia.project.safety.offline_program.session.is_logged_on",
                        "safety logon status",
                        "Read whether the session is logged on to the offline safety program (IsLoggedOnToSafetyOfflineProgram).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist.")),
                    Op(
                        "safetySessionLogin",
                        "tia.project.safety.offline_program.session.login",
                        "safety logon",
                        "Log on to the offline safety program (LoginToSafetyOfflineProgram). Required before some hardware edits "
                        + "on F-CPU / safety-protected projects.",
                        Req("device", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist."),
                        Param("password", "Current safety program password; forwarded as SecureString.")),
                    Op(
                        "safetySessionLogoff",
                        "tia.project.safety.offline_program.session.logoff",
                        "safety logoff",
                        "Log off the offline safety program session (LogoffFromSafetyOfflineProgram).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("safetyUnit", "Optional PlcSafetyUnit name when multiple SafetyUnits exist.")),
                    Op(
                        "plcMasterSecretGet",
                        "tia.project.plc_master_secret.get",
                        "CPU confidential config protection status",
                        "Read the CPU checkbox Protect confidential PLC configuration data via "
                        + "PlcMasterSecretConfigurator.MasterSecretConfiguration. Not UMAC project protection and not F-CPU "
                        + "safety offline password. Returns: masterSecretConfiguration, protectConfidentialPlcConfigurationEnabled, "
                        + "masterSecretConfigurationValue. Guide: " + masterSecretGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem; needed for an R/H system with two CPUs.")),
                    DestructiveOp(
                        "plcMasterSecretUnprotect",
                        "tia.project.plc_master_secret.unprotect",
                        "disable CPU confidential config protection",
                        "Uncheck Protect confidential PLC configuration data using PlcMasterSecretConfigurator.Unprotect. "
                        + "Omit password when status is WithoutPassword; pass password for WithPassword or "
                        + "WithPasswordAllDataProtection (UnprotectAllPlcConfiguration runs first and is switched on again when the password is rejected). Switch it on again with "
                        + "TiaProjectSecurity(plcMasterSecretProtect). Returns: unprotected, masterSecretConfiguration, "
                        + "previousMasterSecretConfiguration. Guide: " + masterSecretGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem; needed for an R/H system with two CPUs."),
                        Param(
                            "password",
                            "Master secret password from TIA Setup; omit when MasterSecretConfiguration is WithoutPassword; "
                            + "required for WithPassword and WithPasswordAllDataProtection.")),
                    Op(
                        "plcMasterSecretProtect",
                        "tia.project.plc_master_secret.protect",
                        "protect CPU confidential config",
                        "Check Protect confidential PLC configuration data with a master secret password via "
                        + "PlcMasterSecretConfigurator.Protect(SecureString); the secure fix for a CPU in state WithoutPassword "
                        + "that does not compile. A CPU that already has a password is left unchanged. Returns: protected, "
                        + "masterSecretConfiguration, previousMasterSecretConfiguration. Guide: " + masterSecretGuide + ".",
                        Req("device", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem; needed for an R/H system with two CPUs."),
                        Param("password", "New master secret password; ask the user, never invent one.")),
                    Op(
                        "plcCertificateList",
                        "tia.project.plc_certificate.list",
                        "list PLC certificates",
                        "List certificates in the CPU LocalCertificateStore via LocalCertificateManager. Returns: count, "
                        + "items[].id, items[].subjectCommonName, items[].hasPrivateKey, items[].webServerAssigned (the usage is not readable on a store certificate). Guide: "
                        + certificatesGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param(
                            "deviceItemPath",
                            "Optional slash path to the CPU DeviceItem; required when the station has multiple CPUs. "
                            + PDeviceItemPath)),
                    Op(
                        "plcCertificateCreate",
                        "tia.project.plc_certificate.create",
                        "create PLC certificate",
                        "Create a certificate from GetCertificateTemplate(CertificateUsage) and LocalCertificateStore.Certificates.Create. "
                        + "Default usage WebServer. Returns: created, certificateId, requestedUsage. Guide: " + certificatesGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("usage", "Certificate usage enum string; default WebServer."),
                        Param("subjectCommonName", "Template SubjectCommonName."),
                        Param(
                            "subjectAlternativeNamesJson",
                            "JSON array of SAN entries, e.g. [{\"type\":\"IP\",\"value\":\"192.0.2.10\"}]; types Dns, IP, Email, Uri."),
                        Param("validUntil", "Optional ISO 8601 date for template ValidUntil."),
                        Param("signature", "Signature algorithm enum string; default Sha256RSA.")),
                    Op(
                        "plcCertificateImport",
                        "tia.project.plc_certificate.import",
                        "import PLC certificate",
                        "Import a certificate file into LocalCertificateStore.Certificates.Import(FileInfo) with optional SecureString "
                        + "password. Returns: imported, certificateId, hasPrivateKey. Guide: " + certificatesGuide + ".",
                        Req("device", "certificatePath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("certificatePath", "Absolute path to the certificate file (.cer, .pfx, â€¦)."),
                        Param("password", "Optional import password; forwarded as SecureString.")),
                    ReadOnlyOp(
                        "plcCertificateExport",
                        "tia.project.plc_certificate.export",
                        "export PLC certificate",
                        "Export a store certificate via Certificate.Export(FileInfo). Returns: exported, certificateId, targetPath. "
                        + "Guide: " + certificatesGuide + ".",
                        Req("device", "certificateId", "targetPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("certificateId", "Certificate Id from plcCertificateList or create/import response."),
                        Param("targetPath", "Absolute output file path.")),
                    DestructiveOp(
                        "plcCertificateDelete",
                        "tia.project.plc_certificate.delete",
                        "delete PLC certificate",
                        "Delete a certificate from the local store via Certificate.Delete(). Returns: deleted, certificateId. "
                        + "Guide: " + certificatesGuide + ".",
                        Req("device", "certificateId"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("certificateId", "Certificate Id from plcCertificateList.")),
                    Op(
                        "webserverCertificateGet",
                        "tia.project.webserver_certificate.get",
                        "read webserver certificate",
                        "Read the assigned Web server certificate via GetAttribute(\"WebserverCertificate\"). Returns: assigned, "
                        + "certificateId, subjectCommonName. Guide: " + certificatesGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath)),
                    Op(
                        "webserverCertificateAssign",
                        "tia.project.webserver_certificate.assign",
                        "assign webserver certificate",
                        "Assign a store certificate to the Web server via SetAttribute(\"WebserverCertificate\", certificate). Returns: "
                        + "assigned, certificateId. Guide: " + certificatesGuide + ".",
                        Req("device", "certificateId"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("certificateId", "Certificate Id from plcCertificateList or create/import response.")),
                    DestructiveOp(
                        "webserverCertificateUnassign",
                        "tia.project.webserver_certificate.unassign",
                        "unassign webserver certificate",
                        "Clear the Web server certificate via SetAttribute(\"WebserverCertificate\", null). Returns: unassigned, "
                        + "previousCertificateId. Guide: " + certificatesGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath)),
                    Op(
                        "webserverCertificateEnsure",
                        "tia.project.webserver_certificate.ensure",
                        "ensure webserver certificate",
                        "If no WebserverCertificate is assigned, create a self-signed WebServer certificate and assign it; idempotent "
                        + "when already assigned. Returns: assigned, created, certificateId, alreadyAssigned. Guide: "
                        + certificatesGuide + ".",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("subjectCommonName", "Optional template SubjectCommonName when creating."),
                        Param(
                            "subjectAlternativeNamesJson",
                            "Optional SAN JSON array when creating, e.g. [{\"type\":\"IP\",\"value\":\"192.0.2.10\"}].")),
                    Op(
                        "webserverUserList",
                        "tia.hw.webserver_user.list",
                        "list web server users",
                        "List the web server users of a CPU via GetService<WebserverUserManagement>().WebserverUsers, or the fixed users "
                        + "of a SIWAREX module (SimpleWebserverUserManagement). Returns: fixedUsers, items[].userName, permissions, active.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath)),
                    Op(
                        "webserverUserCreate",
                        "tia.hw.webserver_user.create",
                        "create web server user",
                        "Create a web server user via WebserverUserComposition.Create(userName, permissions, password); the web "
                        + "server must be activated on the CPU. Returns: user.",
                        Req("device", "userName", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("userName", "User name."),
                        Param("password", "Password; forwarded to TIA as SecureString."),
                        Param("permissions", WebserverPermissionsDescription)),
                    Op(
                        "webserverUserSet",
                        "tia.hw.webserver_user.set",
                        "update web server user",
                        "Change permissions and/or the password of a web server user (WebserverUser.Permissions, SetPassword); a fixed "
                        + "user of a SIWAREX module also takes active and newName. Returns: user, passwordChanged.",
                        Req("device", "userName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("userName", "User name."),
                        Param("password", "Optional new password; forwarded to TIA as SecureString."),
                        Param("permissions", WebserverPermissionsDescription + " SIWAREX: None, ReadOnly or ReadWrite."),
                        Param("active", "Optional true or false, SIWAREX users only."),
                        Param("newName", "Optional new user name, SIWAREX users only.")),
                    DestructiveOp(
                        "webserverUserDelete",
                        "tia.hw.webserver_user.delete",
                        "delete web server user",
                        "Delete a web server user via WebserverUser.Delete().",
                        Req("device", "userName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("userName", "User name.")),
                    Op(
                        "opcUaUserList",
                        "tia.hw.opc_ua_user.list",
                        "list OPC UA users",
                        "List the OPC UA server users via GetService<OpcUaUserManagement>().OpcUaUsers on the CPU's OPC UA "
                        + "submodule (found below the CPU). Returns: items[].userName.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU or OPC UA submodule path. " + PDeviceItemPath)),
                    Op(
                        "opcUaUserCreate",
                        "tia.hw.opc_ua_user.create",
                        "create OPC UA user",
                        "Create an OPC UA server user via OpcUaUserComposition.Create(userName, password); the OPC UA server and "
                        + "user name/password authentication must be enabled. Returns: created, userName.",
                        Req("device", "userName", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU or OPC UA submodule path. " + PDeviceItemPath),
                        Param("userName", "User name."),
                        Param("password", "Password; forwarded to TIA as SecureString.")),
                    Op(
                        "opcUaUserSetPassword",
                        "tia.hw.opc_ua_user.set_password",
                        "set OPC UA user password",
                        "Replace the password of an OPC UA server user via OpcUaUser.SetPassword. Returns: updated.",
                        Req("device", "userName", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU or OPC UA submodule path. " + PDeviceItemPath),
                        Param("userName", "User name."),
                        Param("password", "New password; forwarded to TIA as SecureString.")),
                    DestructiveOp(
                        "opcUaUserDelete",
                        "tia.hw.opc_ua_user.delete",
                        "delete OPC UA user",
                        "Delete an OPC UA server user via OpcUaUser.Delete().",
                        Req("device", "userName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU or OPC UA submodule path. " + PDeviceItemPath),
                        Param("userName", "User name.")),
                    Op(
                        "syslogGet",
                        "tia.hw.syslog.get",
                        "read Syslog configuration",
                        "Read the CPU Syslog configuration via GetService<SysLogConfigurationManager>() (S7-1500 firmware V3.1 and "
                        + "later). Returns: enabled, transportProtocol, servers[].",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath)),
                    Op(
                        "syslogSet",
                        "tia.hw.syslog.set",
                        "set Syslog configuration",
                        "Switch system logging on or off (EnableSystemLogging) and set TransportProtocol (None, UDP, "
                        + "TLSOnlyServerAuthentication, TLSServerAndClientAuthentication). Returns: enabled, transportProtocol.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("enabled", "Optional true or false."),
                        Param("transportProtocol", "Optional SysLogTransportProtocolType name.")),
                    Op(
                        "syslogServerCreate",
                        "tia.hw.syslog_server.create",
                        "add Syslog server",
                        "Add a Syslog server via SysLogServerConfiguration.Create(address, port). Returns: servers[].",
                        Req("device", "serverAddress", "serverPort"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("serverAddress", "Server host name or IP address."),
                        Param("serverPort", "Server port (integer as string), e.g. 514.")),
                    DestructiveOp(
                        "syslogServerDelete",
                        "tia.hw.syslog_server.delete",
                        "remove Syslog server",
                        "Remove a Syslog server found by address via SysLogServerConfiguration.Find(address).Delete().",
                        Req("device", "serverAddress"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("serverAddress", "Server host name or IP address.")),
                    Op(
                        "accessLevelGet",
                        "tia.hw.access_level.get",
                        "read CPU protection level",
                        "Read the CPU protection level via GetService<PlcAccessLevelProvider>().PlcProtectionAccessLevel. "
                        + "Returns: accessLevel, allowedLevels.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath)),
                    Op(
                        "accessLevelSet",
                        "tia.hw.access_level.set",
                        "set CPU protection level",
                        "Set the CPU protection level (FullAccess, ReadAccess, HMIAccess, NoAccess, FullAccessIncludingFailsafe) "
                        + "and the passwords per level (PlcAccessLevelProvider.SetPassword; an empty value calls ResetPassword); "
                        + "levels below FullAccess need the passwords of the higher levels. Returns: accessLevel, passwordResults.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("accessLevel", "Optional PlcProtectionAccessLevel name."),
                        Param("passwordsJson", "Optional JSON object: level name to password, e.g. {\"FullAccess\":\"...\"}; empty string resets.")),
                    Op(
                        "displayPasswordSet",
                        "tia.hw.display_password.set",
                        "set display password",
                        "Set the CPU display password (1 to 8 letters or digits, no special characters) via GetService<DisplayProtection>().SetPassword on the "
                        + "CPU display submodule; switches the display attribute DisplayProtection on first when needed. "
                        + "Returns: updated, displayProtectionEnabled.",
                        Req("device", "password"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem path when multiple CPUs exist. " + PDeviceItemPath),
                        Param("password", "Password; forwarded to TIA as SecureString.")),
                    Op(
                        "webserverTableAccessList",
                        "tia.hw.table_access.list",
                        "web server table access",
                        "List the watch and force tables released for the web server (CPU) or the CPU display (display submodule) "
                        + "via GetService<WatchAndForceTableAccessManager>(). Returns: items[].tableKind, items[].table, items[].access.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU (web server) or CPU display DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "webserverTableAccessSet",
                        "tia.hw.table_access.set",
                        "release table for web server",
                        "Release a watch or force table for the web server or the CPU display with Read or Write access (creates "
                        + "the access rule or changes its Access); the web server must be active for the CPU. Returns: created, items.",
                        Req("device", "deviceItemPath", "tableName", "access"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU (web server) or CPU display DeviceItem. " + PDeviceItemPath),
                        Param("tableName", "Watch or force table name."),
                        Param("tableKind", "Optional watch (default) or force."),
                        Param("access", "Read or Write.")),
                    DestructiveOp(
                        "webserverTableAccessDelete",
                        "tia.hw.table_access.delete",
                        "withdraw table release",
                        "Withdraw the web server or display release of a watch or force table via its access rule Delete().",
                        Req("device", "deviceItemPath", "tableName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU (web server) or CPU display DeviceItem. " + PDeviceItemPath),
                        Param("tableName", "Watch or force table name."),
                        Param("tableKind", "Optional watch (default) or force."))
                });
        }
    }
}
