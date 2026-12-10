// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>What an operation does with the objects of its kind.</summary>
    public enum ObjectKindAction
    {
        Read,
        Create,
        Change,
        Delete
    }

    /// <summary>
    /// One object kind of a TIA project in the vocabulary of TiaProjectFile (objectKind of list, get and search): where it
    /// lives, which Openness operations work on it (by bridge method prefix) and what OpenPEData reads from the file.
    /// </summary>
    public sealed class TiaObjectKind
    {
        public TiaObjectKind(string name, string area, string label, string description, string[] opennessPrefixes, bool xref = false, bool compare = false, bool bulkOnly = false)
        {
            BulkOnly = bulkOnly;
            Name = name;
            Area = area;
            Label = label;
            Description = description;
            OpennessPrefixes = opennessPrefixes ?? Array.Empty<string>();
            Xref = xref;
            Compare = compare;
        }

        /// <summary>objectKind of TiaProjectFile, e.g. block or faceplate.</summary>
        public string Name { get; }

        /// <summary>PLC, HMI, HMI Classic, Library, Project, Hardware, Network or UMAC.</summary>
        public string Area { get; }

        /// <summary>Display name, e.g. "Block".</summary>
        public string Label { get; }

        public string Description { get; }

        /// <summary>Bridge method prefixes of the Openness operations on this kind; empty when Openness offers none.</summary>
        public IReadOnlyList<string> OpennessPrefixes { get; }

        /// <summary>TiaProjectFile(xref) reports cross references of this kind (XRef.db).</summary>
        public bool Xref { get; }

        /// <summary>TiaProjectFile(compare) compares objects of this kind between two project files.</summary>
        public bool Compare { get; }

        /// <summary>
        /// True when Openness reaches the kind only as a whole file (export, import), not object by object; OpenPEData
        /// lists and reads each object (the OfflineReader catalog names no Openness equivalent for it).
        /// </summary>
        public bool BulkOnly { get; }

        /// <summary>True when only OpenPEData reads the kind (no Openness operation).</summary>
        public bool OnlyOffline => OpennessPrefixes.Count == 0;

        /// <summary>Openness operations of the registry that work on this kind.</summary>
        public IReadOnlyList<McpToolOperation> OpennessOperations(IEnumerable<McpToolDefinition> tools)
        {
            return tools
                .SelectMany(t => t.Operations)
                .Where(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.Openness
                            && OpennessPrefixes.Any(p => o.BridgeMethod.StartsWith(p, StringComparison.Ordinal)))
                .ToList();
        }
    }

    /// <summary>
    /// The 45 object kinds that TiaProjectFile reads (same names and order as the OfflineReader catalog), each mapped to the
    /// Openness operations of the registry. Lets the server window compare both engines per object kind: what Openness
    /// does live (read, create, change, delete) and what OpenPEData reads offline from the file.
    /// </summary>
    public static class TiaObjectKindCatalog
    {
        private const string Plc = "tia.project.plc.";
        private const string Feature = "tia.project.plc.feature.";
        private const string Unified = "tia.project.hmi_unified.";
        private const string Classic = "tia.project.hmi_classic.";
        private const string ProjectLibrary = "tia.project.library.";
        private const string GlobalLibrary = "tia.library.";
        private const string Umac = "tia.project.umac.";

        /// <summary>Operations of TiaProjectFile that work on every object kind.</summary>
        public static IReadOnlyList<string> OfflineOperations { get; } = new[] { "kinds", "list", "get", "search", "content" };

        public static IReadOnlyList<TiaObjectKind> Kinds { get; } = new[]
        {
            // PLC
            new TiaObjectKind("block", "PLC", "Block", "OB, FB, FC and DB with interface and networks",
                P(Plc + "block.list", Plc + "block.export", Plc + "block.get", Plc + "block.editor.", Plc + "block.code.",
                  Plc + "block.call.", Plc + "block.text.", Plc + "block.compile", Plc + "block.import", Plc + "block.source.",
                  Plc + "block.delete", Plc + "block.group.", Plc + "block.create", Plc + "block.memory_list",
                  Plc + "block.attribute.", Plc + "block.cross_reference_list", Plc + "block.fingerprint.",
                  Plc + "block.document.", Plc + "block.network.", Plc + "block.protection", Plc + "block.compare",
                  Plc + "block.checksum.", Plc + "block.member.", Feature + "snapshot.", Feature + "live.",
                  Feature + "start_values.", Feature + "loadable."),
                xref: true, compare: true),
            new TiaObjectKind("tagTable", "PLC", "PLC tag table", "PLC tag tables with their tags and constants",
                P(Plc + "tag_table.list", Plc + "tag_table.export", Plc + "tag_table.get", Plc + "tag_table.editor.",
                  Plc + "tag_table.text.", Plc + "tag_table.import", Plc + "tag_table.delete", Plc + "tag_table.group.",
                  Plc + "tag_table.create", Plc + "tag_table.attribute.", Plc + "tag_table.cross_reference_list",
                  Plc + "tag_table.constant.", Plc + "tag_table.system_constant."),
                xref: true, compare: true),
            new TiaObjectKind("plcTag", "PLC", "PLC tag", "PLC tags with address, data type and comment",
                P(Plc + "tag_table.tag."), xref: true),
            new TiaObjectKind("dataType", "PLC", "PLC data type", "PLC data types (UDT) with members",
                P(Plc + "type."), xref: true, compare: true),
            new TiaObjectKind("watchTable", "PLC", "Watch and force table", "watch and force tables with their entries",
                P(Plc + "watch_table.")),
            new TiaObjectKind("plcAlarm", "PLC", "PLC alarm", "program alarms, ProDiag and system diagnostics alarms with texts",
                P(Feature + "alarm_text.")),
            new TiaObjectKind("plcAlarmClass", "PLC", "PLC alarm class", "alarm classes of the PLC alarms",
                P(Feature + "alarm_class."), bulkOnly: true),
            new TiaObjectKind("plcTextList", "PLC", "PLC text list", "PLC text lists, user and system",
                P(Feature + "alarm_text_list."), bulkOnly: true),
            new TiaObjectKind("softwareUnit", "PLC", "Software unit", "software units and their relations",
                P(Plc + "block.unit.", Feature + "unit_relation.")),
            new TiaObjectKind("opcUaInterface", "PLC", "OPC UA interface", "OPC UA server interfaces and companion specifications",
                P(Feature + "opc_ua.")),
            new TiaObjectKind("supervision", "PLC", "ProDiag supervision", "ProDiag supervisions",
                P(Feature + "supervision."), bulkOnly: true),

            // HMI (WinCC Unified, and Classic where the kind exists there too)
            new TiaObjectKind("screen", "HMI", "Screen", "screens with items, dynamizations and events; Classic also templates, pop-ups and slide-ins",
                P(Unified + "screen.", Classic + "screen."), xref: true, compare: true),
            new TiaObjectKind("hmiTagTable", "HMI", "HMI tag table", "HMI tag tables and their groups",
                P(Unified + "tag_table.", Unified + "tag_table_group.", Classic + "tag_table.")),
            new TiaObjectKind("hmiTag", "HMI", "HMI tag", "HMI tags with connection, PLC tag and cycle",
                P(Unified + "tag.", Unified + "system_tag.", Classic + "tag."), xref: true),
            new TiaObjectKind("hmiConnection", "HMI", "HMI connection", "HMI connections to PLCs",
                P(Unified + "connection.", Classic + "connection.", "tia.network.hmi_connection.")),
            new TiaObjectKind("alarmClass", "HMI", "HMI alarm class", "HMI alarm classes",
                P(Unified + "alarm_class.", Unified + "alarm_audit_class.")),
            new TiaObjectKind("discreteAlarm", "HMI", "Discrete alarm", "bit alarms with trigger tag, bit and text",
                P(Unified + "discrete_alarm.")),
            new TiaObjectKind("analogAlarm", "HMI", "Analog alarm", "analog alarms with trigger tag, limit and text",
                P(Unified + "analog_alarm.")),
            new TiaObjectKind("textList", "HMI", "HMI text list", "HMI text lists with entries, user and system",
                P(Unified + "text_list.", Unified + "system_text_list.", Classic + "text_list.")),
            new TiaObjectKind("graphicList", "HMI", "HMI graphic list", "HMI graphic lists with entries",
                P(Unified + "graphic_list.", Classic + "graphic_list.")),
            new TiaObjectKind("scriptModule", "HMI", "Script module", "global script modules with functions and code; Classic VB scripts",
                P(Unified + "script_module.", Classic + "vb_script.")),
            new TiaObjectKind("cycle", "HMI", "Acquisition cycle", "acquisition cycles",
                P(Classic + "cycle.")),
            new TiaObjectKind("dataLog", "HMI", "Data log", "data logs (tag archives) with their logging tags",
                P(Unified + "data_log.", Unified + "logging_tag.")),
            new TiaObjectKind("alarmLog", "HMI", "Alarm log", "alarm logs",
                P(Unified + "alarm_log.")),
            new TiaObjectKind("auditTrail", "HMI", "Audit trail", "audit trails",
                P(Unified + "audit_trail.")),
            new TiaObjectKind("runtimeSetting", "HMI", "Runtime settings", "runtime settings of an HMI",
                P(Unified + "runtime_setting.")),
            new TiaObjectKind("runtimeLanguage", "HMI", "Runtime language", "runtime languages and fonts",
                P(Unified + "language_and_font.")),
            new TiaObjectKind("style", "HMI", "Style", "the style of an HMI with values per item type and render templates",
                P()),
            new TiaObjectKind("recipe", "HMI", "Recipe (Classic)", "recipes of Classic HMIs",
                P()),

            // Libraries and project
            new TiaObjectKind("faceplate", "Library", "Faceplate", "Unified faceplate types: interface, local tags, items, all scripts, dependencies and instances",
                P()),
            new TiaObjectKind("libraryType", "Library", "Library type", "library types of every kind with folder and versions",
                P(ProjectLibrary + "types.", ProjectLibrary + "type.create", ProjectLibrary + "type.export", ProjectLibrary + "type.set",
                  ProjectLibrary + "type.delete", GlobalLibrary + "types.", GlobalLibrary + "type.get", GlobalLibrary + "type.base",
                  GlobalLibrary + "type.export", GlobalLibrary + "type.create", GlobalLibrary + "compare", GlobalLibrary + "update")),
            new TiaObjectKind("libraryTypeVersion", "Library", "Type version", "versions of the library types",
                P(ProjectLibrary + "type.version.", GlobalLibrary + "type.version.", GlobalLibrary + "type.versions.")),
            new TiaObjectKind("masterCopy", "Library", "Master copy", "master copies with their content",
                P(ProjectLibrary + "master_cop", GlobalLibrary + "master_cop")),
            new TiaObjectKind("libraryFolder", "Library", "Library folder", "folders of the type and master copy trees",
                P(ProjectLibrary + "folder.", GlobalLibrary + "folders.")),
            new TiaObjectKind("typeInstance", "Library", "Type instance", "typed instances in the project with version state",
                P(ProjectLibrary + "instances.", ProjectLibrary + "harmonize", ProjectLibrary + "update_project", ProjectLibrary + "cleanup",
                  GlobalLibrary + "harmonize", GlobalLibrary + "update_project", GlobalLibrary + "cleanup")),
            new TiaObjectKind("graphic", "Project", "Project graphic", "project graphics with format and size",
                P("tia.project.graphic.")),

            // Hardware and network
            new TiaObjectKind("device", "Hardware", "Device", "stations with hardware parameters, folders and online functions",
                P("tia.project.device.", "tia.project.devicegroup.", "tia.project.hardware_type.search", "tia.project.hardware_type.catalog_search",
                  "tia.hw.hardware.", "tia.cax."),
                compare: true),
            new TiaObjectKind("deviceItem", "Hardware", "Device item", "modules and interfaces with addresses, channels and parameters",
                P("tia.project.device_item.", "tia.project.hardware_type.module_search", "tia.hw.service.", "tia.hw.hw_identifier.",
                  "tia.hw.gsd_prm_data.", "tia.hw.object_id.", "tia.hw.app_id.", "tia.hw.module_description.", "tia.hw.device_item.",
                  "tia.hw.feature.", "tia.hw.web_pages.", "tia.hw.display_logo.", "tia.hw.telecontrol_data_point.", "tia.hw.pc_interface.",
                  "tia.hw.process_image.", "tia.hw.channel", "tia.hw.address_attributes.", "tia.network.node.get_attributes",
                  "tia.network.node.set_", "tia.network.node.list_attribute_infos", "tia.network.interface", "tia.hw.mrp_instance.",
                  "tia.hw.transfer_area.", "tia.hw.multicast_transfer_area.", "tia.hw.im_port.")),
            new TiaObjectKind("subnet", "Network", "Subnet", "subnets with parameters, nodes and MRP domains",
                P("tia.network.subnet.", "tia.network.node.connect_to_subnet", "tia.network.node.disconnect_from_subnet",
                  "tia.network.node.create_and_connect_to_subnet", "tia.hw.mrp_domain.", "tia.network.provision.")),
            new TiaObjectKind("ioSystem", "Network", "IO system", "IO systems with controller and devices",
                P("tia.network.iosystem.", "tia.network.io.")),
            new TiaObjectKind("syncDomain", "Network", "Sync domain", "sync domains with participants",
                P("tia.hw.sync_domain.")),
            new TiaObjectKind("connection", "Network", "Connection", "S7 and other CPU connections",
                P("tia.hw.connection.")),
            new TiaObjectKind("portLink", "Network", "Port link", "port interconnections",
                P("tia.network.port.")),

            // User management
            new TiaObjectKind("umacUser", "UMAC", "User", "project users with roles, and the anonymous user",
                P(Umac + "users.", Umac + "user.", Umac + "anonymous_user.")),
            new TiaObjectKind("umacRole", "UMAC", "Role", "project roles with rights",
                P(Umac + "custom_role", Umac + "system_role"))
        };

        /// <summary>What <paramref name="operation"/> does with its objects: exports and reads count as read.</summary>
        public static ObjectKindAction ActionOf(McpToolOperation operation)
        {
            if (operation == null)
            {
                throw new ArgumentNullException(nameof(operation));
            }

            var name = operation.Operation;
            bool Has(string word) => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

            if (operation.ReadOnly || Has("export") || Has("validate") || Has("compare"))
            {
                return ObjectKindAction.Read;
            }

            if (Has("delete") || Has("remove") || Has("discard") || Has("cleanup"))
            {
                return ObjectKindAction.Delete;
            }

            if (Has("create") || Has("add") || Has("import") || Has("instantiate") || Has("new") || Has("copy"))
            {
                return ObjectKindAction.Create;
            }

            return ObjectKindAction.Change;
        }

        private static string[] P(params string[] prefixes) => prefixes;
    }
}
