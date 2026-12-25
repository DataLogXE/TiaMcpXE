// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaPlcOnline (direct connection to a CPU, S7-1200/1500 or S7-300/400, through the OfflineReader process
    /// and OpenPEData.Online, without TIA Portal; answered by the host).
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PlcOnlinePrefix = TiaPlcOnlineOperations.MethodPrefix;

        private const string POnlineHost = "IPv4 address or host name of the CPU.";

        private const string POnlineProtocol =
            "Optional s7commplus (default: S7-1200/1500) or s7comm (S7-300/400; reads only).";

        private const string POnlineRack = "Optional (s7comm) rack of the CPU, 0 to 7, default 0.";

        private const string POnlineSlot = "Optional (s7comm) slot of the CPU, 0 to 31; default: tries 2, then 3.";

        private const string POnlineProjectPath =
            "Optional (s7comm) STEP 7 V5 project (folder, .s7p, .zip): adds names, comments and declaration.";

        private const string POnlineProgram = "Optional (s7comm, projectPath) S7 program of the project.";

        private const string POnlinePort = "Optional TCP port, default 102.";

        private const string POnlinePassword =
            "Optional password of an access level, or of userName. Only for a protected CPU: an unprotected CPU refuses a call with a password.";

        private const string POnlineUserName = "Optional user name for a CPU with user management.";

        private const string POnlineRequestTimeout = "Optional time limit of one request to the CPU in seconds, 1 to 120, default 10.";

        private const string POnlineTimeout = "Optional time limit of the whole call in seconds, 1 to 600, default 60.";

        private const string POnlineMaxItems = "Optional max. entries per page.";

        private const string POnlineCursor = "Optional nextCursor of the last result.";

        private const string POnlineCodeBlock = "One code block: type and number (OB1, FB12, FC3) or name.";

        private const string POnlineVariables =
            "JSON array of variables: PLC tag by name (\"Motor_On\") or its address (\"%M10.0\"), data block variable as \"DbName\".Member; "
            + "with s7comm addresses (\"MW10\", \"DB1.DBD4:REAL\").";

        /// <summary>The connection parameters every operation with a CPU shares, after the operation's own ones.</summary>
        private static McpToolParameter[] PlcOnlineParameters(params McpToolParameter[] own)
        {
            var parameters = new McpToolParameter[own.Length + 9];
            parameters[0] = Param("host", POnlineHost);
            own.CopyTo(parameters, 1);
            parameters[own.Length + 1] = Param("port", POnlinePort);
            parameters[own.Length + 2] = Param("password", POnlinePassword);
            parameters[own.Length + 3] = Param("userName", POnlineUserName);
            parameters[own.Length + 4] = Param("requestTimeoutSeconds", POnlineRequestTimeout);
            parameters[own.Length + 5] = Param("timeoutSeconds", POnlineTimeout);
            parameters[own.Length + 6] = Param("protocol", POnlineProtocol);
            parameters[own.Length + 7] = Param("rack", POnlineRack);
            parameters[own.Length + 8] = Param("slot", POnlineSlot);
            return parameters;
        }

        private static McpToolDefinition BuildTiaPlcOnlineTool()
        {
            return new McpToolDefinition(
                "TiaPlcOnline",
                "Direct connection to a real or simulated S7-1200 or S7-1500 CPU, or with protocol s7comm an S7-300 or S7-400 "
                + "(reads only, addresses instead of names), by IP address (host), without TIA Portal and "
                + "without a project: status, blocks with source, data block values, PLC tags, watch, diagnostic buffer, "
                + "alarms, hardware, program upload and program status (monitor). Every call connects, runs one operation "
                + "and disconnects. Reads only, except writeValues (allowWrite true) and setOperatingState "
                + "(allowStateChange true). Start with status. Every result has connection (encrypted, loggedIn).",
                requiresAttachedSession: false,
                operations: new[]
                {
                    ReadOnlyOp(
                        "status",
                        PlcOnlinePrefix + "status",
                        "operating state and identification",
                        "First call for a CPU: tells whether it is reachable and in RUN or STOP, its article number, serial number, "
                        + "firmware, the access level of this connection (protectionLevel) and the cycle times in ms. "
                        + "Returns: status.operatingState, .isRunning, .orderNumber, .serialNumber, .firmware, .protectionLevel, "
                        + ".lastCycleMs, .shortestCycleMs, .longestCycleMs, connection.encrypted; with s7comm also .modeSelector, .leds[], "
                        + ".memory[], connection.family, connection.slot.",
                        Req("host"),
                        PlcOnlineParameters()),
                    ReadOnlyOp(
                        "blocks",
                        PlcOnlinePrefix + "blocks",
                        "blocks in the CPU",
                        "The blocks loaded in the CPU, ordered by type and number: OB, FB, FC, DB, UDT with number, name and "
                        + "comment. type (OB, FB, FC, DB, UDT; comma-separated) and name (name, JSON array or wildcard) filter. "
                        + "items[].block (e.g. FB12) is what the argument block of the other operations takes. "
                        + "Returns: blocks.count, blocks.items[].block, .type, .number, .name, blocks.byType, blocks.nextCursor.",
                        Req("host"),
                        PlcOnlineParameters(
                            Param("type", "Optional block types, comma-separated: OB, FB, FC, DB, UDT."),
                            Param("name", "Optional block name, JSON array or wildcard (Motor*)."),
                            Param("includeSystemObjects", "Optional true also lists system blocks and other objects of the program."),
                            Param("maxItems", POnlineMaxItems),
                            Param("cursor", POnlineCursor))),
                    ReadOnlyOp(
                        "blockSource",
                        PlcOnlinePrefix + "block_source",
                        "block source from the CPU",
                        "Reads blocks from the CPU and returns their source text (code blocks, data blocks and PLC data "
                        + "types), i.e. the program that really runs. block: type and number (FB12, DB5), a name, a JSON "
                        + "array of those or a wildcard on the name, at most 20 per call; the whole program: upload. A block "
                        + "without source has error (e.g. know-how protected). LAD and FBD are shown as SCL; eno_30 is the ENO of the box "
                        + "that has ENO => eno_30. To compare with the project read the same block "
                        + "with TiaProjectFile(sources). With s7comm: statement list from the MC7 code, with projectPath also names, "
                        + "comments and declaration. "
                        + "Returns: blockSource.count, blockSource.failed, blockSource.items[].block, .name, .source, .lines, "
                        + ".knowHowProtected, .error.",
                        Req("host", "block"),
                        PlcOnlineParameters(
                            Param("block", "Block as type and number (FB12, DB5) or name; JSON array or wildcard for several."),
                            Param("mnemonics", "Optional (s7comm) international (default) or german."),
                            Param("projectPath", POnlineProjectPath),
                            Param("program", POnlineProgram))),
                    ReadOnlyOp(
                        "blockNetworks",
                        PlcOnlinePrefix + "block_networks",
                        "networks of a code block",
                        "The networks of one code block (OB, FB, FC) as the CPU stores them: number, language (LAD_CLASSIC, "
                        + "FBD_CLASSIC, STL, SCL ...), title, comment and the network description as XML (parts and wires of LAD and "
                        + "FBD), plus the operands the networks use (name, address, constant). detail summary leaves out xml and "
                        + "operands. empty true: a network without program. For readable code use blockSource. "
                        + "Returns: blockNetworks.block, .networkCount, .networks[].number, .language, .title, .empty, .xml, "
                        + "blockNetworks.operands.",
                        Req("host", "block"),
                        PlcOnlineParameters(
                            Param("block", POnlineCodeBlock),
                            Param("detail", "Optional summary (no xml, no operands) or full (default)."))),
                    ReadOnlyOp(
                        "dbValues",
                        PlcOnlinePrefix + "db_values",
                        "current values of a data block",
                        "The current values of all elementary variables of one data block in declaration order, with data type. "
                        + "block: DB and number (DB5) or the name. name filters the variables (Motor.*, JSON array). "
                        + "With s7comm the CPU holds no names: rows of 16 bytes, with projectPath the variables with values. "
                        + "Returns: dbValues.block, dbValues.count, dbValues.items[].name, .dataType, .value, dbValues.problems[], "
                        + "dbValues.nextCursor.",
                        Req("host", "block"),
                        PlcOnlineParameters(
                            Param("block", "One data block: DB and number (DB5) or name."),
                            Param("name", "Optional variable below the block, JSON array or wildcard (Motor.*)."),
                            Param("maxItems", POnlineMaxItems),
                            Param("cursor", POnlineCursor),
                            Param("projectPath", POnlineProjectPath),
                            Param("program", POnlineProgram))),
                    ReadOnlyOp(
                        "tags",
                        PlcOnlinePrefix + "tags",
                        "PLC tags with values",
                        "The PLC tags of the CPU (inputs, outputs, bit memory) with data type, absolute address and current value, "
                        + "ordered by area and address. name filters (wildcard); withValues false lists without reading values. "
                        + "Returns: tags.count, tags.items[].name, .dataType, .address, .value, tags.nextCursor.",
                        Req("host"),
                        PlcOnlineParameters(
                            Param("name", "Optional tag name, JSON array or wildcard."),
                            Param("withValues", "Optional false lists the tags without their values. Default true."),
                            Param("maxItems", POnlineMaxItems),
                            Param("cursor", POnlineCursor))),
                    ReadOnlyOp(
                        "readValues",
                        PlcOnlinePrefix + "read_values",
                        "current values of chosen variables",
                        "Reads the current value of chosen variables once: declared PLC tags by name or address (%M10.0) and data "
                        + "block variables as \"DbName\".Member; a structure returns all its elements, an array of an elementary type one value. At most 200 "
                        + "variables. With s7comm absolute addresses: MW10, M1.0, IW2:INT, DB1.DBD4:REAL, DB1.DBB0:STRING[10], T5, C3. For all variables of a data block use dbValues, for all tags tags. "
                        + "An unknown variable has items[].error, the others their value. "
                        + "Returns: readValues.count, readValues.failed, readValues.items[].name, .dataType, .value, .error.",
                        Req("host", "variables"),
                        PlcOnlineParameters(Param("variables", POnlineVariables))),
                    ReadOnlyOp(
                        "watch",
                        PlcOnlinePrefix + "watch",
                        "follow variables for some seconds",
                        "Follows variables for durationSeconds (default 5, max 300): all values once, then every change the CPU "
                        + "reports in its update cycle (cycleMs, default 500), each with the time stamp of the CPU. Use it to see "
                        + "a signal change, a counter run or a sequence step. latest[] holds the last value of every variable. "
                        + "mode samples reads all variables every cycleMs instead and returns every reading as a row (curve, trend; "
                        + "times of this computer): samples[].values in the order of variables[]. "
                        + "Returns: watch.variableCount, watch.changeCount, watch.latest[].name, .value, watch.changes[].name, "
                        + ".value, .timestampUtc, .atMs, watch.truncated; mode samples: watch.variables[], watch.samples[].atMs, .values[].",
                        Req("host", "variables"),
                        PlcOnlineParameters(
                            Param("variables", POnlineVariables),
                            Param("durationSeconds", "Optional seconds to watch, 1 to 300, default 5."),
                            Param("cycleMs", "Optional update cycle, or interval of mode samples, in ms, 100 to 60000, default 500."),
                            Param("maxChanges", "Optional max. changes or samples to return, default 1000; the watch ends when reached."),
                            Param("mode", "Optional changes (default) or samples (every reading at the interval cycleMs)."))),
                    DestructiveOp(
                        "writeValues",
                        PlcOnlinePrefix + "write_values",
                        "write values into the CPU",
                        "Writes values into the running CPU: this changes the process and can move a machine, so ask the user "
                        + "first; it runs only with allowWrite true. values is a JSON object of variable and value: PLC tags by "
                        + "name or address and elementary data block variables (\"DbName\".Member); values as in the block editors "
                        + "(TRUE, 42, 1.5, T#2s; S5Time cannot be written). A fail-safe CPU is refused unless it is a simulation. After writing the values "
                        + "are read back (valueNow; note when the program overwrote it). An unknown name or a bad value refuses the "
                        + "whole call and writes nothing. "
                        + "Returns: writeValues.count, writeValues.failed, writeValues.items[].name, .requested, .written, "
                        + ".valueNow, .note, .error.",
                        Req("host", "values"),
                        PlcOnlineParameters(
                            Param("values", "JSON object of variable and value, such as {\"Motor_On\":\"TRUE\",\"\\\"Data\\\".Speed\":\"42\"}."),
                            Param("allowWrite", "Must be true: confirms that values in the CPU are changed."))),
                    DestructiveOp(
                        "setOperatingState",
                        PlcOnlinePrefix + "set_operating_state",
                        "switch CPU to RUN or STOP",
                        "Requests RUN or STOP: STOP halts the process, RUN starts the program, so ask the user first; it runs only "
                        + "with allowStateChange true. The CPU refuses it without the needed access level (PLC_ACCESS_DENIED: pass "
                        + "password). The state is read before and after. "
                        + "Returns: setOperatingState.requested, .operatingStateBefore, .operatingState, .reached.",
                        Req("host", "state"),
                        PlcOnlineParameters(
                            Param("state", "run or stop."),
                            Param("allowStateChange", "Must be true: confirms that the operating state is changed."))),
                    ReadOnlyOp(
                        "diagnostics",
                        PlcOnlinePrefix + "diagnostics",
                        "diagnostic buffer",
                        "The diagnostic buffer of the CPU, newest entry first (index 1): time, event id, incoming or outgoing, "
                        + "category and text with the decoded parameters; texts in English, else German, from the CPU. First "
                        + "place to look after a STOP or a fault. Returns: diagnostics.count, diagnostics.items[].index, "
                        + ".timestampUtc, .eventId, .direction, .category, .text, .details[], diagnostics.nextCursor.",
                        Req("host"),
                        PlcOnlineParameters(
                            Param("maxItems", "Optional max. entries, default 50."),
                            Param("cursor", POnlineCursor))),
                    ReadOnlyOp(
                        "alarms",
                        PlcOnlinePrefix + "alarms",
                        "pending alarms",
                        "The alarms pending in the CPU right now with the texts of "
                        + "the CPU: text, source (module or object), additional info, time it came, priority. language en "
                        + "(default) or de (German only when the CPU holds German texts). An empty list means no alarm is pending. "
                        + "Returns: alarms.count, alarms.language, alarms.items[].alarmId, .comingUtc, .text, .source, .info, .priority.",
                        Req("host"),
                        PlcOnlineParameters(
                            Param("language", "Optional en (default) or de."),
                            Param("maxItems", POnlineMaxItems),
                            Param("cursor", POnlineCursor))),
                    ReadOnlyOp(
                        "hardware",
                        PlcOnlinePrefix + "hardware",
                        "modules with state",
                        "The hardware configuration in the CPU as a tree: stations and modules with hardware identifier, state, "
                        + "article number, serial number and firmware. faults[] lists every module that reports a problem with "
                        + "its path; onlyFaults true returns only that list. "
                        + "Returns: hardware.moduleCount, hardware.faultCount, hardware.faults[].path, .state, "
                        + "hardware.hardware.name, .children[].",
                        Req("host"),
                        PlcOnlineParameters(Param("onlyFaults", "Optional true returns faults[] without the tree."))),
                    ReadOnlyOp(
                        "profinet",
                        PlcOnlinePrefix + "profinet",
                        "PROFINET interface and neighbours",
                        "The PROFINET interface of the CPU: device name, MAC address, IP address, subnet mask, router, and per "
                        + "port link state, medium and the neighbouring devices and ports (topology). available false when the "
                        + "CPU does not report it. Returns: profinet.available, .stationName, .macAddress, .ipAddress, "
                        + ".subnetMask, .router, .ports[].name, .linkUp, .medium, .neighbours[].",
                        Req("host"),
                        PlcOnlineParameters()),
                    ReadOnlyOp(
                        "upload",
                        PlcOnlinePrefix + "upload",
                        "whole program as files",
                        "Reads the whole program of the CPU into targetPath (default a new folder under "
                        + "%TEMP%\\TiaMcpXE\\upload): every OB, FB, FC, UDT and DB as external source (source\\: .scl, .db, .udt, "
                        + ".awl), as document for TIA Portal V21 (sd\\: SIMATIC SD, STL as .awl, GRAPH as SimaticML), as readable text (one folder per type), the current values of "
                        + "every data block and the PLC tags as CSV, and the index README.md. Nothing is written to the CPU. "
                        + "With s7comm: one .mc7 and .awl per block. "
                        + "keepXml true also writes the XML parts per block (input of blockFiles). Takes minutes for a large "
                        + "program (default time limit 600 s). Returns: upload.targetPath, .index, .blocks, .failed, "
                        + ".folders[], .problems[].",
                        Req("host"),
                        PlcOnlineParameters(
                            Param("targetPath", "Optional folder for the files; created when missing."),
                            Param("keepXml", "Optional true also writes the XML parts of every block."))),
                    ReadOnlyOp(
                        "monitorCheck",
                        PlcOnlinePrefix + "monitor_check",
                        "can the program status be shown",
                        "Tells before monitor whether the program status can be shown: the rules for this CPU (monitoringAllowed, "
                        + "refusal, simulation, rules[]: CPU family, firmware V2.5 or later, fail-safe only in a simulation) and, "
                        + "with block (OB, FB, FC; name, list or wildcard, at most 20), per block canMonitor with the reason "
                        + "(debug information in the CPU, GRAPH, know-how protection). Sets no measuring point. "
                        + "Returns: monitorCheck.monitoringAllowed, .refusal, .simulation, .rules[], monitorCheck.items[].block, "
                        + ".canMonitor, .verdict, .reason, .networkCount.",
                        Req("host"),
                        PlcOnlineParameters(
                            Param("block", "Optional code blocks: type and number, name, JSON array or wildcard."))),
                    ReadOnlyOp(
                        "callPaths",
                        PlcOnlinePrefix + "call_paths",
                        "where a block is called",
                        "Lists the ways one FB or FC is called in the program of the CPU, from an organization block down to "
                        + "the block: label (caller, network and instance of every call) and callInstance, the value for the "
                        + "argument callInstance of monitor. Reads the calling blocks, which can take a minute. "
                        + "Returns: callPaths.block, callPaths.count, callPaths.items[].label, .callInstance, .instancePath.",
                        Req("host", "block"),
                        PlcOnlineParameters(Param("block", "One FB or FC: type and number (FB12) or name."))),
                    ReadOnlyOp(
                        "monitor",
                        PlcOnlinePrefix + "monitor",
                        "program status of a code block",
                        "Program status of one code block as 'Monitoring on' in the block editor: per execution one sample with "
                        + "signal flow and values (LAD, FBD, STL, SCL per network) or the steps and transitions (GRAPH). samples "
                        + "(default 1, max 50): executions to record. callInstance selects one call of an FB or FC: an "
                        + "instance DB (DB18), an instance path, or callInstance of callPaths; without it every call is monitored. "
                        + "detail structured adds networks[] (elements with powerIn, powerOut and pin values, SCL statements) or "
                        + "steps[] and transitions[]. It only reads values but sets the measuring points the block editor uses; "
                        + "monitorCheck tells in advance whether the CPU and the block allow it. No sample within "
                        + "sampleTimeoutSeconds means the block is not executed (ended). "
                        + "Returns: monitor.block, .sampleCount, .samples[].number, .time, .text, .networks[], .steps[], "
                        + ".transitions[], monitor.ended, monitor.notes[].",
                        Req("host", "block"),
                        PlcOnlineParameters(
                            Param("block", POnlineCodeBlock),
                            Param("callInstance", "Optional call to monitor: instance DB (DB18), instance path or callInstance of callPaths; s7comm: DB18 or the callers FC123,OB1."),
                            Param("samples", "Optional number of executions to record, 1 to 50, default 1."),
                            Param("sampleTimeoutSeconds", "Optional wait for one execution in seconds, 1 to 120, default 5."),
                            Param("detail", "Optional text (default) or structured (adds networks or steps)."))),
                    ReadOnlyOp(
                        "blockFiles",
                        PlcOnlinePrefix + "block_files",
                        "blocks from an upload folder",
                        "Reads code blocks from files instead of a CPU: folder holds block folders with their XML parts, as "
                        + "upload with keepXml true writes them (needs no host). Per block the networks as blockNetworks returns "
                        + "them and assessment, what the files tell about monitoring. block filters (FC2, name, wildcard); detail "
                        + "full adds xml and operands (5 blocks per page). "
                        + "Returns: blockFiles.count, blockFiles.items[].block, .folder, .networkCount, .networks[], .assessment, "
                        + "blockFiles.nextCursor.",
                        Req("folder"),
                        Param("folder", "Folder with block folders (upload with keepXml true)."),
                        Param("block", "Optional code blocks: type and number, name, JSON array or wildcard."),
                        Param("detail", "Optional summary (default) or full (xml and operands)."),
                        Param("maxItems", POnlineMaxItems),
                        Param("cursor", POnlineCursor),
                        Param("timeoutSeconds", POnlineTimeout))
                });
        }
    }
}
