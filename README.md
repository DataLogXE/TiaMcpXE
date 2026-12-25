# TiaMcpXE

MCP server for Siemens TIA Portal V19 to V21 and S7-1200/S7-1500 CPUs. Any MCP client on the same PC can engineer
projects through TIA Portal Openness, and read project files and diagnose CPUs even without TIA Portal.
Every call is shown in the TiaMcpXE window.

> [!CAUTION]
> **Early development stage (version 0.1). Use at your own risk:** unintended actions can cause serious damage to
> equipment or injury to people. See [Disclaimer](#disclaimer).

## Features

### No TIA Portal needed

- **Online diagnostics on the CPU:** `TiaPlcOnline` connects directly to a real or simulated S7-1200 or S7-1500 CPU, and reads from an S7-300 or S7-400.
  Operating state, diagnostic buffer, alarms, data block values and PLC tags, watching values, hardware and PROFINET
  topology, program upload into files and the **program status** of a block (S7-1500 from firmware V2.5, blocks with
  debug information). Writing values only with an explicit confirmation.
- **Reading projects:** `TiaProjectFile` reads project and library files of V19 to V21, also archives: blocks, tags,
  HMI screens, hardware, network and users. Search, cross references, comparison of project states and screens as SVG.
  Read-only.
- **Reading STEP 7 V5 projects:** `TiaStep7Project` reads S7-300/400 projects and libraries (`.s7p`, `.s7l`, folder or
  `.zip`) without STEP 7: blocks as statement list, symbols, sources, hardware and networks. Read-only.
- **PLC simulation:** `TiaPlcSim` controls simulated CPUs of S7-PLCSIM V21 or S7-PLCSIM Advanced V6.0 and later: operating state, values, single step and virtual time, interrupts and module events.

### With TIA Portal installed

- Almost the whole Openness API: 512 of the 525 functional sections of the Openness V21 manual
  ([coverage list](TiaMcpXE.Tests/Data/OpennessV21Coverage.tsv)). In total TiaMcpXE has 29 tools with 805 operations.
- Creating and changing projects: hardware, networks, PLC software, WinCC Unified and Classic, libraries, UMAC, safety
  administration, Multiuser Engineering and Version Control Interface; compile, download, upload and online comparison.
- One worker process per TIA Portal session: several instances and versions side by side, long operations run as jobs.
- 62 prompts and 19 guides for complete workflows.

## Requirements

- Windows x64 with .NET Framework 4.8. This is enough for `TiaPlcOnline`, `TiaProjectFile` and `TiaStep7Project`.
- For all other tools: TIA Portal V19, V20 or V21 (STEP 7 or WinCC). Openness is installed with it by default.
  Without a version given, the newest installed version is used; `TIA_MCP_TIA_VERSION` (e.g. `20`) changes this
  default.
- For Openness, the Windows user is a member of the local group **Siemens TIA Openness** (takes effect after signing in
  again).

Optional:

| Product | Needed for |
| --- | --- |
| S7-PLCSIM V21 or S7-PLCSIM Advanced V6.0+ | `TiaPlcSim` (both share one Simulation Runtime; TCP/IP network mode needs S7-PLCSIM Advanced and its license). Downloading a program into an instance needs TIA Portal. |
| WinCC Unified / WinCC Basic, Comfort, Advanced | `TiaHmiUnified` / `TiaHmiClassic` |
| WinCC Unified Runtime | Download of a Unified HMI to the local simulation |
| STEP 7 Safety Basic or Advanced | Safety administration in `TiaProjectSecurity` |
| Multiuser Engineering with a project server | `TiaMultiuser` |
| HSP and GSD files | Hardware that is not in the standard catalog |

TiaMcpXE contains no Siemens software; it loads Openness and the S7-PLCSIM runtime from the installed products.

## Installation

1. Run `TiaMcpXE-Setup-V*.exe` from [Releases](https://github.com/DataLogXE/TiaMcpXE/releases) (per-user, no
   administrator rights).
2. Start TiaMcpXE and click **Test TIA connection**. Confirm the Siemens dialog *Openness access* in TIA Portal.

**Updates** in the window installs newer or older releases; settings and logs are kept.

## Connecting a client

TiaMcpXE is a standard MCP server with the transport Streamable HTTP at `http://127.0.0.1:47124/mcp`. Any MCP client
that supports this transport and runs on the same PC can use it, for example a coding assistant, an IDE or an own
application with an MCP SDK. Clients that only support stdio need an HTTP bridge. Clients that connect to servers
through the internet (cloud connectors) cannot reach it, because the endpoint accepts local connections only.

**MCP client setup…** in the settings (gear) shows ready-made configurations for two common clients:

Claude Code ([install](https://code.claude.com/docs/en/setup)), in a terminal:

```powershell
claude mcp add --transport http --scope user tia-mcp-xe http://127.0.0.1:47124/mcp
```

`--scope user` registers it for all projects; the command shown by **MCP client setup…** uses `--scope local`
(current project only).

Cursor, in `%USERPROFILE%\.cursor\mcp.json`:

```json
{ "mcpServers": { "tia-mcp-xe": { "url": "http://127.0.0.1:47124/mcp" } } }
```

Other ports: start TiaMcpXE with `--http-port <port>` and `--tcp-port <port>` (default 47123, stdio adapter).

## Tools

| Area | Tools |
| --- | --- |
| Server, instances, jobs | `TiaServer`, `TiaInstance`, `TiaJob`, `TiaBatch` |
| Project | `TiaProject`, `TiaProjectSecurity`, `TiaProjectFile`, `TiaStep7Project`, `TiaVersionControl`, `TiaMultiuser` |
| Hardware | `TiaDevice`, `TiaDeviceItem`, `TiaCax` |
| Network | `TiaNetwork`, `TiaNetworkSubnet`, `TiaNetworkNode`, `TiaNetworkIoSystem`, `TiaNetworkProvision` |
| PLC | `TiaPlcSoftware`, `TiaPlcSim`, `TiaPlcOnline` |
| HMI | `TiaHmiUnified`, `TiaHmiClassic` |
| Libraries | `TiaLibrary`, `TiaLibraryContent`, `TiaProjectLibrary` |
| User management (UMAC) | `TiaUmacUser`, `TiaUmacRole`, `TiaUmacRight` |

`operation: "help"` lists the operations of a tool. **Operations…** in the settings shows which operation works in
which TIA Portal version.

Multiuser: Openness uses the login stored for the Windows user, so connect to the project server once in TIA Portal
(per version) and save the login. Guide: `tia-mcp://docs/multiuser`.

## Security

- Online actions reach only PLC addresses ticked under **Online access**, with **Read** (go online, upload, compare,
  read values) and **Write** (download, write values, RUN/STOP, load snapshots) allowed separately. Reading or changing a
  remote project server needs a **Read** or **Write** tick under **Settings → Multiuser project servers…**, which lists the servers
  of every installed TIA Portal version. Ticks are cleared at every start.
- The endpoint listens on `127.0.0.1` only and refuses requests from web pages.
- The *Openness access* dialog is answered by you, not by the server.

## Data and logs

Settings, logs and call transcripts are in `%LOCALAPPDATA%\DataLogXE\TiaMcpXE`. Logs are deleted after 14 days;
secrets are masked. `TIA_MCP_TRANSCRIPTS=off` switches transcripts off. The export button of the activity list saves
a diagnostics package (logs of the last hour as ZIP). Apart from the update check on GitHub, TiaMcpXE sends
nothing anywhere.

## Disclaimer

TiaMcpXE is experimental software at an early stage of development. Functions, tools and their arguments can change
at any time, and errors are to be expected. An AI assistant controls TIA Portal and, once you allow it, real CPUs
through TiaMcpXE. It can make wrong decisions and carry out actions you did not intend. Machines may behave
unexpectedly, causing serious damage to equipment or injury to people. You use TiaMcpXE entirely at your own risk.

TiaMcpXE is provided "as is", without any warranty and without any liability, as far as the law allows (sections 6
and 7 of the [license](LICENSE)). It is not affiliated with or endorsed by Siemens AG.

## License

Copyright (c) 2026 DataLogXE. [Mozilla Public License 2.0](LICENSE); third-party components in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Siemens, SIMATIC, TIA Portal and WinCC are trademarks of
Siemens AG.
