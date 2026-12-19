# TiaMcpXE

TiaMcpXE connects AI assistants to Siemens TIA Portal. It is a [Model Context Protocol](https://modelcontextprotocol.io)
(MCP) server that gives an MCP client, such as Claude Code or Cursor, the engineering functions of TIA Portal Openness:
projects, hardware, networks, PLC software, HMI, libraries, user management and PLC simulation.

The assistant works in the TIA Portal you have open, with your projects, while you watch every call in the TiaMcpXE
window.

> TiaMcpXE is not affiliated with or endorsed by Siemens AG. Version 0.1 is a pre-release.

## Top 10 reasons

1. **Reads projects without TIA Portal:** blocks, HMI and hardware straight from the project file or archive
2. **Almost the whole Openness API:** 97.5 % of the V21 functional sections, kept there by a test
3. **Talks to the CPU without TIA Portal:** data block values, watching, diagnostic buffer, alarms, program status
4. **The full online cycle:** download, upload, online comparison, PLC simulation control
5. **Complete HMI:** WinCC Unified and Classic with write access, screens rendered as SVG
6. **Networks in detail:** subnets, IO systems, MRP, sync domains, I-device
7. **Security and safety:** UMAC, safety administration, certificates, know-how protection
8. **Teamwork:** Multiuser with sessions and commit, version control (VCI)
9. **Robust:** one worker process per session, V19 to V21 side by side, long operations as jobs
10. **Safe and guided:** online access only to allowed addresses, 62 prompts and 19 guides

## Why TiaMcpXE

- **Almost the whole Openness API.** 28 tools with 784 operations cover 97.5 % of the functional sections of the
  TIA Portal Openness V21 manual (512 of 525). The remaining gaps and the deliberately left-out areas are listed in
  [OpennessV21Coverage.tsv](TiaMcpXE.Tests/Data/OpennessV21Coverage.tsv), and a test keeps the coverage from falling.
- **Built for AI assistants.** Each tool groups related operations and has a `help` operation. Unknown or missing
  arguments are rejected with a clear message before TIA Portal is called. Tools carry the MCP hints read-only and
  destructive, so clients can ask before changes. 62 prompts and 19 guide documents (MCP resources) describe complete workflows, for example
  creating a PLC with network, I/O system and HMI connection.
- **Isolated and robust.** Each TIA Portal session runs in its own worker process, which loads exactly one Openness
  version. A hanging or crashing TIA Portal does not take the server down, several TIA Portal instances and versions
  (V19, V20, V21) can be used side by side, and long operations such as compiling continue as jobs that the client
  checks later.
- **Reads projects without TIA Portal.** `TiaProjectFile` reads every object kind of the Openness tools (blocks, tags,
  screens, HMI tags and alarms, text lists, library types, hardware, network, users) straight from the project file or
  archive, also Unified faceplate types with their scripts, which Openness does not offer. The project stays loaded
  between calls, so follow-up questions answer in milliseconds. It also draws screens and faceplates as SVG images
  and returns LAD and FBD networks as SimaticML.
- **Talks to the CPU without TIA Portal.** `TiaPlcOnline` connects directly to a real or simulated S7-1200 or S7-1500
  CPU: operating state, blocks with source, data block values, PLC tags, watching values, diagnostic buffer, alarms,
  hardware, PROFINET topology, program upload into files and program status of a block. It only reads, except
  writing values and switching RUN or STOP, which each need an explicit confirmation in the call.
- **Safe by default.**
  - Online actions reach only the PLC addresses you allow with the Online access button of the window, and reading and
    writing are allowed separately per address: **Read** covers going online, upload, online compare, reading values and
    the reading `TiaPlcOnline` operations; **Write** covers download, writing values, RUN/STOP and loading snapshots or
    start values into the CPU. The ticks are not saved, so every start of TiaMcpXE begins with nothing allowed.
  - The HTTP endpoint listens on `127.0.0.1` only and refuses requests from web pages (Origin, Host and content-type
    checks).
  - The Siemens "Openness access" dialog is answered by you, not by the server.
- **Transparent.** The window shows every call with arguments, result, duration and problems, per client and per TIA
  instance. Call transcripts and a diagnostics package (logs of the last minutes in one ZIP file) make problems easy to
  report. Passwords and other secrets are masked in logs.

## Requirements

- Windows (x64) with .NET Framework 4.8
- TIA Portal V19, V20 or V21 with TIA Portal Openness installed and licensed
- The Windows user is a member of the local group **Siemens TIA Openness** (TiaMcpXE reports it when this is missing)
- Optional: S7-PLCSIM V21 for `TiaPlcSim`
- To build: .NET SDK 10

TiaMcpXE contains no Siemens software. It loads the Openness assemblies from the installed TIA Portal at run time and
picks the newest installed version; the environment variable `TIA_MCP_TIA_VERSION` (e.g. `20`) selects another one.

## Getting started

1. Build the solution (see below) or create the installer, and start **TiaMcpXE** (`TiaMcpXE.UI.exe`; its window is titled
   "TIA MCP Bridge").
2. Open TIA Portal, or let the assistant start it.
3. Connect your MCP client to `http://127.0.0.1:47124/mcp`. The button **Connect client…** in the TiaMcpXE window shows
   the configuration for Cursor and the command for Claude Code:

   ```powershell
   claude mcp add --transport http --scope local tia-mcp-xe http://127.0.0.1:47124/mcp
   ```

   `--scope local` registers the server only for you in the current project. Use `--scope user` for all your projects,
   or `--scope project` to share it through `.mcp.json`; Claude Code asks you to approve such a server on the next start.
   This repository already contains a matching [.mcp.json](.mcp.json) for Claude Code.
4. When the server attaches to a TIA Portal instance, TIA Portal may show the Siemens "Openness access" dialog;
   confirm it there.

The ports can be changed in the window while the server is stopped, or with `--http-port` and `--tcp-port`.

## Tools

| Area | Tools |
| --- | --- |
| Server, instances, jobs | `TiaServer`, `TiaInstance`, `TiaJob`, `TiaBatch` |
| Project | `TiaProject`, `TiaProjectSecurity`, `TiaProjectFile`, `TiaVersionControl`, `TiaMultiuser` |
| Hardware | `TiaDevice`, `TiaDeviceItem`, `TiaCax` |
| Network | `TiaNetwork`, `TiaNetworkSubnet`, `TiaNetworkNode`, `TiaNetworkIoSystem`, `TiaNetworkProvision` |
| PLC | `TiaPlcSoftware`, `TiaPlcSim`, `TiaPlcOnline` |
| HMI | `TiaHmiUnified`, `TiaHmiClassic` |
| Libraries | `TiaLibrary`, `TiaLibraryContent`, `TiaProjectLibrary` |
| User management (UMAC) | `TiaUmacUser`, `TiaUmacRole`, `TiaUmacRight` |

### Multiuser Engineering

`TiaMultiuser` covers the Multiuser functions of TIA Portal Openness: project server connections, server groups and
server projects, local and exclusive sessions, the server project view, the lock state, markings and commit. The
guide `tia-mcp://docs/multiuser` describes the three ways of working (exclusive session, server project view,
Multiuser local session). Two things stay with the user:

- **Login:** Openness uses the login stored by the Windows user. Connect to the project server once in the TIA Portal
  user interface of every TIA Portal version you use and save the login.
- **Allow list:** changes on a remote project server (add a project, create or delete sessions, open the server project,
  commit) need the server ticked under *Settings > Safety settings > Allowed project servers*. The ticks are cleared at
  every start; reading needs no tick, and the local project server needs none.

- **Certificate:** the first server call of a TIA Portal version can show the Windows dialog *Confirm certificate*, also
  for an instance without user interface; the call waits until it is answered. Check that it is the project server's own
  certificate and confirm it once per version; waiting calls report the dialog in `blockedBy`.

TIA Portal V19 has no server groups and cannot mark or unmark objects through Openness (TIA marks changed objects itself).
Openness has no check-in for Multiuser local sessions and cannot delete server projects; do both in TIA Portal.

Call any tool with `operation: "help"` for its operations and arguments. The button **Operations per version…** in the
window shows which operation works in which installed TIA Portal version.

## Building and testing

```powershell
dotnet build TiaMcpXE.slnx -c Release
```

```powershell
dotnet test TiaMcpXE.Tests/TiaMcpXE.Tests.csproj -c Release
```

The unit tests do not need TIA Portal. Tests against a live TIA Portal are skipped when none is installed.

| Project | Purpose |
| --- | --- |
| `TiaMcpXE.UI` | Windows application (WPF): MCP endpoint, activity view, settings |
| `TiaMcpXE.Bridge` | MCP protocol, tool registry and the TIA Portal Openness operations |
| `TiaMcpXE.Worker` | Worker process for one TIA Portal session |
| `TiaMcpXE.OfflineReader` | Reads TIA Portal project files and connects to a CPU without TIA Portal (based on OpenPEData) |
| `TiaMcpXE.SetupLauncher` | Installer wrapper, built only by `scripts/Pack-TiaMcpUI.ps1` |
| `TiaMcpXE.Tests` | Unit tests (MSTest) |

### Installer

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Pack-TiaMcpUI.ps1
```

The script publishes `TiaMcpXE.UI`, packs it with [Velopack](https://github.com/velopack/velopack) and creates
`TiaMcpXE-Setup-V0-1-0.exe` (for version 0.1.0) in `artifacts\Releases`. To sign it, pass `-SignParams` with the signtool arguments
or set `TIAMCP_SIGN_PARAMS`.

### Updates

The **Updates** button in the header lists the releases of the GitHub repository (`RepositoryUrl` in
`TiaMcpXE.UI/TiaMcpXE.UI.csproj`) and installs the selected one with Velopack: a newer version, or an older one to go
back. TiaMcpXE closes, the Velopack updater installs the release and starts TiaMcpXE again; settings and logs are kept.
At startup TiaMcpXE checks once for a newer release and highlights the button. To publish a release, run the pack
script with `-PublishGitHub` (token in `GITHUB_TOKEN`, needs write access to releases; `-Prerelease` for a
pre-release):

```powershell
.\scripts\Pack-TiaMcpUI.ps1 -Version 0.2.0 -PublishGitHub
```

Each release carries its own Velopack feed (`releases.win.json` and the full `.nupkg`) plus `TiaMcpXE-Setup-V*.exe`
for new installations.

The GitHub Actions workflow `.github/workflows/release.yml` does the same on GitHub: set `<Version>` in
`TiaMcpXE.UI/TiaMcpXE.UI.csproj`, then push a matching tag. A tag with a suffix (`v0.2.0-beta1`) becomes a pre-release.

```powershell
git tag v0.2.0
git push origin v0.2.0
```

The build needs no Siemens assemblies, so it runs on a GitHub-hosted Windows runner. To sign the setup there, add the
repository secrets `SIGN_CERT_PFX_BASE64` (the `.pfx` file as Base64) and `SIGN_CERT_PASSWORD`.

## Data and logs

TiaMcpXE keeps its settings, logs and call transcripts in `%LOCALAPPDATA%\DataLogXE\TiaMcpXE`; the button **Open log
folder** opens the logs. Log files are deleted after 14 days. Transcripts (`logs\transcripts`) record the arguments and
the full results of every call, with secrets masked; set `TIA_MCP_TRANSCRIPTS=off` to switch them off. Nothing is sent anywhere by TiaMcpXE itself; what your MCP client does
with the results is up to the client.

## License

Copyright (c) 2026 DataLogXE. TiaMcpXE is licensed under the [Mozilla Public License 2.0](LICENSE). Third-party components and their licenses are
listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Siemens, SIMATIC, TIA Portal and WinCC are trademarks of Siemens AG.
