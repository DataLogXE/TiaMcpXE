// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaStep7Project (reads STEP 7 V5 projects through the OfflineReader process and the NuGet package
    /// OpenPEData; answered by the host).
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string Step7ProjectPrefix = TiaStep7ProjectOperations.MethodPrefix;

        private const string PStep7Path = "STEP 7 V5 project or library: folder, .s7p or .s7l file, or .zip archive.";

        private const string PStep7Program = "Optional S7 program (overview lists them); needed when several hold the block.";

        private const string PStep7Mnemonics = "Optional international (default: A, I, Q) or german (U, E, A).";

        private const string PStep7Timeout = "Optional time limit in seconds, 1 to 600, default 60.";

        private const string PStep7Format = "Optional json (default) or text.";

        private static McpToolParameter[] Step7Parameters(params McpToolParameter[] own)
        {
            var parameters = new McpToolParameter[own.Length + 2];
            parameters[0] = Param("path", PStep7Path);
            own.CopyTo(parameters, 1);
            parameters[own.Length + 1] = Param("timeoutSeconds", PStep7Timeout);
            return parameters;
        }

        private static McpToolDefinition BuildTiaStep7ProjectTool()
        {
            return new McpToolDefinition(
                "TiaStep7Project",
                "Reads STEP 7 V5 projects and libraries (SIMATIC Manager, S7-300/400: .s7p, .s7l, folder or .zip) without STEP 7 and "
                + "without TIA Portal: blocks with code, symbols, sources, hardware, networks. Never changes the files. TIA Portal "
                + "projects: TiaProjectFile. The CPU itself: TiaPlcOnline with protocol s7comm.",
                requiresAttachedSession: false,
                operations: new[]
                {
                    ReadOnlyOp(
                        "overview",
                        Step7ProjectPrefix + "overview",
                        "programs, stations, subnets",
                        "First call for a project: the S7 programs with their number of blocks, sources and symbols, the stations with "
                        + "their CPUs and the program of each, the subnets, and issues[], what could not be read. "
                        + "Returns: kind, name, overview.programs[].name, .blockCount, .byType, overview.stations[].name, .cpus[], "
                        + "overview.subnets[], overview.issueCount.",
                        Req("path"),
                        Step7Parameters()),
                    ReadOnlyOp(
                        "blocks",
                        Step7ProjectPrefix + "blocks",
                        "blocks of the programs",
                        "The blocks with symbol, language, title, header data and time of the last change. type (OB, FB, FC, DB, UDT, "
                        + "SFC, SFB; comma-separated), name and program filter. "
                        + "Returns: blocks.count, blocks.items[].block, .program, .symbol, .language, .title, .modified, "
                        + ".knowHowProtected, blocks.nextCursor.",
                        Req("path"),
                        Step7Parameters(
                            Param("program", PStep7Program),
                            Param("type", "Optional block types, comma-separated: OB, FB, FC, DB, UDT, SFC, SFB."),
                            Param("name", "Optional name, JSON array or wildcard: block (FC1*) or symbol; symbols: symbol or address; dbValues: variable; sources: source; hardware: station."),
                            Param("maxItems", "Optional max. entries per page, default 500."),
                            Param("cursor", "Optional nextCursor of the last result."))),
                    ReadOnlyOp(
                        "blockSource",
                        Step7ProjectPrefix + "block_source",
                        "code and declaration of blocks",
                        "The declaration (interface, or the variables of a DB or UDT) and the code of blocks as statement list, with "
                        + "network titles and comments; LAD and FBD blocks are shown as statement list too, SCL blocks also as "
                        + "sclSource when the project holds the source. block: type and number (FC2), symbol, JSON array or "
                        + "wildcard, at most 20 per call. "
                        + "Returns: blockSource.count, blockSource.items[].block, .declaration, .source, .sclSource, .note.",
                        Req("path", "block"),
                        Step7Parameters(
                            Param("block", "Block as type and number (FC2) or symbol; several (not dbValues): JSON array or wildcard."),
                            Param("program", PStep7Program),
                            Param("mnemonics", PStep7Mnemonics))),
                    ReadOnlyOp(
                        "dbValues",
                        Step7ProjectPrefix + "db_values",
                        "variables of a data block",
                        "The variables of one data block with data type, address in the block, initial value and the actual value saved "
                        + "in the project. The values in the CPU: TiaPlcOnline(dbValues) with protocol s7comm and projectPath. "
                        + "Returns: dbValues.block, dbValues.count, dbValues.items[].name, .dataType, .address, .value, .initialValue, "
                        + ".comment, dbValues.nextCursor.",
                        Req("path", "block"),
                        Step7Parameters(
                            Param("block", "One data block: DB and number (DB1) or symbol."),
                            Param("program", PStep7Program),
                            Param("name", "Optional variable, JSON array or wildcard (Motor.*)."),
                            Param("maxItems", "Optional max. entries per page, default 500."),
                            Param("cursor", "Optional nextCursor of the last result."))),
                    ReadOnlyOp(
                        "symbols",
                        Step7ProjectPrefix + "symbols",
                        "symbol table",
                        "The symbol table: symbol, address, data type, comment. name filters by symbol or address (Motor*, M10.0), so it "
                        + "translates both ways; TiaPlcOnline with protocol s7comm takes the address. "
                        + "Returns: symbols.count, symbols.items[].name, .address, .dataType, .comment, .program, symbols.nextCursor.",
                        Req("path"),
                        Step7Parameters(
                            Param("program", PStep7Program),
                            Param("name", "Optional symbol or address, JSON array or wildcard."),
                            Param("maxItems", "Optional max. entries per page, default 500."),
                            Param("cursor", "Optional nextCursor of the last result."))),
                    ReadOnlyOp(
                        "sources",
                        Step7ProjectPrefix + "sources",
                        "source files (STL, SCL, GRAPH)",
                        "The sources in the source folders of the programs. Without name and targetPath: the list. With name: their text. "
                        + "With targetPath: all sources of the project as files (without name and program; outside the project folder). "
                        + "Returns: sources.count, sources.items[].name, .program, .language, .lines, .text, sources.targetPath, "
                        + "sources.files[].",
                        Req("path"),
                        Step7Parameters(
                            Param("program", PStep7Program),
                            Param("name", "Optional source name, JSON array or wildcard: returns the text."),
                            Param("targetPath", "Optional folder outside the project: writes all sources there."),
                            Param("maxItems", "Optional max. entries per page, default 500."),
                            Param("cursor", "Optional nextCursor of the last result."))),
                    ReadOnlyOp(
                        "hardware",
                        Step7ProjectPrefix + "hardware",
                        "stations with modules",
                        "The hardware configuration: stations, racks, modules with article number, firmware, input and output "
                        + "addresses, interfaces, PROFIBUS DP and PROFINET IO devices. name selects stations; format text returns all "
                        + "stations as an indented tree (hardware.text), which is much shorter. "
                        + "Returns: hardware.count, hardware.stations[], hardware.text.",
                        Req("path"),
                        Step7Parameters(
                            Param("name", "Optional station, JSON array or wildcard."),
                            Param("format", PStep7Format))),
                    ReadOnlyOp(
                        "networks",
                        Step7ProjectPrefix + "networks",
                        "subnets and connections",
                        "The subnets (MPI, PROFIBUS, Industrial Ethernet) with their nodes and addresses, the configured connections, and "
                        + "the calls of communication blocks that use them (connectionUses). "
                        + "Returns: networks.subnets[], networks.connections[], networks.connectionUses[], networks.text.",
                        Req("path"),
                        Step7Parameters(Param("format", PStep7Format)))
                });
        }
    }
}
