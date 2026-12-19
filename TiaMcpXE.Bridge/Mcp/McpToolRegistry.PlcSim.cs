// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaPlcSim (S7-PLCSIM V21 instances through its Simulation Runtime; answered by the host).</summary>
    public static partial class McpToolRegistry
    {
        private const string PlcSimPrefix = "plcsim.";

        private const string PSimName = "S7-PLCSIM instance name or ID (TiaPlcSim(list)); optional when one instance exists.";

        private const string PSimTimeout = "Optional wait in ms for the new state, default 60000.";

        private static McpToolDefinition BuildTiaPlcSimTool()
        {
            return new McpToolDefinition(
                "TiaPlcSim",
                "S7-PLCSIM V21 instances (simulated S7-1500 CPUs) through the Simulation Runtime that S7-PLCSIM V21 ships; no "
                + "TIA session needed. Download programs with TiaDevice(download) and pcInterface PLCSIM.",
                requiresAttachedSession: false,
                operations: new[]
                {
                    ReadOnlyOp(
                        "info",
                        PlcSimPrefix + "info",
                        "runtime and API state",
                        "API path and version, runtimeManagerAvailable, networkMode, default storage path, instance names and the "
                        + "CPU types create accepts. Fails with OPERATION_NOT_SUPPORTED when S7-PLCSIM V21 is not installed. "
                        + "Returns: apiVersion, runtimeManagerAvailable, instances[], cpuTypes[].",
                        Req()),
                    Op(
                        "list",
                        PlcSimPrefix + "list",
                        "list instances",
                        "Registered instances (also those created in S7-PLCSIM V21) with operatingState (Off, Stop, Run, ...), "
                        + "cpuType, ipAddresses, storagePath, scaleFactor, licenseStatus. Returns: count, items[].name, "
                        + "items[].operatingState.",
                        Req()),
                    Op(
                        "create",
                        PlcSimPrefix + "create",
                        "register new instance",
                        "Register a new instance (SimulationRuntimeManager.RegisterInstance); S7-PLCSIM V21 shows it as an external "
                        + "PLC. It starts Off: powerOn, then download. It lives as long as the TiaMcpXE window that created it: after a restart of "
                        + "TiaMcpXE create it again. Returns: created, instance.",
                        Req("name"),
                        Param("name", PSimName),
                        Param("cpuType", "Optional ECPUType for create and configure, e.g. CPU1515 or CPU1516F; default CPU1500_Unspecified (adopts the downloaded CPU).")),
                    DestructiveOp(
                        "delete",
                        PlcSimPrefix + "delete",
                        "power off and unregister",
                        "Power the instance off and unregister it; cleanupStorage true also deletes its virtual memory card. "
                        + "Returns: deleted, poweredOffFirst, storageDeleted.",
                        Req("name"),
                        Param("name", PSimName),
                        Param("cleanupStorage", "Optional true deletes the storage folder (virtual memory card) too."),
                        Param("timeoutMs", PSimTimeout)),
                    Op(
                        "powerOn",
                        PlcSimPrefix + "power_on",
                        "switch instance on",
                        "PowerOn: starts the virtual CPU (STOP without a program, else its last mode). Returns: result, instance.",
                        Req(),
                        Param("name", PSimName),
                        Param("timeoutMs", PSimTimeout)),
                    Op(
                        "powerOff",
                        PlcSimPrefix + "power_off",
                        "switch instance off",
                        "PowerOff: ends the virtual CPU; retentive data stay on its memory card. Returns: previousState, instance.",
                        Req(),
                        Param("name", PSimName),
                        Param("timeoutMs", PSimTimeout)),
                    Op(
                        "run",
                        PlcSimPrefix + "run",
                        "set CPU to RUN",
                        "Switch a powered-on instance to RUN. Returns: previousState, instance.operatingState.",
                        Req(),
                        Param("name", PSimName),
                        Param("timeoutMs", PSimTimeout)),
                    Op(
                        "stop",
                        PlcSimPrefix + "stop",
                        "set CPU to STOP",
                        "Switch a powered-on instance to STOP. Returns: previousState, instance.operatingState.",
                        Req(),
                        Param("name", PSimName),
                        Param("timeoutMs", PSimTimeout)),
                    DestructiveOp(
                        "memoryReset",
                        PlcSimPrefix + "memory_reset",
                        "memory reset (MRES)",
                        "Memory reset of a powered-on instance: resets data and work memory to the loaded program's start "
                        + "values. Returns: previousState, instance.",
                        Req(),
                        Param("name", PSimName),
                        Param("timeoutMs", PSimTimeout)),
                    Op(
                        "tagList",
                        PlcSimPrefix + "tag.list",
                        "list readable tags",
                        "Refresh and list the tags of the downloaded program (inputs, outputs, markers, timers, counters, DB "
                        + "members incl. array elements) with area, dataType and address. Returns: count, truncated, items[].name, "
                        + "items[].dataType.",
                        Req(),
                        Param("name", PSimName),
                        Param("filter", "Optional wildcard on the tag name, e.g. \"Data*\".*"),
                        Param("limit", "Optional maximum number of tags, default 500.")),
                    ReadOnlyOp(
                        "read",
                        PlcSimPrefix + "read",
                        "read tag or I/O values",
                        "Read tags by name (tags) or raw process image bytes / a bit (area, offset, bit or length) of a powered-on "
                        + "instance. Returns: values[].name, values[].value; or hex, value.",
                        Req(),
                        Param("name", PSimName),
                        Param("tags", "Tag names as a JSON array or comma separated, e.g. [\"Start\",\"\\\"Data\\\".Level\"] (TiaPlcSim(tagList))."),
                        Param("area", "Optional Input, Output or Marker for raw access instead of tags."),
                        Param("offset", "Byte address with area."),
                        Param("bit", "Optional bit 0 to 7 with area."),
                        Param("length", "Optional byte count for read with area, default 1, max 1024.")),
                    Op(
                        "write",
                        PlcSimPrefix + "write",
                        "write tag or I/O values",
                        "Write tags (values, converted to each tag's type) or raw bytes / a bit (area, offset, bit, value), e.g. to "
                        + "simulate inputs. Outputs the program writes are overwritten in its next cycle. Returns: written[].",
                        Req(),
                        Param("name", PSimName),
                        Param("values", "JSON object {tag: value}, e.g. {\"Start\": true, \"\\\"Data\\\".Level\": 42.5}."),
                        Param("area", "Optional Input, Output or Marker for raw access instead of tags."),
                        Param("offset", "Byte address with area."),
                        Param("bit", "Optional bit 0 to 7 with area."),
                        Param("value", "With area: true/false for a bit, else hex bytes such as \"0A FF\".")),
                    Op(
                        "ipSet",
                        PlcSimPrefix + "ip.set",
                        "set interface IP address",
                        "SetIPSuite of one CPU interface; usually the download sets the project address. Returns: ipAddress, instance.",
                        Req("ipAddress"),
                        Param("name", PSimName),
                        Param("ipAddress", "IPv4 address, e.g. 192.0.2.1."),
                        Param("subnetMask", "Optional, default 255.255.255.0."),
                        Param("gateway", "Optional, default 0.0.0.0."),
                        Param("interfaceIndex", "Optional CPU interface index, default 0 (X1)."),
                        Param("permanent", "Optional; default true keeps the address after power off.")),
                    Op(
                        "configure",
                        PlcSimPrefix + "configure",
                        "set time scale or CPU type",
                        "Set scaleFactor of the virtual clock (0 to 1000, 1 = real time, 10 = ten times faster) and / or cpuType "
                        + "(instance off). Returns: changed[], instance.",
                        Req(),
                        Param("name", PSimName),
                        Param("scaleFactor", "Optional virtual time factor, above 0 up to 1000."),
                        Param("cpuType", "Optional ECPUType for create and configure, e.g. CPU1515 or CPU1516F; default CPU1500_Unspecified (adopts the downloaded CPU).")),
                    ReadOnlyOp(
                        "archive",
                        PlcSimPrefix + "archive",
                        "save memory card to ZIP",
                        "ArchiveStorage: save the virtual memory card of an instance that is off into a new .zip file (snapshot of "
                        + "program and retentive data). Returns: file, bytes.",
                        Req("file"),
                        Param("name", PSimName),
                        Param("file", "Full path of the .zip file; archive needs a new file, retrieve an existing one.")),
                    DestructiveOp(
                        "retrieve",
                        PlcSimPrefix + "retrieve",
                        "load memory card from ZIP",
                        "RetrieveStorage: replace the virtual memory card of an instance that is off with an archived .zip. "
                        + "Returns: file, retrieved.",
                        Req("file"),
                        Param("name", PSimName),
                        Param("file", "Full path of the .zip file; archive needs a new file, retrieve an existing one."))
                });
        }
    }
}
