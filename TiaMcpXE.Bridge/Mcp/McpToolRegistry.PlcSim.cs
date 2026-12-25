// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaPlcSim (S7-PLCSIM V21 and S7-PLCSIM Advanced instances through their shared Simulation Runtime; answered by the host).</summary>
    public static partial class McpToolRegistry
    {
        private const string PlcSimPrefix = "plcsim.";

        private const string PSimName = "S7-PLCSIM instance name or ID (TiaPlcSim(list)); optional when one instance exists.";

        private const string PSimStoragePath = "Optional folder of the virtual memory card; the instance must be off.";

        private const string PSimHardwareId = "Hardware identifier of the module or station (TiaDeviceItem, or TiaPlcSim(eventList)).";

        private const string PSimTimeout = "Optional wait in ms for the new state, default 60000.";

        private static McpToolDefinition BuildTiaPlcSimTool()
        {
            return new McpToolDefinition(
                "TiaPlcSim",
                "Simulated CPUs of S7-PLCSIM V21 or S7-PLCSIM Advanced (V6.0 or later) through their shared Simulation Runtime; no "
                + "TIA session needed. Download programs with TiaDevice(download) and pcInterface PLCSIM.",
                requiresAttachedSession: false,
                operations: new[]
                {
                    ReadOnlyOp(
                        "info",
                        PlcSimPrefix + "info",
                        "runtime and API state",
                        "Loaded product and API (S7-PLCSIM V21 or S7-PLCSIM Advanced, the highest API wins), installed products, "
                        + "runtimeManagerAvailable, networkMode, default storage path, instance names and the CPU types create accepts. "
                        + "Fails with OPERATION_NOT_SUPPORTED when neither is installed. Returns: product, apiVersion, products, "
                        + "runtimeManagerAvailable, instances[], cpuTypes[].",
                        Req()),
                    Op(
                        "list",
                        PlcSimPrefix + "list",
                        "list instances",
                        "Registered instances (also those created in S7-PLCSIM V21 or the S7-PLCSIM Advanced control panel) with operatingState (Off, Stop, Run, ...), "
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
                        Param("cpuType", "Optional ECPUType for create and configure, e.g. CPU1515 or CPU1516F; default CPU1500_Unspecified (adopts the downloaded CPU)."),
                        Param("storagePath", PSimStoragePath)),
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
                        "set time scale, CPU type, network",
                        "Set scaleFactor of the virtual clock (0 to 1000, 1 = real time, 10 = ten times faster), cpuType (instance off) "
                        + "and / or networkMode of the Simulation Runtime (all instances off; TCP/IP needs S7-PLCSIM Advanced). "
                        + "Returns: changed[], networkMode, instance.",
                        Req(),
                        Param("name", PSimName),
                        Param("scaleFactor", "Optional virtual time factor, above 0 up to 1000."),
                        Param("storagePath", PSimStoragePath),
                        Param("netAdapter", "Optional PC adapter (name or index, TiaPlcSim(netInterfaces)) the PLCSIM virtual switch binds to in TCPIPSingleAdapter."),
                        Param("networkMode", "Optional Softbus (local, default), TCPIPSingleAdapter or TCPIPMultipleAdapter (S7-PLCSIM Advanced: reachable over the PLCSIM Virtual Ethernet Adapter)."),
                        Param("cpuType", "Optional ECPUType for create and configure, e.g. CPU1515 or CPU1516F; default CPU1500_Unspecified (adopts the downloaded CPU).")),
                    Op(
                        "cycleMode",
                        PlcSimPrefix + "cycle.mode",
                        "single step or free running",
                        "Set the operating mode of the instance: default (free running), singleStep (the CPU halts after every cycle "
                        + "until TiaPlcSim(step)) or timespan (runs timeMs of virtual time per step); also minimalCycleTimeMs. Without "
                        + "arguments it only reports. Returns: changed[], cycle.mode, cycle.systemTime.",
                        Req(),
                        Param("name", PSimName),
                        Param("mode", "Optional default, singleStep, timespan (or an EOperatingMode name such as SingleStep_CP)."),
                        Param("minimalCycleTimeMs", "Optional minimal cycle time in ms overriding the CPU setting, 0 = CPU setting."),
                        Param("sendSyncEvents", "Optional true sends sync point events in default mode too."),
                        Param("cycleTimeMonitoring", "Optional Downloaded (CPU setting), Ignored or Specified (with maxCycleTimeMs)."),
                        Param("maxCycleTimeMs", "Maximum cycle time in ms for cycleTimeMonitoring Specified."),
                        Param("strictMotionTiming", "Optional true or false: strict timing for motion control (technology objects).")),
                    Op(
                        "step",
                        PlcSimPrefix + "cycle.step",
                        "run cycles",
                        "In singleStep mode run one CPU cycle per step (RunToNextSyncPoint), in timespan mode timeMs of virtual time "
                        + "(StartProcessing); waits for each sync point. The instance must be in RUN. Returns: steps, lastSyncPoint "
                        + "(syncPointCount, timeSinceSameSyncPoint_ns), systemTime.",
                        Req(),
                        Param("name", PSimName),
                        Param("cycles", "Optional number of steps, 1 to 10000, default 1."),
                        Param("timeMs", "Virtual milliseconds per step in timespan mode."),
                        Param("timeoutMs", "Optional wait in ms for each sync point, default 60000.")),
                    Op(
                        "time",
                        PlcSimPrefix + "time",
                        "read or set virtual clock",
                        "Without time: mode, minimal cycle time and the system time (virtual clock) of the instance. With time: set the "
                        + "system time, e.g. to test a shift change or new year. Returns: systemTime, previous.",
                        Req(),
                        Param("name", PSimName),
                        Param("time", "Optional new system time, ISO such as 2026-12-31T23:59:50 (UTC).")),
                    ReadOnlyOp(
                        "eventList",
                        PlcSimPrefix + "event.list",
                        "configured hardware interrupts",
                        "Hardware interrupts the downloaded hardware configuration enables (GetConfiguredProcessEvents). Returns: "
                        + "items[].hardwareIdentifier, items[].channel, items[].processEventType, items[].name.",
                        Req(),
                        Param("name", PSimName)),
                    Op(
                        "processEvent",
                        PlcSimPrefix + "event.process",
                        "trigger hardware interrupt",
                        "Trigger a hardware (process) interrupt of a module channel; the CPU starts the hardware interrupt OB. Returns: "
                        + "sequenceNumber.",
                        Req("hardwareId"),
                        Param("name", PSimName),
                        Param("hardwareId", PSimHardwareId),
                        Param("channel", "Optional channel, default 0."),
                        Param("type", "Optional RisingEdge (default), FallingEdge, Limit_1_Underrun, Limit_1_Overrun, Limit_2_Underrun, Limit_2_Overrun.")),
                    Op(
                        "diagnosticEvent",
                        PlcSimPrefix + "event.diagnostic",
                        "trigger diagnostic interrupt",
                        "Report a channel diagnosis of a module (AlarmNotification): coming, or going with going true; the CPU starts "
                        + "OB 82 and writes the diagnostic buffer. Returns: errorType, direction, sequenceNumber.",
                        Req("hardwareId", "errorType"),
                        Param("name", PSimName),
                        Param("hardwareId", PSimHardwareId),
                        Param("channel", "Optional channel, default 0."),
                        Param("errorType", "Channel error type, e.g. 1 short circuit, 6 wire break, 7 upper limit, 8 lower limit, 9 error."),
                        Param("severity", "Optional Failure (default), MaintDemanded or MaintRequired."),
                        Param("going", "Optional true reports the diagnosis as going (cleared).")),
                    DestructiveOp(
                        "pullPlug",
                        PlcSimPrefix + "event.pull_plug",
                        "pull or plug a module",
                        "Pull or plug a module (OB 83): the CPU may go to STOP when no OB 83 is loaded. Returns: action, sequenceNumber.",
                        Req("hardwareId", "action"),
                        Param("name", PSimName),
                        Param("hardwareId", PSimHardwareId),
                        Param("action", "pull, plug, plugErrorRemains or plugWrongModule.")),
                    DestructiveOp(
                        "stationFault",
                        PlcSimPrefix + "event.station",
                        "rack or station failure",
                        "Report the failure of a rack or distributed I/O station (OB 86), or its return with returned true. Returns: event.",
                        Req("hardwareId"),
                        Param("name", PSimName),
                        Param("hardwareId", PSimHardwareId),
                        Param("returned", "Optional true reports the return of the station.")),
                    Op(
                        "moduleEvent",
                        PlcSimPrefix + "event.module",
                        "profile, status or update interrupt",
                        "Trigger a profile (OB 57), status (OB 55) or update (OB 56) interrupt of a module. Returns: kind, specifier.",
                        Req("hardwareId", "kind"),
                        Param("name", PSimName),
                        Param("hardwareId", PSimHardwareId),
                        Param("kind", "profile, status or update."),
                        Param("specifier", "Optional specifier passed to the OB, 0 to 65535, default 0.")),
                    Op(
                        "display",
                        PlcSimPrefix + "display",
                        "CPU display: keys and image",
                        "Press a key of the CPU display (up, down, left, right, ok, esc, longEsc) and / or save the display as image "
                        + "(.png or .bmp). Returns: key, file, width, height.",
                        Req(),
                        Param("name", PSimName),
                        Param("key", "Optional display key: up, down, left, right, ok, esc or longEsc."),
                        Param("file", "Optional full path of a .png or .bmp file for the display image.")),
                    ReadOnlyOp(
                        "netInterfaces",
                        PlcSimPrefix + "net.list",
                        "PC adapters and interface mapping",
                        "Network adapters of the PC that the Simulation Runtime offers (PLCSIM Virtual Ethernet Adapter and others) and "
                        + "the adapter each CPU interface (IE1 to IE3) of the instance uses in TCP/IP mode. Returns: networkMode, "
                        + "adapters[], mapping[].",
                        Req(),
                        Param("name", PSimName)),
                    Op(
                        "netInterfaceMap",
                        PlcSimPrefix + "net.map",
                        "map CPU interface to PC adapter",
                        "Map a CPU interface (IE1 to IE3) of the instance to a PC network adapter by name or index (networkMode "
                        + "TCPIPMultipleAdapter, S7-PLCSIM Advanced). Returns: check, interfaces.",
                        Req("pcInterface"),
                        Param("name", PSimName),
                        Param("plcInterface", "Optional IE1 (default), IE2 or IE3."),
                        Param("pcInterface", "PC network adapter name or index (TiaPlcSim(netInterfaces)).")),
                    ReadOnlyOp(
                        "leds",
                        PlcSimPrefix + "leds",
                        "CPU LEDs",
                        "LED modes of the CPU (Stop, Run, Error, Maint, Force, ...): changes reported by the runtime since the first call, "
                        + "RUN and STOP derived from the operating state otherwise. Returns: leds[].led, leds[].mode, leds[].source.",
                        Req(),
                        Param("name", PSimName)),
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
