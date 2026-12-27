<div align="center">

<img src="TiaMcpXE.UI/Assets/app_icon.png" width="112" alt="TiaMcpXE icon">

# TiaMcpXE

**Work in Siemens TIA Portal V19 to V21 with any AI assistant.**<br>
Read projects and diagnose S7 CPUs even without TIA Portal.

[![Latest release](https://img.shields.io/github/v/release/DataLogXE/TiaMcpXE?style=flat-square&color=5FB3B0)](https://github.com/DataLogXE/TiaMcpXE/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/DataLogXE/TiaMcpXE/total?style=flat-square&color=5FB3B0)](https://github.com/DataLogXE/TiaMcpXE/releases)
[![TIA Portal V19, V20, V21](https://img.shields.io/badge/TIA%20Portal-V19%20%7C%20V20%20%7C%20V21-343A46?style=flat-square)](#requirements)
[![License: MPL-2.0](https://img.shields.io/badge/license-MPL--2.0-343A46?style=flat-square)](LICENSE)

[Quick start](#quick-start) · [Features](#features) · [Connect a client](#connect-a-client) · [Tools](#tools) · [Security](#security)

<img src="docs/images/demo.gif" width="100%" alt="Demo: an MCP client reads a project file, writes and compiles an SCL block, loads it into PLCSIM and reads live values, while every call appears in the TiaMcpXE window">

*Real calls and answers from one run. Waiting times are sped up; the client side is redrawn from the session log.*

</div>

> [!CAUTION]
> **Early development stage (version 0.1). Use at your own risk:** unintended actions can cause serious damage to
> equipment or injury to people. See [Disclaimer](#disclaimer).

## Quick start

1. **Install:** run `TiaMcpXE-Setup-V*.exe` from [Releases](https://github.com/DataLogXE/TiaMcpXE/releases). It installs per user and needs no
   administrator rights.
2. **Check:** start TiaMcpXE and click **Test TIA connection**. Confirm the Siemens dialog *Openness access* in TIA
   Portal. Without TIA Portal, skip this step.
3. **Connect:** add TiaMcpXE to your AI client, for example to Claude Code:

   ```powershell
   claude mcp add --transport http --scope user tia-mcp-xe http://127.0.0.1:47124/mcp
   ```

4. **Ask:**

   > *Open C:\Projects\Line1.ap21 and list every block that writes Motor_Start.*
   >
   > *Why is the CPU in STOP? Show me the diagnostic buffer and the block behind it.*
   >
   > *Write an SCL block for a conveyor with a jam timer, compile it and test it in PLCSIM.*

## Features

<img src="docs/images/overview.png" width="100%" alt="An MCP client talks to TiaMcpXE on the same PC, which works with TIA Portal V19 to V21, PLCSIM, TIA project files and real S7 CPUs">

### Without TIA Portal

- **CPU diagnostics:** Connects directly to real or simulated S7-1200 and S7-1500 CPUs: operating state, diagnostic
  buffer, alarms, live values, hardware, PROFINET topology and program status. S7-300 and S7-400 read-only.
- **TIA project files:** Reads projects, libraries and archives of V19 to V21: blocks, tags, HMI screens, hardware,
  network and users. Search, cross references and comparison. Read-only.
- **STEP 7 V5 projects:** Reads S7-300/400 projects and libraries: blocks as statement list, symbols, sources, hardware
  and networks. Read-only.
- **PLC simulation:** Controls S7-PLCSIM V21 and S7-PLCSIM Advanced V6.0 or later: values, single step, virtual time,
  interrupts and module events.

### With TIA Portal

- **Engineering:** Creates and changes hardware, networks, PLC software, WinCC Unified and Classic, libraries, user
  management and safety administration.
- **Compile and go online:** Compiles, downloads, uploads and compares online with offline.
- **Automated tests:** Runs and evaluates TIA Portal Test Suite Advanced: style guide, application tests on S7-PLCSIM
  Advanced and system tests over OPC UA.
- **Teamwork:** Multiuser Engineering and Version Control Interface.
- **Parallel sessions:** Several TIA Portal instances and versions side by side. Long operations run as jobs.

31 tools with 855 operations, 62 prompts and 21 guides
([coverage of the Openness V21 manual](TiaMcpXE.Tests/Data/OpennessV21Coverage.tsv)).
TiaMcpXE is also listed on [Glama](https://glama.ai/mcp/servers/DataLogXE/TiaMcpXE).

<details>
<summary><b>Details and limits</b></summary>

- **`TiaPlcOnline`** also uploads the program into files. Program status needs an S7-1500 from firmware V2.5 and blocks
  with debug information. Values are written only with an explicit confirmation.
- **`TiaProjectFile`** also shows screens as SVG.
- **`TiaStep7Project`** opens `.s7p`, `.s7l`, a folder or a `.zip`.
- **Sessions:** every TIA Portal session has its own worker process.

</details>

## Connect a client

Start TiaMcpXE and add this address to any MCP client on the same PC:

```text
http://127.0.0.1:47124/mcp
```

**Claude Code** needs only the command from the [quick start](#quick-start). For other clients, open yours:

<details>
<summary><b>Cursor</b></summary>

Put this into `%USERPROFILE%\.cursor\mcp.json`:

```json
{ "mcpServers": { "tia-mcp-xe": { "url": "http://127.0.0.1:47124/mcp" } } }
```

</details>

<details>
<summary><b>GitHub Copilot CLI</b></summary>

Put this into `%USERPROFILE%\.copilot\mcp-config.json`:

```json
{ "mcpServers": { "tia-mcp-xe": { "type": "http", "url": "http://127.0.0.1:47124/mcp", "tools": ["*"] } } }
```

</details>

<details>
<summary><b>Codex</b></summary>

Put this into `%USERPROFILE%\.codex\config.toml` (CLI, IDE extension and desktop app):

```toml
[mcp_servers.tia-mcp-xe]
url = "http://127.0.0.1:47124/mcp"
```

</details>

<details>
<summary><b>OpenCode</b></summary>

Put this into `opencode.jsonc` in your project:

```json
{ "mcp": { "servers": { "tia-mcp-xe": { "type": "remote", "url": "http://127.0.0.1:47124/mcp", "oauth": false } } } }
```

</details>

<details>
<summary><b>Gemini CLI</b></summary>

Put this into `%USERPROFILE%\.gemini\settings.json`:

```json
{ "mcpServers": { "tia-mcp-xe": { "httpUrl": "http://127.0.0.1:47124/mcp" } } }
```

Gemini CLI uses MCP servers only in folders that you trust.

</details>

<details>
<summary><b>LM Studio</b></summary>

In the right sidebar of a chat, open **Integrations > Install > Edit mcp.json** (**Program** in older versions) and put
this in:

```json
{ "mcpServers": { "tia-mcp-xe": { "url": "http://127.0.0.1:47124/mcp" } } }
```

Save, then switch **mcp/tia-mcp-xe** on under **Integrations**.

</details>

<details>
<summary><b>Good to know</b></summary>

- **Quick check:** ask your client "Which TIA Portal versions are installed?" The call appears in the TiaMcpXE window.
- **Ready-made configurations:** **MCP client setup…** in the settings (gear) shows them for Claude Code and Cursor.
- **Claude Code** ([install](https://code.claude.com/docs/en/setup)): `--scope user` registers TiaMcpXE for all projects.
  The command shown by **MCP client setup…** uses `--scope local` (current project only).
- **Any other client** on the same PC works if it supports the transport Streamable HTTP, for example an IDE or your own
  application with an MCP SDK.
- **Clients that only support stdio** need an HTTP bridge.
- **Cloud connectors** connect through the internet and cannot reach TiaMcpXE, because it accepts local connections
  only.
- **Other ports:** start TiaMcpXE with `--http-port <port>` and `--tcp-port <port>` (default 47123, stdio adapter).

</details>

## Tools

<details>
<summary><b>All 31 tools by area</b></summary>

| Area | Tools |
| :--- | :--- |
| Server, instances, jobs | `TiaServer`, `TiaInstance`, `TiaJob`, `TiaBatch` |
| Project | `TiaProject`, `TiaProjectSecurity`, `TiaProjectFile`, `TiaStep7Project`, `TiaVersionControl`, `TiaMultiuser` |
| Hardware | `TiaDevice`, `TiaDeviceItem`, `TiaCax` |
| Network | `TiaNetwork`, `TiaNetworkSubnet`, `TiaNetworkNode`, `TiaNetworkIoSystem`, `TiaNetworkProvision` |
| PLC | `TiaPlcSoftware`, `TiaPlcSim`, `TiaPlcOnline` |
| HMI | `TiaHmiUnified`, `TiaHmiClassic` |
| Tests | `TiaTestSuite`, `TiaSafetyValidation` |
| Libraries | `TiaLibrary`, `TiaLibraryContent`, `TiaProjectLibrary` |
| User management (UMAC) | `TiaUmacUser`, `TiaUmacRole`, `TiaUmacRight` |

</details>

`operation: "help"` lists the operations of a tool. **Operations…** in the settings shows which operation works in
which TIA Portal version.

Multiuser: Openness uses the login stored for the Windows user, so connect to the project server once in TIA Portal
(per version) and save the login. Guide: `tia-mcp://docs/multiuser`.

## Security

- **You see everything.** The TiaMcpXE window lists every call with its arguments and its result.
- **You decide what goes online.** Online actions reach only PLC addresses ticked under **Online access**, with **Read**
  (go online, upload, compare, read values) and **Write** (download, write values, RUN/STOP, load snapshots) allowed
  separately. Ticks are cleared at every start.
- **Project servers work the same way.** Reading or changing a remote project server needs a **Read** or **Write** tick
  under **Settings → Multiuser project servers…**, which lists the servers of every installed TIA Portal version.
- **The server is local.** It listens on `127.0.0.1` only and refuses requests from web pages. What your AI client reads
  goes to the provider of its model, unless the model runs on your PC.
- **You confirm the access.** The *Openness access* dialog is answered by you, not by the server.

<img src="docs/images/main-window.png" width="100%" alt="TiaMcpXE window with a list of calls">

<br>

<details>
<summary><b>Show the details of one call</b></summary>

<img src="docs/images/call-details.png" width="100%" alt="Details of one call in the TiaMcpXE window">

</details>

## Requirements

- Windows x64 with .NET Framework 4.8. This is enough for `TiaPlcOnline`, `TiaProjectFile` and `TiaStep7Project`.
- For all other tools: TIA Portal V19, V20 or V21 (STEP 7 or WinCC). Openness is installed with it by default.
- For Openness, the Windows user is a member of the local group **Siemens TIA Openness** (takes effect after signing in
  again).

Without a version given, the newest installed TIA Portal is used; `TIA_MCP_TIA_VERSION` (e.g. `20`) changes this
default.

<details>
<summary><b>Optional products</b></summary>

| Product | Needed for |
| :--- | :--- |
| S7-PLCSIM V21 or S7-PLCSIM Advanced V6.0+ | `TiaPlcSim` (both share one Simulation Runtime; TCP/IP network mode needs S7-PLCSIM Advanced and its license). Downloading a program into an instance needs TIA Portal. |
| WinCC Unified / WinCC Basic, Comfort, Advanced | `TiaHmiUnified` / `TiaHmiClassic` |
| WinCC Unified Runtime | Download of a Unified HMI to the local simulation |
| STEP 7 Safety Basic or Advanced | Safety administration in `TiaProjectSecurity` |
| Multiuser Engineering with a project server | `TiaMultiuser` |
| TIA Portal Test Suite Advanced with license | `TiaTestSuite`. Application tests also need S7-PLCSIM Advanced: V6 for TIA Portal V19, V7 for V20, V8 for V21, or an own instance of V4.0 or later. |
| Safety Validation Assistant V21 with license | Changes with `TiaSafetyValidation`; reading works without a license. Openness cannot execute the tests. |
| HSP and GSD files | Hardware that is not in the standard catalog |

</details>

TiaMcpXE contains no Siemens software; it loads Openness and the S7-PLCSIM runtime from the installed products.

## Updates, data and logs

**Updates** in the window installs newer or older releases; settings and logs are kept.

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
