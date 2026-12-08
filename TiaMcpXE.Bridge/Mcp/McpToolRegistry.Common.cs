// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Shared parameter description constants used across the registry partials.
    /// Cross-references between tools use the notation <c>ToolName(operation)</c>,
    /// e.g. <c>TiaProject(list)</c> or <c>TiaPlcSoftware(list, block)</c>.
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PPath =
            "Open .ap* project: full path, project name, or list index (see TiaProject(list)).";

        private const string PProject = PPath + " Optional with exactly one open project.";

        private const string PCatalogRefresh =
            "Optional true: search the TIA catalog again instead of the cache (after installing an HSP or GSD).";

        private const string PDevice =
            "Station/device name; full path in device groups allowed (e.g. myGroup/MyDevice), same key as TiaDevice(list).";

        private const string PPlcDevice = PDevice
            + " Optional with exactly one PLC; also accepts the PLC software or CPU name; when a name fits the station of one PLC "
            + "and the PLC of another, prefix station: or plc:.";

        private const string PNames =
            "Optional list of object names (JSON array or comma separated) for one call over several objects.";

        private const string PRecursive = "Optional; default true includes subfolders below groupPath.";

        private const string PCulture = "Optional project language (e.g. de-DE) to limit returned texts; default all languages.";

        private const string PPlcExportTargetPath =
            "Optional target: a directory (created when missing) or a single .xml file; default "
            + "%TEMP%\\TiaMcpXE\\exports\\tia<TIA process id>\\<project>\\<device>\\<kind>.";

        private const string PDeviceItemPath =
            "Slash-separated DeviceItem path from station root (e.g. CPU_1/PROFINET interface_1). "
            + "A leading station-name prefix is accepted and normalized. "
            + "Find via TiaNetwork(interfacesDiscover) or the TiaDevice(getDetails) tree.";

        private const string PNodeIndex =
            "Index in NetworkInterface.Nodes (integer as string); default 0 = first node.";

        private const string PSubnet =
            "Project subnet: name (e.g. PN/IE_1) or index from TiaNetworkSubnet(list). Not the IPv4 SubnetMask of a node.";

        private const string PIoSystem =
            "IO system on the controller interface: name or index. Optional if exactly one exists there.";

        private const string PLibrary =
            "Open global library key: logical name, .al* file path, or list index (see TiaLibrary(list)). Required for content operations.";

        private const string PGroupPath =
            "Optional group path below the root group, slash-separated (e.g. MyFolder/Sub). Default: root group.";

        private const string PNameFilter =
            "Optional case-insensitive substring filter on the object name; * alone (or empty) selects all.";

        private const string PExportTargetPath =
            "Target file (.xml) or existing directory (file name derived from the object name). Directories are created as needed.";

        private const string PSummaryOnly =
            "Optional true for a bulk call: items[] keeps only skipped or failed entries, itemsOmitted counts the others.";

        private const string PExportMode =
            "Optional Siemens.Engineering.ExportOptions value: WithDefaults (default), WithReadOnly, None, or both flags as "
            + "\"WithDefaults, WithReadOnly\"; an unknown value is rejected.";

        private const string PImportSourcePath =
            "Path to the SimaticML XML file to import. Prefer XML from TiaPlcSoftware(export) in the same TIA version; "
            + "see tia-mcp://docs/plc-software for tag addresses and SCL rules.";

        private const string PImportMode =
            "Optional Siemens.Engineering.ImportOptions value: Override (default, replaces existing objects) or None "
            + "(fails if an object with the same name exists); an unknown value is rejected, never replaced by Override.";

        private const string PExportDir =
            "Existing directory for HMI tag bulk export (YML); created if missing when possible.";

        private const string PImportDir =
            "Directory containing YML file(s) for HMI tag bulk import.";

        private const string PHmiScreenGroupPath =
            "Optional screen group path, slash-separated for nested groups (e.g. 16 Recipes/Sub), as in "
            + "groupList; default: root level and all screen groups.";

        private const string PTagTable =
            "Optional HMI tag table name; default tag table when omitted for tag create/list/delete/get/set.";

        private const string PScreenName =
            "Screen name on the Unified HMI device (from TiaHmiUnified(list, screen)).";

        private const string PBulkItemName = "Screen item name; * and ? select several items (one result each).";

        private const string PBulkItemType = "Optional filter when several items are selected: item class, e.g. HmiFaceplateContainer.";

        private const string PBulkContainedType =
            "Optional filter when several items are selected: faceplate or custom control type with or without version, "
            + "e.g. FP_Checkbox or V0.1.0\\FP_Checkbox.";

        /// <summary>Operation description text of the WinCC Unified item operations that take several items.</summary>
        private const string BulkItemsText =
            "Several items: a wildcard in name (instCheckbox_*), names, or the filters itemType/containedType; one result per "
            + "item, a failed item does not stop the others.";

        private const string BulkItemsReturns = "count, succeeded, failed, partial, results[] (name, status, result or error).";

        private const string PImportJustification =
            "Required: newObject | noDirectOperation (with missingOperation) | userRequestedXml | crossProjectTransfer.";

        private const string PMissingOperation = "With justification noDirectOperation: the change no direct operation makes.";

        private const string PConfirmReplace = "Optional true replaces existing content; without it the call only returns a plan.";

        private const string PSaveFirst = "Optional true saves unsaved changes first; without it they fail with PROJECT_UNSAVED.";

        /// <summary>Operation description text of the WinCC Unified importXml operations.</summary>
        private const string ImportJustificationText =
            "newObject, noDirectOperation (with missingOperation), userRequestedXml or crossProjectTransfer; else "
            + "XML_JUSTIFICATION_REQUIRED.";

        private const string ImportSaveText = "Unsaved changes fail with PROJECT_UNSAVED unless saveFirst true saves first.";

        private const string PItemType =
            "Openness screen item type short name or full type name under Siemens.Engineering.HmiUnified.UI.*. Common: "
            + HmiScreenItemTypeNames.CommonTypesDescription + " (an input field is HmiIOField or HmiTextBox; an unknown "
            + "name lists every valid one with didYouMean).";

        private const string PAttribute =
            "Tag property or attribute name to set (e.g. PlcTag, AccessMode); one attribute per call.";

        private const string PAlarmAttribute =
            "Alarm property to set (several in one call: attributes): e.g. RaisedStateTag, AlarmClass, Priority, Condition, ConditionValue, "
            + "EventText, EventText1-9, InfoText (placeholder {param1} or {param1:5.1} shows parameter 1), or the alarm parameters AlarmParameterTags (JSON array or comma list of up "
            + "to 10 HMI tag names; positions are kept), AlarmParameterTags[0..9] or AlarmParameterTag1..10 (one entry).";

        private const string PValue =
            "String value coerced to the target property/attribute type.";

        private const string PLanguage =
            "Optional project language culture (e.g. de-DE, en-US) for MultilingualText attributes; default EditingLanguage.";

        private const string PBinding =
            "Optional binding mode; usually left out (derived): processValue shows the tag value in ProcessValue (no propertyName), dynamization changes propertyName with the tag value, pressedState sets the tag while a button or toggle switch is pressed (binding pressedState or propertyName PressedStateTags).";

        private const string PThreshold =
            "Optional limit for a two-band mapping, e.g. 100: valueAbove applies when the tag value is greater than threshold, valueBelow when it is less or equal. Covers the whole data type range of the tag.";

        private const string PValueAbove =
            "Value of propertyName when the tag is greater than threshold, e.g. red or 0xFFFF0000 for a color, true for Visible.";

        private const string PValueBelow =
            "Optional value of propertyName when the tag is less or equal threshold; default the current static value of the property.";

        private const string PEventType =
            "Screen item event type enum name (e.g. Tapped, Activated, Down) as supported by the item EventHandlers composition; custom widget and custom web control containers take the event names their control defines (an unknown name lists them). Aliases: Click->Tapped, Press->Down, Release->Up.";

        private const string PScript =
            "Optional JavaScript body for the created event handler (WinCC Unified runtime script). System functions need "
            + "their object: HMIRuntime.UI.SysFct.ChangeScreen(\"Screen_2\", \"~\"), HMIRuntime.UI.SysFct.OpenScreenInPopup("
            + "\"Popup_1\", \"Screen_2\", true, \"Caption\", 100, 100, false, \"./Screen\"), HMIRuntime.UI.SysFct.ClosePopup("
            + "\"./Popup_1\"), HMIRuntime.Tags.SysFct.InvertBitInTag(\"Status\", 0); tags: Tags(\"Level\").Read(), "
            + "Tags(\"Setpoint\").Write(50).";

        private const string PHmiPropertyName =
            "Item property that follows the tag, e.g. BackColor, ForeColor, Visible; omit to show the tag value in ProcessValue (IO field, bar, gauge). "
            + "On a faceplate or custom control an interface property name (or Interface/<name>) binds that interface property. Unknown names fail with similar valid names.";

        private const string PEvaluationType =
            "Optional; derived from the mapping arguments: direct (none), range (threshold or rangeEntries), singleBit (colorFalse/colorTrue).";

        private const string PColorFalse =
            "Color when the bit is 0 (singleBit, e.g. a Bool tag): 0xAARRGGBB, #RRGGBB or a CSS name such as gray.";

        private const string PColorTrue =
            "Color when the bit is 1 (singleBit, e.g. a Bool tag): 0xAARRGGBB, #RRGGBB or a CSS name such as green.";

        private const string PBitPosition =
            "Optional bit index for colorFalse/colorTrue (default 0); checked against the tag data type.";

        private const string PRangeEntries =
            "JSON array of bands: [{\"from\":n,\"to\":n,\"value\":\"...\"}]; value type follows propertyName (color, bool, number, string). Touching boundaries (e.g. [0,25] and [25,75]) are normalized to non-overlapping bands like Openness v21 ([0,25] and [26,75]); bands beyond the tag data type are clipped. See tia-mcp://docs/hmi-unified.";

        private const string PXmlExportDir =
            "Existing directory for HMI XML export; created if missing when possible.";

        private const string PXmlImportDir =
            "Directory containing the HMI XML file to import.";

        private const string PXmlFileName =
            "Optional XML file name; default is {name}.xml when omitted.";

        private const string PIncludeAlarms =
            "When true, include discrete alarms whose RaisedStateTag belongs to the tag table (exportXml/importXml only). Default false.";

        private const string PRuntimeScope =
            "Runtime settings section: root (default), opcUa, maxLogin, processDiagnostics, reporting, upss, unifiedTag, telemetry. "
            + "See " + McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri + ".";

        private const string PLanguageIndex =
            "Zero-based LanguageAndFonts index from TiaHmiUnified(list, languageAndFont).";

        private const string PLanguageCulture =
            "Project language display name or culture (e.g. en-US, English (United States)); alternative to index on get/set.";

        private const string PRuntimeAttribute =
            "Runtime setting or LanguageAndFonts property name (e.g. EnableForLogging, StartScreen, ActAsOPCServer); one per call.";

        /// <summary>
        /// Generated from <see cref="HmiConnectionPropertyCatalog"/> so the published description cannot drift
        /// from the runtime write guard.
        /// </summary>
        private static readonly string PConnectionAttribute =
            "HmiConnection property to set; one property per call. Writable: "
            + HmiConnectionPropertyCatalog.DescribeWritableProperties() + ". Read-only ("
            + HmiConnectionPropertyCatalog.DescribeReadOnlyProperties()
            + ") follow the network topology and are rejected. See "
            + McpServerInstructions.HmiUnifiedConnectionsResourceUri + ".";

        private const string PConnectionName =
            "Connection name on the Unified HMI device (from TiaHmiUnified(list, connection)).";

        private const string PHmiDeviceIntegrate =
            "HMI station name (same key as TiaDevice(list)): WinCC Unified (HmiSoftware) or a classic Comfort/Advanced panel (HmiTarget).";

        private const string PPlcDeviceIntegrate =
            "Partner PLC station in the same project (from TiaDevice(list)); required for integrated connections.";

        private const string PConnectionNameIntegrate =
            "Optional connection name (LocalConnectionName on the HW table and Name on HmiSoftware.Connections); default "
            + "the first free HMI_Connection_n (reported in defaulted). An existing connection of the same name is replaced.";

        private const string PConnectSubnetIntegrate =
            "Optional false leaves subnet membership unchanged. Default true: when the HMI and PLC interface share no subnet, "
            + "the side that is off a subnet joins the other one's, or both join a new PN/IE_n; an HMI address that collides "
            + "on that subnet moves to the next free one (result subnet).";

        private const string PHmiInterfacePathIntegrate =
            "Optional HMI interface path from TiaNetwork(interfacesDiscover). Default: the only interface, the only "
            + "subnet-connected one, or the first Ethernet interface (X1) when none is on a subnet; required when several "
            + "are on subnets. Prefer items[].recommendedForIntegrate.";

        private const string PPlcCpuPathIntegrate =
            "Optional partner path: CPU DeviceItem (e.g. CPU_1514); the station name (e.g. PLC_1) stands for the "
            + "station's CPU DeviceItem. Auto-detected when unambiguous.";

        private const string PPlcInterfacePathIntegrate =
            "Optional PLC interface path from TiaNetwork(interfacesDiscover). Default: the only interface, the only "
            + "subnet-connected one, or the first Ethernet interface (X1) when none is on a subnet; required when several "
            + "are on subnets. Prefer items[].recommendedForIntegrate.";

        private const string PCommunicationManagementOwnedByIntegrate =
            "Optional CommunicationManagement ownedByPath from TiaNetwork(hmiConnectionManagementDiscover); use "
            + "recommendedOwnedByPath on Comfort panels when auto-selection picks the PROFINET interface.";

        private static readonly string PConnectionSourcePath =
            "Path to the connection XML file to import; prefer XML from TiaHmiUnified(export, connection) in the same "
            + "TIA version. See " + McpServerInstructions.HmiUnifiedConnectionsResourceUri + ".";
    }
}
