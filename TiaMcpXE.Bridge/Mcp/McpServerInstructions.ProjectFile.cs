// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Instructions partial: the guide for TiaProjectFile (reading project files without TIA Portal).</summary>
    public static partial class McpServerInstructions
    {
        public const string ProjectFileResourceUri = "tia-mcp://docs/project-file";

        /// <summary>One sentence for the handshake: when to read the file instead of asking TIA Portal.</summary>
        public const string ProjectFileRuleShort =
            "Only reading a project or .zap* archive: TiaProjectFile needs no TIA and no retrieve; guide " + ProjectFileResourceUri + ".";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="ProjectFileResourceUri"/>.</summary>
        public const string ProjectFileGuideMarkdown =
            "## TiaProjectFile: read project files without TIA Portal\r\n\r\n"
            + "**TiaProjectFile** reads TIA Portal project and library files (V19 to V21): a project folder, its .apNN/.alNN file, "
            + "or a .zapNN/.zalNN archive. It needs no TIA Portal instance, no license and no binding, answers in seconds "
            + "(a 100 MB archive: about 15 s) and never changes the files. It reads what is **saved on disk**, nothing else.\r\n\r\n"
            + "### Openness or the file?\r\n\r\n"
            + "| Task | Use | Why |\r\n"
            + "|---|---|---|\r\n"
            + "| Change anything (blocks, tags, hardware, HMI) | Openness tools | TiaProjectFile is read-only |\r\n"
            + "| Read a project that is not open, or an archive | **TiaProjectFile** | no instance, no retrieve, seconds instead of minutes |\r\n"
            + "| Overview of a project (devices, blocks, screens) | **TiaProjectFile(structure)** | one call for the whole project |\r\n"
            + "| Read several blocks, tag tables or screens | **TiaProjectFile(content)** with a name list or wildcard | no export per object |\r\n"
            + "| Find a text in code, comments, addresses, screens | **TiaProjectFile(search)** | whole project in one call, no compile |\r\n"
            + "| Who uses a tag, DB member or block | **TiaProjectFile(xref)** | TIA Portal's own cross references, also STL and GRAPH |\r\n"
            + "| Load and work memory, call and dependency structure, assignment list | **TiaProjectFile(programInfo)** | Openness has no memory figures |\r\n"
            + "| What changed between two states | **TiaProjectFile(compare)** | project against archive, or two archives |\r\n"
            + "| Check an archive before retrieve, or a project after a crash | **TiaProjectFile(probe, verify)** | version and integrity without opening |\r\n"
            + "| TIA Portal is busy (compile, download, a long job) | **TiaProjectFile** | does not wait for the instance |\r\n"
            + "| State that is not saved yet | Openness tools, or **saveFirst** | the file holds the last save only |\r\n"
            + "| Online values, compile results, consistency | Openness tools | not part of the file |\r\n"
            + "| Know-how protected code | neither | protected code is not readable; sources lists such blocks in skipped[] |\r\n\r\n"
            + "Rule of thumb: **read from the file, write through Openness**. After a write through Openness, save "
            + "(**TiaProject(save)** or **saveFirst**) before the file shows it.\r\n\r\n"
            + "### Saved state: readState, unsavedChanges, saveFirst\r\n\r\n"
            + "Every result tells which state was read:\r\n"
            + "- **readState.savedUtc** - time of the save that was read; it changes with every save in TIA Portal.\r\n"
            + "- **readState.xrefCurrent** - true when XRef\\XRef.db belongs to that save. TIA Portal writes it on compile and save; "
            + "**xref** and **programInfo** are only as current as this flag (a notice says so when it is false).\r\n"
            + "- **readState.complete** - false when TIA Portal was saving while the file was read; repeat the call.\r\n"
            + "- **unsavedChanges** - true when a TIA Portal instance has the project open with changes that are not saved "
            + "(the result then shows the older state, with a notice), false when the files are current, null when it is not "
            + "known (the instance has no session with this server; **TiaInstance(attach)** makes it known).\r\n"
            + "- **openInTia** - the process that has the project open, or null.\r\n\r\n"
            + "Nothing is saved automatically. **saveFirst: true** saves the project in its attached instance when it has unsaved "
            + "changes, then reads; the result reports **saved**. Use it after your own changes, not on a project a person is "
            + "working on without asking.\r\n\r\n"
            + "**path** can be left out while this client is bound to an instance with exactly one open project.\r\n\r\n"
            + "### Operations\r\n\r\n"
            + "| Operation | Answers |\r\n"
            + "|---|---|\r\n"
            + "| probe | what a path is: project or library, version, archive; nothing is loaded |\r\n"
            + "| readState | which save the files hold, and whether TIA Portal has newer changes |\r\n"
            + "| structure | devices, PLCs with blocks, tag tables and data types, HMIs with screens, libraries; names and counts |\r\n"
            + "| content | objects in detail: **block**, **tagTable**, **dataType** or **screen** as one name, a JSON array of names or a "
            + "wildcard (FB_*, *); **detail** summary, interface or full |\r\n"
            + "| search | **pattern** (text, or regular expression with **regex** true) in names, comments, code, addresses, "
            + "screen texts and scripts; hits with object, path and code line |\r\n"
            + "| xref | cross references and used addresses from XRef.db; **nameFilter**, **device**, **maxItems** |\r\n"
            + "| programInfo | memory per block, call structure, dependency structure, assignment list |\r\n"
            + "| communication | interfaces, IP addresses, access level, PUT/GET, OPC UA; with **includeSymbols** the readable symbols |\r\n"
            + "| sources | block, data type and tag table sources as text (.scl, .awl, .db, .udt, .xml); **kinds** selects block, dataType or tagTable, **targetPath** writes them to a folder |\r\n"
            + "| compare | differences to **otherPath**; with an object selector the changed lines |\r\n"
            + "| verify | integrity of PEData.plf and PEData.idx |\r\n\r\n"
            + "Full description of each: **TiaProjectFile(help)** with **topic**.\r\n\r\n"
            + "### Typical sequences\r\n\r\n"
            + "**Get to know a project**\r\n"
            + "1. **TiaProjectFile(structure)** - devices, blocks, screens.\r\n"
            + "2. **TiaProjectFile(content)** with **block** \"*\" and **detail** summary - every block with its sections and network titles.\r\n"
            + "3. **TiaProjectFile(content)** with the names you need, **detail** full.\r\n\r\n"
            + "**Find where something is used**\r\n"
            + "1. **TiaProjectFile(search)** with the tag, address or text - hits in code, tag tables and screens.\r\n"
            + "2. **TiaProjectFile(xref)** with **nameFilter** - the references TIA Portal computed (check readState.xrefCurrent).\r\n\r\n"
            + "**Check an archive before using it**\r\n"
            + "1. **TiaProjectFile(probe)** - version, so that **TiaProject(retrieve)** runs in the right TIA Portal version.\r\n"
            + "2. **TiaProjectFile(verify)** - the archive is intact.\r\n"
            + "3. **TiaProjectFile(structure)** - it is the project you expect.\r\n\r\n"
            + "**What changed since the last archive**\r\n"
            + "1. **TiaProjectFile(compare)** with **path** of the project and **otherPath** of the archive - lists per PLC and HMI.\r\n"
            + "2. **TiaProjectFile(compare)** again with **block** set to the changed names - the changed lines.\r\n\r\n"
            + "**Change with Openness, verify from the file**\r\n"
            + "1. Change with **TiaPlcSoftware** or **TiaHmiUnified**, compile.\r\n"
            + "2. **TiaProjectFile(programInfo)** with **saveFirst** true - memory and call structure of the new state.\r\n\r\n"
            + "### Limits\r\n\r\n"
            + "- Saved state only; read-only. No online values, no compile, no consistency check.\r\n"
            + "- TIA Portal V19, V20 and V21. Another version is refused with PROJECT_FILE_VERSION_UNSUPPORTED; "
            + "**allowUnknownVersion** tries anyway.\r\n"
            + "- Know-how protected blocks: their code is not readable; sources lists them in skipped[].\r\n"
            + "- A call ends after **timeoutSeconds** (default 60, up to 600; OFFLINE_READER_TIMEOUT) and at 4 GB of memory "
            + "(OFFLINE_READER_MEMORY_LIMIT). Large results arrive through **fullResultPath**.\r\n"
            + "- The read runs in its own process (TiaMcpXE.OfflineReader) that ends with every call; at most four run at once.\r\n";
    }
}
