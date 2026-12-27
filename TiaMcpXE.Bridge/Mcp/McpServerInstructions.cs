// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Text for MCP <c>initialize</c> instructions, the shared session-prerequisite prefix for tool
    /// descriptions, and the MCP documentation resources (<c>tia-mcp://docs/...</c>).
    /// Tool notation in prose: <c>ToolName(operation)</c>, e.g. <c>TiaInstance(attach)</c>.
    /// </summary>
    public static partial class McpServerInstructions
    {
        /// <summary>Compact archive policy for handshake and cross-references (English).</summary>
        public const string TiaArchivePolicyShort =
            "For TIA .zal* use TiaLibrary(archive) and TiaLibrary(retrieve); for .zap* use TiaProject(archive) and "
            + "TiaProject(retrieve) — not generic zip tools (unzip, 7-Zip, Expand-Archive, Compress-Archive) unless the "
            + "user explicitly requests them.";

        /// <summary>
        /// Handshake text for the <c>initialize</c> result's <c>instructions</c> field; keep below
        /// <see cref="McpToolRegistry.MaxToolDescriptionLength"/> characters (clients truncate longer text).
        /// </summary>
        public const string ServerConnectionGuideShort =
            "TIA MCP: " + ProjectFileRuleShort + " " + PlcOnlineRuleShort + " Every tool takes an 'operation' argument; its "
            + "schema lists all operations with summaries and required args. Operation 'help' with "
            + "topic=<operation> returns full docs without a TIA session. Results above ~40k chars go to a "
            + "JSON file (fullResultPath). Calls running longer than ~25 s return a jobId: fetch the "
            + "outcome with TiaJob(result) instead of repeating the call; never run two TIA calls on the same instance in parallel. "
            + "Each MCP client binds its own TIA instance; different instances run in parallel. If a task needs TIA (create project/library, hardware, network), "
            + "set up a session yourself: TiaInstance(info), then TiaInstance(list); TiaInstance(acquire) binds a free instance (no project, no other client) or starts one, "
            + "TiaInstance(attach) with processId binds a specific one (shared with clients already on it). Default: acquire/start/attach "
            + "with UI (withUserInterface true); headless only if requested. TiaInstance(info) shows "
            + "sessionConnected, sessionGuidance, openProjectCount. Re-attach after TIA restart. Lifecycle: "
            + ConnectionResourceUri + ". End-to-end: " + GettingStartedResourceUri + ". Recipes: " + RecipesResourceUri
            + ". Dialogs: " + DialogsResourceUri + ". Without resources/read use TiaServer(docs) with uri. "
            + HmiUnifiedDirectAccessRuleShort + " "
            + TiaArchivePolicyShort;

        /// <summary>
        /// Rule of the feature request "direct access before XML" for the handshake: WinCC Unified objects are
        /// changed with direct operations; XML import is a last resort that the server enforces (justification, plan).
        /// </summary>
        public const string HmiUnifiedDirectAccessRuleShort =
            "WinCC Unified: change existing objects ONLY with direct operations (itemSet incl. Interface/<name>, itemBindTag, "
            + "itemUnbind, itemEventCreate, itemBindScript, faceplateInterfaceCopy, set/tag, create/tag; many items per call "
            + "via name wildcards). exportXml/importXml are a LAST RESORT (importXml needs a justification); never re-import "
            + "a screen to change a few properties. Table: TiaHmiUnified(help, topic=directVsXml).";

        /// <summary>Long-form TIA archive policy for MCP documentation resources.</summary>
        public const string TiaArchivePolicyMarkdown =
            "### TIA archives (.zal* / .zap*)\r\n\r\n"
            + "TIA library and project archives are **not** generic zip files. When the user asks to archive, compress, pack, "
            + "zip, unpack, extract, restore, or entpacken a TIA archive, map the task to Openness via MCP:\r\n\r\n"
            + "| User intent (DE/EN) | Archive type | MCP operation |\r\n"
            + "|---|---|---|\r\n"
            + "| archivieren / komprimieren / pack / zip | `.zal*` global library | **TiaLibrary(archive)** |\r\n"
            + "| entpacken / unpack / extract / restore | `.zal*` | **TiaLibrary(retrieve)** |\r\n"
            + "| archivieren / komprimieren / pack / zip | `.zap*` project archive | **TiaProject(archive)** |\r\n"
            + "| entpacken / unpack / extract / restore | `.zap*` | **TiaProject(retrieve)** |\r\n\r\n"
            + "Examples: `.zal21` (library), `.zap21` (project) — version suffix follows the TIA release.\r\n\r\n"
            + "**Hard rule:** Do **not** use generic zip/archive tools (`unzip`, 7-Zip, `Expand-Archive`, `Compress-Archive`, "
            + "`tar`, …) to **create or extract** `.zal*` / `.zap*` archives. Only when the user **explicitly** requests an "
            + "external tool.\r\n\r\n"
            + "Library workflow detail: **" + LibraryResourceUri + "**.\r\n\r\n";

        /// <summary>Prepended to tool descriptions for tools that require an attached TIA Portal session.</summary>
        public const string ToolPrerequisiteAttachedSession =
            "Needs a TIA Portal instance bound to this client: TiaInstance(acquire) with version, or TiaInstance(attach) "
            + "with processId; never ask the user to start TIA. ";

        public const string ConnectionResourceUri = "tia-mcp://docs/connection";

        public const string DeviceItemResourceUri = "tia-mcp://docs/device-items";

        public const string GettingStartedResourceUri = "tia-mcp://docs/getting-started";

        public const string NetworkResourceUri = "tia-mcp://docs/network";

        public const string LibraryResourceUri = "tia-mcp://docs/library";

        public const string PlcSoftwareResourceUri = "tia-mcp://docs/plc-software";

        public const string HmiUnifiedResourceUri = "tia-mcp://docs/hmi-unified";

        public const string HmiUnifiedRuntimeSettingsResourceUri = "tia-mcp://docs/hmi-unified-runtime-settings";

        public const string HmiUnifiedConnectionsResourceUri = "tia-mcp://docs/hmi-unified-connections";

        public const string UmacResourceUri = "tia-mcp://docs/umac";

        public const string PlcMasterSecretResourceUri = "tia-mcp://docs/plc-master-secret";

        public const string PlcCertificatesResourceUri = "tia-mcp://docs/plc-certificates";

        public const string DialogsResourceUri = "tia-mcp://docs/dialogs";

        public const string RecipesResourceUri = "tia-mcp://docs/recipes";

        public const string CaxResourceUri = "tia-mcp://docs/cax";

        public const string HmiClassicResourceUri = "tia-mcp://docs/hmi-classic";

        /// <summary>All documentation resource URIs served by <c>resources/read</c>.</summary>
        public static readonly string[] AllDocumentationResourceUris =
        {
            ConnectionResourceUri,
            DeviceItemResourceUri,
            GettingStartedResourceUri,
            NetworkResourceUri,
            LibraryResourceUri,
            PlcSoftwareResourceUri,
            HmiUnifiedResourceUri,
            HmiUnifiedRuntimeSettingsResourceUri,
            HmiUnifiedConnectionsResourceUri,
            UmacResourceUri,
            PlcMasterSecretResourceUri,
            PlcCertificatesResourceUri,
            DialogsResourceUri,
            RecipesResourceUri,
            CaxResourceUri,
            HmiClassicResourceUri,
            ProjectFileResourceUri,
            PlcOnlineResourceUri,
            Step7ProjectResourceUri,
            MultiuserResourceUri,
            TestSuiteResourceUri
        };

        /// <summary>Builds the MCP <c>resources/list</c> payload for all documentation resources.</summary>
        public static object[] BuildDocumentationResourceList()
        {
            return new object[]
            {
                DocResource(
                    ConnectionResourceUri,
                    "TIA session connection",
                    "Instance lifecycle for agents: proactive start, UI default, reuse empty instances, teardown"),
                DocResource(
                    DeviceItemResourceUri,
                    "DeviceItem details guide",
                    "TiaDeviceItem background: attributes vs properties, ET200SP potential groups, I/O start addresses"),
                DocResource(
                    GettingStartedResourceUri,
                    "Getting started",
                    "End-to-end workflow: session, project, device, compile, PLC export; .zap* archive/retrieve"),
                DocResource(
                    NetworkResourceUri,
                    "Network workflow",
                    "interfacesDiscover, deviceItemPath, subnets, IO systems"),
                DocResource(
                    LibraryResourceUri,
                    "Library workflow",
                    "Global vs project library; archive/retrieve .zal*; library and typeName keys"),
                DocResource(
                    PlcSoftwareResourceUri,
                    "PLC software",
                    "objectKind, compile, export/import SimaticML"),
                DocResource(
                    HmiUnifiedResourceUri,
                    "HMI Unified",
                    "WinCC Unified screens, tags, tag tables, alarms; objectKind workflow"),
                DocResource(
                    HmiUnifiedRuntimeSettingsResourceUri,
                    "HMI Unified runtime settings",
                    "Language & font, OPC UA, login, diagnostics, reporting; scope and EnableForLogging workflow"),
                DocResource(
                    HmiUnifiedConnectionsResourceUri,
                    "HMI Unified connections",
                    "objectKind connection: CRUD, writable vs read-only properties, validate, cross references, tag binding"),
                DocResource(
                    UmacResourceUri,
                    "UMAC",
                    "UMAC prerequisite (new V21 projects are protected); user/role/right workflow"),
                DocResource(
                    PlcMasterSecretResourceUri,
                    "PLC Master Secret",
                    "CPU confidential PLC configuration checkbox; plcMasterSecretGet / plcMasterSecretProtect / plcMasterSecretUnprotect"),
                DocResource(
                    PlcCertificatesResourceUri,
                    "PLC certificates",
                    "LocalCertificateManager store; WebserverCertificate assign; compile fix workflow"),
                DocResource(
                    DialogsResourceUri,
                    "Dialog handling",
                    "Openness Confirmation auto-ack vs Openness access UIA watcher; env vars and limits"),
                DocResource(
                    RecipesResourceUri,
                    "Workflow recipes",
                    "Exact tool sequences: new project with F-CPU, ET 200SP, I/O, LAD program and WinCC Unified panel; compile blockers"),
                DocResource(
                    CaxResourceUri,
                    "CAx / AutomationML",
                    "Hardware exchange via AML: export, inspect, import, conflict options, limits"),
                DocResource(
                    HmiClassicResourceUri,
                    "HMI classic (Comfort/Advanced)",
                    "TiaHmiClassic: export, edit XML, import workflow; exportable screen objects; what Openness does not offer"),
                DocResource(
                    ProjectFileResourceUri,
                    "Project files without TIA Portal",
                    "TiaProjectFile: when to read the saved files instead of Openness; readState, unsavedChanges, saveFirst; search, compare, limits"),
                DocResource(
                    PlcOnlineResourceUri,
                    "CPU without TIA Portal",
                    "TiaPlcOnline: connect to an S7-1200/1500 or S7-300/400 by IP address; status, blocks, values, watch, diagnostics, upload, program status; naming of blocks and variables, sequences, errors"),
                DocResource(
                    Step7ProjectResourceUri,
                    "STEP 7 V5 projects",
                    "TiaStep7Project: read S7-300/400 projects (.s7p, .s7l, .zip) without STEP 7; blocks, symbols, sources, hardware, networks; with TiaPlcOnline protocol s7comm"),
                DocResource(
                    MultiuserResourceUri,
                    "Multiuser Engineering",
                    "TiaMultiuser: project servers, local and exclusive sessions, server project view, markings, commit, login and allow list"),
                DocResource(
                    TestSuiteResourceUri,
                    "Test Suite Advanced",
                    "TiaTestSuite: style guide rule sets, application tests on S7-PLCSIM Advanced, system tests over OPC UA; file formats, scopes, test syntax, results, errors")
            };
        }

        private static object DocResource(string uri, string name, string description)
        {
            return new
            {
                uri,
                name,
                description,
                mimeType = "text/markdown"
            };
        }

        /// <summary>Prefix of every documentation resource URI.</summary>
        public const string DocumentationUriPrefix = "tia-mcp://docs/";

        /// <summary>
        /// Points <c>tia-mcp://docs/...</c> references to TiaServer(docs) for clients without <c>resources/read</c>
        /// (some MCP clients cannot open them).
        /// </summary>
        public const string DocumentationToolHint =
            "Guides named tia-mcp://docs/<name> can be read with resources/read or, without resource support, "
            + "TiaServer(docs) with uri <name>.";

        /// <summary>
        /// Full documentation URI for <paramref name="uriOrName"/>: the URI itself, or a guide's last segment such as
        /// <c>hmi-unified</c> (case-insensitive); null when no guide matches.
        /// </summary>
        public static string ResolveDocumentationUri(string uriOrName)
        {
            var trimmed = (uriOrName ?? string.Empty).Trim().TrimEnd('/');
            if (trimmed.Length == 0)
            {
                return null;
            }

            var name = trimmed.StartsWith(DocumentationUriPrefix, StringComparison.OrdinalIgnoreCase)
                ? trimmed.Substring(DocumentationUriPrefix.Length)
                : trimmed;
            foreach (var uri in AllDocumentationResourceUris)
            {
                if (string.Equals(uri.Substring(DocumentationUriPrefix.Length), name, StringComparison.OrdinalIgnoreCase))
                {
                    return uri;
                }
            }

            return null;
        }

        /// <summary>Markdown for a documentation URI, or null if unknown.</summary>
        public static string TryGetDocumentationMarkdown(string uri)
        {
            if (string.Equals(uri, ConnectionResourceUri, StringComparison.Ordinal))
            {
                return ConnectionGuideMarkdown;
            }

            if (string.Equals(uri, DeviceItemResourceUri, StringComparison.Ordinal))
            {
                return DeviceItemGuideMarkdown;
            }

            if (string.Equals(uri, GettingStartedResourceUri, StringComparison.Ordinal))
            {
                return GettingStartedGuideMarkdown;
            }

            if (string.Equals(uri, NetworkResourceUri, StringComparison.Ordinal))
            {
                return NetworkGuideMarkdown;
            }

            if (string.Equals(uri, LibraryResourceUri, StringComparison.Ordinal))
            {
                return LibraryGuideMarkdown;
            }

            if (string.Equals(uri, PlcSoftwareResourceUri, StringComparison.Ordinal))
            {
                return PlcSoftwareGuideMarkdown;
            }

            if (string.Equals(uri, HmiUnifiedResourceUri, StringComparison.Ordinal))
            {
                return HmiUnifiedGuideMarkdown;
            }

            if (string.Equals(uri, HmiUnifiedRuntimeSettingsResourceUri, StringComparison.Ordinal))
            {
                return HmiUnifiedRuntimeSettingsGuideMarkdown;
            }

            if (string.Equals(uri, HmiUnifiedConnectionsResourceUri, StringComparison.Ordinal))
            {
                return HmiUnifiedConnectionsGuideMarkdown;
            }

            if (string.Equals(uri, UmacResourceUri, StringComparison.Ordinal))
            {
                return UmacGuideMarkdown;
            }

            if (string.Equals(uri, HmiClassicResourceUri, StringComparison.Ordinal))
            {
                return HmiClassicGuideMarkdown;
            }

            if (string.Equals(uri, PlcMasterSecretResourceUri, StringComparison.Ordinal))
            {
                return PlcMasterSecretGuideMarkdown;
            }

            if (string.Equals(uri, PlcCertificatesResourceUri, StringComparison.Ordinal))
            {
                return PlcCertificatesGuideMarkdown;
            }

            if (string.Equals(uri, DialogsResourceUri, StringComparison.Ordinal))
            {
                return DialogsGuideMarkdown;
            }

            if (string.Equals(uri, RecipesResourceUri, StringComparison.Ordinal))
            {
                return RecipesGuideMarkdown;
            }

            if (string.Equals(uri, CaxResourceUri, StringComparison.Ordinal))
            {
                return CaxGuideMarkdown;
            }

            if (string.Equals(uri, ProjectFileResourceUri, StringComparison.Ordinal))
            {
                return ProjectFileGuideMarkdown;
            }

            if (string.Equals(uri, PlcOnlineResourceUri, StringComparison.Ordinal))
            {
                return PlcOnlineGuideMarkdown;
            }

            if (string.Equals(uri, Step7ProjectResourceUri, StringComparison.Ordinal))
            {
                return Step7ProjectGuideMarkdown;
            }

            if (string.Equals(uri, TestSuiteResourceUri, StringComparison.Ordinal))
            {
                return TestSuiteGuideMarkdown;
            }

            if (string.Equals(uri, MultiuserResourceUri, StringComparison.Ordinal))
            {
                return MultiuserGuideMarkdown;
            }

            return null;
        }

        /// <summary>
        /// WinCC Unified JavaScript for event scripts, from the V21 object model ("SysFct (RT Unified)", "Tag.Read",
        /// "Tag.Write", "Screen.FindItem"). Part of <see cref="HmiUnifiedGuideMarkdown"/>.
        /// </summary>
        public const string HmiUnifiedScriptCheatSheetMarkdown =
            "### JavaScript cheat sheet (WinCC Unified V21)\r\n"
            + "System functions belong to an object: screen functions to **HMIRuntime.UI.SysFct**, tag functions to "
            + "**HMIRuntime.Tags.SysFct** (UI and Tags alone are aliases). A bare `ChangeScreen(...)` passes the compiler but "
            + "fails in runtime; **itemEventCreate** and **scriptEdit** report such calls in **scriptWarnings**.\r\n\r\n"
            + "| Task | Script |\r\n"
            + "|---|---|\r\n"
            + "| Screen change | `HMIRuntime.UI.SysFct.ChangeScreen(\"Screen_2\", \"~\");` — second argument: screen window path, "
            + "`~` = top-level window of the own hierarchy, `.` = own screen window, `../` = parent window, `~/Screen_window_1` = a screen window |\r\n"
            + "| Open popup | `HMIRuntime.UI.SysFct.OpenScreenInPopup(\"Popup_1\", \"Screen_2\", true, \"Caption\", 100, 100, false, \"./Screen\");` — "
            + "popupWindowName, screenName, toggleOpen, caption, left, top, hideCloseButton, optional parentScreenPath |\r\n"
            + "| Close popup | `HMIRuntime.UI.SysFct.ClosePopup(\"./Popup_1\");` — popup path built from popupWindowName and "
            + "parentScreenPath (`/Popup_1` when no parent was given). There is no CloseScreenInPopup |\r\n"
            + "| Read tag | `let v = Tags(\"Level\").Read();` |\r\n"
            + "| Write tag | `Tags(\"Setpoint\").Write(50);` |\r\n"
            + "| Toggle bit | `HMIRuntime.Tags.SysFct.InvertBitInTag(\"Status\", 0);` (also SetBitInTag, ResetBitInTag) |\r\n"
            + "| Set value | `HMIRuntime.Tags.SysFct.SetTagValue(\"Mode\", 2);` (also IncreaseTag, DecreaseTag) |\r\n"
            + "| Screen item | `Screen.FindItem(\"Button_1\").Visible = false;` |\r\n\r\n"
            + "For a single system function, **TiaHmiUnified(itemEventCreate, screen)** takes **systemFunction** (e.g. ChangeScreen) "
            + "and **systemFunctionArgs** (JSON array) instead of **script** and writes the call itself: V21 Openness offers event "
            + "scripts only, no function lists.\r\n\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="ConnectionResourceUri"/>.</summary>
        public const string ConnectionGuideMarkdown =
            "## TIA Portal session (required for most tools)\r\n\r\n"
            + "### bridgeReady vs sessionConnected\r\n"
            + "- **bridgeReady**: Openness (**Siemens.Engineering**) is loaded and **TiaPortal** is available.\r\n"
            + "- **sessionConnected**: The bridge holds an attached **TiaPortal** instance (via **TiaInstance(attach)** or **TiaInstance(start)**).\r\n"
            + "Project / library / network tools need **sessionConnected**; it implies **bridgeReady**.\r\n\r\n"
            + "### When Openness loads (TiaMcpXE.UI)\r\n"
            + "After MCP servers start, the UI calls **ConnectAsync** with the Siemens DLL path. If that fails, **bridgeReady** stays **false** "
            + "(check the UI log); **TiaInstance(list)** / **TiaServer(versionInfo)** then throw *Bridge is not connected.* - fix the DLL path or installation first.\r\n\r\n"
            + "### Required workflow before project / library / network tools\r\n"
            + "1. **TiaInstance(list)** - requires **bridgeReady**. Returns running TIA processes (`processId`, `mode`).\r\n"
            + "2. **TiaInstance(attach)** - requires **bridgeReady**. Set **processId** from step 1. Then **TiaInstance(info)** shows `sessionConnected: true`.\r\n"
            + "3. Use the project, library, and network tools as needed.\r\n\r\n"
            + "**Alternative:** **TiaInstance(start)** - requires **bridgeReady**; launches a TIA instance via Openness (e.g. with UI).\r\n\r\n"
            + "### Instance lifecycle (for agents)\r\n"
            + "When the user asks to create or modify a project, library, device, or network — **establish a TIA session yourself**. "
            + "Do not wait for the user to start TIA Portal manually.\r\n\r\n"
            + "1. **TiaInstance(info)** — if **sessionConnected** is false, continue below.\r\n"
            + "2. **TiaInstance(list)** — note **processId** and **mode** (`WithUserInterface` or `WithoutUserInterface`). "
            + "**list** does not show open projects.\r\n"
            + "3. **UI default (recommended):** attach to a **WithUserInterface** process before starting a new one. "
            + "Headless (**WithoutUserInterface**) only when the user or task explicitly requests no UI.\r\n"
            + "4. **TiaInstance(attach)** with **processId**, then **TiaProject(list)**. If **count** is **0**, reuse this instance "
            + "instead of **TiaInstance(start)**.\r\n"
            + "5. **TiaInstance(start)** only when **list** has no suitable process (matching **mode**). Default **withUserInterface: true**.\r\n"
            + "6. **Long workflows / teardown:** when done or switching tasks, **TiaProject(close)** if applicable, then "
            + "**TiaInstance(disconnect)** or **TiaInstance(terminate)** on unused bridge-owned instances "
            + "(foreign instances need **force: true** on terminate).\r\n\r\n"
            + "| Situation | Preferred action |\r\n"
            + "|-----------|------------------|\r\n"
            + "| No session, task needs one | **TiaInstance(list)** then attach or start (do not ask user) |\r\n"
            + "| **list** shows **WithUserInterface** process | **attach**, then **TiaProject(list)**; reuse if count 0 |\r\n"
            + "| **list** empty, UI workflow | **TiaInstance(start)** (default with UI) |\r\n"
            + "| User asked headless / no UI | Attach **WithoutUserInterface** or **start** with **withUserInterface: false** |\r\n"
            + "| Workflow finished, instance unused | **disconnect** or **terminate** (bridge-owned) |\r\n\r\n"
            + "**TiaInstance(info)** and **TiaServer(status)** return **sessionGuidance** and, when attached, **openProjectCount** "
            + "to support reuse decisions. **TiaInstance(list)** items include **suggestedAction** per process.\r\n\r\n"
            + TiaArchivePolicyMarkdown
            + "### Several clients and TIA instances\r\n"
            + "- Every MCP client (each Claude Code or Cursor session) has its **own binding** to one TIA Portal process. "
            + "**TiaInstance(attach)**, **TiaInstance(start)**, **TiaInstance(acquire)** and **TiaInstance(use)** change only the "
            + "calling client's binding; other clients keep theirs. **TiaInstance(info)** reports it under **routing.client.boundProcessId**.\r\n"
            + "- The server holds one Openness session per TIA process. Calls on **different** instances run in parallel; calls on the "
            + "**same** instance run one after another (Openness executes one call at a time per TIA Portal).\r\n"
            + "- **TiaInstance(acquire)** is the preferred way to get an own instance: it binds a **free** process (no open project, no "
            + "client of this server, no other Openness client; read from the Openness process **ProjectPath** and **AttachedSessions** "
            + "without attaching) or starts a new one. Two clients acquiring at the same time never get the same process.\r\n"
            + "- **TiaInstance(list)** shows per process **projectPath**, **boundClients**, **isMine**, **free**, **queueDepth**, "
            + "**currentOperation** and **lease**.\r\n"
            + "- Any session tool accepts **instance** (process id) to run one call on another instance without changing the binding, "
            + "e.g. reading from project A while bound to project B.\r\n"
            + "- **TiaInstance(disconnect)** releases only this client's binding; the server detaches when no other client uses the "
            + "instance. An instance the server started stays running as a free instance. **TiaInstance(terminate)** fails with "
            + "**SESSION_IN_USE** while other clients are bound unless **force: true**.\r\n"
            + "- Clients sharing one instance coordinate with **TiaInstance(lock)** / **TiaInstance(unlock)**: while one client holds the "
            + "write lease, changes of other clients fail with **LEASE_HELD** (reads stay allowed). The lease ends after **ttlSeconds** "
            + "(default 600) without calls of the holder, on unlock, or when the holder disconnects.\r\n"
            + "- **TiaJob(list)** shows this client's jobs; **otherClients** counts jobs of other clients.\r\n"
            + "- **Labels:** **label** on **TiaInstance(attach | acquire | start | use)** names the TIA process (shown in **list**). Any "
            + "client can pass the label instead of the process id (**processId**, **instance**), e.g. "
            + "**TiaInstance(attach, label: \"plantA\")** binds again after the MCP connection was rebuilt; with **unlock force** it "
            + "takes over its own lease from before the reconnect. Labels end with the process.\r\n"
            + "- HTTP clients are told apart by the **Mcp-Session-Id** header (sent on **initialize**); clients without it share "
            + "one default binding. A client idle for 30 min (**TIA_MCP_CLIENT_IDLE_MIN**) loses its binding and leases.\r\n"
            + "- **TiaInstance(release)** ends the work on an instance: one the server started and nobody else uses is closed after "
            + "**save: true** or **save: false**; without a decision, unsaved changes fail with **PROJECT_UNSAVED**. TIA instances stay "
            + "open otherwise: closing the UI or a client that vanishes without release closes nothing. An instance with unsaved "
            + "changes left by a vanished client is reported **orphaned** by **TiaInstance(list)**; take it over with **attach** and "
            + "decide with **release(save)**.\r\n\r\n"
            + "### Several TIA Portal versions\r\n"
            + "- Every TIA session runs in its own worker process with the Openness of its TIA version, so V19, V20 and V21 instances "
            + "work side by side. **TiaInstance(versions)** lists the installed versions, **preferredVersion** and one sentence per "
            + "version on what it can do; **TiaInstance(list)** "
            + "shows **version** per process; **TiaInstance(acquire | start)** take **version** (e.g. V20).\r\n"
            + "- **TiaInstance(info)** reports **tiaVersion** of the bound instance. Use it for SimaticML (**Engineering version**) and "
            + "for XML you write; the facts in these guides were verified with V21 unless they name another version.\r\n"
            + "- **What a version can do:** **TiaInstance(capabilities)** (optional **version**) lists every tool as **full** or "
            + "**partial** and, for partial tools, the operations or the part of them the version lacks; **TiaInstance(info)** "
            + "reports the same for the bound instance, and **help** of an operation names the version it needs. Everything else "
            + "works in every version. Measured against the Openness of V19, V20 and V21: V21 offers everything; "
            + "V20 lacks data block snapshots, block write protection, PLC simulation settings, hardware communication connections "
            + "(including **TiaNetwork(hmiConnectionIntegrate)**) and block **title**/**comment** via **TiaPlcSoftware(setText)**; "
            + "V19 additionally lacks SIMATIC SD documents (**documentGet**, **documentWrite**, **networkGet**, ...), library types "
            + "from documents, Expression/TagParameter dynamizations in screen XML imports and parameter fields such as "
            + "**{param1}** in WinCC Unified alarm texts. Calling what a version lacks fails with **NOT_SUPPORTED_IN_VERSION**; the "
            + "hint names the alternative. The UMAC system role **PLCFAdministrator** exists from V20. The hardware "
            + "catalog (firmware versions) differs per version: resolve types with **TiaDevice(typeSearch)** on the instance. "
            + "SimaticML block exports of V19, V20 and V21 all use the Interface namespace **…/SW/Interface/v5** and differ in "
            + "**Engineering version**.\r\n"
            + "- Projects move only upwards: export from the older version and import into the newer one (TIA does not downgrade).\r\n\r\n"
            + "### Automatic attach and session loss\r\n"
            + "- **No automatic binding:** a tool that needs a session fails with **NO_INSTANCE_BOUND** while this client has no binding, "
            + "even when only one TIA Portal runs. The error **details** list how to bind: **acquire** with its arguments and an "
            + "example, **attach**, **start**, **use**, the installed versions, **preferredVersion** (always the highest installed) and "
            + "the running instances. **TiaInstance(acquire | start)** without **version** fail with **VERSION_REQUIRED**: always name "
            + "the version, when unsure the preferredVersion.\r\n"
            + "- **MCP server restart:** a binding this client made before the server restarted is taken up again by its next session "
            + "call when the instance still runs (notice in the result); **TiaInstance(list)** reports it beforehand as "
            + "**restoredBindingProcessId**.\r\n"
            + "- **Instance limit:** the server starts at most 4 TIA Portal instances itself (**TIA_MCP_MAX_INSTANCES**, 0 = no limit); "
            + "**TiaInstance(list)** shows **startedByServer**, **maxInstances** and each instance's **status**. At most 6 TIA sessions run "
            + "in worker processes at the same time (**TIA_MCP_MAX_WORKERS**, 0 = no limit); beyond that a new session fails with **BUSY**.\r\n"
            + "- **Worker state:** every TIA session runs in a worker process; **TiaInstance(list)** reports **workerState** "
            + "(ready, notAnswering, ended, inProcess). A call cancelled while its worker does not answer ends at once; a call that "
            + "had already started may still finish when the worker answers again. When a worker ends, its running and later calls "
            + "fail with **SESSION_LOST**; bind again with **TiaInstance(acquire | attach)**.\r\n"
            + "- When the attached TIA process exits, the next call detects it (**sessionHealth** in **TiaInstance(info)**), re-attaches "
            + "when possible, or fails with **errorCode SESSION_LOST**.\r\n"
            + "- **Idle detach:** an attached session (not one started by **TiaInstance(start)**) is released after 10 min without MCP calls "
            + "while no call or job runs (**TIA_MCP_IDLE_DETACH_SECONDS**, 0 disables); TIA Portal and its projects stay open. The next call "
            + "re-attaches to the same process automatically (**sessionHealth** `idleDetached`, **idleDetach** in **TiaInstance(info)**). "
            + "The first connection (and a re-attach) can raise the \"Openness access\" dialog, which only the user answers "
            + "(\"Yes to all\" stops later prompts). While it is open, the waiting call returns within a few seconds with **jobId** and "
            + "**blockedBy**, **TiaJob(result)** keeps reporting **blockedBy**, and **TiaInstance(info)** reports "
            + "**opennessAccessDialogPendingSince** and **sessionGuidance**: tell the user to answer the dialog in TIA Portal, then "
            + "call TiaJob(result) instead of repeating the call.\r\n"
            + "- **Hang watch:** the bridge logs when the TIA Portal main window stops responding, with a bridge state snapshot "
            + "(**hangWatch** in **TiaInstance(info)**; **TIA_MCP_HANG_WATCH=0** disables). When TIA hangs while no MCP call runs, "
            + "it releases an attached session it did not start (the next call re-attaches; **TIA_MCP_HANG_DETACH=0** keeps it).\r\n\r\n"
            + "### When TIA or the PID changes\r\n"
            + "If TIA Portal is restarted, the client is no longer bound: run "
            + "**TiaInstance(acquire)** with version, or **TiaInstance(list)** and **TiaInstance(attach)**, again.\r\n\r\n"
            + "### Defaults, long calls, errors\r\n"
            + "- **path** may be omitted when exactly one project is open (also Multiuser local sessions); **TiaProject(close)** and the "
            + "global library tools keep it required. Defaulted keys are reported in **defaulted**.\r\n"
            + "- Calls running longer than ~25 s (**waitMs**, max 50000) return **jobId** instead of timing out: fetch the outcome with "
            + "**TiaJob(result)**, watch with **TiaJob(status)** / **TiaJob(list)**; never repeat the call or run two TIA calls on the same instance in parallel "
            + "(Openness executes one call at a time per instance). **TiaServer(status)** answers even while TIA is busy (**staBusy**, **staCurrentMethod**).\r\n"
            + "- While a long read-only bulk call runs (e.g. a script or code search), queued read-only calls of the same instance run "
            + "between its items instead of waiting for the end; writes wait. **TiaJob(cancel)** stops a running bulk call at its next "
            + "item; its result is then partial and carries **stopped** (**reason**, **done**, **total**).\r\n"
            + "- Failures are tool results with **isError** and JSON **errorCode**, **message**, **hint** (e.g. NOT_CONNECTED, SESSION_LOST, "
            + "NO_OPEN_PROJECT, AMBIGUOUS_PROJECT, NOT_FOUND, ONLINE_MODE, NOT_CONSISTENT, ALREADY_EXISTS, KNOW_HOW_PROTECTED, IMPORT_FAILED, "
            + "BUSY, JOB_NOT_FOUND). Every result carries **durationMs** and **queueMs**.\r\n"
            + "- Argument names are checked strictly: a name the operation does not document rejects the whole call before "
            + "anything changes (INVALID_ARGUMENT with **details.unknownArguments[].didYouMean** and **details.validArguments**). "
            + "Fix the names and repeat the call.\r\n"
            + "- **TiaBatch(run)** sends up to 50 calls in one request (each {tool, operation, ...arguments, id}); all are "
            + "validated before the first runs, the batch stops at the first failure (or continues with **continueOnError**), and "
            + "nothing is rolled back.\r\n\r\n"
            + "### Tools that work before an attached portal session\r\n"
            + "- **TiaServer(ping)** - no Openness; always returns `pong`.\r\n"
            + "- **TiaServer(status)** - no Openness check; returns bridge/TIA snapshot (**state**, **bridgeReady**, **sessionConnected**, **processId**, ...).\r\n"
            + "- **TiaInstance(info)** - no guard; read **bridgeReady** / **sessionConnected** anytime.\r\n"
            + "- **TiaServer(versionInfo)** - needs **bridgeReady** only (Openness version / **activeDll**; does not attach a process).\r\n"
            + "- **TiaInstance(list / attach / start)** - need **bridgeReady** (list processes, attach, or start TIA).\r\n"
            + "- **TiaInstance(disconnect / terminate)** - session teardown; **terminate** on a foreign instance requires **force**.\r\n\r\n"
            + "### Error messages\r\n"
            + "- *Bridge is not connected.* - Openness is not loaded (**bridgeReady** false) or the bridge is disconnected. Fix **ConnectAsync** / DLL, then retry.\r\n"
            + "- *Bridge is not connected to an active TIA Portal session.* - Openness is ready but nothing is attached; run **TiaInstance(list)** then **TiaInstance(attach)** or **TiaInstance(start)**.\r\n\r\n"
            + "### Dialog handling\r\n"
            + "During Openness calls, TIA may show system dialogs. The bridge can auto-acknowledge official Openness **Confirmation** "
            + "events (see **tia-mcp://docs/dialogs**). Check **TiaInstance(info)** fields **confirmationHandlerAttached** and "
            + "**confirmationAutoAcknowledge**. This is separate from the Openness access UIA watcher at connect time.\r\n\r\n"
            + "### Device user folders (hardware tree)\r\n"
            + "Openness V21 creates, enumerates and deletes devices and device user groups but has **no** API to move a station between "
            + "folders: Device.Parent is read-only and the Devices composition rejects IList.Add/Insert. **TiaDevice(move)** with the default "
            + "strategy direct proves that live (**notSupportedByOpenness**, **attempts[]**); strategy copyDelete replaces the station by a "
            + "verified copy in the target folder (stations without PLC/HMI software only). Workflow: Recipe 3 in " + RecipesResourceUri + ".\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="DeviceItemResourceUri"/>.</summary>
        public const string DeviceItemGuideMarkdown =
            "## DeviceItem details: attributes, properties, ET200SP potential groups\r\n\r\n"
            + "Applies to **TiaDeviceItem** operations **getDetails**, **setDetails**, **addressList**, **addressSetStart**, "
            + "**addressAssignRange**, and **addressSpaceList**.\r\n\r\n"
            + "### Attributes vs properties\r\n"
            + "- **Attributes** come from Openness **GetAttributeInfos/GetAttribute**: dynamic per device and TIA version; entries carry "
            + "**Writable** when exposed. **setDetails** skips keys marked Writable=false.\r\n"
            + "- **Properties** are public scalar CLR properties on the DeviceItem (primitives, string, decimal, DateTime, enum). "
            + "Blocked property names in **setDetails**: DeviceItems, Items, Parent, Device, Project, EngineeringProject.\r\n"
            + "- The same name may appear as both attribute and property - compare values if in doubt.\r\n"
            + "- **Name** uses the rename path (writable Name / set_Name / Rename), same as **TiaDevice(rename)**.\r\n"
            + "- Values in **attributesJson** are coerced to the CLR type exposed by GetAttributeInfos (e.g. **PotentialGroup** may be "
            + "UInt64 or Siemens.Engineering.HW.Features.PotentialGroup, not a plain JSON Int32).\r\n\r\n"
            + "### ET200SP potential groups (Siemens catalog focus)\r\n"
            + "- The attribute **PotentialGroup** usually appears on the **module slot DeviceItem** (slash path e.g. `5090KF2.1`), "
            + "not always on the inner submodule node.\r\n"
            + "- Common SetAttribute mapping: **0** continues the potential group (dark base unit / dunkle Basiseinheit, continued feed, "
            + "same supply group); **1** starts a new potential group (light base unit / helle Basiseinheit, new feed). "
            + "Example for light: `attributesJson {\"PotentialGroup\":1}`.\r\n"
            + "- Enum member names can differ by TIA version - confirm Writable and type with GetAttributeInfos in TIA Portal if in doubt.\r\n"
            + "- Third-party GSD devices may omit or differ. Project data does not replace verifying the physically installed base unit "
            + "against catalog or manual.\r\n\r\n"
            + "### I/O addresses (addressList, addressSetStart, addressAssignRange)\r\n"
            + "- The address rows live on the **DeviceItem.Addresses** composition (IoType, StartAddress, Length in **bits**). "
            + "This is the primary access path.\r\n"
            + "- **GetService(AddressController)** is never used by these three operations: it returns **null** for GSD submodules in "
            + "TIA V21, and on a CPU it exposes the **whole address space** (every address of every assigned IO device), not the "
            + "addresses of that DeviceItem. That CPU-wide view has its own read-only operation, see the next section.\r\n"
            + "- Do not treat **GetServiceInfos** as a capability check: it returns the same static catalog for every DeviceItem (a "
            + "drive submodule lists FrontPanelDisplay), so a listed service says nothing about availability.\r\n"
            + "- Addresses usually sit on the **submodule**, not on the container: a drive with the telegram PPO2 carries them on `PPO2/PCV4` and "
            + "`PPO2/PCD6`. Start with **addressList** to see the real carriers, then target them by **deviceItemPath**.\r\n"
            + "- **addressSetStart** resolves Self, a single matching child, or - only when unambiguous - the one descendant with "
            + "addresses, reported as **resolvedDeviceItemHint**. It never climbs to Parent levels, because that would silently write "
            + "to a different module.\r\n"
            + "- With multiple Address rows, pass **ioType** (Input | Output) and/or **addressIndex** (0-based into the filtered list). "
            + "Without both, the bridge picks the sole Input-like row if unique, otherwise it fails with a hint listing indices and IoTypes.\r\n"
            + "- **addressAssignRange** renumbers whole stations. **packing** is mandatory: **continuous** runs separate gap-free "
            + "counters for input and output, **perStationAligned** puts both directions of one station on a shared base. Lengths are "
            + "rounded up to full bytes, Diagnosis rows (StartAddress -1) are never touched, and writes are ordered so no intermediate "
            + "overlap occurs. Overlaps with modules outside the selection abort the run unless **ignoreForeignConflicts** is set.\r\n"
            + "- Numeric coercion follows GetAttributeInfos on the Address (e.g. UInt32 vs Int32); the CLR property setter is the fallback.\r\n"
            + "- F-CPU safety passwords block **compiling**, not writing addresses; **TiaProjectSecurity(safetySessionLogin)** is not "
            + "required for these operations.\r\n"
            + "- Do not set StartAddress via **setDetails** - use **addressSetStart** or **addressAssignRange**.\r\n\r\n"
            + "### CPU address space (informational)\r\n"
            + "**TiaDeviceItem(addressSpaceList)** reads the peripheral address space of one CPU in a single call via "
            + "**GetService(AddressController).Addresses**. It is the only operation using that service, and it never writes.\r\n\r\n"
            + "| Question | Operation | Openness source | Scope |\r\n"
            + "| --- | --- | --- | --- |\r\n"
            + "| Which addresses does this module own? | **addressList** | DeviceItem.Addresses | one module or station |\r\n"
            + "| Which addresses exist on this CPU at all? | **addressSpaceList** | GetService(AddressController).Addresses | every IO device of the CPU |\r\n\r\n"
            + "- Measured on a live project: the CPU head has **Addresses.Count 0**, while its AddressController returns all rows of "
            + "the assigned drives. So an empty **addressList** on a CPU is correct, not a bug.\r\n"
            + "- Each row is attributed to its real owner: **Address.Parent** is the carrying DeviceItem, and walking its parents up "
            + "to the Device yields **ownerStation** plus **ownerDeviceItemPath**, which can be passed straight back to "
            + "**addressList** or **addressSetStart**. **Address.AddressControllers** points to the managing CPU.\r\n"
            + "- **analysis** gives usedBytes, gaps, overlaps and **nextFreeAddress** per direction over the whole space - use it to "
            + "choose a free **startAddress** for **addressAssignRange** instead of guessing.\r\n"
            + "- Never feed this view into a collision check for **addressAssignRange**: the rows belong to other stations that report "
            + "to the same CPU, which once produced 79 phantom conflicts. Foreign reservations come from **DeviceItem.Addresses** of "
            + "the stations outside the selection.\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="GettingStartedResourceUri"/>.</summary>
        public const string GettingStartedGuideMarkdown =
            "## Getting started with TIA MCP\r\n\r\n"
            + "### 1 Session\r\n"
            + "Tools never bind automatically. Start with **TiaInstance(acquire)** and **version** (e.g. V21; **TiaInstance(versions)** "
            + "lists them, the highest is preferred), which gets an own instance. Otherwise:\r\n"
            + "1. **TiaServer(status)** or **TiaInstance(info)** - check **bridgeReady**, **sessionConnected**, **sessionGuidance**.\r\n"
            + "2. If no session: follow the instance lifecycle in **" + ConnectionResourceUri + "** — **TiaInstance(list)**, prefer "
            + "**attach** on a matching **mode**, **TiaProject(list)** to reuse empty instances, or **TiaInstance(start)** "
            + "(UI default).\r\n\r\n"
            + "### 2 Open or create a project\r\n"
            + "- **TiaProject(list)** - note **path** for project-scoped tools; omit **path** when exactly one project is open.\r\n"
            + "- **TiaProject(create)** + **TiaProject(open)** or open an existing .ap* file.\r\n"
            + "- Only reading? **TiaProjectFile** answers from the saved files (project folder or archive) in seconds, without an "
            + "instance and while TIA Portal is busy: structure, content, search, xref, programInfo (memory), compare. "
            + "Guide: **" + ProjectFileResourceUri + "**.\r\n"
            + "- A CPU without a project? **TiaPlcOnline** reads state, blocks, values and the diagnostic buffer by IP address "
            + "(start with **TiaPlcOnline(status)**). Guide: **" + PlcOnlineResourceUri + "**.\r\n"
            + "- A STEP 7 V5 project (.s7p, S7-300/400)? **TiaStep7Project(overview)** reads it without STEP 7. Guide: **" + Step7ProjectResourceUri + "**.\r\n\r\n"
            + "### 3 Add hardware (optional)\r\n"
            + "- **TiaDevice(create)** with **orderNumber** + **firmwareVersion** or full **deviceType** id.\r\n"
            + "- **TiaDevice(list)** / **TiaDevice(getDetails)** for station names and DeviceItem tree.\r\n\r\n"
            + "### 4 PLC software\r\n"
            + "Read with **TiaPlcSoftware(get)**, search with **TiaPlcSoftware(textSearch)**, compile with **TiaPlcSoftware(compile)**; "
            + "XML is only needed to change code. For the saved project, **TiaProjectFile(content, search, xref, programInfo)** "
            + "reads many blocks, finds texts and gives cross references and memory figures in one call each.\r\n"
            + "Use the **export-modify-import** pattern (never hand-author SimaticML from scratch). Details: **tia-mcp://docs/plc-software**.\r\n"
            + "1. **TiaPlcSoftware(export, tagTable)** - use exported XML as tag table template; set **LogicalAddress** on every tag.\r\n"
            + "2. **TiaPlcSoftware(import, tagTable)** with **importMode** Override, then **TiaProject(compile)**.\r\n"
            + "3. **TiaPlcSoftware(export, block)** after compile - **isConsistent** must be true; use export as SCL template.\r\n"
            + "4. **TiaPlcSoftware(import, block)** with modified XML, then **TiaProject(compile)** again.\r\n\r\n"
            + "### 5 WinCC Unified HMI to in-project PLC\r\n"
            + "1. **TiaNetwork(interfacesDiscover)** on HMI and PLC — copy **items[].deviceItemPath**; prefer **recommendedForIntegrate**.\r\n"
            + "2. **TiaNetwork(hmiConnectionIntegrate)** — path, hmiDevice, plcDevice, optional connectionName; pass interface paths when "
            + "ambiguous. Both interfaces are put on one subnet (result **subnet**).\r\n"
            + "3. **TiaHmiUnified(get, connection)** — **partner** must be set; compare address to integrate **partnerAddress**.\r\n"
            + "4. **TiaProject(save)**.\r\n"
            + "Do **not** use **TiaHmiUnified(create, connection)** for an in-project PLC. Details: " + NetworkResourceUri + ".\r\n\r\n"
            + TiaArchivePolicyMarkdown
            + "### Common errors\r\n"
            + "Errors are **isError** results with **errorCode** and **hint**; follow the hint.\r\n"
            + "- *Bridge is not connected to an active TIA Portal session* (NOT_CONNECTED) - attach first.\r\n"
            + "- jobId instead of a result - the call still runs in TIA: **TiaJob(result)**, do not repeat it.\r\n"
            + "- *Device not found* - use **TiaDevice(list)** keys.\r\n"
            + "- *isConsistent: false* (NOT_CONSISTENT) - run **TiaPlcSoftware(compile)** (PLC) or **TiaProject(compile)**.\r\n"
            + "- *not supported in online mode* (ONLINE_MODE) - **TiaDevice(goOffline)**, then retry.\r\n"
            + "- Missing Web server certificate on compile - see **tia-mcp://docs/plc-certificates**.\r\n"
            + "- Blocking modal during compile or library ops - see **tia-mcp://docs/dialogs**; F-CPU safety permission errors may still "
            + "require **TiaProjectSecurity(safetySessionLogin)** after the modal is dismissed.\r\n"
            + "- More: **tia-mcp://docs/plc-software**, **tia-mcp://docs/network**, **tia-mcp://docs/library**, "
            + "**tia-mcp://docs/plc-master-secret**, **tia-mcp://docs/plc-certificates**.\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="NetworkResourceUri"/>.</summary>
        public const string NetworkGuideMarkdown =
            "## Network tools workflow\r\n\r\n"
            + "### Discover paths first\r\n"
            + "Always run **TiaNetwork(interfacesDiscover)** with **path** and **device** before other network tools. "
            + "Use **items[].deviceItemPath** where **hasNetworkInterface** is true (e.g. `PLC_1/PROFINET interface_1`). "
            + "Do not use rail or module paths like `Rail_0` unless **explain** shows NetworkInterface there.\r\n\r\n"
            + "### Subnet vs SubnetMask\r\n"
            + "- **TiaNetworkSubnet** = logical project subnet (e.g. PN/IE_1).\r\n"
            + "- **TiaNetworkNode(setAttributes)** **SubnetMask** = IPv4 mask on a node.\r\n\r\n"
            + "### Create subnet\r\n"
            + "**TiaNetworkSubnet(create)** - type alias **Profinet** maps to Openness **System:Subnet.Ethernet**.\r\n\r\n"
            + "### IO systems\r\n"
            + "**TiaNetworkIoSystem** ops need a controller **deviceItemPath** from **interfacesDiscover**.\r\n\r\n"
            + "### Bulk networking (more than a few stations)\r\n"
            + "Networking one IO device takes three calls: **TiaNetworkSubnet(nodeConnect)**, **TiaNetworkNode(setIpv4)**, "
            + "**TiaNetworkIoSystem(ioConnect)**. From roughly three stations upwards use **TiaNetworkProvision** instead - "
            + "it does all three for the whole selection in a single call and resolves project, subnet, controller "
            + "interface, and IO system once instead of once per station.\r\n\r\n"
            + "Order: **TiaNetworkProvision(preview)** (read-only plan) -> **TiaNetworkProvision(apply)** (same arguments) "
            + "-> **TiaNetworkProvision(status)** (verify the whole selection in one call).\r\n\r\n"
            + "```json\r\n"
            + "{\r\n"
            + "  \"operation\": \"apply\",\r\n"
            + "  \"path\": \"MyProject\",\r\n"
            + "  \"controllerDevice\": \"PLC_1\",\r\n"
            + "  \"controllerDeviceItemPath\": \"PLC_1/PROFINET interface_1\",\r\n"
            + "  \"deviceFilter\": \"Drive\",\r\n"
            + "  \"startAddress\": \"198.18.10.40\",\r\n"
            + "  \"subnetMask\": \"255.255.0.0\"\r\n"
            + "}\r\n"
            + "```\r\n\r\n"
            + "- **deviceFilter** is a case-insensitive substring of the station name; the controller is always excluded.\r\n"
            + "- **groupFilter** is a case-insensitive substring of the station group path (e.g. `8x Drive PN_3`) "
            + "to target only stations in new library folders without touching older groups with the same name.\r\n"
            + "- **device** keys in items[] and **devicesJson** match **TiaDevice(list)** (`groupPath/stationName`, "
            + "or plain name when ungrouped) — never duplicate the station name in the key.\r\n"
            + "- After updating TiaMcpXE, reconnect the MCP client so new operations "
            + "such as **setPnDeviceNumbers** appear; **TiaInstance(info)** reports **mcpToolCount** from the bridge.\r\n"
            + "- **startAddress** counts upwards in natural station order (`Drive_2` before `Drive_10`), skipping the "
            + "network and broadcast address of **subnetMask**.\r\n"
            + "- **subnet** and **ioSystem** are optional: the subnet of the controller interface and its only IO system "
            + "are used by default.\r\n"
            + "- **devicesJson** overrides single stations (address, deviceItemPath, profinetName, pnDeviceNumber) and can "
            + "be combined with **deviceFilter**; addresses it claims are skipped by the automatic counter.\r\n"
            + "- **apply** writes nothing while **preview** reports **conflicts**, runs inside one Openness transaction, "
            + "and skips stations that already match when **skipExisting** is true — GSD devices with a PN number but "
            + "empty ioSystem name count as connected.\r\n"
            + "- **setPnDeviceNumbers** sets PROFINET device numbers only (no subnet/IO reconnect); use "
            + "**pnDeviceNumberFromIpOctet: true** after addresses are assigned to set PN = last IP octet.\r\n"
            + "- Interface paths are detected automatically; a station with several NetworkInterfaces is reported as a "
            + "conflict, pass its **deviceItemPath** in **devicesJson**.\r\n\r\n"
            + "### WinCC Unified HMI–PLC integration\r\n\r\n"
            + "**Default:** To connect a WinCC Unified HMI to a **PLC CPU in the same project**, always use "
            + "**TiaNetwork(hmiConnectionIntegrate)**. Only use **TiaHmiUnified(create, connection)** when you "
            + "deliberately need a connection **without** a project partner (non-integrated shell).\r\n\r\n"
            + "Do **not** use create plus InitialAddress to reach an in-project CPU — validate may pass while **partner** "
            + "stays null. After integrate, read and configure the Unified mirror with **TiaHmiUnified(get/set/validate, connection)**.\r\n\r\n"
            + "### Interface selection for integrate\r\n"
            + "Distributed CPUs (e.g. 1514SP F-2 PN) often expose **several** NetworkInterfaces. The bridge never picks "
            + "the first tree-order interface when that would be ambiguous.\r\n\r\n"
            + "- Run **TiaNetwork(interfacesDiscover)** on HMI and PLC before integrate.\r\n"
            + "- Prefer **items[].recommendedForIntegrate** true, or the row whose **connectedSubnetName** matches the project subnet.\r\n"
            + "- Pass **plcInterfacePath** (and **hmiInterfacePath** if needed) when several interfaces exist or auto-detect fails.\r\n"
            + "- After integrate, confirm **partnerAddress** and **partnerConnectedSubnet** in the integrate response.\r\n\r\n"
            + "Workflow:\r\n"
            + "1. **TiaNetwork(interfacesDiscover)** on the HMI and PLC — note **deviceItemPath**, **connectedSubnetName**, "
            + "**address**, **recommendedForIntegrate**.\r\n"
            + "2. **TiaNetwork(hmiConnectionIntegrate)** — path, hmiDevice, plcDevice, optional connectionName (default first free "
            + "HMI_Connection_n); pass interface paths when discover lists more than one candidate and none is subnet-connected. "
            + "With connectSubnet (default true) the interface that is off a subnet joins the other one's, or both join a new "
            + "PN/IE_n, and a colliding HMI address moves to the next free one; result **subnet** reports it.\r\n"
            + "3. **TiaHmiUnified(get, connection)** — **partner** must be set; compare address to **partnerAddress**.\r\n"
            + "4. **TiaHmiUnified(validate, connection)** — expect valid true.\r\n"
            + "5. **TiaProject(save)**.\r\n\r\n"
            + "Comfort panels: CommunicationManagement often lives on the panel module (e.g. MTP1200 Unified Comfort PRO), "
            + "not on the PROFINET interface. Use **TiaNetwork(hmiConnectionManagementDiscover)** when integrate fails.\r\n\r\n"
            + "### ET200SP / distributed I/O\r\n"
            + "Distributed I/O stations (e.g. **System:Device.ET200SP**) often host **PlcSoftware** on the station "
            + "**Device**, not on the CPU module DeviceItem. The CPU module may lack Openness Classification CPU.\r\n\r\n"
            + "- Run **TiaNetwork(interfacesDiscover)** and pick **items[].recommendedForIntegrate** (e.g. "
            + "`CPU_1514/PN-X1` on subnet PN/IE_1).\r\n"
            + "- **plcCpuPath**: omit for auto-detect, or pass the **station name** (e.g. `MXXXYYY-XPL-PLC`) as partner "
            + "root — not only a nested CPU module path.\r\n"
            + "- Do **not** fall back to **TiaHmiUnified(create, connection)** for an in-project PLC.\r\n\r\n"
            + "### Bridge return values (Openness STA)\r\n"
            + "All MCP tool results are materialized to JSON on the Openness STA thread before the MCP handler serializes them. "
            + "Bridge implementations must return only JSON-safe values (string, number, bool, null, arrays/objects built from those). "
            + "Do not place Openness/COM object references in response DTOs; keep them in private resolver types only.\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="LibraryResourceUri"/>.</summary>
        public const string LibraryGuideMarkdown =
            "## Global vs project library\r\n\r\n"
            + "| Tool | Scope |\r\n"
            + "|------|-------|\r\n"
            + "| **TiaLibrary** | Open/close/save global .al* files |\r\n"
            + "| **TiaLibraryContent** | Types and master copies inside an open global library |\r\n"
            + "| **TiaProjectLibrary** | Types/master copies of the open project |\r\n\r\n"
            + "### Required keys\r\n"
            + "- **TiaLibraryContent** ops need **library** from **TiaLibrary(list)**.\r\n"
            + "- Type ops need **typeName** (or **typeGuid**).\r\n"
            + "- Project-scoped ops need **path** from **TiaProject(list)**.\r\n\r\n"
            + "### After writes\r\n"
            + "Call **TiaLibrary(save)** after creating master copies or types in a global library.\r\n\r\n"
            + "### Library archives (.zal*)\r\n\r\n"
            + "**Create:** open and saved library → **TiaLibrary(archive)** → `.zal*` (e.g. `.zal21`).\r\n"
            + "**Retrieve:** **TiaLibrary(retrieve)** from `.zal*` opens the library → **TiaLibraryContent(...)**.\r\n\r\n"
            + "When the user says archive, compress, pack, zip, unpack, extract, restore, or entpacken for a `.zal*` file, "
            + "use these ops — **not** generic zip tools unless explicitly requested.\r\n\r\n"
            + "### Hardware master copies (Devices and networks)\r\n\r\n"
            + "| Master copy content | Example | targetKind for TiaProjectLibrary(masterCopyInstantiate) |\r\n"
            + "|---------------------|---------|----------------------------------------------------------|\r\n"
            + "| Single device | CPU 1514SP F-2 PN, 1x Drive PN | **Device** (or Auto) |\r\n"
            + "| Device user folder with devices | 8x Drive PN | **DeviceUserGroup** (or Auto) |\r\n"
            + "| Subnet | PN/IE_1 | **Subnet** (or Auto) |\r\n"
            + "| Module under a station | IM 155-6 PN ST | **DeviceItem** + parentDevice |\r\n\r\n"
            + "Folder master copies (names like **8x ...**) contain a DeviceUserFolder with several devices; one call creates "
            + "the folder and all devices. **targetKind Device fails** on them with 'not compatible with "
            + "DeviceComposition.CreateFrom'.\r\n\r\n"
            + "Workflow example - 20 drives in folders of 8 from an '8x' master copy:\r\n"
            + "1. **TiaLibrary(retrieve)** the .zal*, then **TiaLibraryContent(masterCopyInstantiate)** to copy the master "
            + "copy into the project library (no hardware yet).\r\n"
            + "2. **TiaProjectLibrary(masterCopyInstantiate)** with **targetKind DeviceUserGroup** - repeat 3x for 24 devices "
            + "in 3 folders.\r\n"
            + "3. **TiaDevice(list)** - verify folder names and device count.\r\n"
            + "4. **TiaDevice(delete)** - remove the 4 surplus devices from the last folder.\r\n\r\n"
            + "Anti-patterns:\r\n"
            + "- Do **not** fall back to a 1x master copy when an 8x folder master copy exists.\r\n"
            + "- Do **not** call TiaDevice(groupCreate) before instantiating a folder master copy - the folder is created by "
            + "the master copy itself.\r\n"
            + "- Do **not** set targetKind Device on folder master copies.\r\n"
            + "- Do **not** set targetGroup when instantiating a folder master copy at the project root; use targetGroup only "
            + "to nest inside an existing parent folder.\r\n";

        /// <summary>
        /// Safety program (F_FBD / F_LAD) in SIMATIC SD with ESTOP1 and FDBACK; syntax read live in V21 from instructions
        /// placed in the TIA UI and verified by import and compile (PumpLevel1515F, F-RQ relay module).
        /// </summary>
        private const string SafetyProgramGuideMarkdown =
            "### Safety program (F-CPU): ESTOP1, FDBACK and the F-RQ relay module in SD\r\n"
            + "F-blocks are written with **documentWrite** like standard blocks (header pragma `S7_Safety := \"TRUE\"`, "
            + "`S7_PreferredLanguage := \"FBD\"` or `\"LAD\"`). Rules found live in V21:\r\n"
            + "- **Main safety block** (e.g. Main_Safety_RTG1): every import with Override, already the first documentWrite, "
            + "recreates it and the F-runtime group loses its main safety block. Openness has no setter, so the user must select it "
            + "again in Safety Administration; the tool result then carries a notice, **TiaProjectSecurity(safetyRuntimeGroupList)** "
            + "shows mainSafetyBlock empty and the project compile reports \"does not have a valid main safety block\". Therefore: "
            + "write the main safety block exactly once with only the call of an own F-FB (e.g. `F_PumpSafety`) as multi-instance "
            + "(`VAR pumpSafety : \"F_PumpSafety\"; END_VAR`, network `RUNG` / `#pumpSafety()` / `END_RUNG`), ask the user to "
            + "reassign it once, and put all later changes into the F-FB only (its import keeps the assignment, verified live). "
            + "After every compile a notice reports the main safety block and the program signatures.\r\n"
            + "- Safety instructions are multi-instances (`estop : ESTOP1;`, `relayFeedback : FDBACK;`) and need the pragma "
            + "`{ f_user_card := \"1\"; f_image_card := \"0\" }` directly before the call, otherwise every operand is rejected "
            + "with \"Operand ... is not valid for this instruction\".\r\n"
            + "- **Every pin** must appear; leave unused outputs empty (`Q_DELAY =>  ,`, `DIAG =>  `). Pin names in capitals.\r\n"
            + "- Pins take operands or literals only (`TRUE`, `FALSE`, `T#500MS`), no expressions: compute AND/OR in an own FBD "
            + "network into a static Bool (`RUNG` / `#a` / `A( in2 := #b )` / `Coil( #x )` / `END_RUNG`).\r\n"
            + "- The safety program may read standard DB members and standard inputs (e.g. the F-RQ readback) and write status "
            + "bits to a standard DB for the standard program and the HMI. It must not read the output process image (compile: "
            + "\"No read access is allowed to the process image of the outputs\"): write FDBACK Q to a static Bool and assign it "
            + "to the F-DQ tag and to the status bit in own networks.\r\n"
            + "- Acknowledge safety functions with a push button on an input that the safety program reads directly (here "
            + "`PB_Reset`); an acknowledgment from the HMI alone needs the instruction ACK_OP. The F-I/O DB of each F-module "
            + "(all at once: **fIoDbName** in TiaDeviceItem(channelList) of the station; e.g. `F00002_F-DI_1`) takes the reintegration "
            + "`RUNG` / `\"PB_Reset\"` / `Coil( \"F00002_F-DI_1\".ACK_REI )` / `END_RUNG`; its QBAD feeds FDBACK QBAD_FIO, its "
            + "ACK_REQ the HMI. Without ACK_REI the compile warns \"does not contain re-integration for the F-module\".\r\n\r\n"
            + "ESTOP1 (emergency stop up to SIL3 / PL e, stop category 0 with TIME_DEL T#0S, or 1 with a delay):\r\n"
            + "```\r\n"
            + "RUNG\r\n"
            + "    {\r\n        f_user_card := \"1\";\r\n        f_image_card := \"0\"\r\n    }\r\n"
            + "    #estop.ESTOP1(\r\n"
            + "        E_STOP := \"F_EStop_Ch0\",           // F-DI channel, NC: TRUE = released\r\n"
            + "        ACK_NEC := TRUE,                  // acknowledgment required after release\r\n"
            + "        ACK := \"PB_Reset\",                // reset push button (rising edge)\r\n"
            + "        TIME_DEL := T#0S,\r\n"
            + "        Q => #estopOk,                    // TRUE = may run\r\n"
            + "        Q_DELAY =>  ,\r\n"
            + "        ACK_REQ => \"PumpSafetyIf\".estopAckRequired,\r\n"
            + "        DIAG =>  \r\n"
            + "    )\r\n"
            + "END_RUNG\r\n"
            + "```\r\n"
            + "FDBACK (feedback monitoring of an actuator, here the fail-safe relay module F-RQ 1x24..48VDC/24..230VAC/5A, "
            + "6ES7136-6RA00-0BF0):\r\n"
            + "```\r\n"
            + "RUNG\r\n"
            + "    {\r\n        f_user_card := \"1\";\r\n        f_image_card := \"0\"\r\n    }\r\n"
            + "    #relayFeedback.FDBACK(\r\n"
            + "        ON := #relayRequest,              // estopOk AND pump requested by the standard program\r\n"
            + "        FEEDBACK := #readbackOpen,        // TRUE while the relay contacts are open\r\n"
            + "        QBAD_FIO := \"F00021_F-DQ_2\".QBAD,   // passivation of the F-DQ that drives the relay\r\n"
            + "        ACK_NEC := TRUE,\r\n"
            + "        ACK := \"PB_Reset\",\r\n"
            + "        FDB_TIME := T#500MS,              // feedback must follow Q within this time\r\n"
            + "        Q => #relayOut,                   // then a network #relayOut -> Coil( \"F_PumpRelay\" )\r\n"
            + "        ERROR => \"PumpSafetyIf\".feedbackFault,\r\n"
            + "        ACK_REQ => \"PumpSafetyIf\".feedbackAckRequired,\r\n"
            + "        DIAG =>  \r\n"
            + "    )\r\n"
            + "END_RUNG\r\n"
            + "```\r\n"
            + "F-RQ wiring: an F-DQ channel drives the F-RQ (which one depends on the wiring; ask the user), and the F-RQ reports "
            + "its relays K1 and K2 on two standard input bits, 1 = contact open. Read the actual addresses, never copy them from an "
            + "example: **TiaDeviceItem(channelList)** on the F-RQ for the readback bits and on the F-DQ for its channel bits "
            + "(e.g. `%I10.0`/`%I10.1` and `%Q8.0` in one project, other addresses in the next), and "
            + "**fIoDbName** of the same channelList for the F-I/O DB names. FEEDBACK = K1 AND K2 (network "
            + "before FDBACK). ERROR latches when the readback does not follow "
            + "Q within FDB_TIME (welded or broken relay); Q then stays off until ACK.\r\n"
            + "Standard program side: a standard DB (e.g. `PumpSafetyIf`) carries pumpRequest to the safety program and "
            + "estopOk, relayOn, feedbackFault and the ACK_REQ bits back. "
            + "Without estopOk the standard program "
            + "switches the pump off, ends the manual request and falls back to manual mode (no automatic restart). HMI alarms: "
            + "estopOk with TriggerMode OnFallingEdge, feedbackFault, and the ACK_REQ bits with alarm class Information.\r\n\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="PlcSoftwareResourceUri"/>.</summary>
        public const string PlcSoftwareGuideMarkdown =
            "## TiaPlcSoftware (objectKind)\r\n\r\n"
            + "Always set **objectKind**: **block** | **tagTable** | **type** | **watchTable** | **technologyObject**.\r\n\r\n"
            + "Reading only, across many objects? **TiaProjectFile** reads the saved project without TIA Portal: **content** (several "
            + "blocks by name list or wildcard, detail summary | interface | full), **search** (text in code, comments, addresses), "
            + "**xref** (who uses what), **programInfo** (load and work memory, call structure, assignment list) and **sources** "
            + "(.scl, .awl, .db, .udt). Changes always go through TiaPlcSoftware. Guide: **" + ProjectFileResourceUri + "**.\r\n\r\n"
            + "What runs in the CPU itself (state, loaded blocks with source, current values, diagnostic buffer, program status)? "
            + "**TiaPlcOnline** connects to the CPU by IP address without TIA Portal and without the project; it only reads unless "
            + "writeValues or setOperatingState is confirmed. Guide: **" + PlcOnlineResourceUri + "**.\r\n\r\n"
            + "### Write code as text (SIMATIC SD) - SCL, LAD and FBD\r\n"
            + "Preferred way to create and change blocks in every language, without XML: **TiaPlcSoftware(networkGet)** returns "
            + "each network as SIMATIC SD code (language, title, comment), **TiaPlcSoftware(networkWrite)** appends, inserts, "
            + "replaces or deletes networks, **TiaPlcSoftware(documentGet)** / **TiaPlcSoftware(documentWrite)** read and create "
            + "or replace a whole block or PLC data type (declaration, interface, networks). TIA validates the text on import and "
            + "reports errors per network; start from the text of a similar block. Syntax (TIA V21 exports):\r\n"
            + "- LAD rung: `RUNG wire#powerrail` ... `END_RUNG`; contacts `Contact( #a )`, normally closed `I_Contact( #b )`, "
            + "coils `Coil( #q )`, `S_Coil( #q )`, `R_Coil( #q )`; operands `#local`, `\"Tag\"`, `\"DB\".member`, literals `5`, `T#5S`.\r\n"
            + "- LAD parallel branch: mark the join point with `wire#w1` in the main rung and add `RUNG wire#powerrail` (or "
            + "`RUNG wire#w2` for a branch that starts after a contact marked `wire#w2`) ... `END_RUNG wire#w1`.\r\n"
            + "- FBD: `RUNG #a` (first input), then boxes `A( in2 := NOT #b )`, `O( in2 := #c )` and the assignment `Coil( #q )`; "
            + "plain `RUNG` for boxes whose inputs are all named.\r\n"
            + "- Boxes: `{ S7_Templates := \"SrcType := Int\" }` before `GT_Contact( in1 := #x, in2 := 5 )` (EQ/NE/GT/GE/LT/LE, "
            + "LAD and FBD), `Move( in := #x, out1 => #y )`, timers `{ S7_Templates := \"time_type := Time\" }` + "
            + "`#delay.TON( pt := T#5S, et => #elapsed )` followed by `Coil( #q )` for Q (ET must be connected, IN comes from "
            + "the rung), calls `\"FC_x\"( a := #x, Ret_Val => #y )`, an FB with its own instance DB `\"FB_x_DB\"( in := #a, out => #b )` "
            + "(inside `RUNG wire#powerrail` ... `END_RUNG`) and multi-instance `#inst( start := #s, done => #d )`.\r\n"
            + "- Edge contacts: `P_Contact( #in, bit := #edgeMem )` / `N_Contact( #in, bit := #edgeMem )` (edge memory must be "
            + "static or global).\r\n"
            + "- NORM_X / SCALE_X in LAD/FBD are named `Normalize` / `Scale` in SD (the names NORM_X / SCALE_X fail with "
            + "\"Not a Valid instruction\") and need their types in a pragma: `{ S7_Templates := \"[SrcType := Int, DestType := Real]\" }` "
            + "before `Normalize( min := 0, value := #raw, max := 27648, out => #norm )`, then "
            + "`{ S7_Templates := \"[SrcType := Real, DestType := Real]\" }` before `Scale( min := 0.0, value := #norm, max := 100.0, out => #pct )` "
            + "(verified V21 by export and re-import). In doubt, place the box in TIA and read it with documentGet.\r\n"
            + "- SCL network: plain SCL code as network body; one block may mix LAD/FBD and SCL networks (**language** per network).\r\n"
            + "- Global DB: `DATA_BLOCK \"Name\"` with `VAR` / `VAR RETAIN` sections (`{ S7_Setpoint := \"True\" }` before a "
            + "member marks it as setpoint); start values follow the last `END_VAR` as plain assignments `member := 20.0;` "
            + "(no BEGIN, no `:=` in the declaration). Long sources: write the .s7dcl file and use documentImport.\r\n"
            + "- Interface for documentWrite: `VAR_INPUT`, `VAR_OUTPUT`, `VAR_IN_OUT`, `VAR` (static), `VAR_TEMP`, `VAR CONSTANT` "
            + "with `name : Type;`, e.g. `delay : TON_TIME;` or `motor : \"FB_Motor\";`.\r\n\r\n"
            + "Complete minimal FB for **documentWrite** with block, member and network texts (source and resources):\r\n"
            + "```\r\n"
            + "{\r\n    S7_BlockComment := \"MLC_C\";\r\n    S7_BlockTitle := \"MLC_T\";\r\n    S7_Optimized := \"TRUE\";\r\n"
            + "    S7_PreferredLanguage := \"LAD\"\r\n}\r\n"
            + "FUNCTION_BLOCK \"FB_Example\"\r\n"
            + "    VAR_INPUT\r\n        { S7_MLC := \"MLC_A\" }\r\n        start : Bool;\r\n    END_VAR\r\n"
            + "    VAR_OUTPUT\r\n        { S7_MLC := \"MLC_Q\" }\r\n        running : Bool;\r\n    END_VAR\r\n\r\n"
            + "    {\r\n        S7_Language := \"LAD\";\r\n        S7_NetworkComment := \"MLC_N1C\";\r\n        S7_NetworkTitle := \"MLC_N1T\"\r\n    }\r\n"
            + "    NETWORK\r\n        RUNG wire#powerrail\r\n            Contact( #start )\r\n            Coil( #running )\r\n"
            + "        END_RUNG\r\n    END_NETWORK\r\n"
            + "END_FUNCTION_BLOCK\r\n"
            + "```\r\n"
            + "resources (YAML, every id referenced once):\r\n"
            + "```\r\n"
            + "MultiLingualTexts:\r\n  - id: MLC_T\r\n    en-US: Example block\r\n  - id: MLC_C\r\n    en-US: What the block does.\r\n"
            + "  - id: MLC_A\r\n    en-US: Start command\r\n  - id: MLC_Q\r\n    en-US: Running state\r\n"
            + "  - id: MLC_N1T\r\n    en-US: Run\r\n  - id: MLC_N1C\r\n    en-US: The start command sets the running state.\r\n"
            + "```\r\n"
            + "Call it from an OB with its instance DB (create the DB with **TiaPlcSoftware(create)** blockType InstanceDB): "
            + "`RUNG wire#powerrail` / `\"FB_Example_DB\"( start := \"Start\", running => \"Running\" )` / `END_RUNG`.\r\n\r\n"
            + SafetyProgramGuideMarkdown
            + "### Tags, constants and tables without XML\r\n"
            + "**TiaPlcSoftware(create)** with objectKind tagTable, **tagCreate** / **tagSet** / **tagDelete** (name, data type, "
            + "%I/%Q/%M address, comment, HMI flags; **tagCreate** with **tags** creates a whole list in one call) and **constantCreate** / **constantSet** / **constantDelete**; system "
            + "constants via **systemConstantList**. Openness creates FBs only as ProDiag and instance DBs via "
            + "**TiaPlcSoftware(create)** with objectKind block; every other block comes from documentWrite, sourceImport or import.\r\n\r\n"
            + "SimaticML XML (export-modify-import, below) stays available for everything SD does not cover.\r\n\r\n"
            + "### Read, search, export without XML handling\r\n"
            + "- **TiaPlcSoftware(get)** returns one block, tag table, or type as compact JSON (interface with comments, network "
            + "titles/comments, SCL source, LAD/FBD as statements such as `S #x IF P_TRIG(#cmd)`); **detail** summary | interface | full. "
            + "Use it instead of exporting and parsing XML yourself. Cached until the object changes. Read a whole folder in one "
            + "call with **groupPath** (or **names**) instead of one get per block; jump labels, jumps and returns are explicit "
            + "(`LABEL x`, `JMP x IF #c`, `RETURN IF false`), empty networks carry **empty**, dead statements a warning.\r\n"
            + "- **TiaPlcSoftware(codeSearch)** is the cross reference over code: where an **operand** (and its members) is read, "
            + "written, or called in many OBs/FBs/FCs (**access** read | write | call; hits with network, line, code). Use it to "
            + "answer \"who writes X?\" instead of grepping exported XML.\r\n"
            + "- **TiaPlcSoftware(callTree)** shows which OBs run (**secondaryType**, e.g. ProgramCycle) and, recursively, which "
            + "FBs/FCs they call with instance DB or multi-instance, plus FBs/FCs that are never called (**notCalled**). Start "
            + "program analysis with it instead of reading every OB with get; **names** limits the roots to some blocks.\r\n"
            + "- **TiaPlcSoftware(textSearch)** searches titles, comments, interface and code comments, and string constants of many "
            + "objects in one call (regex **pattern**, **groupPath** / **names** / **nameFilter**); it does not search code operands.\r\n"
            + "- **TiaPlcSoftware(export)** exports one object (**name**) or many in one call (**names**, or all below **groupPath**); "
            + "without **targetPath** files go to %TEMP%\\TiaMcpXE\\exports; existing files are replaced (**overwrite**). Exported "
            + "files also fill the get/codeSearch cache, so a following get or codeSearch on them needs no second export.\r\n"
            + "- **TiaPlcSoftware(compile)** compiles only the PLC program, one block folder, or one block and returns compiler "
            + "**messages** - prefer it over **TiaProject(compile)** for PLC work.\r\n"
            + "- Changing texts: never replace wording mechanically. Find with **TiaPlcSoftware(textSearch)**, read the context "
            + "(**TiaPlcSoftware(get)**), formulate every new text completely (grammar, plural, compounds), show the list to the "
            + "user, then **TiaPlcSoftware(textEdit)** with before/after per location (dry run first, dryRun false after "
            + "approval). **TiaPlcSoftware(setText)** sets a single title or comment via the API.\r\n"
            + "- Inconsistent objects: errorCode NOT_CONSISTENT (bulk operations list them as skipped) - compile first.\r\n"
            + "- Online CPU: errorCode ONLINE_MODE - **TiaDevice(onlineStateGet)** shows the state, **TiaDevice(goOffline)** disconnects.\r\n"
            + "- **device** is optional with a single PLC; never run several TIA calls in parallel - use one bulk call instead.\r\n\r\n"
            + "### Create program workflow\r\n"
            + "1. **TiaDevice(create)** - add S7-1200/1500 PLC (**orderNumber** + **firmwareTryList** or **deviceType**).\r\n"
            + "2. **TiaPlcSoftware(export, tagTable)** - export Default tag table (or existing table) as XML template.\r\n"
            + "3. Edit XML: add **SW.Tags.PlcTag** entries with **LogicalAddress** (see below); do not leave addresses empty.\r\n"
            + "4. **TiaPlcSoftware(import, tagTable)** with **importMode** Override.\r\n"
            + "5. **TiaProject(compile)**.\r\n"
            + "6. **TiaPlcSoftware(export, block)** - export Main [OB1] or other block as SCL/LAD template (**isConsistent** must be true).\r\n"
            + "7. Edit XML: add logic in **NetworkSource** (SCL rules below).\r\n"
            + "8. **TiaPlcSoftware(import, block)** with **importMode** Override.\r\n"
            + "9. **TiaProject(compile)** - import success does not mean compile success.\r\n"
            + "10. **TiaPlcSoftware(export, …)** - verify **LogicalAddress** and block content on disk.\r\n\r\n"
            + "### Tag table SimaticML\r\n"
            + "Root: `<Document><Engineering version=\"V21\"/><SW.Tags.PlcTagTable>…` (Engineering version = **tiaVersion** of the instance)\r\n"
            + "Per tag (`SW.Tags.PlcTag`, CompositionName=\"Tags\"):\r\n"
            + "- **DataTypeName** (Bool, Int, Real, …)\r\n"
            + "- **Name**\r\n"
            + "- **LogicalAddress** - required for usable S7 tags; empty → TIA shows invalid address\r\n"
            + "- **ExternalAccessible/ExternalVisible/ExternalWritable** - typically true for HMI/OPC\r\n\r\n"
            + "Address examples (M area, device view):\r\n"
            + "| Type | Example |\r\n"
            + "|------|--------|\r\n"
            + "| Bool | %M0.0, %M0.1 |\r\n"
            + "| Real | %MD4, %MD8 (4-byte aligned) |\r\n\r\n"
            + "**importMode** Override replaces the **entire** tag table - keep all existing tags in the XML.\r\n\r\n"
            + "### SCL block SimaticML\r\n"
            + "Always derive from **TiaPlcSoftware(export, block)** of a compiled block in the same TIA version.\r\n"
            + "Do not start from repo placeholders (`smoke-tests/fixtures/plc/sample-block.xml` - invalid for blocks/types).\r\n\r\n"
            + "SCL **NetworkSource** uses StructuredText (TIA V21 exports: `…/StructuredText/v4`; not checked for V19/V20). "
            + "Always copy the xmlns from your last successful **export**.\r\n"
            + "- Global PLC tags: `<Access Scope=\"GlobalVariable\">` + `<Symbol><Component Name=\"TagName\">` with "
            + "**HasQuotes=\"true\"** on Component when the SCL name is quoted\r\n"
            + "- Block constants (FC): `<Access Scope=\"LocalConstant\"><Constant Name=\"CONST_NAME\"/></Access>`\r\n"
            + "- Bool literals: **TypedConstant** with `<ConstantValue UId=\"…\">bool#true</ConstantValue>` - not Token TRUE/FALSE\r\n"
            + "- Real literals: **TypedConstant** with `<ConstantValue UId=\"…\">real#12.5</ConstantValue>`\r\n"
            + "- Do **not** use LiteralConstant + ConstantType inside SCL StructuredText (rejected by import/compile)\r\n"
            + "- **ConstantValue** must include a **UId** attribute in SCL XML\r\n"
            + "- SCL allows **one** CompileUnit per block (no second network via import)\r\n"
            + "- Keep **UId** values unique within each CompileUnit; copy patterns from export\r\n\r\n"
            + "### SCL - call user FC (void)\r\n"
            + "SCL equivalent: `\"FC_Name\"();`\r\n\r\n"
            + "Workflow: insert **one** call line in TIA, **TiaPlcSoftware(export, block)**, copy the Call XML fragment.\r\n\r\n"
            + "Correct SimaticML (void FC):\r\n"
            + "`<Access Scope=\"Call\">` → `<CallInfo BlockType=\"FC\">` (no Name attribute on CallInfo)\r\n"
            + "→ `<Instance Scope=\"GlobalVariable\"><Component Name=\"FC_Name\"/></Instance>`\r\n"
            + "→ `<Token Text=\"(\"/>` and `<Token Text=\")\"/>` inside CallInfo → trailing `<Token Text=\";\"/>`\r\n\r\n"
            + "**Do not:**\r\n"
            + "- Set `Name=\"FC_Name\"` on `<CallInfo>` alone - import and compile may succeed but TIA **silently removes** "
            + "the call (empty `;` left in NetworkSource)\r\n"
            + "- Reuse FB call XML (`Instance Scope=\"LocalVariable\"`) for FC calls\r\n"
            + "- Omit parentheses inside CallInfo when Instance is present (compile error)\r\n"
            + "- Hand-write `\"FC_Name\"()` as raw Token elements (import rejected)\r\n\r\n"
            + "### SCL - call user FB (contrast)\r\n"
            + "| Aspect | FC | FB |\r\n"
            + "|--------|----|----|\r\n"
            + "| Instance | Scope=\"GlobalVariable\", Component = FC name | Scope=\"LocalVariable\", multi-instance in VAR |\r\n"
            + "| CallInfo Name attribute | no | often via Instance + parameters |\r\n"
            + "| Static section | not allowed | allowed |\r\n\r\n"
            + "### FC / FB interface sections\r\n"
            + "| Section | FC | FB |\r\n"
            + "|---------|----|----|\r\n"
            + "| Input / Output / InOut / Temp / Constant | yes | yes |\r\n"
            + "| Static | **no** | yes |\r\n"
            + "| Return | yes (Void: Ret_Val Datatype=\"Void\") | via outputs / FB name |\r\n\r\n"
            + "Import error: `Section 'Static' is not valid for this block` → FC cannot have Static; use global helper tags "
            + "(%M…, %MW…) for cross-cycle state, or convert to FB with instance DB.\r\n\r\n"
            + "### Retrofit workflow (typical extension)\r\n"
            + "Example: new outputs, helper tags, new FC, call from Main OB.\r\n"
            + "1. **TiaPlcSoftware(export, tagTable)** → add tags + LogicalAddress → **import** Override\r\n"
            + "2. **TiaPlcSoftware(export, block)** → new FC logic → **import**\r\n"
            + "3. **TiaPlcSoftware(export, block)** Main → add FC call from export template → **import** Override\r\n"
            + "4. **TiaProject(compile)** - evaluate **PLC device only** (HMI errors may be unrelated)\r\n"
            + "5. **TiaPlcSoftware(export, block)** Main again - verify CallInfo + Instance in NetworkSource\r\n"
            + "6. **TiaProject(save)**\r\n\r\n"
            + "### Verify and troubleshoot\r\n"
            + "- **TiaPlcSoftware(list, tagTable)** returns **tagCount** only - no addresses; use **export** to verify LogicalAddress.\r\n"
            + "- **TiaPlcSoftware(list, block)** - check **isConsistent**; false → **TiaProject(compile)** before export.\r\n"
            + "- Import returns **imported: true** even when tags lack addresses or SCL will not compile - always compile after import.\r\n"
            + "- **Silent import loss (blocks):** malformed CallInfo may be stripped to empty `;` without import or compile error. "
            + "After block import + compile, always **re-export** and inspect NetworkSource.\r\n"
            + "- Post-change checklist: **list(block)** → isConsistent; **export** tagTable for addresses; **export** Main for CallInfo.\r\n"
            + "- Import errors include bridge hints; align XML with your last successful **export** template.\r\n\r\n"
            + "### Stale writes (contentHash)\r\n"
            + "**get**, **attributeGet** and **fingerprintGet** return **contentHash** for blocks, PLC data types, tag tables and "
            + "watch tables (blocks and types: from the TIA fingerprints, so compiling does not change it; tables: from "
            + "ModifiedTimeStamp). Pass it as **expectedContentHash** to the write (networkWrite, documentWrite, import, tagSet, "
            + "delete, ...): when the object changed in the meantime the write is refused with **CONTENT_CHANGED** before anything "
            + "is written, and **details.changed** lists the current hashes. A successful write returns the new **contentHashes**, "
            + "so the next write can use them without reading again. For writes that touch other objects than **name** (import, "
            + "sourceImport, textEdit) pass a JSON object of name to hash; \"absent\" requires that the object does not exist yet.\r\n\r\n"
            + "### Version control (VCI)\r\n"
            + "**TiaVersionControl** maps project objects to files in a workspace folder (typically a Git working copy): "
            + "**workspaceCreate** (name, rootPath), **objectExport** per object (block, type, tagTable, watchTable, "
            + "technologyObject, plcSoftware or device; compile first, inconsistent objects are refused), then **mappingList** "
            + "with **withStatus** shows which side changed. **sync** with **projectToWorkspace** writes the files, "
            + "**workspaceToProject** imports changed files (then compile and save). Commit and pull with the version control "
            + "tool; after a fresh clone, **objectConnect** maps objects to the existing files.\r\n\r\n"
            + "### User folders\r\n"
            + "**groupCreate** / **groupDelete** under **groupPath** for organizing imports.\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="HmiUnifiedResourceUri"/>.</summary>
        public const string HmiUnifiedGuideMarkdown =
            "## TiaHmiUnified (WinCC Unified)\r\n\r\n"
            + "Always set **objectKind**: **screen** | **tag** | **tagTable** | **connection** | **alarmClass** | **discreteAlarm** | **analogAlarm** | **runtimeSetting** | **languageAndFont**.\r\n\r\n"
            + "**Runtime settings** (Language & font, OPC UA, login, diagnostics, reporting): see "
            + HmiUnifiedRuntimeSettingsResourceUri + ".\r\n\r\n"
            + "**Connections** (PLC links, drivers, addresses): see " + HmiUnifiedConnectionsResourceUri + ".\r\n\r\n"
            + "### Direct operations before XML (enforced)\r\n"
            + "Change existing screens, items, interfaces, dynamizations, events, tags and alarms **only** with direct operations; "
            + "**TiaHmiUnified(help, topic=directVsXml)** maps each task to its operation with an example call. One call covers many "
            + "items: a wildcard in **name** (instCheckbox_*), **names**, **itemType** / **containedType** on itemSet, itemBindTag, "
            + "itemUnbind and itemDelete (one result per item); **itemSet** with **Interface/<name>** sets faceplate interface values "
            + "(also the tag name of a tag parameter); **itemBindTag** takes member paths of structured tags (Recipe.line[1].count, "
            + "HMI indices from 0). **importXml** is a last resort: it needs **justification** (newObject, noDirectOperation + "
            + "missingOperation, userRequestedXml, crossProjectTransfer), returns a plan with **suggestedCalls** instead of replacing a "
            + "screen with items or a table with tags (**confirmReplace** true replaces, **applyAsDirect** true writes a screen's "
            + "differences directly), and runs only on a saved project (**saveFirst**). Measured (V21 Upd. 3, 192 items): export "
            + "2.5 min, import 9.5 min; a direct itemSet about 1 s per item.\r\n\r\n"
            + "### Limits (check before planning a task)\r\n"
            + "- **Reading** objects that Openness lacks (cycles, popup and slide-in screens, faceplate types, styles): "
            + "**TiaProjectFile(list | get)** with objectKind reads them from the saved project.\r\n"
            + "- **Not offered by Openness V21 for WinCC Unified** (do not try, ask the user to do it in TIA): recipes, cycles, "
            + "scheduled tasks, alarm groups, popup / slide-in screens, creating text and graphic lists (import only), creating or "
            + "deleting thresholds, creating languages, the runtime settings password and encrypted transfer, faceplate and "
            + "custom control types (read faceplate types with **TiaProjectFile(get)** and objectKind faceplate: items, interface, "
            + "scripts, instances; TiaProjectLibrary(typeExport) exports only their header), alarm audit classes beyond their names, the OPC UA alarm service of a connection (crashes TIA), "
            + "the screen items HmiLabel (Create answers \"Not supported\"; itemCreate creates HmiText instead) and HmiComboBox (no Openness class), groups of screen items; "
            + "HmiProcessControl only on devices that support it (MTP700: \"not supported for this device\").\r\n"
            + "- **Flashing, expression, resource list and tag parameter dynamizations:** **partCreate** on partPath **Dynamizations** "
            + "with **partType** FlashingDynamization | ExpressionDynamization | ResourceListDynamization | TagParameterDynamization and "
            + "**partName** = the property, then **partSet** (e.g. FlashingCondition, AlternateColor); exportXml/importXml keep them.\r\n"
            + "- **Offered but not live-tested on a Comfort panel** (expect TIA errors, verify the result): plant view assignment "
            + "(Unified PC only), CPM plant object instances, faceplate interfaces and events, custom web control interfaces, "
            + "structured HMI tags (members need a PLC UDT connection), audit trail changes (Unified PC with GMP), screen item parts beyond trend areas, and the HMI download "
            + "(the local Unified simulation answered \"Connect to module HMI_RT_1 failed\"; only 127.0.0.1 is allowed as target).\r\n"
            + "- **WinCC Unified PC RT cannot be added through Openness V21:** TiaDevice(create) and TiaDeviceItem(plugNew) refuse "
            + "6AV2 155-... with OPERATION_NOT_SUPPORTED (TIA rejects every item name and ended TIA Portal without one). Add that PC "
            + "station once by hand in TIA Portal or use a project copy that has one; all TiaHmiUnified operations then work on it "
            + "except the download.\r\n"
            + "- **A PC station with WinCC Unified PC RT cannot be downloaded through Openness V21:** its HMI item offers a "
            + "DownloadProvider without connection modes and the Stationmanager offers none (SIMATIC PC station V1.0; the PC "
            + "interface assignment exists only from version 2.x). downloadInfo reports downloadable false with the reason, download "
            + "fails with OPERATION_NOT_SUPPORTED. Download such a station by hand in TIA Portal.\r\n\r\n"
            + "### Prerequisites\r\n"
            + "- Device must expose **HmiSoftware** (check **TiaDevice(getDetails)** → softwareKind **HmiSoftware**).\r\n"
            + "- Valid **WinCC Unified license** required for create/delete; missing license → LicenseNotFoundException.\r\n"
            + "- Classic Comfort/Advanced HMIs use **HmiTarget**: see " + HmiClassicResourceUri + " (TiaHmiClassic).\r\n\r\n"
            + "### Reading and analysis\r\n"
            + "- **TiaHmiUnified(get, screen)** reads one screen or many in one call (**names**, **groupPath**, **nameFilter**) as JSON: "
            + "**detail** summary | items (default: per item type, dynamizations with tag or ScriptCode, event scripts) | full "
            + "(+ all item attributes). Prefer one bulk get over **itemList** / **itemGet** per item.\r\n"
            + "- Screens may live in nested **screen groups**: **TiaHmiUnified(list, screen)** returns **groupPath**, "
            + "**TiaHmiUnified(groupList, screen)** the group paths; every screen operation finds a screen by name in any group.\r\n"
            + "- **TiaHmiUnified(get, tag)**, **TiaHmiUnified(get, discreteAlarm)** and **TiaHmiUnified(get, analogAlarm)** read one "
            + "object or many (**names**, **nameFilter**) with all attributes: tag **PlcTag** (PLC operand), alarm **RaisedStateTag**, "
            + "**TriggerBitAddress**, **AlarmClass**. Alarm texts (**EventText**, **InfoText**) only with **includeTexts** true "
            + "(about 30 ms per alarm); narrow with **names** / **nameFilter** first. Never run several TIA calls in parallel; use one bulk call.\r\n\r\n"
            + "### Screens\r\n"
            + "1. **TiaHmiUnified(list, screen)**\r\n"
            + "2. **TiaHmiUnified(create, screen)** → **TiaHmiUnified(itemCreate, screen)** with **screenName**, **itemType** (e.g. HmiLine) "
            + "and **attributes** for the layout in the same call (Left, Top, Width, Height, Text + optional **language**)\r\n"
            + "3. **TiaHmiUnified(itemSet, screen)** with **attribute** + **value** or **attributes** for later changes\r\n"
            + "4. **TiaHmiUnified(itemBindTag, screen)** links a tag to a property. An IO field shows a tag value only through a tag "
            + "dynamization of ProcessValue (pass **tagName** without **propertyName**); a tag name written into ProcessValue with "
            + "itemCreate/itemSet stays static text.\r\n"
            + "   - Property follows the tag: **propertyName** plus one mapping; **binding** and **evaluationType** are derived and may be left out.\r\n"
            + "   - One limit: **threshold** + **valueAbove** (+ **valueBelow**, default the current static value). IO field red above 100: "
            + "`{tagName: \"Level\", propertyName: \"BackColor\", threshold: 100, valueAbove: \"red\", valueBelow: \"white\"}`.\r\n"
            + "   - Status lamps (Bool or one bit): **colorFalse** / **colorTrue** (+ **bitPosition**).\r\n"
            + "   - Bands: **rangeEntries** JSON array; value type follows **propertyName** (color, bool, number, string).\r\n"
            + "   - Colors: **0xAARRGGBB** (alpha first), #RRGGBB or a CSS name (red, green, gray, ...).\r\n"
            + "   - The result reads the dynamization back: **summary** says in one sentence what TIA now does, **dynamization** holds "
            + "tag and mapping entries. Arguments that contradict each other or would be ignored are rejected with **details.suggestedCall**.\r\n"
            + "   - **TiaHmiUnified(itemGet, screen)** lists **dynamizations** and **dynamizationSummary**; its property values are the "
            + "static values. **TiaHmiUnified(itemUnbind, screen)** removes a dynamization.\r\n"
            + "   - Faceplates and custom controls: **propertyName** may be an interface property (or Interface/<name>); the tag is "
            + "bound on that interface property. **TiaHmiUnified(faceplateInterfaceCopy, screen)** copies the interface wiring of one "
            + "instance to the other instances of the same type (dryRun first, optional **tagReplace** for per-instance tags).\r\n"
            + "5. **TiaHmiUnified(itemEventCreate, screen)** for button/control events (+ optional **script**)\r\n"
            + "   - Existing scripts: **TiaHmiUnified(scriptSearch, screen)** finds lines (item, handler, field), "
            + "**TiaHmiUnified(scriptEdit, screen)** replaces exact snippets (dry run first, **dryRun** false after approval).\r\n"
            + "6. **TiaHmiUnified(delete, screen)** for cleanup\r\n\r\n"
            + HmiUnifiedScriptCheatSheetMarkdown
            + "### Status lamps (Singlebit color dynamization)\r\n"
            + "1. **TiaHmiUnified(itemCreate, screen)** with **itemType** HmiRectangle (or similar indicator shape).\r\n"
            + "2. **TiaHmiUnified(itemSet, screen)** — Left, Top, Width, Height; optional static **BackColor** via **0xAARRGGBB**.\r\n"
            + "3. **TiaHmiUnified(itemBindTag, screen)** — **propertyName** BackColor, **tagName**, **colorFalse**, **colorTrue**.\r\n"
            + "Example palette (valve control): Open/Close FB gray **0xFF808080** / green **0xFF00AA00**; Running yellow **0xFFFFCC00** / green; Fault gray / red **0xFFCC0000**; Interlock gray / orange **0xFFFF8800**.\r\n\r\n"
            + "### Range dynamization (MappingTable)\r\n"
            + "Use for analog tags, percent scales, or multi-band property mapping (BackColor, Visible, Text, numeric layout properties when supported).\r\n\r\n"
            + "| evaluationType (derived) | Use case | Arguments |\r\n"
            + "|---|---|---|\r\n"
            + "| direct | Tag value is the property value | tagName (+ propertyName) |\r\n"
            + "| singleBit | Bool lamp, two colors | colorFalse, colorTrue |\r\n"
            + "| range | One limit | threshold, valueAbove (+ valueBelow) |\r\n"
            + "| range | Analog / multi-band | rangeEntries |\r\n\r\n"
            + "Bands are checked against the tag data type: a band outside is rejected, one reaching beyond is clipped, uncovered "
            + "values are named in notices (the property keeps its static value there).\r\n\r\n"
            + "**rangeEntries** JSON (bands sorted by from; touching boundaries are normalized like Openness v21):\r\n"
            + "`[{\"from\":0,\"to\":25,\"value\":\"0xFF00AA00\"},{\"from\":25,\"to\":75,\"value\":\"0xFFFFCC00\"},{\"from\":75,\"to\":100,\"value\":\"0xFFCC0000\"}]` → applied as `[0,25]`, `[26,75]`, `[76,100]`.\r\n\r\n"
            + "Examples:\r\n"
            + "1. Temperature analog → BackColor: three color bands (hex **0xAARRGGBB**).\r\n"
            + "2. Percent 0–100 → Visible: `[{\"from\":0,\"to\":50,\"value\":\"false\"},{\"from\":50,\"to\":100,\"value\":\"true\"}]` → `[0,50]` / `[51,100]`.\r\n"
            + "3. Numeric property → `[{\"from\":0,\"to\":100,\"value\":\"42\"}]` when the target property accepts a number.\r\n\r\n"
            + "Rules: true overlaps (e.g. [0,50] and [40,100]) are rejected; Color values always **0xAARRGGBB**; re-binding replaces existing dynamization on the same propertyName.\r\n\r\n"
            + "### Tags\r\n"
            + "- **TiaHmiUnified(create, tagTable)** then **TiaHmiUnified(create, tag)** with **tagTable**\r\n"
            + "- **TiaHmiUnified(set, tag)** with **attribute** + **value** (one attribute per call). **StartValue** writes the tag's start value (**InitialValue**); **HmiStartValue** / **PlcStartValue** are the linear-scaling range ends and are set only under their own names.\r\n"
            + "- Many tags: **TiaHmiUnified(create | set, tag)**, several in one request with **TiaBatch(run)**; XML only for new tables or transfers (see above).\r\n"
            + "- Tag table XML (new tables, transfers): **TiaHmiUnified(exportXml, tagTable)** / **importXml, tagTable)** per tag table on HmiSoftware.TagTables; optional **includeAlarms**; file **fileName** defaults to {name}.xml. YML **export/import, tagTable** is often unavailable in Openness v21.\r\n"
            + "- Screen XML (new screens from templates, transfers): **TiaHmiUnified(exportXml, screen)** / **importXml, screen)** for full screen + items (schemaVersion 1); MappingTable/ValueConverter on Tag dynamizations are supported.\r\n"
            + "- Screen XML import MVP: ScriptDynamization triggers and deferred text-layout ordering are not fully supported yet. Faceplate and custom control interfaces are exported per property (Interface/InterfaceProperty: PropertyName, Value, Dynamizations) and set again on import; a property missing on the new item is reported in warnings.\r\n\r\n"
            + "### Connections\r\n"
            + "- **In-project PLC (default):** **TiaNetwork(interfacesDiscover)** on HMI and PLC, then "
            + "**TiaNetwork(hmiConnectionIntegrate)**, then **TiaHmiUnified(get/validate, connection)** on the mirror. "
            + "See " + HmiUnifiedConnectionsResourceUri + " and " + NetworkResourceUri + ".\r\n"
            + "- **If integrate fails:** fix interface paths or run **TiaNetwork(hmiConnectionManagementDiscover)**; "
            + "**do not** use **TiaHmiUnified(create, connection)** as fallback.\r\n"
            + "- **TiaHmiUnified(list/get/set/validate/delete, connection)** on HmiSoftware.Connections for read/configure.\r\n"
            + "- **TiaHmiUnified(create, connection)** — non-integrated shell only (partner stays null; not for in-project PLC).\r\n"
            + "- Bind a tag to a connection with **TiaHmiUnified(set, tag)**, **attribute** Connection.\r\n"
            + "- Full reference (writable vs read-only properties, address format, workflows): " + HmiUnifiedConnectionsResourceUri + ".\r\n\r\n"
            + "### Alarms\r\n"
            + "1. Pick an alarm class: **TiaHmiUnified(list, alarmClass)** (default classes include Alarm, Warning, "
            + "Information, Notification, AlarmWithReset, WarningWithReset, Critical); create own classes with "
            + "**TiaHmiUnified(create, alarmClass)**.\r\n"
            + "2. **TiaHmiUnified(create, discreteAlarm)** or **(create, analogAlarm)** with **name** and **attributes** (JSON object), "
            + "or all alarms in one call with **alarms** (JSON array, each object flat: name plus the attribute keys, e.g. [{\"name\":\"TankHigh\",\"RaisedStateTag\":\"PumpHmi_levelHigh\",\"EventText\":\"Tank level high\"}]); later changes with "
            + "**TiaHmiUnified(set, …)** (attribute + value or attributes). Every alarm and attribute is reported on its own. Properties:\r\n"
            + "   - Both: **RaisedStateTag** (HMI tag name), **AlarmClass** (class name), **Priority** (0-16), **EventText** "
            + "(alarm text; plain text, optional **language**), **EventText1**-**EventText9** (additional texts), **InfoText**.\r\n"
            + "   - Discrete: **RaisedStateTagBitNumber** (bit of the trigger tag, 0 = bit 0), **TriggerMode** OnRisingEdge | "
            + "OnFallingEdge; optional **AcknowledgmentControlTag** / **AcknowledgmentStateTag** with their bit numbers. "
            + "**TriggerBitAddress** (e.g. PumpHmi.faultMotor.x0) is derived by TIA and read-only.\r\n"
            + "   - Analog: **Condition** LowerLimit | UpperLimit | Equal | NotEqual | LowerLimitOrEqual | UpperLimitOrEqual, "
            + "**ConditionValue** (number). **TriggerAddress** is derived from the tag. Openness V21 offers the limit only as a fixed "
            + "number, not as a tag (e.g. a PLC setpoint); for a variable limit use a discrete alarm on a comparison bit computed in "
            + "the PLC.\r\n"
            + "   - Parameters: **AlarmParameterTags** holds 10 HMI tag names (parameter 1 = index 0). Set the whole list "
            + "(JSON array or comma list, positions kept) or one entry with **AlarmParameterTags[0]** / **AlarmParameterTag1**. "
            + "Show a parameter in the text with the placeholder `{param1}` in **EventText** (e.g. `Tank level high: {param1} %`); "
            + "`{param1:5.1}` sets length 5 and 1 decimal place (default 5.0, decimal). The tool turns placeholders into TIA "
            + "parameter output fields and warns when the parameter has no tag; reading returns the same placeholders.\r\n"
            + "3. **TiaHmiUnified(get, discreteAlarm | analogAlarm)** reads one alarm or many in one call; texts only with "
            + "**includeTexts** true (texts that exist but are empty are named in **emptyTexts**); **includeTexts** raw returns "
            + "the stored markup.\r\n"
            + "4. **TiaHmiUnified(compile, software)** checks tag references and texts.\r\n"
            + "Texts are stored per project language; a project with only en-US keeps every text in en-US. Alarm groups are "
            + "not offered by Openness V21.\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="HmiUnifiedRuntimeSettingsResourceUri"/>.</summary>
        public const string HmiUnifiedRuntimeSettingsGuideMarkdown =
            "## TiaHmiUnified runtime settings (HmiSoftware.RuntimeSettings)\r\n\r\n"
            + "### Not available via Openness V21\r\n"
            + "- The secure **transfer password** that Unified Comfort panels require by the security policy (compile errors \"does "
            + "not comply with the password security concept\" and \"password confirmation does not match\" on <HMI> > Runtime "
            + "settings; TIA checks the attributes SecureTransferPassword and ConfirmSecureTransferPassword) has no Openness "
            + "property, and the obligation cannot be switched off through Openness; the user enters the password and its "
            + "confirmation in TIA Portal (HMI device > Runtime settings). **TiaDevice(create)** of a Unified Comfort Panel names it "
            + "in **securityPrerequisites**, so ask the user early; compile results report it in **diagnoses** (id "
            + "hmiRuntimePassword).\r\n"

            + "- Switching off encrypted transfer is not exposed either (checked on all V21 assemblies and the dynamic attributes of "
            + "panel, HMI_RT_1 and runtime settings).\r\n\r\n"
            + "### TIA Portal UI\r\n"
            + "Open the Unified HMI station → **Runtime settings** → **Language & font**.\r\n"
            + "- **Enable** column: activates a project language for runtime.\r\n"
            + "- **Enable for logging** column: logs alarm texts in that language (requires Enable).\r\n"
            + "- **Fallback font** column: replacement character set (e.g. Siemens Sans).\r\n"
            + "- **Enable language-compatible font families**: may appear in UI; Openness v21 root property table does not "
            + "document it — MCP exposes **EnableLanguageCompatibleFontFamilies** on scope **root** when present on the device.\r\n\r\n"
            + "### Openness object model\r\n"
            + "`HmiSoftware.RuntimeSettings` (`HmiRuntimeSetting`):\r\n"
            + "- `LanguageAndFonts[index]` — runtime languages (association)\r\n"
            + "- `OpcUaServerRuntimeSettings` — scope **opcUa**\r\n"
            + "- `MaxLoginRuntimeSettings` — scope **maxLogin**\r\n"
            + "- `ProcessDiagnosticsRuntimeSettings` — scope **processDiagnostics**\r\n"
            + "- `HmiReportingSettings` — scope **reporting** (dynamic attributes via GetAttributeInfos)\r\n"
            + "- `HmiUpssRuntimeSettings` — scope **upss** (WinCC Unified PC devices of version V20 or newer only; device version, not the TIA Portal version)\r\n"
            + "- `HmiUnifiedTagSettings` — scope **unifiedTag** (WinCC Unified PC devices of version V20 or newer only; device version, not the TIA Portal version)\r\n"
            + "- `TelemetryRuntimeSettings` — scope **telemetry** (when exposed on device)\r\n\r\n"
            + "### MCP workflow — alarm logging language\r\n"
            + "1. **TiaHmiUnified(list, languageAndFont)** — find **index** and confirm **enable** is true.\r\n"
            + "2. **TiaHmiUnified(set, languageAndFont)** — **attribute** EnableForLogging, **value** true (use **index** or **language**).\r\n"
            + "3. **TiaProject(save)** to persist.\r\n\r\n"
            + "### scope reference (MCP parameter scope)\r\n\r\n"
            + "| scope | Openness object | Writable properties | Device constraint |\r\n"
            + "|---|---|---|---|\r\n"
            + "| root | HmiRuntimeSetting | StartScreen, GMPEnabled, BitSelectionStrategyForResourceLists, AutoLogOffURL, CentralPanning, CentralZooming, EnableLanguageCompatibleFontFamilies | All Unified HMI |\r\n"
            + "| opcUa | OpcUaServerRuntimeSettings | ActAsOPCServer | All Unified HMI |\r\n"
            + "| maxLogin | MaxLoginRuntimeSettings | EnableLockAfterNumberOfAttempts, MaxLoginErrors | All Unified HMI |\r\n"
            + "| processDiagnostics | ProcessDiagnosticsRuntimeSettings | EnableProcessDiagnostics | All Unified HMI |\r\n"
            + "| reporting | HmiReportingSettings | (inspect via get; writable attrs from Openness) | Device-dependent |\r\n"
            + "| upss | HmiUpssRuntimeSettings | PersistencyStrategy, GlobalScopePersistencyAuthorization | WinCC Unified PC device version V20 or newer |\r\n"
            + "| unifiedTag | HmiUnifiedTagSettings | IgnoreInitialQCNotifications, IgnoreTimestampNotifications, TagOptimizationActive | WinCC Unified PC device version V20 or newer |\r\n"
            + "| telemetry | TelemetryRuntimeSettings | (inspect via get; writable attrs from Openness) | When available |\r\n\r\n"
            + "### Enum values (scope root)\r\n"
            + "- **CentralPanning** / **CentralZooming**: Customised, Enabled, Disabled\r\n"
            + "- **BitSelectionStrategyForResourceLists**: BitNumberEvaluationType enum name\r\n"
            + "- **PersistencyStrategy** (scope upss): GeneralPersistencyStrategy enum name (e.g. Discard)\r\n\r\n"
            + "### Deprecation (Openness v21)\r\n"
            + "**OperateAsOpcServer** on root is deprecated. Use **TiaHmiUnified(set, runtimeSetting)** with **scope** opcUa and **attribute** ActAsOPCServer.\r\n\r\n"
            + "### Not exposed / reserved\r\n"
            + "- **RuntimeResourceSettings**: marked future in v21 manual — not implemented in MCP.\r\n\r\n"
            + "### UI ↔ MCP response (languageAndFont)\r\n\r\n"
            + "| TIA UI column | JSON field (list/get) |\r\n"
            + "|---|---|\r\n"
            + "| Order | order |\r\n"
            + "| Enable | enable |\r\n"
            + "| Language | language |\r\n"
            + "| Enable for logging | enableForLogging |\r\n"
            + "| Fallback font | fixedFont1 |\r\n\r\n"
            + "### Do not confuse with\r\n\r\n"
            + "| Topic | Use instead |\r\n"
            + "| --- | --- |\r\n"
            + "| Project languages (engineering) | TIA project language settings (not RuntimeSettings) |\r\n"
            + "| Screen item localized text | **TiaHmiUnified(itemSet, screen)** with optional **language** |\r\n"
            + "| UMAC runtime login language | Central user management / login dialog |\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="HmiClassicResourceUri"/>.</summary>
        public const string HmiClassicGuideMarkdown =
            "## TiaHmiClassic (WinCC Basic/Comfort/Advanced)\r\n\r\n"
            + "Classic HMI devices carry an **HmiTarget** (TiaDevice(getDetails) shows softwareKind **HmiTarget**). WinCC "
            + "Unified devices carry HmiSoftware and use TiaHmiUnified instead.\r\n\r\n"
            + "### How Openness changes classic HMI\r\n"
            + "Openness V21 has no Create for screens, tags, connections or lists. Objects are created and changed in three ways:\r\n\r\n"
            + "1. **XML round trip** (the main path): TiaHmiClassic(export) one object or all, edit the XML file, then "
            + "TiaHmiClassic(import) it back (importMode Override replaces an object of the same name, None refuses it). "
            + "A copy is an export, a changed Name element and an import.\r\n"
            + "2. **Master copy**: TiaHmiClassic(createFromMasterCopy) instantiates a master copy of the project library "
            + "(screen, screen template, pop-up screen, tag table, tag, VB script).\r\n"
            + "3. **Attributes**: TiaHmiClassic(get) lists every attribute and writable[]; TiaHmiClassic(set) writes one where "
            + "Openness allows it. In V21 most classic attributes, Name included, are read-only, so renaming also goes through XML "
            + "(the live check found none writable on a TP700 Comfort). Screen items, events, animations and links are not attributes; change them in the XML.\r\n\r\n"
            + "4. **Library type**: TiaHmiClassic(createFromLibraryType) instantiates a released screen or VB script type of "
            + "the project library.\r\n\r\n"
            + "Cross references: classic HMI objects register no CrossReferenceService in V21 (live check), so Openness cannot "
            + "tell where a screen, tag or VB script is used. TiaHmiClassic(libraryTypeGet) shows the library type an object "
            + "is an instance of.\r\n\r\n"
            + "Download: TiaHmiClassic(download, software) loads the panel through its DownloadProvider. It needs pcInterface and "
            + "expectedAddress (the panel's address; any other target and every address that is not allowed is refused) and only plans "
            + "the download until dryRun is false.\r\n\r\n"
            + "User folders: TiaHmiClassic(folderCreate) and TiaHmiClassic(folderDelete) for screens, screen templates, "
            + "pop-up screens, tag tables and VB scripts.\r\n\r\n"
            + "### Object kinds\r\n\r\n"
            + "| objectKind | Openness | Notes |\r\n"
            + "|---|---|---|\r\n"
            + "| screen | ScreenFolder.Screens | folders, master copy |\r\n"
            + "| screenTemplate | ScreenTemplateFolder.ScreenTemplates | folders, master copy |\r\n"
            + "| screenPopup | ScreenPopupFolder.ScreenPopups | folders, master copy |\r\n"
            + "| screenSlidein | ScreenSlideinFolder.ScreenSlideins | name is the SlideinType (Top, Bottom, Left, Right); no delete |\r\n"
            + "| screenGlobalElements | ScreenGlobalElements | one per device; import via HmiTarget.ImportScreenGlobalElements |\r\n"
            + "| screenOverview | ScreenOverview | one per device; import via HmiTarget.ImportScreenOverview |\r\n"
            + "| tagTable | TagFolder.TagTables | folders, master copy; the default tag table cannot be deleted |\r\n"
            + "| tag | TagTable.Tags | needs tagTable; single tags export and import too |\r\n"
            + "| connection | Connections | non-integrated connections only; integrated ones come from TiaNetwork(hmiConnectionIntegrate) |\r\n"
            + "| cycle | Cycles | system cycles are read-only |\r\n"
            + "| textList, graphicList | TextLists, GraphicLists | |\r\n"
            + "| vbScript | VBScriptFolder.VBScripts | folders, master copy |\r\n\r\n"
            + "### Limits from the V21 manual\r\n"
            + "- **Screen objects that export and import**: line, polyline, polygon, ellipse, circle, rectangle, text field, "
            + "graphic view, I/O field, graphic I/O field, button, illuminated button, switch, symbolic I/O field, date/time "
            + "field, bar, symbol library, slider, gauge, clock, function keys, groups, faceplate instances, user view.\r\n"
            + "- **Not exportable**: alarm view, alarm window, alarm indicator, f(t) and f(x) trend views, recipe view, table "
            + "and value table, screen window, HTML browser, media player, PDF and camera view, system diagnostics view, "
            + "status/force, list and combo box, check box, option buttons, pipes and T-pieces, connector, circle and "
            + "ellipse segments and arcs, among others. A screen that holds one fails to export; TiaHmiClassic(export) "
            + "without name lists it in failed[] and continues.\r\n"
            + "- **External tags with an integrated connection** export only the link to the PLC tag; the PLC, the PLC tag "
            + "and the integrated connection must exist before the import. External tag names must be unique across all tag tables.\r\n"
            + "- **Tags with a UDT data type** need a versioned type in the project library.\r\n"
            + "- **Not in Openness for classic HMI**: HMI alarms (discrete, analog), alarm classes and groups, recipes, data and "
            + "alarm logs, user administration, reports, scheduled tasks, runtime settings (e.g. the start screen). Configure "
            + "them in the TIA Portal UI.\r\n\r\n"
            + "### Linking a Comfort panel to a PLC\r\n"
            + "TiaNetwork(hmiConnectionIntegrate) creates the integrated HMI connection on Comfort panels too (hardware "
            + "CommunicationManagement). It lives in the device configuration only: TiaHmiClassic(list, connection) shows the "
            + "non-integrated connections of HmiTarget.Connections, not integrated ones. TiaProject(compile) checks the link.\r\n\r\n"
            + "### XML shapes confirmed live (TP700 Comfort, V21)\r\n"
            + "Export an existing object first and edit that file; these minimal shapes import:\r\n"
            + "- **External tag**: `Hmi.Tag.Tag` with Name and the links AcquisitionCycle, Connection (the integrated "
            + "connection) and ControllerTag (the PLC tag name); TIA derives DataType and HmiDataType.\r\n"
            + "- **Screen items**: inside `Hmi.Screen.ScreenLayer` (composition **Layers**, attributes Index and Name), "
            + "composition **ScreenItems**; the item name is the attribute **ObjectName**, not Name.\r\n"
            + "- **Tag on a screen item** (e.g. the process value of an I/O field): in the item's ObjectList a "
            + "`Hmi.Screen.Property` (composition **Properties**, attribute Name = ProcessValue) holding a "
            + "`Hmi.Dynamic.TagConnectionDynamic` (composition **Dynamic**, attribute Indirect false) with the link "
            + "`<Tag TargetID=\"@OpenLink\"><Name>Motor_Speed</Name></Tag>`. A ProcessValue link directly on the item is rejected.\r\n"
            + "- **Text list entries**: `Hmi.TextGraphicList.TextListEntry` in composition **Entries** (attributes "
            + "DefaultEntry, From, To); the entry text is formatted: `<Text>&lt;body&gt;&lt;p&gt;Running&lt;/p&gt;&lt;/body&gt;</Text>`. "
            + "ListRange takes e.g. Bit.\r\n"
            + "- **VB script**: the code is the attribute **Code** (plus PreCode, Type Sub or Function).\r\n"
            + "- **Screen item types** that imported with only Left, Top, Width, Height and ObjectName: Line, Polyline, "
            + "Polygon, Ellipse, Circle, Rectangle, TextField, GraphicView, GraphicIOField, Button, Switch, SymbolicIOField, "
            + "DateTimeField, Bar, SymbolLibrary, Slider, Gauge, Clock, UserView (`Hmi.Screen.<Type>`). IlluminatedButton is "
            + "refused on a TP700 Comfort (device dependent).\r\n"
            + "- **Import errors that end TIA**: when TIA fails while creating an imported object (message \"Cannot create the "
            + "... object ... Error when calling method 'Create'\", e.g. a system function with an unknown name), the TIA Portal "
            + "V21 process ends. Errors found while reading the file (\"... is not supported\") are harmless. TiaHmiClassic(import) "
            + "therefore saves the project first (saveFirst, default true); after such a crash start TIA again and open the project.\r\n"
            + "- **Event**: `Hmi.Event.Event` (composition **Events**, Name e.g. Press) → `Hmi.Event.FunctionListEventHandler` "
            + "(composition **EventHandler**) → `Hmi.Event.FunctionListEntry` (composition **FunctionListEntries**, attributes "
            + "Name and Type: VBScript calls the VB script of that name, SystemFunction a system function).\r\n"
            + "- **Animation**: e.g. `Hmi.Dynamic.VisibilityAnimation` (composition **Animations**, Name VisibilityAnimation, "
            + "RangeStart, RangeEnd, Visible) with a `Hmi.Dynamic.TagElementTrigger` (composition **VisibilityTag**).\r\n"
            + "- **System function parameter**: in the FunctionListEntry `Hmi.Event.FunctionListEntryParameter` (composition "
            + "**Parameters**, Name as TIA shows it, e.g. \"Screen name\") with the value as link "
            + "`<LinkList><Value TargetID=\"@OpenLink\"><Name>Main</Name></Value></LinkList>`.\r\n"
            + "- **Animation on a tag**: the trigger element carries `<LinkList><Tag TargetID=\"@OpenLink\"><Name>Motor_On</Name></Tag></LinkList>`. "
            + "- **Appearance animation with colors per range**: `Hmi.Dynamic.RangeAppearanceAnimation` (composition **Animations**, "
            + "Name RangeAppearanceAnimation) with a `Hmi.Dynamic.TagElementTrigger` (composition **RangeTag**, Tag link) and one "
            + "`Hmi.Dynamic.Range` per row (composition **RangeValues**: LowerLimit, UpperLimit, BackColor, ForeColor, FlashingType No).\r\n"
            + "- **Faceplate instance**: `Hmi.Screen.FaceplateInstance` with FaceplateTypeName (\"Faceplate_1 V 0.0.2\", type of the "
            + "project library), ObjectName, Left, Top.\r\n"
            + "- **Library**: a screen type allows one instance per device (\"an instance exists in the target device in another "
            + "path\"); TiaHmiClassic(createFromMasterCopy) names a copy T_Button_1 when T_Button exists.\r\n"
            + "- **Group**: `Hmi.Screen.Group` with only ObjectName; its members sit in its own composition **ScreenItems** "
            + "(Left/Top on the group are refused).\r\n"
            + "- **Screen attributes**: BackColor (\"0, 128, 0\") and Number in the screen's AttributeList; the template as "
            + "`<LinkList><Template TargetID=\"@OpenLink\"><Name>McpTemplate</Name></Template></LinkList>` right after it.\r\n"
            + "- **Screen template / pop-up screen**: `Hmi.Screen.ScreenTemplate` / `Hmi.Screen.ScreenPopup` (Name, for pop-ups "
            + "Width and Height) with the same Layers structure as a screen.\r\n"
            + "- **Function key**: `Hmi.Screen.SoftKey` on the screen (composition **SoftKeys**), identified by KeyCode as a number (1 = F1).\r\n"
            + "- **Circle**: Height must equal Width. A circle with other values ended the TIA Portal V21 process during the "
            + "import, so TiaHmiClassic(import) refuses such a file before calling TIA.\r\n"
            + "- Unknown attribute or composition names fail with \"... is not supported\" naming the line, which helps to "
            + "correct the file.\r\n\r\n"
            + "### Typical workflow\r\n"
            + "1. TiaHmiClassic(get, software) — what the device holds.\r\n"
            + "2. TiaHmiClassic(export, screen) with name and targetPath — read the XML.\r\n"
            + "3. Edit the XML (keep IDs unique; references outside the file use TargetID @OpenLink with a Name).\r\n"
            + "4. TiaHmiClassic(import, screen) with sourcePath.\r\n"
            + "5. TiaProject(compile) and TiaProject(save).\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="HmiUnifiedConnectionsResourceUri"/>.</summary>
        public const string HmiUnifiedConnectionsGuideMarkdown =
            "## TiaHmiUnified connections (HmiSoftware.Connections)\r\n\r\n"
            + "A connection links a WinCC Unified HMI to a PLC. HMI tags reference it by name, so the connection must "
            + "exist and be valid before tags can read PLC values.\r\n\r\n"
            + "Every call needs **objectKind** **connection** — also **validate** and **crossReferenceList**, even "
            + "though no other objectKind offers those operations.\r\n\r\n"
            + "### Prerequisites\r\n"
            + "- Attached session: **TiaInstance(attach)**.\r\n"
            + "- Device must expose **HmiSoftware** (check **TiaDevice(getDetails)** → softwareKind **HmiSoftware**).\r\n"
            + "- Classic Comfort/Advanced panels use HmiTarget connections: TiaHmiClassic with objectKind **connection**.\r\n"
            + "- Valid **WinCC Unified license** for create/delete; missing license → LicenseNotFoundException.\r\n\r\n"
            + "### Before you create\r\n\r\n"
            + "**Default:** When the connection must reach a **PLC CPU in the same project**, use "
            + "**TiaNetwork(hmiConnectionIntegrate)** — not **TiaHmiUnified(create, connection)**. Only **create** when "
            + "you deliberately need a **non-integrated** shell (no project partner). Confirm integration with "
            + "**TiaHmiUnified(get, connection)** (**partner** must be set). See " + NetworkResourceUri + ".\r\n\r\n"
            + "### Object model\r\n"
            + "`HmiSoftware.Connections` is an `HmiConnection` composition for read/configure operations. Integrated "
            + "connections are created through **TiaNetwork(hmiConnectionIntegrate)** (HW CommunicationManagement); the "
            + "Unified mirror then exposes **partner**, **node**, and **station** as read-only properties.\r\n\r\n"
            + "### Operations\r\n\r\n"
            + "| Operation | Purpose | Required args |\r\n"
            + "|---|---|---|\r\n"
            + "| **TiaHmiUnified(list, connection)** | Enumerate connections | path, device |\r\n"
            + "| **TiaHmiUnified(create, connection)** | Non-integrated shell only (partner stays null) | path, device, name |\r\n"
            + "| **TiaHmiUnified(get, connection)** | Read all properties | path, device, name |\r\n"
            + "| **TiaHmiUnified(set, connection)** | Write one property | path, device, name, attribute, value |\r\n"
            + "| **TiaHmiUnified(validate, connection)** | Openness property check | path, device, name |\r\n"
            + "| **TiaHmiUnified(crossReferenceList, connection)** | Who references it | path, device, name |\r\n"
            + "| **TiaHmiUnified(delete, connection)** | Remove it (destructive) | path, device, name |\r\n"
            + "| **TiaHmiUnified(export, connection)** | XML export, if Openness offers it | path, device, name, targetPath |\r\n"
            + "| **TiaHmiUnified(import, connection)** | XML import, if Openness offers it | path, device, sourcePath |\r\n"
            + "| **TiaHmiUnified(partGet, connection)** | Read DriverProperties (partPath DriverProperties) | path, device, name |\r\n"
            + "| **TiaHmiUnified(partSet, connection)** | Write a driver property, e.g. partPath DriverProperties/<PropertyName>, attribute Value | path, device, name, partPath, attribute, value |\r\n"
            + "| **TiaHmiUnified(partCreate, connection)** | Create an element in a connection composition, where Openness offers Create | path, device, name, partPath |\r\n"
            + "| **TiaHmiUnified(partDelete, connection)** | Delete an element below the connection (destructive) | path, device, name, partPath |\r\n\r\n"
            + "The OpcUaAlarm service of a connection (GetService<OpcUaAlarm>: DisplayNames, GetNodeId, Import) is not "
            + "offered: calling it on an OPC UA connection ended the TIA Portal V21 process. Create OPC UA alarm types with "
            + "**TiaHmiUnified(create, opcUaAlarmType)** and a known nodeId instead.\r\n\r\n"
            + "### Properties\r\n\r\n"
            + "| Openness property | JSON field | Writable | Notes |\r\n"
            + "|---|---|---|---|\r\n"
            + "| Name | name | yes | Rename allowed; the set response returns the new name |\r\n"
            + "| CommunicationDriver | communicationDriver | yes | Driver name as offered by the installed WinCC Unified drivers |\r\n"
            + "| InitialAddress | initialAddress | yes | Driver-specific address string |\r\n"
            + "| Online (Openness: DisabledAtStartup) | online | yes | true = online, false = offline: the \"Online\" checkbox of "
            + "the TIA connection editor. Openness V21 names the member DisabledAtStartup but inverts it (true = online; live check "
            + "and the manual sample), so MCP reads and writes it as **Online**. **set** still accepts attribute DisabledAtStartup "
            + "with the raw value and warns when false switches the connection OFFLINE |\r\n"
            + "| Comment | comment | yes | Free text |\r\n"
            + "| Partner | partner | **no** | Partner PLC name, from the network topology |\r\n"
            + "| Node | node | **no** | HMI-side interface node |\r\n"
            + "| Station | station | **no** | Partner station |\r\n\r\n"
            + "**set** writes exactly one property per call. Passing partner, node, or station is rejected with the "
            + "writable list before Openness is touched.\r\n\r\n"
            + "### CommunicationDriver and InitialAddress\r\n"
            + "Both are driver-specific strings, and Openness accepts only what the installed WinCC Unified drivers "
            + "define. The exact grammar of **InitialAddress** differs per driver and is not fixed by the MCP layer, so "
            + "do not guess it:\r\n\r\n"
            + "1. Run **TiaHmiUnified(list, connection)** and **TiaHmiUnified(get, connection)** on a connection that "
            + "already works in this project, and mirror the shape of its communicationDriver and initialAddress.\r\n"
            + "2. If the project has none, create the first connection in the TIA connection editor, then read it back "
            + "with **TiaHmiUnified(get, connection)** and use that as the template.\r\n"
            + "3. For SIMATIC S7 drivers the address carries the partner CPU IPv4 address; confirm it against "
            + "**TiaNetwork(interfacesDiscover)** on the PLC interface.\r\n"
            + "4. Always run **TiaHmiUnified(validate, connection)** afterwards — it is the authoritative check for a "
            + "malformed address or an unknown driver.\r\n\r\n"
            + "### End-to-end workflow (in-project PLC)\r\n"
            + "1. **TiaNetwork(interfacesDiscover)** on HMI and PLC — pick **recommendedForIntegrate** or subnet-connected rows.\r\n"
            + "2. **TiaNetwork(hmiConnectionIntegrate)** — hmiDevice, plcDevice, optional connectionName; pass **plcInterfacePath** "
            + "when needed. Both interfaces are put on one subnet.\r\n"
            + "3. **TiaHmiUnified(get, connection)** — **partner** must be set; compare **initialAddress** to integrate **partnerAddress**.\r\n"
            + "4. **TiaHmiUnified(validate, connection)** — expect **valid** true.\r\n"
            + "5. **TiaHmiUnified(set, connection)** — optional Comment, or attribute **Online** (true or false).\r\n"
            + "6. **TiaHmiUnified(create, tag)** then **TiaHmiUnified(set, tag)** — **attribute** Connection, **value** "
            + "the connection name; then **attribute** PlcTag for the PLC tag path.\r\n"
            + "7. **TiaProject(save)**.\r\n\r\n"
            + "### Non-integrated shell (rare)\r\n"
            + "Use **TiaHmiUnified(create, connection)** only when no project partner is intended, then **set** driver/address "
            + "and **validate**. Do not use this path for normal HMI-to-PLC tag work.\r\n\r\n"
            + "### validate\r\n"
            + "Returns **valid**, **count**, **errorCount**, **warningCount**, and **items[]** with **propertyName** plus "
            + "**errors[]** and **warnings[]**. **valid** true means Openness found no error on this connection (warnings "
            + "do not count); it does not compile the project or test the PLC link.\r\n\r\n"
            + "### crossReferenceList before delete\r\n"
            + "Deleting a connection breaks every HMI tag bound to it. Run **TiaHmiUnified(crossReferenceList, "
            + "connection)** first and check **count**. Each item carries **typeName** plus whatever scalar fields the "
            + "Openness cross-reference entry exposes, because that type is not documented for Unified connections. "
            + "**serviceAvailable** false means this Openness version registers no cross-reference service on "
            + "connections — fall back to **TiaHmiUnified(list, tag)** plus **TiaHmiUnified(get, tag)** and compare the "
            + "Connection field. Connections owned by the device configuration can refuse **delete**.\r\n\r\n"
            + "### export and import\r\n"
            + "Openness documents Export/Import for classic HMI connections but not for Unified ones, so availability "
            + "depends on the installed `Siemens.Engineering.WinCCUnified.dll`. When the method is missing the response "
            + "is **exported**/**imported** false with **notSupportedByOpenness** true and a hint — not an error. "
            + "Clone a connection property by property in that case: **get** the source, **create** the copy, then "
            + "**set** each writable property.\r\n\r\n"
            + "These operations take **targetPath** / **sourcePath** (a file, or a directory for export) plus optional "
            + "**exportMode** / **importMode** — **not** the **exportDir** / **importDir** that objectKind **tagTable** "
            + "uses for YML bulk transfer.\r\n\r\n"
            + "### Errors\r\n\r\n"
            + "| Symptom | Cause | Fix |\r\n"
            + "|---|---|---|\r\n"
            + "| LicenseNotFoundException | No WinCC Unified license | Install/activate the license, then retry create or delete |\r\n"
            + "| HmiSoftware not found on device | Classic panel or wrong station | Check softwareKind via **TiaDevice(getDetails)** |\r\n"
            + "| Property is read-only on HmiConnection | partner, node, or station passed to **set** | Use **TiaNetwork(hmiConnectionIntegrate)** for in-project PLC |\r\n"
            + "| partner is null after create | Used create for an in-project PLC | **TiaNetwork(hmiConnectionIntegrate)** then **get** |\r\n"
            + "| validate reports InitialAddress | Address does not match the driver grammar | Copy the shape from a working connection, then validate again |\r\n"
            + "| Connection not found | Renamed earlier in this session | Use the name from the last **set** response or re-run **list** |\r\n"
            + "| Delete refused | Connection owned by the device configuration | Remove the partner assignment in the TIA network view |\r\n\r\n"
            + "### Do not confuse with\r\n\r\n"
            + "| Topic | Use instead |\r\n"
            + "| --- | --- |\r\n"
            + "| TIA Portal session attach | " + ConnectionResourceUri + " |\r\n"
            + "| Subnets, IO systems, interface nodes | " + NetworkResourceUri + " |\r\n"
            + "| PLC-side tags referenced by the HMI | " + PlcSoftwareResourceUri + " |\r\n"
            + "| Classic HmiTarget connections | TiaHmiClassic, " + HmiClassicResourceUri + " |\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="PlcMasterSecretResourceUri"/>.</summary>
        public const string PlcMasterSecretGuideMarkdown =
            "## PLC Master Secret (confidential PLC configuration)\r\n\r\n"
            + "### TIA Portal UI\r\n"
            + "Open the **CPU station** (not a submodule path) → **Properties** → "
            + "**Protection of confidential PLC configuration data**.\r\n\r\n"
            + "Checkbox **Protect confidential PLC configuration data** encrypts sensitive offline CPU configuration "
            + "(e.g. OPC UA certificates). The master secret password is **not stored in the project**; TIA prompts for it "
            + "on download when configured.\r\n\r\n"
            + "Optional second checkbox **Additional protection of downloadable configuration data** maps to "
            + "`WithPasswordAllDataProtection`.\r\n\r\n"
            + "### Openness service\r\n"
            + "`PlcMasterSecretConfigurator` on the **CPU DeviceItem** (`GetService` on the DeviceItem with Classification CPU). "
            + "MCP resolves **device** as the station name from **TiaDevice(list)** (not **deviceItemPath**). The station must "
            + "contain exactly one CPU DeviceItem.\r\n\r\n"
            + "### UI ↔ MasterSecretConfiguration ↔ MCP response\r\n\r\n"
            + "| TIA UI | MasterSecretConfiguration | protectConfidentialPlcConfigurationEnabled |\r\n"
            + "| --- | --- | --- |\r\n"
            + "| Checkbox off | None (0) | false |\r\n"
            + "| Checkbox on, password not set (Setup) | WithoutPassword (2) | true |\r\n"
            + "| Checkbox on, password set | WithPassword (1) | true |\r\n"
            + "| Both checkboxes + password | WithPasswordAllDataProtection (3) | true |\r\n\r\n"
            + "### MCP workflow (disable protection)\r\n"
            + "1. **TiaProjectSecurity(plcMasterSecretGet)** with **path** and **device**.\r\n"
            + "2. If **masterSecretConfiguration** is not `None`, call **TiaProjectSecurity(plcMasterSecretUnprotect)**:\r\n"
            + "   - `WithoutPassword` → omit **password** (bridge calls `Unprotect()`).\r\n"
            + "   - `WithPassword` → pass **password** (`Unprotect(SecureString)`).\r\n"
            + "   - `WithPasswordAllDataProtection` → pass **password** (`UnprotectAllPlcConfiguration()` runs first; when the password is rejected the all-data protection is switched on again and the error names the resulting state).\r\n"
            + "3. **TiaProjectSecurity(plcMasterSecretGet)** again — expect `None` and **protectConfidentialPlcConfigurationEnabled** false.\r\n"
            + "4. **TiaProject(save)** to persist.\r\n\r\n"
            + "### MCP workflow (enable protection, secure)\r\n"
            + "**TiaProjectSecurity(plcMasterSecretProtect)** with **device** and a **password** from the user "
            + "(`Protect(SecureString)`); use it when the CPU is in `WithoutPassword` and does not compile. A CPU that already "
            + "has a password is left unchanged.\r\n\r\n"
            + "### Response fields\r\n"
            + "- **plcMasterSecretGet**: `masterSecretConfiguration`, `masterSecretConfigurationValue`, "
            + "`protectConfidentialPlcConfigurationEnabled`.\r\n"
            + "- **plcMasterSecretUnprotect**: `unprotected`, `masterSecretConfiguration`, "
            + "`previousMasterSecretConfiguration`; idempotent when already `None` (`alreadyDisabled`).\r\n\r\n"
            + "### Not exposed via MCP (use TIA UI or future ops)\r\n"
            + "`ProtectAllPlcConfiguration*`, `ChangePassword`, and `Reset`. "
            + "Siemens documents that **Reset** removes the master secret configuration and **certificates are lost**; "
            + "passwords cannot be read via Openness.\r\n\r\n"
            + "### Do not confuse with\r\n\r\n"
            + "| Topic | Use instead |\r\n"
            + "| --- | --- |\r\n"
            + "| UMAC / project password policy | **TiaUmacUser**, **TiaProjectSecurity(passwordPolicyGet)** |\r\n"
            + "| F-CPU safety offline program password | **TiaProjectSecurity(safetyPassword*)**, **safetySession*** |\r\n"
            + "| PLC read/write protection at download | DownloadConfiguration (`ModuleReadAccessPassword` / `ModuleWriteAccessPassword`) |\r\n"
            + "| Master secret password during CPU download | `PlcMasterSecretPassword` in PreDownloadDelegate (online), not offline checkbox state |\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="PlcCertificatesResourceUri"/>.</summary>
        public const string PlcCertificatesGuideMarkdown =
            "## PLC certificates and Web server certificate\r\n\r\n"
            + "### Prerequisites\r\n"
            + "1. Attached TIA session: **TiaInstance(list)** then **TiaInstance(attach)**.\r\n"
            + "2. Open project: **TiaProject(list)** / **TiaProject(open)**.\r\n"
            + "3. CPU station with **Web server** enabled (S7-1200/1500 as of firmware V2.0+).\r\n"
            + "4. **device** = station name from **TiaDevice(list)**; use **deviceItemPath** when the station has multiple CPUs "
            + "(discover via **TiaDevice(getDetails)**).\r\n\r\n"
            + "### Openness services\r\n"
            + "- **LocalCertificateManager** on the CPU **DeviceItem** → **LocalCertificateStore** → **Certificates** composition.\r\n"
            + "- Web server assignment: **SetAttribute(\"WebserverCertificate\", certificate)** on the CPU DeviceItem.\r\n"
            + "- Not covered here: **OpcUaServerCertificate** on the OPC UA submodule (separate attribute).\r\n\r\n"
            + "### Which operation to use\r\n\r\n"
            + "| Goal | Operations |\r\n"
            + "| --- | --- |\r\n"
            + "| Compile fails: missing Web server certificate | **TiaProjectSecurity(webserverCertificateEnsure)** → **TiaProject(save)** → **TiaProject(compile)** |\r\n"
            + "| Inspect assignment | **TiaProjectSecurity(webserverCertificateGet)** |\r\n"
            + "| List store certificates | **TiaProjectSecurity(plcCertificateList)** |\r\n"
            + "| Custom SAN / subject | **TiaProjectSecurity(plcCertificateCreate)** → **TiaProjectSecurity(webserverCertificateAssign)** |\r\n"
            + "| Import existing file | **TiaProjectSecurity(plcCertificateImport)** → **TiaProjectSecurity(webserverCertificateAssign)** |\r\n"
            + "| Backup / export | **TiaProjectSecurity(plcCertificateExport)** |\r\n"
            + "| Remove assignment | **TiaProjectSecurity(webserverCertificateUnassign)** (destructive) |\r\n"
            + "| Delete from store | **TiaProjectSecurity(plcCertificateDelete)** (destructive) |\r\n\r\n"
            + "### Compile-fix workflow\r\n"
            + "1. **TiaProjectSecurity(webserverCertificateGet)** — if **assigned** is false, continue.\r\n"
            + "2. **TiaProjectSecurity(webserverCertificateEnsure)** — optional **subjectAlternativeNamesJson** with CPU interface IP(s), "
            + "e.g. `[{\"type\":\"IP\",\"value\":\"192.0.2.10\"}]`.\r\n"
            + "3. **TiaProject(save)**.\r\n"
            + "4. **TiaProject(compile)** — hardware compile must succeed for the certificate to be part of the configuration.\r\n\r\n"
            + "**webserverCertificateEnsure** is idempotent: when a certificate is already assigned, **alreadyAssigned** is true and no new "
            + "certificate is created.\r\n\r\n"
            + "### Master Secret interaction\r\n"
            + "If **Protect confidential PLC configuration data** is enabled, certificate create/import may fail. See "
            + "**tia-mcp://docs/plc-master-secret**: run **TiaProjectSecurity(plcMasterSecretGet)** and, if needed, "
            + "**TiaProjectSecurity(plcMasterSecretUnprotect)** before certificate operations.\r\n\r\n"
            + "### SAN / IP guidance\r\n"
            + "For browser HTTPS access, include CPU interface IP addresses or DNS names in **subjectAlternativeNamesJson**. "
            + "Compile may succeed without SANs, but browsers may reject the certificate.\r\n\r\n"
            + "### Response fields (stable)\r\n"
            + "- **plcCertificateList**: `count`, `items[].id`, `items[].subjectCommonName`, `items[].validUntil`, `items[].hasPrivateKey`, `items[].webServerAssigned` (a store certificate does not report its usage).\r\n"
            + "- **plcCertificateCreate**: `created`, `certificateId`, `requestedUsage`.\r\n"
            + "- **plcCertificateImport**: `imported`, `certificateId`, `hasPrivateKey`.\r\n"
            + "- **webserverCertificateGet**: `assigned`, `certificateId`, `subjectCommonName`.\r\n"
            + "- **webserverCertificateEnsure**: `assigned`, `created`, `certificateId`, `alreadyAssigned`.\r\n\r\n"
            + "### Common errors\r\n"
            + "- *GetService&lt;LocalCertificateManager&gt;() returned null* — CPU/firmware does not expose the service.\r\n"
            + "- *Multiple CPU DeviceItems* — pass **deviceItemPath** from **TiaDevice(getDetails)**.\r\n"
            + "- *Certificate id not found* — run **TiaProjectSecurity(plcCertificateList)** for valid **certificateId** values.\r\n\r\n"
            + "### Do not confuse with\r\n\r\n"
            + "| Topic | Use instead |\r\n"
            + "| --- | --- |\r\n"
            + "| Master Secret / confidential PLC config | **tia-mcp://docs/plc-master-secret**, **TiaProjectSecurity(plcMasterSecretGet)** |\r\n"
            + "| UMAC project protection | **tia-mcp://docs/umac**, **TiaUmacUser** |\r\n"
            + "| F-CPU safety offline password | **TiaProjectSecurity(safetyPassword*)** |\r\n"
            + "| OPC UA server certificate | OpcUaServerCertificate on OPC UA submodule (not in this guide) |\r\n";

        /// <summary>
        /// Markdown for <c>resources/read</c> on <see cref="RecipesResourceUri"/>: the tool sequence that built the live test
        /// project PumpLevel1515F (CPU 1515F, ET 200SP, MTP700 Unified, LAD program, process screen) end to end.
        /// </summary>
        public const string RecipesGuideMarkdown =
            "## Workflow recipes\r\n\r\n"
            + "Each step is one tool call; arguments are the canonical keys. Run the calls one after another (never in parallel); "
            + "a call that returns **jobId** is finished with **TiaJob(result)**. Every error carries **hint** with the next tool.\r\n\r\n"
            + "Recipes that only read (get to know a project, find where something is used, check an archive, compare two states) "
            + "need no TIA Portal instance: see the sequences in **" + ProjectFileResourceUri + "**.\r\n\r\n"
            + "### Recipe 1: new project with F-CPU, ET 200SP, LAD program and WinCC Unified panel\r\n\r\n"
            + "**Session and project**\r\n"
            + "1. **TiaInstance(info)**; without session **TiaInstance(list)** and **TiaInstance(attach)** (or **TiaInstance(start)**).\r\n"
            + "2. **TiaProject(list)** — an open project must be saved and closed first (**TiaProject(save)**, **TiaProject(close)**), "
            + "TIA keeps one project per instance.\r\n"
            + "3. **TiaProject(create)** — directory, name.\r\n\r\n"
            + "**Hardware**\r\n"
            + "4. **TiaDevice(typeSearch)** — query e.g. `6ES7 515-2FN03` to get the full type id; then **TiaDevice(create)** — name "
            + "`PLC_Pump`, deviceType `OrderNumber:6ES7 515-2FN03-0AB0/V4.1` (station, CPU and PLC software are all named `PLC_Pump`).\r\n"
            + "5. **TiaDevice(create)** — the ET 200SP head (e.g. orderNumber `6ES7 155-6AU01-0CN0`, firmwareVersion from "
            + "**TiaDeviceItem(moduleTypeSearch)**).\r\n"
            + "6. **TiaDeviceItem(plugLocationsList)** — free slots; **TiaDeviceItem(plugNew)** per module (device, typeIdentifier without "
            + "/V takes the newest variant, name, positionNumber 1, 2, ...). Openness neither adds nor moves the server module: plug "
            + "`OrderNumber:6ES7 193-6PA00-0AA0` last (**serverModuleNotice** of plugNew and **TiaDevice(getDetails)** names the "
            + "slot); if a slot is reported occupied by it, **TiaDeviceItem(plugMove)** it one slot further.\r\n"
            + "7. **TiaDevice(create)** — the HMI (e.g. MTP700 Unified Comfort found with **TiaDevice(typeSearch)**).\r\n"
            + "8. **TiaDevice(getDetails)** — modules appear as siblings of Rack_0 / Rail_0; their names are the deviceItemPath.\r\n\r\n"
            + "**Network**\r\n"
            + "9. **TiaNetwork(interfacesDiscover)** on each station — note the PROFINET interface paths.\r\n"
            + "10. **TiaNetworkSubnet(nodeCreateAndConnect)** on the CPU interface (creates PN/IE_1); "
            + "**TiaNetworkSubnet(nodeConnect)** for the HMI interface.\r\n"
            + "11. **TiaNetworkIoSystem(create)** on the CPU interface; **TiaNetworkProvision(preview)**, then "
            + "**TiaNetworkProvision(apply)** — controllerDevice, controllerDeviceItemPath, deviceFilter `ET200SP`, startAddress, "
            + "subnetMask (optionally devicesJson with profinetName); check with **TiaNetworkProvision(status)**.\r\n"
            + "12. **TiaNetworkNode(setIpv4)** for the HMI interface in the same IPv4 subnet.\r\n"
            + "13. **TiaDeviceItem(addressAssignRange)** — device `ET200SP_Pump`, startAddress, packing `continuous`, alignWords `true` "
            + "(analog values on even bytes), dryRun first; **TiaDeviceItem(addressList)** to read the addresses.\r\n\r\n"
            + "**PLC program** (see " + PlcSoftwareResourceUri + ")\r\n"
            + "14. **TiaPlcSoftware(tagCreate, tagTable)** with **tags**: all I/O signals in one call (tagName, dataType, logicalAddress "
            + "from step 13, comment).\r\n"
            + "15. **TiaPlcSoftware(documentWrite, block)** — a global DB for the HMI interface (`DATA_BLOCK \"PumpHmi\"`), then FBs/FCs in "
            + "LAD or SCL (long sources: sourceFile). Start from **TiaPlcSoftware(documentGet, block)** of a similar block. Analog "
            + "scaling in LAD: `Normalize` / `Scale` with an S7_Templates pragma (PLC guide), or NORM_X / SCALE_X in an SCL network. Typed literals "
            + "(`INT#0`, `INT#27648`, `REAL#100.0`) avoid the warning \"A loss of value accuracy is possible\".\r\n"
            + "16. **TiaPlcSoftware(create, block)** — blockType InstanceDB, instanceOf the FB; call it from Main via documentWrite.\r\n"
            + "17. **TiaPlcSoftware(compile, block)** — fix messages until errorCount 0.\r\n"
            + "18. Document the program in the same SD sources: `S7_BlockTitle` and `S7_BlockComment` in the attribute pragma before "
            + "the declaration, `{ S7_MLC := \"MLC_x\" }` before every member (further member attributes follow after `;`), "
            + "`S7_NetworkTitle` and `S7_NetworkComment` in every network pragma. The texts go into resources (`MultiLingualTexts:` "
            + "with `- id: MLC_x` and `en-US: text`); every id must be referenced. Single texts: **TiaPlcSoftware(setText, block)** "
            + "(also on F-blocks), title and comment of **TiaPlcSoftware(networkWrite, block)**, tag comments with "
            + "**TiaPlcSoftware(tagSet, tagTable)**. Check with **TiaPlcSoftware(get, block)** detail interface that every block, "
            + "member and network has a title and comment.\r\n\r\n"
            + "**Safety program** (F-CPU; syntax and rules in " + PlcSoftwareResourceUri + ", section Safety program)\r\n"
            + "- Tags for the F-DQ channel that drives the relay and for the readback bits (**TiaDeviceItem(channelList)** on the "
            + "F-RQ); a standard interface DB for request, acknowledgment and states (**documentWrite**).\r\n"
            + "- An own F-FB with ESTOP1 and FDBACK (**documentWrite**, `S7_Safety := \"TRUE\"`); the main safety block only calls "
            + "it as multi-instance. Already this first write of the main safety block drops its assignment: ask the user once to "
            + "reassign it in Safety Administration and check with **TiaProjectSecurity(safetyRuntimeGroupList)** (mainSafetyBlock "
            + "set). Later changes go into the F-FB only.\r\n"
            + "- Standard program: safety release in the FB (acknowledgment with the reset push button in the F-FB), HMI alarms for emergency stop, "
            + "feedback fault and acknowledgment request.\r\n\r\n"
            + "**HMI** (see " + HmiUnifiedResourceUri + ")\r\n"
            + "19. **TiaNetwork(hmiConnectionIntegrate)** — hmiDevice, plcDevice, connectionName `HMI_Connection_1` (the connection is "
            + "left enabled at startup).\r\n"
            + "20. **TiaHmiUnified(tagCreateFromPlc, tag)** — plcBlock `PumpHmi`, connection `HMI_Connection_1`: one HMI tag per DB member. "
            + "Single tags: **TiaHmiUnified(create, tag)** with connection and plcTag.\r\n"
            + "21. **TiaHmiUnified(create, screen)**; **TiaHmiUnified(itemCreate, screen)** per item (itemType e.g. HmiButton, "
            + "HmiIOField, HmiBar, HmiText) with **attributes** JSON for the whole layout of the item in the same call "
            + "(result lists applied and failed); unknown names: **TiaHmiUnified(itemGet, screen)** with detail full; nested parts with "
            + "a dotted name (e.g. StraightScale.EndValue).\r\n"
            + "22. **TiaHmiUnified(itemBindTag, screen)** — tagName only for IO fields and bars, propertyName + threshold/valueAbove "
            + "(or rangeEntries, colorFalse/colorTrue) for colors, "
            + "**TiaHmiUnified(itemEventCreate, screen)** with a script for buttons.\r\n"
            + "23. Alarms: one **TiaHmiUnified(create, discreteAlarm)** with **alarms** for all fault bits, each with "
            + "RaisedStateTag (the HMI tag), RaisedStateTagBitNumber, AlarmClass (e.g. Alarm) and EventText; limits with one "
            + "**TiaHmiUnified(create, analogAlarm)** with **alarms** and Condition (e.g. UpperLimit), ConditionValue, AlarmClass (e.g. Warning). "
            + "A process value in the text: AlarmParameterTag1 = the HMI tag, then EventText with {param1} (Alarms section of the HMI guide). Check with "
            + "**TiaHmiUnified(get, discreteAlarm)** includeTexts true.\r\n\r\n"
            + "**Compile and save**\r\n"
            + "24. **TiaProject(compile)** — read **diagnoses[].nextSteps** for known blockers (table below), fix, compile again.\r\n"
            + "25. **TiaProject(save)**.\r\n\r\n"
            + "### Recipe 2: copy hardware between projects as AutomationML (see " + CaxResourceUri + ")\r\n\r\n"
            + "1. In the source project **TiaCax(export)** — targetPath `C:\\Temp\\Plant.aml` (whole project) or with device for one station; "
            + "check **problems[]** (HMI panels are skipped).\r\n"
            + "2. **TiaCax(inspect)** — sourcePath: the file; note **devices[]** and **tagTables[]**.\r\n"
            + "3. Open or create the target project (**TiaProject(save)** and **TiaProject(close)** the source first); "
            + "**TiaDevice(list)** shows which station names already exist.\r\n"
            + "4. **TiaCax(import)** — sourcePath, importOption RetainTiaDevice (skip existing names), MoveToParkingLot (copies as "
            + "`<name>_CAX` in group ParkingLot) or OverwriteTiaDevice (replace); read **devicesAdded** and **problems[]**.\r\n"
            + "5. **TiaDevice(getDetails)** on the imported stations, PLC program and HMI with **TiaPlcSoftware** / **TiaHmiUnified**, "
            + "then **TiaProject(compile)** and **TiaProject(save)**.\r\n\r\n"
            + "### Recipe 3: move a station into another device folder\r\n\r\n"
            + "Openness V21 has no move API (Device.Parent is read-only, the Devices composition rejects IList.Add/Insert).\r\n"
            + "1. **TiaDevice(groupList)** for the target path; a missing folder with **TiaDevice(groupCreate)** (parentGroup for nesting).\r\n"
            + "2. **TiaDevice(move)** with device and targetGroup (e.g. `Line1/Pumps`, `Ungrouped devices`, or empty for the project root). "
            + "The default strategy direct reports **notSupportedByOpenness**, the rejected **attempts[]** and a **copyDeletePlan**.\r\n"
            + "3. If **copyDeletePlan.canMove** is true and the user agrees: **TiaProject(save)**, then **TiaDevice(move)** with strategy "
            + "copyDelete and dryRun true; check **plan.restores** (subnet, IO system and port links, address rows).\r\n"
            + "4. **TiaDevice(move)** with strategy copyDelete: the station is copied via a temporary project library master copy into the "
            + "target, the original is deleted, names, links, node / IO connector attributes and I/O start addresses are restored and "
            + "verified. Any difference rolls the undo transaction back (error NOT_CONSISTENT with details.mismatches).\r\n"
            + "5. Read **hwIdChanges[]** (recompile the IO controller) and **notCarriedOver**, then **TiaProject(compile)**.\r\n"
            + "Stations with PLC or HMI software and IO controllers are refused (references from other stations cannot be restored "
            + "faithfully): the user drags them in the TIA project tree.\r\n\r\n"
            + "### Recipe 4: reusable logic as a versioned library type\r\n\r\n"
            + "For logic that is used several times and maintained in one place (one FB for many pumps) create a **type**, not a "
            + "master copy: a master copy is an unversioned copy, a type has versions and updates its instances.\r\n"
            + "1. Write and compile the FB, FC or PLC data type in SCL, LAD or FBD (**TiaPlcSoftware(documentWrite, block)**, "
            + "**TiaPlcSoftware(compile, block)**).\r\n"
            + "2. **TiaProjectLibrary(typeCreateFromBlock)** — device, blockName (sourceKind PlcType for a data type, folderPath for a "
            + "type folder): the type is created, the program block becomes its instance and version 0.0.1 is released.\r\n"
            + "3. More instances are instance DBs of the same FB (**TiaPlcSoftware(create, block)**, blockType InstanceDB) or "
            + "multi-instances; **TiaProjectLibrary(instancesList)** shows where the type is used.\r\n"
            + "4. Change it later: **TiaProjectLibrary(typeVersionEdit)**, edit the block, **TiaProjectLibrary(typeVersionRelease)**, "
            + "then **TiaProjectLibrary(updateProject)**.\r\n\r\n"
            + "### Recipe 5: standard logic that compiles but is often wrong\r\n\r\n"
            + "The compiler checks syntax and types, not the function. Check these three patterns before reporting a program as done.\r\n\r\n"
            + "**Operating hours and other time counters.** OB1 has no fixed cycle time, so `#seconds := #seconds + 1` in a cyclic "
            + "block counts cycles (thousands per second), not time. Count on a time base instead, e.g. with a TON_TIME "
            + "multi-instance as one-second clock (count in DInt or UDInt, a Real stops counting single seconds after about "
            + "16.7 million):\r\n"
            + "```\r\n#secondClock(IN := #pumpRunning AND NOT #secondClock.Q, PT := T#1s);\r\n"
            + "IF #secondClock.Q THEN\r\n    #runtimeSeconds := #runtimeSeconds + 1;\r\nEND_IF;\r\n#runtimeHours := DINT_TO_REAL(#runtimeSeconds) / 3600.0;\r\n```\r\n"
            + "Alternatives: the same increment in a cyclic interrupt OB (OB 30, fixed cycle), or the RUNTIME instruction.\r\n\r\n"
            + "**Analog input.** The PLC tag is an Int on the word address of the channel: read it with "
            + "**TiaDeviceItem(addressList)** (tagAddresses lists the address of each channel; channel 0 of a module starting at byte 1 "
            + "is %IW1, not %IW2). Raw values 0 to 27648 are the measuring range, 32767 is overflow or wire break. Scale with "
            + "NORM_X and SCALE_X:\r\n"
            + "```\r\n#levelPct := SCALE_X(MIN := 0.0, VALUE := NORM_X(MIN := 0, VALUE := \"LevelRaw\", MAX := 27648), MAX := 100.0);\r\n```\r\n\r\n"
            + "**Push buttons from the panel.** A button that only sets a command bit leaves it set forever. Let the HMI set the bit "
            + "(**TiaHmiUnified(itemEventCreate, screen)** with systemFunction SetBitInTag) and let the PLC take the command and "
            + "reset it in the same cycle, so a lost connection cannot hold a command:\r\n"
            + "```\r\nIF \"HMI_Data\".cmdStart THEN\r\n    #start := TRUE;\r\n    \"HMI_Data\".cmdStart := FALSE;\r\nEND_IF;\r\n```\r\n"
            + "Setting on press and resetting on release in the HMI is no substitute: the release event is lost when the connection drops.\r\n\r\n"
            + "### Known compile blockers (V21) and their fix\r\n\r\n"
            + "| Message (excerpt) | Fix |\r\n"
            + "|---|---|\r\n"
            + "| Password for confidential PLC configuration data is not configured | **TiaProjectSecurity(plcMasterSecretGet)**, test "
            + "projects **TiaProjectSecurity(plcMasterSecretUnprotect)**; otherwise **TiaProjectSecurity(plcMasterSecretProtect)** "
            + "with a password from the user |\r\n"
            + "| At least one local user must have ... Full access including fail-safe | Ask the user: **TiaUmacUser(userAdd)** + "
            + "**TiaUmacUser(userRoleAssign)** role PLCFAdministrator, or **TiaUmacUser(anonymousRoleAssign)** (test only) |\r\n"
            + "| Invalid certificate configuration, please recompile your PLC | **TiaProject(compile)** again |\r\n"
            + "| password ... does not comply with the password security concept / password confirmation does not match (HMI > "
            + "Runtime settings) | WinCC Unified secure transfer password (SecureTransferPassword): no Openness API in V21, the "
            + "user enters it and its confirmation in TIA (" + HmiUnifiedRuntimeSettingsResourceUri + "). Test projects only, when "
            + "the user agrees: create the panel with **TiaDevice(create)** and transferTemplate `default` (a template with "
            + "encrypted transfer switched off; the result of a normal create names it as option testOnly) |\r\n"
            + "| The configuration is missing a user with the function right \u201cUser management\u201d (HMI warning) | "
            + "**TiaUmacUser(userRoleAssign)** with an existing administrator and role HMIAdministrator |\r\n"
            + "| The parameter '#...' might not be initialized (warning) | Check each output per branch; no blanket assignment at "
            + "the start of the block, and check the other outputs too |\r\n\r\n"

            + "CPU firmware V4.x has no protection levels: **TiaProjectSecurity(accessLevelGet)** reports UMAC instead; see " + UmacResourceUri + ".\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="DialogsResourceUri"/>.</summary>
        public const string DialogsGuideMarkdown =
            "## Dialog handling during Openness / MCP automation\r\n\r\n"
            + "### Openness dialog auto-ack and UIA watcher (do not confuse)\r\n\r\n"
            + "| Mechanism | When | How |\r\n"
            + "| --- | --- | --- |\r\n"
            + "| **Openness `TiaPortal.Notification`** (this feature) | Single-button prompts (e.g. OK) during Openness API calls | Bridge registers after **TiaInstance(start)** / **TiaInstance(attach)**; sets **IsHandled** |\r\n"
            + "| **Openness `TiaPortal.Confirmation`** (this feature) | Multi-button decisions during Openness API calls (compile, import, …) | Same handler; sets **IsHandled** and **Result** |\r\n"
            + "| **Openness access UIA watcher** (development only) | \"Openness access\" security dialog at connect/open | Off by default, the user answers the dialog; only **TIA_OPENNESS_AUTO_DISMISS=1** turns it on for development |\r\n\r\n"
            + "No separate MCP tool is required — Confirmation and Notification auto-ack run automatically for all domain tools once a session is attached. "
            + "They are subscribed only while an MCP call runs, so dialogs the user raises in the TIA UI (e.g. delete prompts) go to the user and do not wait for the idle server.\r\n\r\n"
            + "The Openness access watcher confirms the access dialog only when **TIA_OPENNESS_AUTO_DISMISS=1** is set, the Windows "
            + "session is unlocked (UI Automation cannot click on a locked screen), and no Openness access test from the TiaMcpXE "
            + "window is waiting (it pauses the confirmation so the user answers). In every other case the dialog stays for the user, "
            + "and waiting calls report it in **blockedBy**.\r\n\r\n"
            + "### Configuration\r\n\r\n"
            + "Allowed PLC addresses: TiaDevice(goOnline), TiaDevice(download), TiaDevice(upload), online compare, online reads "
            + "and DB snapshot loads reach only IPv4 addresses or CIDR networks that the user put on the allow list in the "
            + "TiaMcpXE window (button Online access) and ticked; every other address is refused (PERMISSION_DENIED) "
            + "before TIA is called. Every online operation is either a read or a write, and the user ticks **Read** and **Write** "
            + "separately per address. Read: TiaDevice(goOnline), TiaDevice(upload), online compare, online reads, creating a DB "
            + "snapshot and the TiaPlcOnline reads. Write: TiaDevice(download) of PLC and HMI, loading a DB snapshot or start values "
            + "into the CPU, TiaPlcOnline(writeValues) and TiaPlcOnline(setOperatingState). The error details name the missing "
            + "access (details.access read or write). The ticks are not saved: after every start of TiaMcpXE nothing is allowed until the user "
            + "ticks the addresses again. Ask the user to allow an address; do not edit the list on the user's behalf. "
            + "Environment variables of the TiaMcpXE.UI process:\r\n\r\n"
            + "| Variable | Effect |\r\n"
            + "| --- | --- |\r\n"
            + "| **TIA_OPENNESS_NO_CONFIRMATION=1** | Disable Confirmation and Notification auto-ack |\r\n"
            + "| **TIA_OPENNESS_CONFIRMATION_RESULT** | Preferred result: **OK**, **Yes**, **Cancel**, **No** (fallback chain if unavailable) |\r\n"
            + "| **TIA_OPENNESS_AUTO_DISMISS=1** | Development only: confirm the Openness access dialog automatically (never in production; **TIA_OPENNESS_NO_AUTO_DISMISS=1** overrides it) |\r\n"
            + "| **TIA_OPENNESS_CONFIRMATION=1** | Enable dialog auto-ack in headless mode (**WithUserInterface** false) |\r\n\r\n"
            + "### Observability\r\n\r\n"
            + "**TiaServer(status)** and **TiaInstance(info)** return:\r\n"
            + "- **confirmationHandlerAttached** — handler subscribed on the portal instance\r\n"
            + "- **confirmationAutoAcknowledge** — effective setting (env + UI mode)\r\n"
            + "- **confirmationPreferredResult** — effective preferred **ConfirmationResult** name\r\n"
            + "- **confirmationEventsHandled** — count of auto-acknowledged Confirmation and Notification events this session\r\n"
            + "- **opennessAccessDialogWatcherActive** — UIA watcher for the Openness access dialog (observes it; a dialog "
            + "waiting for the user shows in **opennessAccessDialogPendingSince**)\r\n"
            + "- **opennessAccessDialogAutoConfirm** — true only with the development switch TIA_OPENNESS_AUTO_DISMISS=1\r\n"
            + "- **opennessAccessDialogAutoDismissPaused** — watcher paused while the user answers the dialog "
            + "(**Test TIA connection** button in TiaMcpXE.UI; \"Yes to all\" there stops the dialog on later re-attaches)\r\n\r\n"
            + "### Limits\r\n\r\n"
            + "- Auto-ack **dismisses** Openness modals; it does **not** fix underlying errors (e.g. missing safety login).\r\n"
            + "- F-CPU compile errors about safety program permission: call **TiaProjectSecurity(safetySessionLogin)** before retrying "
            + "**TiaProject(compile)**. See **tia-mcp://docs/umac** and project safety documentation.\r\n"
            + "- Some TIA dialogs never raise Openness events and remain out of scope (UI-only).\r\n\r\n"
            + "### Siemens reference\r\n\r\n"
            + "TIA Portal Openness API v21: *Event handlers* — **TiaPortal.Notification** (**NotificationEventArgs.IsHandled**) "
            + "and *Program-controlled acknowledgement of dialogs with system events* (**TiaPortal.Confirmation**, "
            + "**ConfirmationEventArgs.Choices** / **Result** / **IsHandled**).\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="UmacResourceUri"/>.</summary>
        public const string UmacGuideMarkdown =
            "## UMAC (project users and roles)\r\n\r\n"
            + "### Prerequisite\r\n"
            + "New V21 projects come with project protection / UMAC, so **TiaUmacUser** / **TiaUmacRole** / **TiaUmacRight** work "
            + "at once (verified with TIA Portal V21: usersList, userAdd and userRoleAssign PLCFAdministrator in a fresh project). "
            + "Projects without UMAC (e.g. created or upgraded from older versions without protection) get it with "
            + "**TiaUmacUser(projectProtect)** (Project.ProtectProject: user and password of the administrator TIA creates); it cannot "
            + "be switched off through Openness, so confirm with the user first.\r\n\r\n"
            + "### Typical workflow\r\n"
            + "1. **TiaUmacUser(usersList)** with **path**.\r\n"
            + "2. **TiaUmacUser(userAdd)** with **password**.\r\n"
            + "3. **TiaUmacUser(userRoleAssign)** with **role** from **TiaUmacRole(systemRolesList)** or custom roles.\r\n"
            + "4. **TiaUmacUser(userRemove)** to clean up test users.\r\n\r\n"
            + "### Anonymous user\r\n"
            + "**anonymousActivate** / **anonymousDeactivate** on **TiaUmacUser**.\r\n";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="CaxResourceUri"/>.</summary>
        public const string CaxGuideMarkdown =
            "## CAx data exchange (AutomationML)\r\n\r\n"
            + "**TiaCax** exchanges the hardware configuration as AutomationML (`.aml`, CAEX 2.15, AR APC recommendation) through "
            + "Openness `Project.GetService<CaxProvider>()`. Typical partners: electrical CAE tools, other TIA projects, plant engineering "
            + "tools, or an AML file written by an agent.\r\n\r\n"
            + "### What AML carries\r\n\r\n"
            + "| In AML | Not in AML |\r\n"
            + "|---|---|\r\n"
            + "| Stations, racks, modules (TypeIdentifier `OrderNumber:...`, `GSD:...`, `System:...`), firmware | Program blocks, PLC data types (use **TiaPlcSoftware**) |\r\n"
            + "| Interfaces, ports, subnets, IO systems, IP addresses, PROFINET device names | WinCC Unified screens, HMI tags, alarms (use **TiaHmiUnified**) |\r\n"
            + "| I/O start addresses and channels | Positions of stations in the network or topology view |\r\n"
            + "| PLC tags in tag tables (name, data type, address, comment) | HMI devices except push button and key panels; drives |\r\n"
            + "| Topology (port interconnections), F-CPU / F-I/O settings, multilingual comments | A few SCALANCE and DCS items listed in the Siemens manual |\r\n\r\n"
            + "### Workflow\r\n\r\n"
            + "1. **TiaCax(export)** with **targetPath** (`.aml`, new file) exports the whole project; add **device** for one station. "
            + "The result has **state** (Success, Information, Warning, Error), **errorCount**, **warningCount**, **problems[]** "
            + "(the Warning and Error messages with **context**, the object chain such as `ET200SP_Pump/Rack_0/F-DI_1`) and "
            + "**content** counts; **allMessages** true adds the whole message tree. A WinCC Unified panel is skipped with "
            + "\"The required attribute TypeIdentifier is invalid or missing\" (state Error); the rest of the file is complete.\r\n"
            + "2. **TiaCax(inspect)** with **sourcePath** reads any AML file without TIA: **devices[]** (path, typeIdentifier, head "
            + "modules), **subnets[]**, **ioSystems[]**, **tagTables[]** with tags, **roleCounts**. **element** (a station name or "
            + "path) or **includeTree** adds the InternalElement tree with attributes, **addresses** and **interfaces** (channels, "
            + "ports, tags).\r\n"
            + "3. **TiaCax(import)** with **sourcePath** and **importOption**. Check **state** and **problems[]**, then "
            + "**devicesAdded** / **devicesRemoved** and **TiaDevice(list)**; save with **TiaProject(save)**.\r\n\r\n"
            + "### importOption (stations whose name already exists)\r\n\r\n"
            + "| Value | Effect |\r\n"
            + "|---|---|\r\n"
            + "| **RetainTiaDevice** (default) | The project station stays, the AML station is skipped |\r\n"
            + "| **MoveToParkingLot** | The project station stays, the AML station is imported as `<name>_CAX` into the device group `ParkingLot`; TIA cancels the import while that group still holds devices (move or delete them first) |\r\n"
            + "| **OverwriteTiaDevice** | The AML station replaces the project station (destructive) |\r\n\r\n"
            + "### Rules and limits (Openness V21)\r\n\r\n"
            + "- The import runs without exclusive access (Openness throws inside exclusive access) and creates no undo step; archive "
            + "the project first (**TiaProject(archive)**) when the import may need to be rolled back.\r\n"
            + "- UMAC: export is always allowed; import needs *Project with read and write access* and *Modify project via Openness API*.\r\n"
            + "- Multiuser: with a server project open beside the local session, export and import act on the server project.\r\n"
            + "- License: importing a CPU by TypeIdentifier needs the STEP 7 license; library based elements (TemplateIdentifier) do not.\r\n"
            + "- Pruned AML (e.g. from an electrical CAE tool) omits auto-created submodules; TIA creates them on import.\r\n"
            + "- I/O start addresses and tag addresses are optional on import; TIA assigns them when missing.\r\n"
            + "- Expected import warnings (live V21): an existing subnet is reused (\"The subnet PN/IE_1 of type Ethernet already "
            + "exists\"); Failsafe_FSourceAddress is write-protected on F-modules (TIA takes it from the F-CPU); an S7-1500 CPU with "
            + "Secure HMI communication announces a compile error.\r\n"
            + "- **devicesAdded** / **devicesRemoved** compare station names before and after; a station replaced by "
            + "OverwriteTiaDevice keeps its name and appears in neither list.\r\n";
    }
}
