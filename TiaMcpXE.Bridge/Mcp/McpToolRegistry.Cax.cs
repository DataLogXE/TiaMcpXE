// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaCax (AutomationML hardware exchange via CaxProvider).</summary>
    public static partial class McpToolRegistry
    {
        private const string AllMessagesDescription =
            "Optional true to add messages[], the whole TIA message tree (depth, state, message); default false returns only problems[].";

        private static McpToolDefinition BuildTiaCaxTool()
        {
            return new McpToolDefinition(
                "TiaCax",
                "CAx data exchange in AutomationML (.aml) via CaxProvider: export the hardware configuration of the project or one "
                + "station, read an AML file offline, and import AML into the open project (e.g. from an electrical CAE tool or another TIA project). "
                + "AML covers stations, modules incl. GSD devices, subnets, IO systems, addresses, channels, PLC tags and topology; "
                + "no program blocks, no HMI screens, no positions in the network view. Guide: " + McpServerInstructions.CaxResourceUri + ".",
                requiresAttachedSession: true,
                operations: new[]
                {
                    ReadOnlyOp(
                        "export",
                        "tia.cax.export",
                        "export hardware as AML",
                        "Export the hardware configuration as AutomationML via CaxProvider.Export(ProjectBase, FileInfo), or of one "
                        + "station with device via CaxProvider.Export(Device, FileInfo); existing files are not overwritten. Exported "
                        + "objects follow the AR APC recommendation (stations, modules, subnets, IO systems, tags); unsupported stations such as "
                        + "WinCC Unified panels are skipped with an Error message while the rest is written. Returns: state, errorCount, "
                        + "problems[] (context, message), path, content (device, subnet, IO system and tag table counts).",
                        Req("targetPath"),
                        Param("path", PProject),
                        Param("device", "Optional station to export alone; omit for the whole project. " + PDevice),
                        Param("targetPath", "Absolute path of the new .aml file."),
                        Param("allMessages", AllMessagesDescription)),
                    DestructiveOp(
                        "import",
                        "tia.cax.import",
                        "import AML into project",
                        "Import an AutomationML file into the open project via CaxProvider.Import(FileInfo, CaxImportOptions). "
                        + "importOption decides about stations whose names already exist. Runs without exclusive access (Openness "
                        + "refuses it there) and without undo step; save afterwards with TiaProject(save). Read the file first with "
                        + "TiaCax(inspect). Returns: state, errorCount, warningCount, problems[] (context, message), devicesAdded, devicesRemoved.",
                        Req("sourcePath"),
                        Param("path", PProject),
                        Param("sourcePath", "Absolute path of the .aml file."),
                        Param(
                            "importOption",
                            "Optional conflict handling for stations with an existing name: RetainTiaDevice (default, keep the project "
                            + "station and skip the AML one), MoveToParkingLot (keep the project station, import the AML one with suffix _CAX into "
                            + "the device group ParkingLot, which must be empty), OverwriteTiaDevice (replace the project station)."),
                        Param("allMessages", AllMessagesDescription)),
                    ReadOnlyOp(
                        "inspect",
                        "tia.cax.inspect",
                        "read AML file offline",
                        "Read an AutomationML file without TIA: writer header, AR APC version, role counts, stations with their "
                        + "TypeIdentifier and modules, subnets, IO systems and tag tables with tags. includeTree or element adds the "
                        + "InternalElement tree with attributes, addresses, interfaces (channels, ports, tags) and links. Use before "
                        + "TiaCax(import) and to check a TiaCax(export). Returns: writer, roleCounts, devices[], subnets[], tagTables[].",
                        Req("sourcePath"),
                        Param("sourcePath", "Absolute path of the .aml file."),
                        Param("includeTree", "Optional true to add the InternalElement tree; default false."),
                        Param("element", "Optional InternalElement name or path (e.g. a station name from devices[].path); returns only its subtree."),
                        Param("maxDepth", "Optional tree depth; default 8, max 31."))
                });
        }
    }
}
