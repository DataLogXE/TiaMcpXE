// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaDevice (stations, hardware catalog, device groups) and TiaDeviceItem.</summary>
    public static partial class McpToolRegistry
    {
        private static McpToolDefinition BuildTiaDeviceTool()
        {
            return new McpToolDefinition(
                "TiaDevice",
                "Hardware stations in the open project (Devices and networks): enumerate, create, delete, move, rename, "
                + "inspect details, search the hardware type catalog, and manage device user groups (folders).",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "onlineStateGet",
                        "tia.project.device.online_state.get",
                        "CPU online states",
                        "Online state of PLC CPUs via Openness OnlineProvider.State (Offline, Connecting, Online, NotReachable, ...), R/H systems with both CPUs: "
                        + "all PLCs of the project, or one with device. Openness export and import fail while a CPU is online. "
                        + "Returns: count, items[] (device, plc, cpu, state, isOnline, primaryState, backupState).",
                        Req(),
                        Param("path", PProject),
                        Param("device", PPlcDevice)),
                    Op(
                        "goOffline",
                        "tia.project.device.go_offline",
                        "disconnect online CPUs",
                        "Disconnect the online connection of PLC CPUs via OnlineProvider.GoOffline(): the given device, or every "
                        + "CPU that is online or connecting. Does not change the program or the CPU. Returns: items[] (device, "
                        + "previousState, state, changed).",
                        Req(),
                        Param("path", PProject),
                        Param("device", PPlcDevice)),
                    Op(
                        "connectionTargetsList",
                        "tia.project.device.connection.targets",
                        "PG/PC interfaces and targets",
                        "List the connection modes (e.g. PN/IE), PG/PC interfaces (e.g. PLCSIM for S7-PLCSIM in Softbus "
                        + "mode, or a network adapter) and CPU target interfaces of the OnlineProvider.Configuration of one PLC; "
                        + "scanAccessible true also runs GetAccessibleDevices per interface (slow). Returns: state, isConfigured, "
                        + "modes[].pcInterfaces[].targetInterfaces.",
                        Req(),
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("scanAccessible", "Optional true to list accessible devices per PG/PC interface; default false.")),
                    Op(
                        "connectionConfigure",
                        "tia.project.device.connection.configure",
                        "set PG/PC interface",
                        "Apply mode, PG/PC interface and target interface to the online and download connection of one PLC via "
                        + "ConnectionConfiguration.ApplyConfiguration. Refused (ONLINE_MODE) while the CPU is online; go offline first. "
                        + "Returns: configured (the ApplyConfiguration results), applied (mode, pcInterface, targetInterface).",
                        Req("pcInterface"),
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("mode", PConnectionMode),
                        Param("pcInterface", PPcInterface),
                        Param("pcInterfaceNumber", PPcInterfaceNumber),
                        Param("targetInterface", PTargetInterface)),
                    Op(
                        "goOnline",
                        "tia.project.device.go_online",
                        "connect CPU online",
                        "Connect one PLC online via OnlineProvider.GoOnline(), optionally applying the connection first "
                        + "(pcInterface). On a CPU that is already online the call changes nothing (connection and targetAddress are not applied). "
                        + "While online, Openness export and import of PLC software are blocked; use "
                        + "TiaPlcSoftware(compare) with online true for the online/offline comparison and TiaDevice(goOffline) "
                        + "afterwards. Refused (PERMISSION_DENIED) unless the address is allowed (button Online access of TiaMcpXE, see "
                        + McpServerInstructions.RecipesResourceUri + "). Returns: stationPart, previousState, state.",
                        Req(),
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("mode", PConnectionMode),
                        Param("pcInterface", PPcInterface),
                        Param("pcInterfaceNumber", PPcInterfaceNumber),
                        Param("targetInterface", PTargetInterface),
                        Param("trustCertificate", "Optional true trusts the TLS certificate of the CPU (e.g. an S7-PLCSIM instance); default false refuses. Check the CPU first."),
                        Param("password", "Optional CPU password, sent only when the CPU asks: access-level password (read/write access, legacy) or the password of userName for a UMAC-protected CPU; forwarded to TIA as SecureString."),
                        Param("userName", "Optional user for a CPU with user management (OnlineAuthenticationConfiguration); with password."),
                        Param("userType", "Optional OnlineCredentials user type: ProjectUser (default with userName), GlobalUser, AnonymousUser, SingleSignOnUser or PasswordOnly (default without userName)."),
                        Param("targetAddress", "Optional IP address to go online to instead of the project address, via GoOnline(ConfigurationAddress) (V21, S7-1200/1500; needs pcInterface; the address must be routable)."),
                        Param("stationPart", "Optional for an R/H system: primary (default) or backup CPU. Only one of them can be online.")),
                    DestructiveOp(
                        "upload",
                        "tia.project.device.upload",
                        "upload station from PLC",
                        "Uploads a reachable PLC as a new station into the project: hardware, software and files. The address is created on "
                        + "the PG/PC interface (pcInterface, mode). Upload dialogs are answered automatically and listed in configurations; "
                        + "a read-protected CPU needs password, a CPU with an unknown TLS certificate trustCertificate. dryRun (default true) "
                        + "only resolves the interface. Refused unless targetAddress is allowed (Online access). Long runs return jobId "
                        + "(TiaJob). Returns: state, uploadedStation, errorCount, legitimation[], configurations[], messages[].",
                        Req("targetAddress", "pcInterface"),
                        Param("path", PProject),
                        Param("targetAddress", "IP address of the PLC to upload, e.g. 192.0.2.1."),
                        Param("mode", PConnectionMode),
                        Param("pcInterface", PPcInterface),
                        Param("pcInterfaceNumber", PPcInterfaceNumber),
                        Param("password", "Optional CPU password, sent only when the CPU asks: access-level password (read/write access, legacy) or the password of userName for a UMAC-protected CPU; forwarded to TIA as SecureString."),
                        Param("userName", "Optional user for a CPU with user management (OnlineAuthenticationConfiguration); with password."),
                        Param("userType", "Optional OnlineCredentials user type: ProjectUser (default with userName), GlobalUser, AnonymousUser, SingleSignOnUser or PasswordOnly (default without userName)."),
                        Param("trustCertificate", "Optional true trusts the TLS certificate of the CPU (e.g. an S7-PLCSIM instance); default false refuses. Check the CPU first."),
                        Param("dryRun", "Optional; default true only resolves the PG/PC interface. Set false to upload.")),
                    DestructiveOp(
                        "download",
                        "tia.project.device.download",
                        "download to the CPU",
                        "Download hardware and / or software to one CPU via DownloadProvider.Download(target, pre, post, "
                        + "DownloadOptions). Download dialogs are answered automatically (stop modules, consistent download, "
                        + "overwrite, start unless startAfterDownload is false, simulation as target with pcInterface PLCSIM) and listed in "
                        + "configurations; user management data only as userManagementData says; a password request gets only "
                        + "the password argument of its kind. For S7-PLCSIM use pcInterface PLCSIM with a powered-on S7-PLCSIM instance and "
                        + "enable TiaDevice(plcSimulationSet) first. An online connection of the CPU is closed first (Openness downloads offline). The download is refused unless expectedAddress is one of the target "
                        + "interface addresses, and always when an address is not allowed (Online access). Returns: state, targetAddresses, errorCount, configurations[], messages[].",
                        Req("pcInterface", "expectedAddress"),
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("expectedAddress", "IP address the download must go to (safety check against the target interface addresses; anything else is refused)."),
                        Param("options", "Optional DownloadOptions: Hardware, Software, SoftwareOnlyChanges, comma separated; default Hardware,Software."),
                        Param("mode", PConnectionMode),
                        Param("pcInterface", PPcInterface),
                        Param("pcInterfaceNumber", PPcInterfaceNumber),
                        Param("targetInterface", PTargetInterface),
                        Param("password", "Optional CPU password, sent only when the CPU asks: access-level password (read/write access, legacy) or the password of userName for a UMAC-protected CPU; forwarded to TIA as SecureString. Never used for the master secret or block binding."),
                        Param("masterSecretPassword", "Optional PLC Master Secret password (TiaProjectSecurity(plcMasterSecretProtect)), sent only for a PlcMasterSecretPassword request; ask the user, never invent one."),
                        Param("blockBindingPassword", "Optional block binding password, sent only for a BlockBindingPassword request; forwarded as SecureString."),
                        Param("userName", "Optional user for a CPU with user management (OnlineAuthenticationConfiguration); with password."),
                        Param("userType", "Optional OnlineCredentials user type: ProjectUser (default with userName), GlobalUser, AnonymousUser, SingleSignOnUser or PasswordOnly (default without userName)."),
                        Param("trustCertificate", "Optional true trusts the TLS certificate of the CPU (e.g. an S7-PLCSIM instance); default false refuses. Check the CPU first."),
                        Param("startAfterDownload", "Optional; default true starts the CPU after the download (StartModules), false leaves it in STOP."),
                        Param("userManagementData", "Optional UserManagementDownload answer: keep (online data), update (keep online passwords) or reset (to the project); default TIA's preselection."),
                        Param("stationPart", "Optional for an R/H system: primary (default) or backup CPU. For a PC station with a software controller: pcStation loads the station configuration (options Hardware) and comes before the download of the controller."),
                        Param("skipWebApplications", "Optional names of web applications (View of Things) that are not downloaded, updated or deleted; default all."),
                        Param("waitOnReboot", "Optional for pcStation; default true waits until the PC has rebooted.")),
                    ReadOnlyOp(
                        "downloadToFolder",
                        "tia.project.device.download_to_folder",
                        "write memory card to folder",
                        "Write the SIMATIC memory card content of one CPU into a local folder via DownloadProvider.Download(DirectoryInfo, "
                        + "delegate) (manual \"Downloading PLC to a Windows folder\"), without a CPU or simulation; compile first. "
                        + "targetDirectory must be new or empty. simulation true answers TargetForSoftware with PlcSimulationAdvanced. "
                        + "Returns: state, errorCount, fileCount, configurations[], messages[].",
                        Req("targetDirectory"),
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("targetDirectory", "Local folder for the memory card content; must be new or empty."),
                        Param("simulation", "Optional true writes the card for a simulated CPU (TargetForSoftware PlcSimulationAdvanced); default false (CPU).")),
                    Op(
                        "plcSimulationSet",
                        "tia.project.device.plc_simulation.set",
                        "enable PLCSIM support",
                        "Set the project properties IsSimulationDuringBlockCompilationEnabled (\"Support simulation during block "
                        + "compilation\", needed for S7-PLCSIM Advanced) and IsVirtualPlcDuringBlockCompilationEnabled (virtual PLC "
                        + "support, e.g. virtual SINUMERIK) as in the V21 manual \"Updating project properties\". Recompile "
                        + "afterwards. Downloads with pcInterface PLCSIM then answer TargetForSoftware with PlcSimulationAdvanced. "
                        + "Returns: scope, before, enabled, virtualPlc.",
                        Req(),
                        Param("path", PProject),
                        Param("enabled", "Optional true or false: simulation support."),
                        Param("virtualPlc", "Optional true or false: virtual PLC support.")),
                    Op(
                        "list",
                        "tia.project.device.list",
                        "stations in project",
                        "List hardware devices/stations: name (station, the device key), path, typeInfo, classification (HMI for 6AV2 order numbers, "
                        + "else first valid DeviceItem Classification in depth-first preorder), headItemName (CPU, IM or HMI item shown in the project tree), "
                        + "softwareKind and softwareName (PLC or HMI software; its name follows the DeviceItem that owns it). "
                        + "Returns: count, items[].name, items[].path, items[].headItemName, items[].softwareName.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "getDetails",
                        "tia.project.device.get_details",
                        "station attribute tree",
                        "Read device attributes (name, TypeIdentifier, TypeName, IsGsd), headItemName, softwareKind (PlcSoftware / HmiSoftware / HmiTarget "
                        + "if resolvable), softwareName with softwareOwnerItemName, and a DeviceItem subtree from Device.DeviceItems; nodes may include positionNumber. "
                        + "Returns: name, headItemName, softwareKind, softwareName, deviceItems tree.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("maxDepth", "Optional max DeviceItem tree depth; default 6, max 31. Use 0 to skip the tree.")),
                    Op(
                        "create",
                        "tia.project.device.create",
                        "create station",
                        "Create a hardware device. Preferred: deviceType with the full catalog id OrderNumber:MLFB/Vfirmware; "
                        + "or orderNumber plus firmwareVersion (optionally firmwareTryList to probe firmwares in order, first hit wins); "
                        + "or cloneTypeFromDevice to copy an existing device's type. On failure, error details may include code "
                        + "HARDWARE_TYPE_NOT_IN_CATALOG (wrong firmware, different MLFB generation, or HSP not installed). "
                        + "The station, its head DeviceItem (CPU, IM, HMI panel) and a Unified HMI runtime all get name, so PLC and HMI software are named alike. "
                        + "WinCC Unified PC RT (6AV2 155-...) cannot be created through Openness V21 and is refused with OPERATION_NOT_SUPPORTED "
                        + "and the workaround (add that PC station by hand, then use the tools on it). "
                        + "Returns: created, name, headItemName, softwareKind, softwareName.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", "Name of the new device in the project."),
                        Param("deviceType", "Full hardware type id, e.g. OrderNumber:6ES7515-2AM01-0AB0/V2.8 (or GSD:/System: form)."),
                        Param("orderNumber", "Siemens order number (MLFB) without prefix; combine with firmwareVersion or firmwareTryList."),
                        Param("firmwareVersion", "Firmware part only, e.g. 2.8 or V2.8; tried first when firmwareTryList is also set."),
                        Param("firmwareTryList", "Comma- or semicolon-separated firmwares to probe with orderNumber, e.g. 2.8,2.9,4.0. Not used with a full deviceType."),
                        Param("transferTemplate", "Test projects only, WinCC Unified Comfort Panels: default (or the path of a template .al* library) creates the panel from a template whose encrypted transfer is off, so it compiles without transfer password; deviceType changes the type afterwards."),
                        Param("templateMasterCopy", "Optional master copy in the template library; default its only one."),
                        Param("deviceTypeCatalog", "Not needed: a deviceType that is not a full type id is looked up with HardwareCatalog.Find and must match one catalog entry; ignored."),
                        Param("cloneTypeFromDevice", "Existing device whose type is copied; overrides type fields."),
                        Param("parentGroup", "Optional device user group path for the new device."),
                        Param("deviceItem", "Optional name of the head DeviceItem (CPU, IM, HMI); default name. The PLC software follows the CPU name.")),
                    DestructiveOp(
                        "delete",
                        "tia.project.device.delete",
                        "delete station",
                        "Delete a hardware device/station from the project.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    DestructiveOp(
                        "move",
                        "tia.project.device.move",
                        "move station to folder",
                        "Move a station into a device user group (nested paths like Line1/Pumps), the system folder Ungrouped devices, "
                        + "or the project root. Openness V21 has no move API: strategy direct (default) tries the non-destructive "
                        + "reparent paths (Device.Parent, SetAttribute Parent, IList.Add/Insert), which TIA rejects, and returns "
                        + "notSupportedByOpenness with attempts[] and a copyDeletePlan. Strategy copyDelete copies the station via a "
                        + "temporary project library master copy into the target, deletes the original, restores names, subnet / IO "
                        + "system / port links, node and IO connector attributes and I/O start addresses, and verifies them in one undo "
                        + "transaction rolled back on any difference; HW IDs may change. Refused for stations with PLC or HMI software "
                        + "and for IO controllers. Run copyDelete with dryRun true first. "
                        + "Recipe: " + McpServerInstructions.RecipesResourceUri + ". Returns: moved, strategy, attempts[], restored[].",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("targetGroup", "Destination: device user group path (e.g. Line1/Pumps), 'Ungrouped devices' for the system folder, or empty / 'Unassigned devices' for the project root."),
                        Param("strategy", "Optional direct (default; reports what Openness rejects) or copyDelete (copy, delete original, restore and verify)."),
                        Param("dryRun", "Optional true with strategy copyDelete: return the plan (blockers, links to restore) without changing anything.")),
                    Op(
                        "rename",
                        "tia.project.device.rename",
                        "rename station or item",
                        "Rename a station, one DeviceItem under it, or the station's software. Without deviceItemPath the station and its head DeviceItem "
                        + "(CPU, IM, HMI panel) get newName, a Unified HMI runtime too (scope stationOnly or deviceOnly renames just one side); a PLC software follows the CPU name. "
                        + "Some GSD/system items reject renames. "
                        + "With softwareName the PLC or Unified HMI software is renamed: on the software object when Openness allows it, "
                        + "otherwise on the DeviceItem that owns it (CPU, HMI_RT_1), whose name the software follows. Pass newName or softwareName. "
                        + "Returns: renamed, oldName, newName, target; for a station also headItemName and softwareName; for software also method (software or ownerDeviceItem).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("newName", "Target name in TIA for the station or the DeviceItem."),
                        Param("deviceItemPath", "Optional: if set, renames only that DeviceItem, not the station. " + PDeviceItemPath),
                        Param("softwareName", "New name of the PLC or Unified HMI software; used instead of newName."),
                        Param("scope", "Optional without deviceItemPath: both (default, station and head DeviceItem get newName), "
                            + "stationOnly, or deviceOnly (only the head DeviceItem; a PLC software follows the CPU).")),
                    Op(
                        "typeSearch",
                        "tia.project.hardware_type.search",
                        "resolve catalog type",
                        "Resolves hardware types via TiaPortal.HardwareCatalog.Find(filter) by order number, type name or fragment; "
                        + "an OrderNumber: prefix and /V firmware segment are ignored for the filter. Best matches first and, among equal matches, newest "
                        + "firmware first; at most maxResults (default 10, max 200), searchHint says how many more exist. "
                        + "Results come from a catalog cache per TIA version for 7 days (notes says so). "
                        + "Returns: items[].typeIdentifier, items[].name, items[].orderNumber, items[].isCompleteForCreate.",
                        Req("query"),
                        Param("path", PProject),
                        Param("query", "Order number fragment or type string."),
                        Param("maxResults", "Optional maximum number of items; default 10, max 200."),
                        Param("refresh", PCatalogRefresh)),
                    ReadOnlyOp(
                        "editorOpen",
                        "tia.project.device.editor.open",
                        "open Devices & networks",
                        "Open the Devices & networks editor in the TIA Portal user interface for the project (Project.ShowHwEditor) "
                        + "or, with device, for that station (Device.ShowInEditor); needs an instance with user interface. "
                        + "Returns: opened, view, device.",
                        Req(),
                        Param("path", PProject),
                        Param("device", "Optional station to show; omit for the whole project. " + PDevice),
                        Param("view", "Optional Topology, Network (default) or Device.")),
                    Op(
                        "catalogSearch",
                        "tia.project.hardware_type.catalog_search",
                        "explore catalog",
                        "Lists hardware catalog entries via TiaPortal.HardwareCatalog.Find(filter), which matches order numbers, "
                        + "type names and descriptions (e.g. 6ES7 515, 1516, Unified PC); with compatibleWith via "
                        + "Find(filter, typeIdentifier), only entries that can be plugged into that type. Best matches first; "
                        + "a count of 0 usually means the HSP or GSD is not installed. typeIdentifier is complete as returned: copy "
                        + "it verbatim, including spaces and a literal trailing \" ...\" (e.g. OrderNumber:IE_CP/SW V8.2 ... for IE "
                        + "general, OrderNumber:6AV2 155-xxxxx-xxxx/21.0.1.0 for WinCC Unified PC RT); it is not shortened output. "
                        + "Results come from a catalog cache per TIA version for 7 days (notes says so). "
                        + "Returns: totalMatches, items[].typeIdentifier, items[].name, items[].catalogPath.",
                        Req("query"),
                        Param("path", PProject),
                        Param("query", "Filter text: order number fragment, type name or description word (e.g. 6AV2128, Unified PC, 6ES7 515)."),
                        Param("compatibleWith", "Optional type identifier; lists only entries compatible with it (e.g. OrderNumber:6ES7 515-2AM02-0AB0/V2.9)."),
                        Param("maxResults", "Optional max result rows; default 40, cap 200."),
                        Param("maxNodes", "Optional max catalog entries read per Find call; default 2000, cap 200000."),
                        Param("refresh", PCatalogRefresh)),
                    Op(
                        "groupList",
                        "tia.project.devicegroup.list",
                        "device folders",
                        "List device user groups (folders under Devices and networks, not HMI screen folders).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "groupCreate",
                        "tia.project.devicegroup.create",
                        "create device folder",
                        "Create an empty device user group. Do not pre-create folders for folder master copies (e.g. '8x ...'): "
                        + "TiaProjectLibrary(masterCopyInstantiate) with targetKind DeviceUserGroup creates the folder together "
                        + "with its devices.",
                        Req("name"),
                        Param("path", PProject),
                        Param("name", "New group name."),
                        Param("parentGroup", "Optional parent group path for nesting.")),
                    DestructiveOp(
                        "groupDelete",
                        "tia.project.devicegroup.delete",
                        "delete device folder",
                        "Delete a device user group.",
                        Req("groupPath"),
                        Param("path", PProject),
                        Param("groupPath", "Group path identifying the folder.")),
                    Op(
                        "groupRename",
                        "tia.project.devicegroup.rename",
                        "rename device folder",
                        "Rename a device user group.",
                        Req("groupPath", "newName"),
                        Param("path", PProject),
                        Param("groupPath", "Group path identifying the folder."),
                        Param("newName", "New group name.")),
                    ReadOnlyOp(
                        "hardwareCompare",
                        "tia.hw.hardware.compare",
                        "compare hardware offline",
                        "Compare the hardware configuration of two stations, or of two DeviceItems, offline via "
                        + "HardwareObject.CompareTo; only differing elements unless includeIdentical. "
                        + "Returns: rootState, count, elements[].path, elements[].state, elements[].detail.",
                        Req("device", "targetDevice"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional DeviceItem; omit to compare the stations. " + PDeviceItemPath),
                        Param("targetDevice", "Station to compare with."),
                        Param("targetDeviceItemPath", "Optional DeviceItem of the target station."),
                        Param("includeIdentical", "Optional true to list identical elements too."),
                        Param("maxDepth", "Optional result tree depth; default 8, max 30."))
                });
        }

        private static McpToolDefinition BuildTiaDeviceItemTool()
        {
            const string deviceItemDocsHint =
                "Details and ET200SP PotentialGroup semantics: MCP resource " + McpServerInstructions.DeviceItemResourceUri + ".";

            return new McpToolDefinition(
                "TiaDeviceItem",
                "Single DeviceItems (modules/submodules) under a station: read and write dynamic attributes and scalar "
                + "properties, read and assign logical I/O start addresses, read I/O channels, plug new modules from the "
                + "catalog, move, copy, delete, and change their type or firmware.",
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "getDetails",
                        "tia.project.device_item.get_details",
                        "read attributes",
                        "Read one DeviceItem: all dynamic attributes from Openness GetAttributeInfos/GetAttribute (name, writable "
                        + "when exposed, JSON-safe values) plus a modeled scalar property bag (Name, TypeIdentifier, Classification, "
                        + "OrderNumber, FirmwareVersion, ...). Names may appear as both attribute and property. attributeNames "
                        + "limits the read to the named attributes. " + deviceItemDocsHint,
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("attributeNames", "Optional list of attribute names (JSON array or comma separated); only these are read.")),
                    Op(
                        "setDetails",
                        "tia.project.device_item.set_details",
                        "write attributes",
                        "Write one DeviceItem: attributesJson (JSON object string, SetAttribute per key; non-writable keys skipped; "
                        + "values coerced to the CLR type from GetAttributeInfos) and/or propertiesJson (public scalar CLR properties only). "
                        + "At least one of the two is required. Prefer getDetails before writing; PROFINET node attributes belong to "
                        + "TiaNetworkNode(setAttributes). Do not use this for I/O StartAddress - use addressSetStart. " + deviceItemDocsHint,
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("attributesJson", "JSON object string: attribute name to value (typed coercion via GetAttributeInfos); PlcAccessCommunicationModule takes the name or path of a CP of the station."),
                        Param("propertiesJson", "JSON object string: CLR property name to value (primitives, string, decimal, DateTime, enum).")),
                    Op(
                        "addressList",
                        "tia.project.device_item.address.list",
                        "read I/O addresses",
                        "List the Openness Address rows of a station or DeviceItem subtree: ioType, startAddress, endAddress, "
                        + "length in bits and bytes, slotPath (position numbers along the module chain) and tagAddresses (bit range and one word per "
                        + "16-bit channel, the addresses PLC tags use). Without device all stations are scanned; "
                        + "deviceFilter narrows by name substring. Diagnosis rows (startAddress -1) are hidden unless "
                        + "includeDiagnosis is set. Read this before addressSetStart or addressAssignRange to see which "
                        + "submodules actually carry addresses; the address space of a whole CPU is "
                        + "TiaDeviceItem(addressSpaceList). Returns: count, stationCount, assignableCount, items[]. "
                        + deviceItemDocsHint,
                        Req(),
                        Param("path", PProject),
                        Param("device", "Optional single station; omit to scan the whole project. " + PDevice),
                        Param("deviceItemPath", "Optional slash path to limit the scan to one module subtree."),
                        Param("deviceFilter", "Optional case-insensitive station name substring when device is omitted."),
                        Param("includeDiagnosis", "Optional true to also list Diagnosis rows, which carry no assignable address.")),
                    Op(
                        "addressSpaceList",
                        "tia.project.device_item.address.space_list",
                        "read CPU address space",
                        "List the complete peripheral address space of one CPU via GetService<AddressController>().Addresses, "
                        + "with the owning module of every row resolved through Address.Parent. Informational only: it shows "
                        + "the addresses of all IO devices assigned to this CPU, so never use it as a write target or as a "
                        + "collision source - the module view is TiaDeviceItem(addressList) and writing goes through "
                        + "TiaDeviceItem(addressSetStart) or TiaDeviceItem(addressAssignRange) on the owning module. analysis "
                        + "reports usedBytes, gaps, overlaps and nextFreeAddress per direction over the whole space, also when "
                        + "ioType filters items. Returns: count, items[].ownerDeviceItemPath, analysis.input.nextFreeAddress. "
                        + deviceItemDocsHint,
                        Req("device"),
                        Param("path", PProject),
                        Param("device", "CPU station whose address space is read. " + PDevice),
                        Param("deviceItemPath", "Optional DeviceItem carrying the AddressController; omit to use the DeviceItem with Classification CPU."),
                        Param("ioType", "Optional Input or Output; filters items only, analysis stays complete."),
                        Param("includeDiagnosis", "Optional true to also list Diagnosis rows, which carry no assignable address.")),
                    Op(
                        "addressSetStart",
                        "tia.project.device_item.address.set_start",
                        "set I/O start address",
                        "Set the logical I/O StartAddress (byte-oriented, device view) on one Openness Address row. Rows come "
                        + "from DeviceItem.Addresses; the bridge takes the item itself, a single matching child, or - only when "
                        + "unambiguous - the one descendant carrying addresses, reported as resolvedDeviceItemHint. With several "
                        + "rows, filter by ioType and/or pick addressIndex; otherwise a unique Input row is used or the error "
                        + "lists the candidates. Whole stations belong to TiaDeviceItem(addressAssignRange). "
                        + "Returns: startAddress, previousStartAddress, resolvedDeviceItemHint. "
                        + deviceItemDocsHint,
                        Req("device", "deviceItemPath", "startAddress"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Slash-separated path to the I/O module (e.g. ET200SP DI submodule)."),
                        Param("startAddress", "Start byte address as integer string (same base as TIA device view)."),
                        Param("ioType", "Optional Input or Output; filters the address rows before addressIndex."),
                        Param("addressIndex", "Optional 0-based index into the filtered address list.")),
                    DestructiveOp(
                        "addressAssignRange",
                        "tia.project.device_item.address.assign_range",
                        "renumber I/O addresses",
                        "Renumber the I/O start addresses of whole stations consecutively from startAddress. Select with device "
                        + "(one station) or deviceFilter (name substring); deviceItemPath narrows to a subtree. packing is "
                        + "mandatory: continuous gives input and output their own gap-free counter, perStationAligned puts both "
                        + "directions of a station on one shared base. Station and module order follow the current addresses, so "
                        + "an existing slot or station sequence is preserved. Overlaps with modules outside the selection abort "
                        + "the run unless ignoreForeignConflicts is set. Pick a free startAddress with "
                        + "TiaDeviceItem(addressSpaceList), preview with dryRun, verify with "
                        + "TiaDeviceItem(addressList). Returns: changeCount, writtenCount, verifiedCount, items[]. "
                        + deviceItemDocsHint,
                        Req("startAddress", "packing"),
                        Param("path", PProject),
                        Param("device", "Optional single station; omit and use deviceFilter for several. " + PDevice),
                        Param("deviceItemPath", "Optional slash path to limit the renumbering to one module subtree."),
                        Param("deviceFilter", "Optional case-insensitive station name substring when device is omitted."),
                        Param("startAddress", "First byte address of the range as integer string."),
                        Param("inputStartAddress", "Optional override for the input counter; requires packing continuous."),
                        Param("outputStartAddress", "Optional override for the output counter; requires packing continuous."),
                        Param("packing", "Required: continuous (separate input/output counters) or perStationAligned (shared base per station)."),
                        Param("dryRun", "Optional true to compute and return the plan without writing."),
                        Param("ignoreForeignConflicts", "Optional true to skip the overlap check against modules outside the selection (separate CPUs)."),
                        Param("alignWords", "Optional true starts word-structured modules (an even number of bytes, e.g. analog) on an even byte: %IW28 instead of %IW27.")),
                    Op(
                        "plugLocationsList",
                        "tia.project.device_item.plug_locations.list",
                        "free slots",
                        "List free plug slots (HardwareObject.GetPlugLocations) under a host DeviceItem; default host is Rack, other "
                        + "top-level items (e.g. Rail_0 on S7-1500) are probed if it is missing or yields nothing. Response includes suggestedPlugParentDeviceItemPath - pass it "
                        + "as parentDeviceItemPath to plugMove or plugCopy together with a free positionNumber. "
                        + "Returns: items[].positionNumber, suggestedPlugParentDeviceItemPath.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("parentDeviceItemPath", "Host for GetPlugLocations (slash path under station; default Rack).")),
                    Op(
                        "plugMove",
                        "tia.project.device_item.plug_move",
                        "move module to slot",
                        "Move a plugged module to another slot via HardwareObject.PlugMove. Best workflow: plugLocationsList first, "
                        + "then pass its suggestedPlugParentDeviceItemPath and a free positionNumber. Without parentDeviceItemPath the "
                        + "bridge tries Parent, Rack, remaining ancestors, top-level items, then the station. siblingDeviceItemPath "
                        + "copies a sibling's PositionNumber and often fails on occupied slots. May fail while the device is online.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Module to move. " + PDeviceItemPath),
                        Param("parentDeviceItemPath", "HardwareObject host; match suggestedPlugParentDeviceItemPath from plugLocationsList."),
                        Param("positionNumber", "Target slot index (integer as string); omit if siblingDeviceItemPath is set."),
                        Param("siblingDeviceItemPath", "Sibling DeviceItem whose PositionNumber becomes the PlugMove target.")),
                    Op(
                        "plugCopy",
                        "tia.project.device_item.plug_copy",
                        "duplicate module",
                        "Duplicate a plugged module into a free slot via HardwareObject.PlugCopy. Use plugLocationsList for "
                        + "parentDeviceItemPath (suggestedPlugParentDeviceItemPath) and a free positionNumber. Requires an exclusive "
                        + "write transaction; compile may still flag conflicts.",
                        Req("device", "deviceItemPath", "positionNumber"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Source module to copy. " + PDeviceItemPath),
                        Param("parentDeviceItemPath", "HardwareObject host; match suggestedPlugParentDeviceItemPath from plugLocationsList."),
                        Param("positionNumber", "Free slot from plugLocationsList (integer as string).")),
                    Op(
                        "plugNew",
                        "tia.project.device_item.plug_new",
                        "plug module from catalog",
                        "Create a module or submodule from the hardware catalog and plug it into a slot via "
                        + "HardwareObject.CanPlugNew/PlugNew(typeIdentifier, name, positionNumber). Pick a free positionNumber with "
                        + "TiaDeviceItem(plugLocationsList) and a complete typeIdentifier (with /V firmware) with "
                        + "TiaDeviceItem(moduleTypeSearch). Without parentDeviceItemPath the bridge tries Rack, the top-level items, "
                        + "then the station. Fails for an occupied slot, a duplicate name, a type that does not fit, or an online "
                        + "device; the error lists free slots. Returns: plugged, name, deviceItemPath, typeIdentifier, positionNumber.",
                        Req("device", "typeIdentifier", "positionNumber"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("typeIdentifier", "Catalog type, e.g. OrderNumber:6ES7 521-1BL00-0AB0/V2.2 (GSD:/System: forms too); a bare order number gets the OrderNumber: prefix."),
                        Param("name", "Optional name of the new DeviceItem; must be unique in the container. Omit it to let TIA name the item; where TIA needs a name (S7-1500 rail) the item becomes Module_<slot>."),
                        Param("positionNumber", "Free slot (integer as string)."),
                        Param("parentDeviceItemPath", "Optional HardwareObject host, e.g. Rack or a module for submodules; match suggestedPlugParentDeviceItemPath from plugLocationsList.")),
                    DestructiveOp(
                        "delete",
                        "tia.project.device_item.delete",
                        "remove module",
                        "Delete one plugged module or submodule via DeviceItem.Delete(). Built-in items (IsBuiltIn, e.g. CPU "
                        + "interfaces) are refused; a whole station belongs to TiaDevice(delete). Addresses, tags on its I/O and "
                        + "connections of the module are lost. Returns: deleted, name, typeIdentifier, positionNumber.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Module to delete. " + PDeviceItemPath)),
                    DestructiveOp(
                        "changeType",
                        "tia.project.device_item.change_type",
                        "change module type/firmware",
                        "Change the catalog type or firmware version of a module, CPU or head module via "
                        + "DeviceItem.ChangeType(typeIdentifier) (TIA 'Change device'). Openness offers no list of change partners "
                        + "and no feedback messages; GSDML exchange and module description update are not supported. Fails for an "
                        + "unknown type, a read-only item, or a different module family. Firmware variants come from "
                        + "TiaDeviceItem(moduleTypeSearch). Returns: changed, previousTypeIdentifier, typeIdentifier.",
                        Req("device", "deviceItemPath", "typeIdentifier"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Module to change, e.g. the CPU DeviceItem. " + PDeviceItemPath),
                        Param("typeIdentifier", "Target catalog type, e.g. OrderNumber:6ES7 516-3AN01-0AB0/V2.9.")),
                    Op(
                        "channelList",
                        "tia.project.device_item.channel.list",
                        "read I/O channels",
                        "List the I/O channels (DeviceItem.Channels) of one module, or of every DeviceItem of the station when "
                        + "deviceItemPath is omitted: number, type (Analog, Digital, Technology), ioType (Input, Output, Complex) and "
                        + "the dynamic attributes ChannelAddress (bits, also as byte.bit) and ChannelWidth (bits). Items without "
                        + "channels are skipped. F-module channels carry fIoDbName (the F-I/O DB for the safety program, e.g. F00012_F-DI_1). "
                        + "Returns: count, items[].ownerDeviceItemPath, items[].number, items[].channelAddress, items[].fIoDbName.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional module subtree; omit to scan the whole station. " + PDeviceItemPath)),
                    Op(
                        "moduleTypeSearch",
                        "tia.project.hardware_type.module_search",
                        "module firmware variants",
                        "List all catalog type identifiers (firmware variants) of a module via "
                        + "ModuleInformationProvider.FindModuleTypes on the identifier without its /V segment, plus FindContainerTypes "
                        + "(Device/Rack types, network-view modules only). Partial identifiers need complete '/' parts; no wildcards. "
                        + "Use before plugNew or changeType. Returns: count, typeIdentifiers[], containerTypes[].",
                        Req("typeIdentifier"),
                        Param("path", PProject),
                        Param("typeIdentifier", "Full or partial type, e.g. OrderNumber:6ES7 521-1BL00-0AB0 or a bare order number.")),
                    Op(
                        "serviceList",
                        "tia.hw.service.list",
                        "list Openness services",
                        "List the Openness services registered on a DeviceItem (IEngineeringServiceProvider.GetServiceInfos), "
                        + "e.g. NetworkInterface, SysLogConfigurationManager, PlcAccessLevelProvider, WebserverUserManagement, "
                        + "SystemWebPagesFeature, ResourceAssignment; available=false means not supported by this item. Omit "
                        + "deviceItemPath for the station. Returns: services[].service, services[].available.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional; omit for the station (Device). " + PDeviceItemPath)),
                    Op(
                        "serviceGet",
                        "tia.hw.service.get",
                        "read Openness service",
                        "Read one Openness service (GetService<T>) of a DeviceItem or, when missing there, of a submodule up to two "
                        + "levels below: its modeled properties (enums as names, navigators as counts); the owner's dynamic "
                        + "attributes are read with getDetails. Returns: deviceItemPath, service, properties.",
                        Req("device", "service"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional; omit for the station (Device). " + PDeviceItemPath),
                        Param("service", "Service type name from serviceList, e.g. SystemWebPagesFeature or SysLogConfigurationManager.")),
                    Op(
                        "serviceSet",
                        "tia.hw.service.set",
                        "write Openness service",
                        "Write modeled properties of one Openness service found like serviceGet (propertiesJson, e.g. "
                        + "{\"EnableSystemWebPages\":true} or {\"PlcProtectionAccessLevel\":\"FullAccess\"}; enums by name); "
                        + "DeviceItem attributes are written with setDetails. Returns: propertyResults, properties.",
                        Req("device", "service", "propertiesJson"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional; omit for the station (Device). " + PDeviceItemPath),
                        Param("service", "Service type name from serviceList, e.g. SystemWebPagesFeature or SysLogConfigurationManager."),
                        Param("propertiesJson", "JSON object: service property name to value, e.g. {\"PlcPriority\":2}.")),
                    Op(
                        "hwIdentifierList",
                        "tia.hw.hw_identifier.list",
                        "hardware identifiers",
                        "List the hardware identifiers (HardwareObject.HwIdentifiers, HwIdentifier.Identifier = HW ID used by "
                        + "system constants) of a DeviceItem and its submodules, or of the whole station when deviceItemPath is "
                        + "omitted. Returns: items[].deviceItemPath, items[].identifier.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional; omit for the whole station. " + PDeviceItemPath)),
                    Op(
                        "gsdPrmDataGet",
                        "tia.hw.gsd_prm_data.get",
                        "read GSD parameter data",
                        "Read parameter record bytes of a GSD/GSDML DeviceItem via GsdDeviceItem.GetPrmData(dataSetNumber, "
                        + "byteOffset, length). Returns: gsd, dataHex.",
                        Req("device", "deviceItemPath", "dataSetNumber", "length"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("dataSetNumber", "Parameter data record number (integer as string)."),
                        Param("byteOffset", "Optional byte offset in the record (integer as string); default 0."),
                        Param("length", "Number of bytes to read (integer as string).")),
                    Op(
                        "gsdPrmDataSet",
                        "tia.hw.gsd_prm_data.set",
                        "write GSD parameter data",
                        "Write parameter record bytes of a GSD/GSDML DeviceItem via GsdDeviceItem.SetPrmData(dataSetNumber, "
                        + "byteOffset, bytes) and read them back. Returns: written, readBackHex.",
                        Req("device", "deviceItemPath", "dataSetNumber", "dataHex"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("dataSetNumber", "Parameter data record number (integer as string)."),
                        Param("byteOffset", "Optional byte offset in the record (integer as string); default 0."),
                        Param("dataHex", "Bytes as hex, e.g. 01 0A FF.")),
                    ReadOnlyOp(
                        "objectIdGet",
                        "tia.hw.object_id.get",
                        "cross-session identifier",
                        "Identifier of a station or DeviceItem that stays valid across TIA sessions (ObjectIdentifierProvider.GetIdentifier); "
                        + "omit deviceItemPath for the station. Returns: objectId, objectType.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath)),
                    ReadOnlyOp(
                        "objectIdFind",
                        "tia.hw.object_id.find",
                        "find object by identifier",
                        "Find the station or DeviceItem of an identifier from objectIdGet (ObjectIdentifierProvider.Find), also after "
                        + "renames or in a later session. Returns: objectType, name, path.",
                        Req("objectId"),
                        Param("path", PProject),
                        Param("objectId", "Identifier returned by objectIdGet.")),
                    ReadOnlyOp(
                        "appIdGet",
                        "tia.hw.app_id.get",
                        "read application ID",
                        "Read one application ID (CustomIdentityProvider.Get) of a station or DeviceItem; omit deviceItemPath for "
                        + "the station. Returns: value, found.",
                        Req("device", "key"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("key", "Application key, at most 128 characters.")),
                    Op(
                        "appIdSet",
                        "tia.hw.app_id.set",
                        "set application ID",
                        "Set an application ID (CustomIdentityProvider.Set): a key-value pair a tool stores on a station or "
                        + "DeviceItem to find it again, at most 64 per object; an existing key gets the new value. Returns: set.",
                        Req("device", "key", "value"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("key", "Application key, at most 128 characters."),
                        Param("value", "Application value, at most 128 characters.")),
                    DestructiveOp(
                        "appIdDelete",
                        "tia.hw.app_id.delete",
                        "remove application ID",
                        "Remove an application ID (CustomIdentityProvider.Remove); a missing key is NOT_FOUND. Returns: deleted.",
                        Req("device", "key"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath),
                        Param("key", "Application key, at most 128 characters.")),
                    Op(
                        "moduleDescriptionUpdate",
                        "tia.hw.module_description.update",
                        "update module description",
                        "Update the module description of a DeviceItem to the installed catalog version via "
                        + "ModuleDescriptionUpdater.UpdateModuleDescription when CanUpdate is true. Returns: canUpdate, updated.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", PDeviceItemPath)),
                    Op(
                        "compile",
                        "tia.hw.device_item.compile",
                        "compile one DeviceItem",
                        "Compile one DeviceItem via its ICompilable service; on a CPU this compiles hardware configuration and "
                        + "software (needed e.g. before featureExport gsdml). Use TiaProject(compile) for all devices. "
                        + "Returns: state, errorCount, warningCount, messages.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "DeviceItem to compile, usually the CPU. " + PDeviceItemPath)),
                    ReadOnlyOp(
                        "featureExport",
                        "tia.hw.feature.export",
                        "export hardware feature file",
                        "Export a hardware file to a new targetPath (existing files are not overwritten): exportKind gsdml = "
                        + "I-device GSDML of a PROFINET interface (GsdExportProvider.Export), opcUaNodeset = OPC UA server "
                        + "interface of a CPU (OpcUaExportProvider), psc = SIMATIC memory card configuration of the station "
                        + "(CardReaderPscProvider; TIA refuses it for S7-1200/1500 CPUs), resourceAssignment (ResourceAssignment.Export), telecontrolDataPoints "
                        + "(TelecontrolManagement.ExportDataPoints). Returns: api, targetPath, filesWritten.",
                        Req("device", "exportKind", "targetPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "DeviceItem owning the feature (interface for gsdml, CPU otherwise). " + PDeviceItemPath),
                        Param("exportKind", "gsdml, opcUaNodeset, psc, resourceAssignment or telecontrolDataPoints."),
                        Param("targetPath", "Absolute path of the new export file."),
                        Param("designation", "Optional I-device designation for gsdml."),
                        Param("description", "Optional I-device description for gsdml."),
                        Param("password", "Optional password protecting the psc export; forwarded to TIA as SecureString.")),
                    Op(
                        "webPagesGenerate",
                        "tia.hw.web_pages.generate",
                        "generate web page DBs",
                        "Generate the data blocks for user-defined web pages of a CPU via WebserverUserDefinedPages.GenerateBlocks; "
                        + "uses the CPU attributes WebserverHTMLDirectory, WebserverDefaultHTMLPage and WebserverApplicationName "
                        + "unless htmlDirectory is given. The web server must be active. Returns: blocks[].",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU DeviceItem. " + PDeviceItemPath),
                        Param("htmlDirectory", "Optional HTML source directory (not stored in the project)."),
                        Param("defaultHtmlPage", "Default HTML page: file name in htmlDirectory or full path; required with htmlDirectory."),
                        Param("applicationName", "Optional web application name."),
                        Param("overrideExisting", "Optional true replaces previously generated blocks (WebDBGenerateOptions.Override).")),
                    Op(
                        "webApplicationList",
                        "tia.hw.web_application.list",
                        "list web applications",
                        "List the web applications of a CPU and which one is its default page (DefaultWebPagesFeature); empty "
                        + "while the web server is off. Returns: items[].name, applicationType, isDefault.",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "webApplicationDefaultSet",
                        "tia.hw.web_application.default_set",
                        "set default web page",
                        "Make a web application the default page of the CPU (WebApplicationConfiguration.IsDefault). Returns: items[].",
                        Req("device", "name"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem. " + PDeviceItemPath),
                        Param("name", "Web application name from webApplicationList.")),
                    Op(
                        "certificateServiceList",
                        "tia.hw.certificate_service.list",
                        "list runtime certificates",
                        "List the services that get their certificate at runtime (CertificateManagementConfiguration."
                        + "CertificateSupportedServices). Usage Runtime and the expiry alarm are set with serviceSet on "
                        + "CertificateManagementConfiguration. Returns: usage, items[] (id, serviceGroupName, applicationUri, guid).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "certificateServiceCreate",
                        "tia.hw.certificate_service.create",
                        "add certificate service",
                        "Add an OPC UA client with a certificate provided at runtime; needs usage Runtime and attribute "
                        + "OpcUaClient true on the CPU item OPC UA (setDetails). TIA Portal adds the web server "
                        + "and the OPC UA server itself when they are activated. Openness cannot delete a service (TIA Portal V21 "
                        + "ignores it). Returns: service.",
                        Req("device", "id", "serviceGroupName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem. " + PDeviceItemPath),
                        Param("id", "Service id (integer as string)."),
                        Param("serviceGroupName", "Service group name, at most 64 characters."),
                        Param("serviceType", "Optional; default OpcUaClient.")),
                    Op(
                        "certificateServiceSet",
                        "tia.hw.certificate_service.set",
                        "change certificate service",
                        "Change group name or id of a service with a runtime certificate. Returns: service.",
                        Req("device", "id"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Optional CPU DeviceItem. " + PDeviceItemPath),
                        Param("id", "Service id from certificateServiceList."),
                        Param("newId", "Optional new id."),
                        Param("serviceGroupName", "Optional new group name, at most 64 characters.")),
                    Op(
                        "displayLogoSet",
                        "tia.hw.display_logo.set",
                        "set display logo",
                        "Upload a user-defined logo to the CPU front panel display via FrontPanelDisplay.SetUserDefinedLogo (sets "
                        + "UserDefinedLogoActivated) and/or switch AdaptLogoActivated. Returns: properties.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "CPU DeviceItem. " + PDeviceItemPath),
                        Param("logoPath", "Optional image file for the logo."),
                        Param("adaptLogo", "Optional true or false for AdaptLogoActivated.")),
                    Op(
                        "telecontrolDataPointList",
                        "tia.hw.telecontrol_data_point.list",
                        "telecontrol data points",
                        "List the data points of a telecontrol CP (CP 1243-1/-7/-8, CP 1242-7, CP 1542/1543 telecontrol) via "
                        + "GetService<TelecontrolManagement>().TelecontrolDataPoints. Returns: items[].index, items[].kind, items[].properties.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Telecontrol CP DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "telecontrolDataPointCreate",
                        "tia.hw.telecontrol_data_point.create",
                        "create telecontrol data point",
                        "Create a data point for a PLC tag via TelecontrolDataPointComposition.Create<T>(tag); dataPointKind Dnp3, "
                        + "Iec, St7 or Wdc must match the CP attribute ProtocolType. Refused unless the CP attribute "
                        + "TelecontrolCommunicationActive is true (Create<T> crashed TIA Portal V21 otherwise). Returns: dataPoint.",
                        Req("device", "deviceItemPath", "dataPointKind", "plcDevice", "plcDeviceItemPath", "tagTable", "tagName"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Telecontrol CP DeviceItem. " + PDeviceItemPath),
                        Param("dataPointKind", "Dnp3, Iec, St7 or Wdc."),
                        Param("plcDevice", "Station of the PLC owning the tag."),
                        Param("plcDeviceItemPath", "CPU DeviceItem of the tag's PLC."),
                        Param("tagTable", "PLC tag table of the tag."),
                        Param("tagName", "PLC tag the data point reads or writes."),
                        Param("propertiesJson", "Optional JSON object of data point properties, e.g. {\"Name\":\"DP_1\",\"DataPointIndex\":1}.")),
                    DestructiveOp(
                        "telecontrolDataPointDelete",
                        "tia.hw.telecontrol_data_point.delete",
                        "delete telecontrol data point",
                        "Delete the telecontrol data point at dataPointIndex via TelecontrolDataPoint.Delete().",
                        Req("device", "deviceItemPath", "dataPointIndex"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Telecontrol CP DeviceItem. " + PDeviceItemPath),
                        Param("dataPointIndex", "0-based index from telecontrolDataPointList (integer as string).")),
                    DestructiveOp(
                        "telecontrolDataPointImport",
                        "tia.hw.telecontrol_data_point.import",
                        "import telecontrol data points",
                        "Replace all data points of a telecontrol CP with those of a CSV file via TelecontrolManagement.ImportDataPoints; "
                        + "export them first with featureExport telecontrolDataPoints. Returns: dataPointCount.",
                        Req("device", "deviceItemPath", "sourcePath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Telecontrol CP DeviceItem. " + PDeviceItemPath),
                        Param("sourcePath", "Absolute path of the CSV file.")),
                    Op(
                        "pcInterfaceGet",
                        "tia.hw.pc_interface.get",
                        "PC interface assignment",
                        "Read the interface assignment of a PC station interface or IPC expansion via GetService<PcInterfaceAssignment>(): "
                        + "mode (PcStation or SoftwarePlc), hardware resource, software PLC, available IPC expansions. "
                        + "Returns: mode, hardwareResource, softwarePlc.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PC interface DeviceItem. " + PDeviceItemPath)),
                    Op(
                        "pcInterfaceAssign",
                        "tia.hw.pc_interface.assign",
                        "assign PC interface",
                        "Assign a PC station interface to the PC station or to a software controller via "
                        + "PcInterfaceAssignment.AssignInterface(mode[, softwarePlc]). Returns: mode, softwarePlc.",
                        Req("device", "deviceItemPath", "mode"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "PC interface DeviceItem. " + PDeviceItemPath),
                        Param("mode", "PcStation, SoftwarePlc or None."),
                        Param("softwarePlcPath", "Optional software controller DeviceItem path in the same station.")),
                    Op(
                        "processImageAssign",
                        "tia.hw.process_image.assign",
                        "assign process image to OB",
                        "Assign the process image partition of one I/O address to an organization block via "
                        + "AssignProcessImageToOrganizationBlock(OB) on the Address (or its ProcessImageProvider service), e.g. PIP 1 to a "
                        + "cyclic interrupt OB or to the Synchronous Cycle OB for isochronous mode (set IsochronousMode with "
                        + "addressAttributesSet). The address needs a partition (processImage sets the Address attribute ProcessImage first); "
                        + "select the row with ioType and addressIndex as in TiaDeviceItem(addressList); remove=true removes the OB "
                        + "assignment instead (plcDevice, plcDeviceItemPath and obName are then not needed). "
                        + "Returns: assigned, ioType, startAddress, processImage.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I/O module or submodule carrying the address. " + PDeviceItemPath),
                        Param("ioType", "Optional Input or Output; filters the address rows before addressIndex."),
                        Param("addressIndex", "Optional 0-based index into the filtered address list."),
                        Param("plcDevice", "Station of the CPU owning the OB; required unless remove is true."),
                        Param("plcDeviceItemPath", "CPU DeviceItem of that station; required unless remove is true."),
                        Param("obName", "Organization block name, e.g. Cyclic interrupt; required unless remove is true."),
                        Param("remove", "Optional true: remove the OB assignment of the partition (AssignProcessImageToOrganizationBlock(null))."),
                        Param("processImage", "Optional process image partition number to set on the address first (integer as string, e.g. 1).")),
                    Op(
                        "channelTagsGet",
                        "tia.hw.channel_tags.get",
                        "PLC tags of I/O channels",
                        "Read the PLC tags linked to the I/O channels of one module via GetService<PlcTagProvider>() on each Channel "
                        + "and GetLinkedTags(). Filter with channelNumber, channelType and ioType as listed by TiaDeviceItem(channelList). "
                        + "A module without channels whose only submodule with channels is e.g. DI_16/DI_16 is read through that "
                        + "submodule (deviceItemPath names it, requestedDeviceItemPath the module). "
                        + "Returns: count, deviceItemPath, items[].number, items[].tags[].name, items[].tags[].logicalAddress.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I/O module with channels. " + PDeviceItemPath),
                        Param("channelNumber", "Optional channel number (integer as string)."),
                        Param("channelType", "Optional Analog, Digital or Technology."),
                        Param("ioType", "Optional Input or Output.")),
                    Op(
                        "addressAttributesGet",
                        "tia.hw.address_attributes.get",
                        "read address attributes",
                        "Read the dynamic attributes of one I/O address of a module (Address GetAttributeInfos/GetAttribute): "
                        + "IsochronousMode, ProcessImage, InterruptObNumber (S7-300/400) and StartAddress. Select the row with ioType "
                        + "and addressIndex as in addressList when the module has several. Returns: deviceItemPath, addressIndex, ioType, "
                        + "startAddress, attributes[].name, attributes[].value, attributes[].writable.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Module or submodule that carries the address. " + PDeviceItemPath),
                        Param("ioType", "Optional Input or Output; filters the address rows before addressIndex."),
                        Param("addressIndex", "Optional 0-based index into the filtered address list."),
                        Param("attributeNames", "Optional list of attribute names (JSON array or comma separated); only these are read.")),
                    Op(
                        "addressAttributesSet",
                        "tia.hw.address_attributes.set",
                        "write address attributes",
                        "Write dynamic attributes of one I/O address, e.g. {\"IsochronousMode\":true} for isochronous mode of the "
                        + "module's I/O or {\"ProcessImage\":1} for the process image partition (SetAttribute, typed via "
                        + "GetAttributeInfos; the PLC must be offline). StartAddress is refused here: use addressSetStart. "
                        + "processImageAssign assigns a partition to an OB. Returns: deviceItemPath, addressIndex, attributeResults[].",
                        Req("device", "deviceItemPath", "attributesJson"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "Module or submodule that carries the address. " + PDeviceItemPath),
                        Param("ioType", "Optional Input or Output; filters the address rows before addressIndex."),
                        Param("addressIndex", "Optional 0-based index into the filtered address list."),
                        Param("attributesJson", "JSON object string: attribute name to value, e.g. {\"IsochronousMode\":true}.")),
                    Op(
                        "channelGet",
                        "tia.hw.channel.get",
                        "read channel parameters",
                        "Read the dynamic attributes of the I/O channels of one module (Channel GetAttributeInfos/GetAttribute): the "
                        + "channel parameters such as measurement type and range of an analog channel or the operating mode of a "
                        + "technology channel, with writable. Filter with channelNumber, channelType and ioType as listed by "
                        + "TiaDeviceItem(channelList); attributeNames limits the read. A module whose only submodule carries the channels "
                        + "is read through that submodule. Returns: count, deviceItemPath, items[].number, items[].attributes[].name, "
                        + "items[].attributes[].value, items[].attributes[].writable.",
                        Req("device", "deviceItemPath"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I/O module with channels. " + PDeviceItemPath),
                        Param("channelNumber", "Optional channel number (integer as string)."),
                        Param("channelType", "Optional Analog, Digital or Technology."),
                        Param("ioType", "Optional Input or Output."),
                        Param("attributeNames", "Optional list of attribute names (JSON array or comma separated); only these are read.")),
                    Op(
                        "channelSet",
                        "tia.hw.channel.set",
                        "write channel parameters",
                        "Write dynamic attributes of one I/O channel (SetAttribute per key, values coerced to the type from "
                        + "GetAttributeInfos; non-writable keys are skipped with an error row). Read names and current values with "
                        + "channelGet first; enum values are passed by name, the OB of a hardware interrupt (e.g. "
                        + "HardwareInterruptRisingEdgeInterrupt) by its block name or PLC station/block name. channelNumber must select exactly one channel; add "
                        + "channelType and ioType when inputs and outputs share numbers. Returns: deviceItemPath, number, "
                        + "attributeResults[].name, attributeResults[].ok, attributeResults[].error.",
                        Req("device", "deviceItemPath", "channelNumber", "attributesJson"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("deviceItemPath", "I/O module with channels. " + PDeviceItemPath),
                        Param("channelNumber", "Channel number (integer as string)."),
                        Param("channelType", "Optional Analog, Digital or Technology."),
                        Param("ioType", "Optional Input or Output."),
                        Param("attributesJson", "JSON object string: attribute name (as listed by channelGet) to value."))
                });
        }
    }
}
