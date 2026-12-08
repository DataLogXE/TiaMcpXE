// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaHmiUnified (WinCC Unified screens, tags, tag tables, alarms; objectKind x operation).</summary>
    public static partial class McpToolRegistry
    {
        private sealed class HmiUnifiedKind
        {
            public string Kind;
            public string BridgeSegment;
            public string Label;
        }

        private static McpToolDefinition BuildTiaHmiUnifiedTool()
        {
            var kinds = new[]
            {
                new HmiUnifiedKind { Kind = "screen", BridgeSegment = "screen", Label = "HMI screen" },
                new HmiUnifiedKind { Kind = "tag", BridgeSegment = "tag", Label = "HMI tag" },
                new HmiUnifiedKind { Kind = "tagTable", BridgeSegment = "tag_table", Label = "HMI tag table" },
                new HmiUnifiedKind { Kind = "connection", BridgeSegment = "connection", Label = "HMI connection" },
                new HmiUnifiedKind { Kind = "alarmClass", BridgeSegment = "alarm_class", Label = "HMI alarm class" },
                new HmiUnifiedKind { Kind = "discreteAlarm", BridgeSegment = "discrete_alarm", Label = "HMI discrete alarm" },
                new HmiUnifiedKind { Kind = "analogAlarm", BridgeSegment = "analog_alarm", Label = "HMI analog alarm" },
                new HmiUnifiedKind { Kind = "runtimeSetting", BridgeSegment = "runtime_setting", Label = "HMI runtime setting" },
                new HmiUnifiedKind { Kind = "languageAndFont", BridgeSegment = "language_and_font", Label = "HMI runtime language and font" }
            };

            var operations = new List<McpToolOperation>();
            foreach (var kind in kinds)
            {
                operations.AddRange(BuildHmiUnifiedKindOperations(kind));
                operations.AddRange(BuildHmiUnifiedPartOperations(kind));
                operations.AddRange(BuildHmiUnifiedCheckOperations(kind));
            }

            foreach (var kind in HmiUnifiedObjectKinds)
            {
                operations.AddRange(BuildHmiUnifiedObjectKindOperations(kind));
                operations.AddRange(BuildHmiUnifiedCheckOperations(kind));
            }

            return new McpToolDefinition(
                "TiaHmiUnified",
                "WinCC Unified HMI software on a device (HmiSoftware): screens and screen items, HMI tags, tag tables "
                + "and tag table groups, system tags, PLC connections, alarm classes, alarm audit classes, discrete, analog "
                + "and OPC UA alarms, data logs, alarm logs, audit trails and logging tags, text and graphic lists, global "
                + "script modules, runtime settings, runtime language/font entries, the plant model (plant views, plant view "
                + "nodes / CPM object instances, plant object tags), and compiling the HMI software. Requires a Unified "
                + "station (softwareKind HmiSoftware); classic HmiTarget panels use TiaHmiClassic. Recipes, cycles, scheduled tasks and alarm "
                + "groups are not exposed by Openness for WinCC Unified; the guide section Limits lists every gap and what is not live-tested. "
                + "A valid WinCC Unified license is required for create/delete. Guide: "
                + McpServerInstructions.HmiUnifiedResourceUri + ". Runtime settings detail: "
                + McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri + ". Connections detail: "
                + McpServerInstructions.HmiUnifiedConnectionsResourceUri + ".",
                requiresAttachedSession: true,
                operations: operations.ToArray());
        }

        private static IEnumerable<McpToolOperation> BuildHmiUnifiedKindOperations(HmiUnifiedKind kind)
        {
            var prefix = "tia.project.hmi_unified." + kind.BridgeSegment + ".";
            var pathDev = new[] { Param("path", PProject), Param("device", PDevice) };

            if (kind.Kind == "screen")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "enumerate screens",
                    "List " + kind.Label + "s on a WinCC Unified device: HmiSoftware.Screens and the screens of every "
                    + "nested screen group (HmiScreenGroup.Screens / .Groups). Returns count, items[].name, items[].groupPath.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("groupPath", PHmiScreenGroupPath),
                        Param("nameFilter", PNameFilter)
                    }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create screen",
                    "Create an HMI screen via HmiScreenComposition.Create(name), at root level or in the screen group "
                    + "groupPath. Returns: created, name, groupPath.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New screen name."),
                        Param("groupPath", "Optional screen group path, slash-separated as in groupList; default root level.")
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete screen",
                    "Delete one screen via HmiScreenBase.Delete().",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "Screen name to delete.") }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read screens as JSON",
                    "Read one screen (name, found in any screen group) or many in one call (names, or all below groupPath "
                    + "matching nameFilter) as JSON: detail summary (groupPath, itemCount), items (default; + screen "
                    + "attributes, and per screen and item its type, dynamizations with tag or ScriptCode, and event and "
                    + "property event scripts; faceplate containers add interface[] with propertyName, value (bound tag "
                    + "name or constant) and dynamizations, several Openness calls per property), or full (+ all "
                    + "attributes of every item and interface property events). Attributes are read with one "
                    + "GetAttributes call per object; texts per culture as plain text, empty values omitted. Prefer one bulk "
                    + "get over item-by-item reads; long runs return jobId (TiaJob). Returns single: name, groupPath, items[]; "
                    + "bulk: count, objects[], skipped.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Single screen name; omit to read several screens."),
                        Param("names", PNames),
                        Param("groupPath", PHmiScreenGroupPath),
                        Param("nameFilter", PNameFilter),
                        Param("recursive", "Optional; default true includes nested screen groups below groupPath."),
                        Param("detail", "Optional: summary, items (default), or full.")
                    }).ToArray());

                yield return KindOp(
                    "itemList",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.list",
                    "list screen items",
                    "List screen items on one screen (HmiScreen.ScreenItems). Returns count, items[].name, items[].type.",
                    Req("device", "screenName"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("nameFilter", PNameFilter)
                    }).ToArray());

                yield return KindOp(
                    "itemCreate",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.create",
                    "create screen item",
                    "Create a screen item via ScreenItems.Create<T>(name). Pass itemType (e.g. HmiLine) and optionally attributes "
                    + "to set layout and properties in the same call, as in itemSet (e.g. {\"Left\":20,\"Top\":10,\"Width\":200,"
                    + "\"OutputFormat\":\"{F1}\"}). Faceplate instances (HmiFaceplateContainer) and custom controls "
                    + "(HmiCustomWidgetContainer, HmiCustomWebControlContainer) take containedType, the type they show. "
                    + "Returns: created, name, itemType; with attributes: applied, failed[] (attribute, error), partial.",
                    Req("device", "screenName", "name", "itemType"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", "New screen item name."),
                        Param("itemType", PItemType),
                        Param("containedType", "Optional type of a faceplate or custom control as ContainedType of an existing item shows "
                            + "it; a faceplate as V<version>\\<type name>, e.g. \"V0.0.1\\FP_Motor\" (\"FP_Motor V0.0.1\" is mapped to it); "
                            + "uses Create<T>(name, containedTypeValue)."),
                        Param("attributes", "Optional JSON object of property name to value written after the create; failures are reported per property, the item stays."),
                        Param("language", PLanguage)
                    }).ToArray());

                yield return KindOp(
                    "itemDelete",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.delete",
                    "delete screen item",
                    "Delete one screen item via HmiScreenItemBase.Delete(), or several: " + BulkItemsText
                    + " With several items dryRun defaults to true and only lists them. Returns: deleted, name; with several "
                    + "items: " + BulkItemsReturns,
                    Req("device", "screenName"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", "Screen item name to delete; * and ? select several items."),
                        Param("names", PNames),
                        Param("itemType", PBulkItemType),
                        Param("containedType", PBulkContainedType),
                        Param("dryRun", "Optional for several items; default true only lists them. Set false to delete.")
                    }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "itemGet",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.get",
                    "read screen item properties",
                    "Read layout and display properties (Left, Top, Width, Height, Text, X1, Y1, X2, Y2, ProcessValue, …). "
                    + "detail full returns every attribute and nested part with its exact Openness name (e.g. IOFieldType, "
                    + "StraightScale) for itemSet; unsetProperties names settable properties that have no value yet (e.g. OutputFormat). "
                    + "Property values are the static values; dynamizations lists what overrides them at runtime. "
                    + "A faceplate or custom control lists interface[] (propertyName, value, dynamizations): the static value "
                    + "or the tag name of a tag parameter, as itemSet with Interface/<name> writes it. "
                    + "Returns: the properties, itemType, dynamizations[] (propertyName, dynamizationType, tag, conditionType, "
                    + "entries[]), dynamizationSummary (one sentence per dynamization), events, interface[].",
                    Req("device", "screenName", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", "Screen item name."),
                        Param("detail", "Optional: summary (default, common layout fields) or full (all attributes and nested parts).")
                    }).ToArray());

                yield return KindOp(
                    "itemSet",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.set",
                    "set screen item property",
                    "Set one screen item property (attribute + value), or several with attributes (JSON object, written in "
                    + "order, e.g. {\"Left\":20,\"Top\":10}; failures per property). Text/ToolTipText take optional language. "
                    + "Nested parts take a dotted name (StraightScale.EndValue); an unknown name fails with similar valid names. "
                    + "Interface/<name> sets a faceplate interface property: a static value or, for a tag parameter, the tag "
                    + "name (Interface/Enable = True); itemGet lists interface[]. " + BulkItemsText + " "
                    + "Returns: updated, attribute; with attributes: applied, failed[], partial; with several items: " + BulkItemsReturns,
                    Req("device", "screenName"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", PBulkItemName),
                        Param("names", PNames),
                        Param("itemType", PBulkItemType),
                        Param("containedType", PBulkContainedType),
                        Param("attribute", "Property or attribute name; required unless attributes is set."),
                        Param("value", "String value coerced to the property type; used with attribute."),
                        Param("attributes", "Optional JSON object of property name to value, instead of attribute + value; failures are reported per property."),
                        Param("language", PLanguage)
                    }).ToArray());

                yield return KindOp(
                    "itemBindTag",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.bind_tag",
                    "bind HMI tag to screen item",
                    "Link an HMI tag to a screen item property (TagDynamization). Value display (IO field, bar, gauge): tagName "
                    + "only. Other property: propertyName + one mapping: threshold + valueAbove (+ valueBelow), rangeEntries, "
                    + "colorFalse + colorTrue (singleBit), or none (direct); contradicting "
                    + "arguments fail with details.suggestedCall. Colors: 0xAARRGGBB, #RRGGBB or CSS name. Re-binding replaces the "
                    + "dynamization. Interface/<name> of type tag takes the tag name. tagName may be a member path of a structured "
                    + "tag (Recipe.push[0].count, HMI indices from 0); {n} and {name} in tagName take each item's trailing number "
                    + "and name. Several items: wildcard in name, names, itemType/containedType (one result each). Returns: summary, verified, binding, propertyName, "
                    + "evaluationType, dynamization; with several items: " + BulkItemsReturns,
                    Req("device", "screenName", "tagName"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", PBulkItemName),
                        Param("names", PNames),
                        Param("itemType", PBulkItemType),
                        Param("containedType", PBulkContainedType),
                        Param("tagName", "HMI tag name (from TiaHmiUnified(list, tag)), or a member path such as Recipe.line[1].count."),
                        Param("tagTable", PTagTable),
                        Param("propertyName", PHmiPropertyName),
                        Param("threshold", PThreshold),
                        Param("valueAbove", PValueAbove),
                        Param("valueBelow", PValueBelow),
                        Param("rangeEntries", PRangeEntries),
                        Param("colorFalse", PColorFalse),
                        Param("colorTrue", PColorTrue),
                        Param("bitPosition", PBitPosition),
                        Param("binding", PBinding),
                        Param("evaluationType", PEvaluationType)
                    }).ToArray());

                yield return KindOp(
                    "itemUnbind",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.unbind",
                    "remove property dynamization",
                    "Remove the dynamization (tag or script) of one property of a screen item, or of the screen when name is "
                    + "omitted, so the property shows its static value again. On a faceplate interface property (Interface/<name>) "
                    + "it removes the binding: its dynamizations and a tag name or text in Value. " + BulkItemsText
                    + " Returns: removed, summary, propertyName, removedDynamization (interface: previousValue, "
                    + "removedDynamizations); with several items: " + BulkItemsReturns,
                    Req("device", "screenName", "propertyName"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", "Screen item name; omit for a property of the screen; * and ? select several items."),
                        Param("names", PNames),
                        Param("itemType", PBulkItemType),
                        Param("containedType", PBulkContainedType),
                        Param("propertyName", "Dynamized property, e.g. BackColor (itemGet lists dynamizations), or a faceplate interface property as Interface/<name>.")
                    }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "faceplateInterfaceCopy",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.faceplate_interface_copy",
                    "copy faceplate interface wiring",
                    "Copy the interface wiring of one faceplate instance to other instances of the same faceplate type on a "
                    + "screen: per interface property the target's dynamizations are replaced by the source's tag or script "
                    + "dynamizations (with value mapping), or the static Value is copied when the source has none. Targets with "
                    + "another ContainedType are skipped and reported. dryRun (default true) only returns the plan. Returns: "
                    + "summary, targets[] (name, properties[] with tags), skipped[].",
                    Req("device", "screenName", "source", "targets"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("source", "Faceplate instance (screen item name) to copy from."),
                        Param("targets", "Target instance names, comma-separated or JSON array; * and ? are wildcards (e.g. instCommInfo_*); the source is left out."),
                        Param("properties", "Optional interface property names to copy, comma-separated; default all."),
                        Param("tagReplace", "Optional JSON {\"from\":\"_1\",\"to\":\"_{n}\"} applied to every copied tag name; {n} is the trailing number of the target name."),
                        Param("dryRun", "Optional; default true only returns the plan. Set false to apply.")
                    }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "itemEventCreate",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.event_create",
                    "create screen or item event",
                    "Create an event handler on a screen item, or on the screen itself when name is omitted (Loaded, "
                    + "Unloaded, Tapped, ContextTapped), via EventHandlers.Create, and optionally assign a JavaScript script. "
                    + "With propertyName a property event handler is created instead (PropertyEventHandlers.Create; eventType "
                    + "Change or QualityCodeChange). Openness V21 has no function lists: systemFunction (e.g. ChangeScreen) with "
                    + "systemFunctionArgs writes the call HMIRuntime.UI.SysFct.<name>(...) as script. System functions called "
                    + "without HMIRuntime.UI.SysFct. or HMIRuntime.Tags.SysFct. pass the compiler but fail in runtime and are "
                    + "reported in scriptWarnings. Cheat sheet: " + McpServerInstructions.HmiUnifiedResourceUri + ". Returns: "
                    + "created, eventType, scriptSet, scriptWarnings.",
                    Req("device", "screenName", "eventType"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", "Screen item name; omit for an event of the screen itself."),
                        Param("eventType", PEventType),
                        Param("propertyName", "Optional property for a property event handler (e.g. ProcessValue); eventType Change or QualityCodeChange."),
                        Param("script", PScript),
                        Param("systemFunction", "Optional instead of script: one WinCC Unified system function, e.g. ChangeScreen, "
                            + "OpenScreenInPopup, ClosePopup, SetTagValue, InvertBitInTag; the call is written as script."),
                        Param("systemFunctionArgs", "Arguments of systemFunction as JSON array in the documented order, e.g. "
                            + "[\"Screen_2\",\"~\"] for ChangeScreen or [\"Status\",0] for InvertBitInTag.")
                    }).ToArray());

                yield return KindOp(
                    "itemBindScript",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.item.bind_script",
                    "dynamize property by script",
                    "Replace the dynamization of one property of a screen item (or of the screen when name is omitted) with "
                    + "a script dynamization (Dynamizations.Create<ScriptDynamization>), set ScriptCode and optionally the "
                    + "global definition area, and run ScriptDynamization.SyntaxCheck(). The script runs when a tag it reads "
                    + "changes (Trigger AutomaticTags) unless triggerType, triggerTags or customDuration set another "
                    + "trigger; unknown trigger tags are rejected with didYouMean before anything changes. For a tag-driven "
                    + "value without script use TiaHmiUnified(itemBindTag, screen). Returns: summary, verified, propertyName, "
                    + "replacedExisting, syntaxCheck {ok, errors[], warnings[]}, dynamization {scriptCode, triggerType, triggerTags}.",
                    Req("device", "screenName", "propertyName", "script"),
                    pathDev.Concat(new[]
                    {
                        Param("screenName", PScreenName),
                        Param("name", "Screen item name; omit to dynamize a property of the screen."),
                        Param("propertyName", "Property to dynamize, e.g. BackColor or Visible."),
                        Param("script", "JavaScript body that returns the property value."),
                        Param("globalDefinition", "Optional JavaScript for the global definition area of the script."),
                        Param("triggerType", "Optional trigger: AutomaticTags (default), Tags (needs triggerTags), T100ms, T250ms, "
                            + "T500ms, T1s, T2s, T5s, T10s, CustomCycle (needs customDuration) or Disabled."),
                        Param("triggerTags", "Optional HMI tags whose change runs the script, as JSON array or comma-separated, "
                            + "e.g. [\"TagA\",\"TagB\"]; implies triggerType Tags."),
                        Param("customDuration", "Optional cycle for triggerType CustomCycle as ISO 8601 duration, e.g. PT3S; "
                            + "implies triggerType CustomCycle.")
                    }).ToArray());

                yield return KindOp(
                    "resize",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.resize",
                    "resize screen to device",
                    "Adapt a screen to the device display via HmiScreen.ResizeScreen(). Returns: resized, name, before, after (width, height).",
                    Req("device", "screenName"),
                    pathDev.Concat(new[] { Param("screenName", PScreenName) }).ToArray());

                yield return KindOp(
                    "scriptSearch",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.script.search",
                    "search screen scripts",
                    "Search the JavaScript of many screens in one call (regular expression per line): event handlers, property "
                    + "event handlers and script dynamizations of each screen and its items, fields ScriptCode and "
                    + "GlobalDefinitionAreaScriptCode. Use the hits as input for TiaHmiUnified(scriptEdit, screen). Long runs "
                    + "return jobId (TiaJob). Returns: scannedScreens, hitCount, truncated, results[].hits[] (item, handler, "
                    + "field, line, text, match).",
                    Req("device", "pattern"),
                    pathDev.Concat(new[]
                    {
                        Param("pattern", "Regular expression searched in every script line (.NET syntax), e.g. OpenScreenInPopup."),
                        Param("ignoreCase", "Optional; default true."),
                        Param("names", PNames),
                        Param("groupPath", PHmiScreenGroupPath),
                        Param("nameFilter", PNameFilter),
                        Param("recursive", "Optional; default true includes nested screen groups below groupPath."),
                        Param("maxHits", "Optional hit limit; default 500 (truncated true when reached).")
                    }).ToArray());

                yield return KindOp(
                    "scriptEdit",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.script.edit",
                    "apply reviewed script edits",
                    "Replace explicit snippets in existing screen scripts (event handler, property event handler or script "
                    + "dynamization) via SetAttribute on ScriptCode or GlobalDefinitionAreaScriptCode; the handler and its "
                    + "trigger stay unchanged. Each before must occur exactly once in the current script, otherwise the edit "
                    + "is reported as mismatch or ambiguous and not applied; edits on one script apply in order. Dry run by "
                    + "default. A system function in after without HMIRuntime.UI.SysFct. / HMIRuntime.Tags.SysFct. is "
                    + "reported in edits[].scriptWarnings (cheat sheet: " + McpServerInstructions.HmiUnifiedResourceUri
                    + "). Returns: planned, applied, mismatch, ambiguous, notFound, edits[].status.",
                    Req("device", "edits"),
                    pathDev.Concat(new[]
                    {
                        Param("edits", "JSON array of {screen, item, handler, field, before, after}: screen, item (omit for the "
                            + "screen itself) and handler (e.g. event:Tapped, dynamization:ProcessValue) from scriptSearch hits; "
                            + "field ScriptCode (default) or GlobalDefinitionAreaScriptCode; before = exact snippet of the current "
                            + "script, after = its replacement (empty string removes it)."),
                        Param("dryRun", "Optional; default true only checks the edits. Set false after approval to apply.")
                    }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "groupList",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.group.list",
                    "list screen groups",
                    "List user screen groups including nested ones (HmiSoftware.ScreenGroups, HmiScreenGroup.Groups). "
                    + "Returns count, items[].name, items[].path.",
                    Req("device"),
                    pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

                yield return KindOp(
                    "groupCreate",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.group.create",
                    "create screen group",
                    "Create a screen group folder via HmiScreenGroupComposition.Create(name), at root level or below the "
                    + "screen group groupPath (HmiScreenGroup.Groups). Returns: created, name, path.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New screen group name."),
                        Param("groupPath", "Optional parent screen group path, slash-separated as in groupList; default root level.")
                    }).ToArray());

                yield return KindOp(
                    "groupDelete",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.group.delete",
                    "delete screen group",
                    "Delete a screen group via Delete().",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "Screen group path to delete (slash-separated for nested groups, as in groupList).") }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "exportXml",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.export_xml",
                    "export screen XML",
                    "Export one HMI screen and its screen items to custom XML (schemaVersion 1) with properties, dynamizations, event "
                    + "and property event scripts (of the screen and of each item) and faceplate interfaces. To read a screen, "
                    + "TiaHmiUnified(get, screen) and itemGet with detail full give the same without a file. Takes about "
                    + HmiXmlImportPolicy.ExportSecondsPerScreenItem.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " s per item (192 items: 2.5 min). Returns exported, exportDir, file, itemCount, dynamizationCount, "
                    + "estimatedImportDurationS, hint.",
                    Req("device", "name", "exportDir"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Screen name to export."),
                        Param("exportDir", PXmlExportDir),
                        Param("fileName", PXmlFileName)
                    }).ToArray());

                yield return KindOp(
                    "importXml",
                    kind.Kind,
                    "tia.project.hmi_unified.screen.import_xml",
                    "LAST RESORT, replaces whole screen",
                    "Import one HMI screen from custom XML; replaces an existing screen with the same name. LAST RESORT: change "
                    + "existing screens with direct operations (TiaHmiUnified(help, topic=directVsXml)). justification is required: "
                    + ImportJustificationText + " A screen with items is replaced only with confirmReplace true; otherwise nothing "
                    + "changes and the call returns a plan (changedItems, changedProperties, notDirect, suggestedCalls, "
                    + "estimatedDurationS, suggestion); applyAsDirect true writes the differences directly when each has a direct "
                    + "call. " + ImportSaveText + " Returns imported, justification, replaced, saved, itemCount, dynamizationCount, "
                    + "durationS, warnings[], hint.",
                    Req("device", "name", "importDir"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Screen name to import."),
                        Param("importDir", PXmlImportDir),
                        Param("fileName", PXmlFileName),
                        Param("justification", PImportJustification),
                        Param("missingOperation", PMissingOperation),
                        Param("confirmReplace", PConfirmReplace),
                        Param("applyAsDirect", "Optional true writes the differences to the existing screen with direct calls instead of replacing it."),
                        Param("saveFirst", PSaveFirst)
                    }).ToArray(),
                    destructive: true);

                yield break;
            }

            if (kind.Kind == "tag")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "enumerate tags",
                    "List HMI tags on the device or within one tag table (HmiTagComposition). Returns count, items[].name.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("tagTable", PTagTable),
                        Param("nameFilter", PNameFilter)
                    }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create tag",
                    "Create an HMI tag via HmiTagComposition.Create(name) or Create(name, tagTable); with connection and plcTag "
                    + "it is linked to the PLC operand in the same call (DataType follows the PLC tag), and a failed link removes "
                    + "the tag again. For all members of a DB use tagCreateFromPlc. Returns: created, name, connection, plcTag, dataType.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New tag name."),
                        Param("tagTable", PTagTable),
                        Param("connection", "Optional HMI connection to the PLC (TiaHmiUnified(list, connection)), e.g. HMI_Connection_1."),
                        Param("plcTag", "Optional PLC operand with symbolic access, e.g. PumpHmi.levelPct or a PLC tag name; needs connection."),
                        Param("dataType", "Optional HMI data type, e.g. Real; default the type TIA derives from plcTag.")
                    }).ToArray());

                yield return KindOp(
                    "tagCreateFromPlc",
                    kind.Kind,
                    prefix + "create_from_plc",
                    "create tags for a PLC DB",
                    "Create one HMI tag per elementary member of a PLC data block (structs expanded, arrays skipped), linked "
                    + "through connection with symbolic access, as TIA does when DB members are dragged onto the tag table. Tag "
                    + "names are namePrefix + member path (dots become _); existing tags are skipped. Returns: createdCount, "
                    + "created[] (tagName, plcTag, dataType), skipped[], failed[].",
                    Req("device", "plcBlock", "connection"),
                    pathDev.Concat(new[]
                    {
                        Param("plcBlock", "PLC data block (global or instance DB) whose members become HMI tags, e.g. PumpHmi."),
                        Param("connection", "HMI connection to the PLC (TiaHmiUnified(list, connection)), e.g. HMI_Connection_1."),
                        Param("plcDevice", "Optional PLC station; default the only PLC of the project."),
                        Param("tagTable", PTagTable),
                        Param("namePrefix", "Optional tag name prefix; default <DB name>_ (empty string: member names only)."),
                        Param("nameFilter", "Optional case-insensitive substring of the member path; only matching members.")
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete tag",
                    "Delete one HMI tag via HmiTag.Delete().",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Tag name to delete."),
                        Param("tagTable", PTagTable)
                    }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read tags as JSON",
                    "Read one HMI tag (name) or many in one call (names, or all matching nameFilter, optionally in one "
                    + "tagTable) with all Openness attributes, e.g. DataType, Connection, PlcTag (the PLC operand), "
                    + "AccessMode, AcquisitionMode and cycle, Comment per culture, and TagTableName. One GetAttributes call per "
                    + "tag; long runs return jobId (TiaJob). Returns single: the attributes; bulk: count, objects[], skipped.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Single tag name; omit to read several tags."),
                        Param("names", PNames),
                        Param("nameFilter", PNameFilter),
                        Param("tagTable", PTagTable)
                    }).ToArray());

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set tag property",
                    "Set one tag property or attribute (attribute + value), or several in one call with attributes (JSON "
                    + "object); Connection and PlcName are written before PlcTag, because TIA looks a PlcTag up in the PLC of "
                    + "the tag's Connection, and the first failure stops. Texts such as Comment are written in one project "
                    + "language (language, default the editing language). Returns: updated; with attributes: applied.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Tag name."),
                        Param("tagTable", PTagTable),
                        Param("attribute", "Property or attribute name; required unless attributes is set."),
                        Param("value", "String value coerced to the property type; used with attribute."),
                        Param("attributes", "Optional JSON object of attribute name to value, instead of attribute + value, e.g. {\"Connection\":\"HMI_Connection_1\",\"PlcTag\":\"DB_X.Speed\"}."),
                        Param("language", PLanguage)
                    }).ToArray());

                yield break;
            }

            if (kind.Kind == "tagTable")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "enumerate tag tables",
                    "List HMI tag tables via HmiSoftware.TagTables and the TagTables of every tag table group. "
                    + "Returns count, items[].name, items[].groupPath (only for tables in a group).",
                    Req("device"),
                    pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create tag table",
                    "Create a tag table via HmiTagTableComposition.Create(name), at root level or in the tag table group "
                    + "groupPath (TiaHmiUnified(list, tagTableGroup)). Returns: created, name, groupPath.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New tag table name."),
                        Param("groupPath", "Optional tag table group path, slash-separated as in TiaHmiUnified(list, tagTableGroup); default root level.")
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete tag table",
                    "Delete a tag table (root level or in a tag table group) via HmiTagTable.Delete().",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "Tag table name to delete.") }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "export",
                    kind.Kind,
                    prefix + "export",
                    "export tags YML",
                    "Export the tags of one tag table (name) to <table>.hmi.yml via the table's HmiTagComposition.Export"
                    + "(DirectoryInfo); TIA V21 rejects the device-level export without name. Returns exported, exportDir, files[].",
                    Req("device", "exportDir"),
                    pathDev.Concat(new[]
                    {
                        Param("exportDir", PExportDir),
                        Param("name", "Tag table name (TiaHmiUnified(list, tagTable)); other names are passed to the device-level Export.")
                    }).ToArray());

                yield return KindOp(
                    "import",
                    kind.Kind,
                    prefix + "import",
                    "import tags YML",
                    "Import tags from the .hmi.yml files in importDir into one tag table (name) via the table's "
                    + "HmiTagComposition.Import(DirectoryInfo), e.g. a file written by export. Tags with the same name are "
                    + "overwritten. Returns imported, importDir, name.",
                    Req("device", "importDir"),
                    pathDev.Concat(new[]
                    {
                        Param("importDir", PImportDir),
                        Param("name", "Target tag table name; other names are passed as file name to the device-level Import.")
                    }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "exportXml",
                    kind.Kind,
                    prefix + "export_xml",
                    "export tag table XML",
                    "Export one HMI tag table (and its tags) to custom XML on HmiSoftware.TagTables. To read tags, TiaHmiUnified(list "
                    + "| get, tag) needs no file. Returns exported, exportDir, file, tagCount, alarmCount, hint.",
                    Req("device", "name", "exportDir"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Tag table name to export."),
                        Param("exportDir", PXmlExportDir),
                        Param("fileName", PXmlFileName),
                        Param("includeAlarms", PIncludeAlarms)
                    }).ToArray());

                yield return KindOp(
                    "importXml",
                    kind.Kind,
                    prefix + "import_xml",
                    "LAST RESORT, replaces whole table",
                    "Import one HMI tag table from custom XML; replaces an existing table with the same name in its tag table "
                    + "group (new tables at root level). LAST RESORT: use create/tag and set/tag (TiaBatch for many). justification "
                    + "is required: " + ImportJustificationText + " A table with tags is replaced only with confirmReplace true; "
                    + "otherwise nothing changes and the call returns a plan (changedTags, addedTags, removedTags, suggestedCalls). "
                    + ImportSaveText + " Tags are created on HmiSoftware.Tags like create/tag, also in tables inside a group. "
                    + "Returns imported, justification, replaced, saved, tagCount, alarmCount, warnings[], hint.",
                    Req("device", "name", "importDir"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Tag table name to import."),
                        Param("importDir", PXmlImportDir),
                        Param("fileName", PXmlFileName),
                        Param("includeAlarms", PIncludeAlarms),
                        Param("justification", PImportJustification),
                        Param("missingOperation", PMissingOperation),
                        Param("confirmReplace", PConfirmReplace),
                        Param("saveFirst", PSaveFirst)
                    }).ToArray(),
                    destructive: true);

                yield break;
            }

            if (kind.Kind == "connection")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "enumerate connections",
                    "List the PLC connections of a WinCC Unified device via HmiSoftware.Connections. Returns: count, "
                    + "items[] with " + HmiConnectionPropertyCatalog.DescribeListJsonFields() + ". Guide: "
                    + McpServerInstructions.HmiUnifiedConnectionsResourceUri + ".",
                    Req("device"),
                    pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create non-integrated shell",
                    "Creates a non-integrated Unified shell via HmiConnectionComposition.Create(name); partner, node, and "
                    + "station stay null. Do not use for an in-project PLC — prefer TiaNetwork(hmiConnectionIntegrate) when "
                    + "the partner CPU is in TiaDevice(list). If integrate failed, fix integrate — do not use this op as "
                    + "fallback. Returns: created, name, communicationDriver.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New connection name."),
                        Param("communicationDriver", "Optional communication driver for the new connection, e.g. SIMATIC S7 1500.")
                    }).ToArray());

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read connection properties",
                    "Read every HmiConnection property of one connection. Returns: "
                    + HmiConnectionPropertyCatalog.DescribeGetJsonFields()
                    + ". partner, node, and station mirror the network topology, are read-only, and report the name of "
                    + "the referenced object.",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", PConnectionName) }).ToArray());

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set connection property",
                    "Set one writable HmiConnection property (attribute + value); call once per property. Writable: "
                    + HmiConnectionPropertyCatalog.DescribeWritableProperties() + ". Renaming through attribute Name "
                    + "is allowed; the response returns the new name, which follow-up calls must use. Online true or "
                    + "false switches the connection online or offline (Openness member DisabledAtStartup, which V21 "
                    + "inverts; the raw name is still accepted and warns when false sets the connection offline). Run "
                    + "the validate operation after changing CommunicationDriver or InitialAddress. Returns: updated, "
                    + "name, attribute, value, online (Online writes), warning.",
                    Req("device", "name", "attribute", "value"),
                    pathDev.Concat(new[]
                    {
                        Param("name", PConnectionName),
                        Param("attribute", PConnectionAttribute),
                        Param("value", PValue)
                    }).ToArray());

                yield return KindOp(
                    "delete",
                    kind.Kind,
                    prefix + "delete",
                    "delete connection",
                    "Delete one connection via HmiConnection.Delete(). Run the crossReferenceList operation first: HMI "
                    + "tags bound to this connection lose their PLC link. Connections that the device configuration "
                    + "owns can refuse deletion. Returns: deleted, name.",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", PConnectionName) }).ToArray(),
                    destructive: true);

                yield return KindOp(
                    "export",
                    kind.Kind,
                    prefix + "export",
                    "export connection XML",
                    "Export one connection to XML via HmiConnection.Export(FileInfo, ExportOptions). WinCC Unified "
                    + "does not document Export for connections, so when the installed Openness version lacks it the "
                    + "response is exported false with notSupportedByOpenness true instead of an error; clone the "
                    + "connection through get, create, and set in that case. Takes targetPath, not the exportDir that "
                    + "objectKind tagTable uses. Returns: exported, name, targetPath.",
                    Req("device", "name", "targetPath"),
                    pathDev.Concat(new[]
                    {
                        Param("name", PConnectionName),
                        Param("targetPath", PExportTargetPath),
                        Param("exportMode", PExportMode)
                    }).ToArray(),
                    readOnly: true);

                yield return KindOp(
                    "import",
                    kind.Kind,
                    prefix + "import",
                    "import connection XML",
                    "Import connections from one XML file via Import(FileInfo, ImportOptions) on the connection "
                    + "composition. WinCC Unified does not document Import for connections, so when the installed "
                    + "Openness version lacks it the response is imported false with notSupportedByOpenness true "
                    + "instead of an error. Takes sourcePath, not the importDir that objectKind tagTable uses. "
                    + "Returns: imported, sourcePath, count, names[].",
                    Req("device", "sourcePath"),
                    pathDev.Concat(new[]
                    {
                        Param("sourcePath", PConnectionSourcePath),
                        Param("importMode", PImportMode)
                    }).ToArray(),
                    destructive: true);

                yield break;
            }

            if (kind.Kind == "runtimeSetting")
            {
                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read runtime settings",
                    "Reads whitelisted properties for scope root, opcUa, maxLogin, processDiagnostics, reporting, upss, unifiedTag, or telemetry on HmiRuntimeSetting. Default scope root. Returns: scope, properties.",
                    Req("device"),
                    pathDev.Concat(new[] { Param("scope", PRuntimeScope) }).ToArray());

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set runtime setting",
                    "Sets one whitelisted property on a runtime settings scope (scope + attribute + value). Use scope opcUa for ActAsOPCServer; OperateAsOpcServer on root is deprecated in v21.",
                    Req("device", "scope", "attribute", "value"),
                    pathDev.Concat(new[]
                    {
                        Param("scope", PRuntimeScope),
                        Param("attribute", PRuntimeAttribute),
                        Param("value", PValue)
                    }).ToArray());

                yield break;
            }

            if (kind.Kind == "languageAndFont")
            {
                yield return KindOp(
                    "list",
                    kind.Kind,
                    prefix + "list",
                    "list runtime languages",
                    "Lists HmiSoftware.RuntimeSettings.LanguageAndFonts entries. Returns: count, items[].index, items[].language, items[].enable, items[].enableForLogging. Guide: "
                    + McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri + ".",
                    Req("device"),
                    pathDev.ToArray());

                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read language entry",
                    "Reads one LanguageAndFonts entry by index or language name via RuntimeSettings.LanguageAndFonts. Returns: index, order, language, enable, enableForLogging, defaultFont, fixedFont1-fixedFont4.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("index", PLanguageIndex),
                        Param("language", PLanguageCulture)
                    }).ToArray());

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set language entry",
                    "Sets Enable or EnableForLogging on one LanguageAndFonts entry (attribute + value; Enable must be true "
                    + "before logging). DefaultFont is read-only here: TIA V21 rejected every value on a Unified Comfort panel "
                    + "(\"not set due to inconsistency\"). Entries follow the project languages; Openness has no create or "
                    + "delete for them. One attribute per call.",
                    Req("device", "attribute", "value"),
                    pathDev.Concat(new[]
                    {
                        Param("index", PLanguageIndex),
                        Param("language", PLanguageCulture),
                        Param("attribute", PRuntimeAttribute),
                        Param("value", PValue)
                    }).ToArray());

                yield break;
            }

            // alarmClass, discreteAlarm, analogAlarm
            yield return KindOp(
                "list",
                kind.Kind,
                prefix + "list",
                "enumerate " + kind.Label + "s",
                "List " + kind.Label + "s on the Unified device. Returns count, items[].name.",
                Req("device"),
                pathDev.Concat(new[] { Param("nameFilter", PNameFilter) }).ToArray());

            if (string.Equals(kind.Kind, "alarmClass", StringComparison.Ordinal))
            {
                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create " + kind.Label,
                    "Create one " + kind.Label + " via the matching Composition.Create(name). Returns: created, name.",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "New object name.") }).ToArray());
            }
            else
            {
                yield return KindOp(
                    "create",
                    kind.Kind,
                    prefix + "create",
                    "create " + kind.Label + "s",
                    "Create one " + kind.Label + " (name, optional attributes) or many in one call (alarms) via "
                    + "Composition.Create(name); attributes are written as in set, AlarmParameterTag<n> before the texts, e.g. "
                    + "alarms [{\"name\":\"TankHigh\",\"RaisedStateTag\":\"Level\","
                    + (string.Equals(kind.Kind, "analogAlarm", StringComparison.Ordinal)
                        ? "\"Condition\":\"UpperLimit\",\"ConditionValue\":\"95\","
                        : "\"RaisedStateTagBitNumber\":\"0\",")
                    + "\"AlarmClass\":\"Warning\",\"EventText\":\"Tank level high\"}]. Every alarm and attribute is reported "
                    + "on its own; created alarms stay. Returns single: created, name (with attributes: applied, failed[], "
                    + "partial); bulk: created (count), items[] (name, applied, failed), failedAlarms[], partial.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "New alarm name; required unless alarms is set."),
                        Param("attributes", "Optional JSON object of attribute name to value for the new alarm, as in set."),
                        Param("alarms", "Optional JSON array of alarms instead of name: each object is name plus the attribute keys, e.g. {\"name\":\"A1\",\"EventText\":\"...\"}, or name plus a nested attributes object (at most " + McpBulkArguments.MaxItems + ")."),
                        Param("language", PLanguage)
                    }).ToArray());
            }

            yield return KindOp(
                "delete",
                kind.Kind,
                prefix + "delete",
                "delete " + kind.Label,
                "Delete one " + kind.Label + " via Delete().",
                Req("device", "name"),
                pathDev.Concat(new[] { Param("name", "Object name to delete.") }).ToArray(),
                destructive: true);

            if (string.Equals(kind.Kind, "alarmClass", StringComparison.Ordinal))
            {
                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read " + kind.Label + " properties",
                    "Read one " + kind.Label + " with all Openness attributes (Id, IsSystem, Log, Priority, StateMachine, "
                    + "CommonAlarmClass) and the state objects RaisedState, AcknowledgedState, ClearedState, "
                    + "AcknowledgedClearedState with their colors. Returns the attributes.",
                    Req("device", "name"),
                    pathDev.Concat(new[] { Param("name", "Object name.") }).ToArray());

                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set alarm class property",
                    "Set one " + kind.Label + " attribute, e.g. Log (alarm log that records the class; an alarm log needs "
                    + "at least one class), Priority, StateMachine; nested state attributes by dotted path, e.g. "
                    + "RaisedState.BackColor. Returns: updated, name, attribute, value.",
                    Req("device", "name", "attribute", "value"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Alarm class name."),
                        Param("attribute", PHmiObjectAttribute),
                        Param("value", PValue)
                    }).ToArray());
            }
            else
            {
                yield return KindOp(
                    "get",
                    kind.Kind,
                    prefix + "get",
                    "read " + kind.Label + "s as JSON",
                    "Read one " + kind.Label + " (name) or many in one call (names, or all matching nameFilter) with all "
                    + "Openness attributes, e.g. AlarmClass, Priority, RaisedStateTag"
                    + (string.Equals(kind.Kind, "discreteAlarm", StringComparison.Ordinal) ? " with RaisedStateTagBitNumber and TriggerBitAddress, acknowledgment tags" : ", limit values")
                    + " and AlarmParameterTags; with includeTexts also EventText, EventText1-9 and InfoText per culture (texts that exist but are empty are named in emptyTexts). "
                    + "One GetAttributes call per alarm; texts cost several calls each (about 30 ms per alarm), so request "
                    + "them only when needed. Long runs return jobId (TiaJob). Returns single: the attributes; bulk: count, "
                    + "objects[], skipped.",
                    Req("device"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Single alarm name; omit to read several alarms."),
                        Param("names", PNames),
                        Param("nameFilter", PNameFilter),
                        Param("includeTexts", "Optional true to also read EventText, EventText1-9 and InfoText as plain text, or raw for the stored markup incl. parameter fields; default false.")
                    }).ToArray());
            }

            if (string.Equals(kind.Kind, "discreteAlarm", StringComparison.OrdinalIgnoreCase))
            {
                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set discrete alarm property",
                    "Set one discrete alarm property (e.g. RaisedStateTag, RaisedStateTagBitNumber, AlarmClass, Priority) or a "
                    + "text (EventText, InfoText; MultilingualText, optional language), or several in one call with attributes "
                    + "(JSON object; AlarmParameterTag<n> is written before the texts, failures are reported per attribute). "
                    + "Returns: updated, name, attribute, value; with attributes: applied, failed[], partial.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Discrete alarm name."),
                        Param("attribute", PAlarmAttribute + " Required unless attributes is set."),
                        Param("value", PValue),
                        Param("attributes", "Optional JSON object of attribute name to value, instead of attribute + value."),
                        Param("language", PLanguage)
                    }).ToArray());
            }

            if (string.Equals(kind.Kind, "analogAlarm", StringComparison.OrdinalIgnoreCase))
            {
                yield return KindOp(
                    "set",
                    kind.Kind,
                    prefix + "set",
                    "set analog alarm property",
                    "Set one analog alarm property (e.g. RaisedStateTag, Condition, ConditionValue, AlarmClass, Priority) or a "
                    + "text (EventText, InfoText; MultilingualText, optional language), or several in one call with attributes "
                    + "(JSON object; AlarmParameterTag<n> is written before the texts, failures are reported per attribute). "
                    + "Returns: updated, name, attribute, value; with attributes: applied, failed[], partial.",
                    Req("device", "name"),
                    pathDev.Concat(new[]
                    {
                        Param("name", "Analog alarm name."),
                        Param("attribute", PAlarmAttribute + " Required unless attributes is set."),
                        Param("value", PValue),
                        Param("attributes", "Optional JSON object of attribute name to value, instead of attribute + value."),
                        Param("language", PLanguage)
                    }).ToArray());
            }
        }
    }
}
