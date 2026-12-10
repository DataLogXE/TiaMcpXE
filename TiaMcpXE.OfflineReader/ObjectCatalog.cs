// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json.Nodes;

namespace TiaMcpXE.OfflineReader;

/// <summary>One object of the project as the catalog sees it: its kind, the PLC, HMI, device or library that owns it,
/// its name, its folder (group or library folder path) and its JSON node in the reader's tree.</summary>
internal sealed record CatalogEntry(string Kind, string? Owner, string Name, string? Folder, JsonNode Node);

/// <summary>One object kind of TiaProjectFile(list, get, search): name, area, the Openness tool that has the same kind,
/// a short description and how its objects are found in the reader's tree.</summary>
internal sealed class CatalogKind
{
    public CatalogKind(string name, string area, string openness, string description, Func<JsonObject, IEnumerable<CatalogEntry>> enumerate, params string[] aliases)
    {
        Name = name;
        Area = area;
        Openness = openness;
        Description = description;
        Enumerate = enumerate;
        Aliases = aliases;
    }

    public string Name { get; }

    /// <summary>plc, hmi, hmiClassic, library, hardware, network, umac or project.</summary>
    public string Area { get; }

    /// <summary>
    /// The Openness calls for the same objects as "Tool(operation)" or "Tool(operation, objectKind=kind)", several
    /// separated by "; "; "none" when Openness offers none. A test checks every call against the tool registry.
    /// </summary>
    public string Openness { get; }

    public string Description { get; }

    public Func<JsonObject, IEnumerable<CatalogEntry>> Enumerate { get; }

    public string[] Aliases { get; }
}

/// <summary>
/// The object kinds that the reader's tree (OpenPEData, GetContent().Json) holds, in the vocabulary of the Openness
/// tools. Each kind enumerates its objects from the tree, so list, get, search and the NOT_FOUND hints all see the same
/// objects. The tree is read only; the entries point into it.
/// </summary>
internal static class ObjectCatalog
{
    public static readonly IReadOnlyList<CatalogKind> Kinds = new List<CatalogKind>
    {
        // PLC software (per PLC of a device)
        new("block", "plc", "TiaPlcSoftware(list, objectKind=block)", "OB, FB, FC and DB with interface and networks",
            root => Plcs(root).SelectMany(p => Children(p.Plc, "blocks", "block", p.Name, "group"))),
        new("tagTable", "plc", "TiaPlcSoftware(list, objectKind=tagTable)", "PLC tag tables with their tags",
            root => Plcs(root).SelectMany(p => Children(p.Plc, "tagTables", "tagTable", p.Name, "group"))),
        new("plcTag", "plc", "TiaPlcSoftware(get, objectKind=tagTable)", "PLC tags (folder = tag table)",
            root => Plcs(root).SelectMany(p => Nested(p.Plc, "tagTables", "tags", "plcTag", p.Name))),
        new("dataType", "plc", "TiaPlcSoftware(list, objectKind=type)", "PLC data types (UDT) with members",
            root => Plcs(root).SelectMany(p => Children(p.Plc, "types", "dataType", p.Name, "group")), "type", "udt"),
        new("watchTable", "plc", "TiaPlcSoftware(list, objectKind=watchTable)", "watch and force tables (kind watch or force)",
            root => Project(root, "plcWatchTables", "watchTable", "plc", "folder"), "forceTable"),
        new("plcAlarm", "plc", "TiaPlcSoftware(alarmTextListExport, objectKind=block)", "PLC alarms (program alarms, ProDiag, system diagnostics) with texts",
            root => Project(root, "plcAlarms.alarms", "plcAlarm", "plc", null)),
        new("plcAlarmClass", "plc", "none", "alarm classes of the PLC alarms",
            root => Project(root, "plcAlarms.alarmClasses", "plcAlarmClass", null, null)),
        new("plcTextList", "plc", "none", "PLC text lists (user and system)",
            root => Project(root, "plcTextLists", "plcTextList", "plc", null)),
        new("softwareUnit", "plc", "TiaPlcSoftware(unitList, objectKind=block)", "software units",
            root => Project(root, "plcUnits", "softwareUnit", "plc", null)),
        new("opcUaInterface", "plc", "TiaPlcSoftware(opcUaInterfaceList, objectKind=block)", "OPC UA server interfaces and companion specifications",
            root => Project(root, "plcOpcUaInterfaces", "opcUaInterface", "plc", null)),
        new("supervision", "plc", "none", "ProDiag supervisions",
            root => Project(root, "plcSupervisions", "supervision", "plc", null)),

        // HMI (Unified and Classic; per HMI of a device)
        new("screen", "hmi", "TiaHmiUnified(list, objectKind=screen); TiaHmiClassic(list, objectKind=screen)", "screens with items, dynamizations and events (Classic also templates, pop-ups, slide-ins: see screenKind)",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "screens", "screen", h.Name, "group"))),
        new("hmiTagTable", "hmi", "TiaHmiUnified(list, objectKind=tagTable); TiaHmiClassic(list, objectKind=tagTable)", "HMI tag tables with their tags",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "tagTables", "hmiTagTable", h.Name, "group"))),
        new("hmiTag", "hmi", "TiaHmiUnified(list, objectKind=tag); TiaHmiClassic(list, objectKind=tag)", "HMI tags with connection, PLC tag and cycle (folder = tag table)",
            root => Hmis(root).SelectMany(h => Nested(h.Hmi, "tagTables", "tags", "hmiTag", h.Name)), "tag"),
        new("hmiConnection", "hmi", "TiaHmiUnified(list, objectKind=connection); TiaHmiClassic(list, objectKind=connection)", "HMI connections",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "connections", "hmiConnection", h.Name, null))),
        new("alarmClass", "hmi", "TiaHmiUnified(list, objectKind=alarmClass)", "HMI alarm classes",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "alarmClasses", "alarmClass", h.Name, null))),
        new("discreteAlarm", "hmi", "TiaHmiUnified(list, objectKind=discreteAlarm)", "discrete (bit) alarms with trigger tag, bit and text",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "discreteAlarms", "discreteAlarm", h.Name, null))),
        new("analogAlarm", "hmi", "TiaHmiUnified(list, objectKind=analogAlarm)", "analog alarms with trigger tag, limit and text",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "analogAlarms", "analogAlarm", h.Name, null))),
        new("textList", "hmi", "TiaHmiUnified(list, objectKind=textList); TiaHmiClassic(list, objectKind=textList)", "HMI text lists with entries",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "textLists", "textList", h.Name, null))),
        new("graphicList", "hmi", "TiaHmiUnified(list, objectKind=graphicList); TiaHmiClassic(list, objectKind=graphicList)", "HMI graphic lists with entries",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "graphicLists", "graphicList", h.Name, null))),
        new("scriptModule", "hmi", "TiaHmiUnified(list, objectKind=scriptModule)", "global script modules with functions and code",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "scriptModules", "scriptModule", h.Name, null))),
        new("cycle", "hmi", "TiaHmiClassic(list, objectKind=cycle)", "acquisition cycles",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "cycles", "cycle", h.Name, null))),
        new("dataLog", "hmi", "TiaHmiUnified(list, objectKind=dataLog)", "data logs (tag archives)",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "dataLogs", "dataLog", h.Name, null))),
        new("alarmLog", "hmi", "TiaHmiUnified(list, objectKind=alarmLog)", "alarm logs",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "alarmLogs", "alarmLog", h.Name, null))),
        new("auditTrail", "hmi", "TiaHmiUnified(list, objectKind=auditTrail)", "audit trails",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "auditTrails", "auditTrail", h.Name, null))),
        new("runtimeSetting", "hmi", "TiaHmiUnified(get, objectKind=runtimeSetting)", "runtime settings of an HMI (one object per HMI, named after it)",
            root => Hmis(root).SelectMany(h => Single(h.Hmi, "runtimeSettings", "runtimeSetting", h.Name))),
        new("runtimeLanguage", "hmi", "TiaHmiUnified(list, objectKind=languageAndFont)", "runtime languages",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "runtimeLanguages", "runtimeLanguage", h.Name, null, "language"))),
        new("style", "hmi", "none", "the style of an HMI with values per item type and render templates (one object per HMI)",
            root => Hmis(root).SelectMany(h => Single(h.Hmi, "style", "style", h.Name))),
        new("recipe", "hmiClassic", "none", "recipes of Classic HMIs",
            root => Hmis(root).SelectMany(h => Children(h.Hmi, "recipes", "recipe", h.Name, null))),

        // Libraries
        new("faceplate", "library", "none", "Unified faceplate types with versions: content (items, interface, local tags, script module, all scripts) and instances",
            root => Array(root, "faceplates").Select(f => Entry("faceplate", Text(f, "library"), Text(f, "name"), Text(f, "folderPath"), f))),
        new("libraryType", "library", "TiaProjectLibrary(typesList); TiaLibraryContent(typesList)", "library types of all kinds with typeKind (unifiedFaceplate, graphic, textList, classicFaceplate, block, plcDataType ...), folder and versions",
            root => Libraries(root).SelectMany(l => Children(l.Library, "types", "libraryType", l.Name, "folderPath"))),
        new("libraryTypeVersion", "library", "TiaLibraryContent(typeVersionsList)", "versions of the library types (name = type name and version)",
            root => Libraries(root).SelectMany(l => TypeVersions(l.Library, l.Name))),
        new("masterCopy", "library", "TiaProjectLibrary(masterCopiesList); TiaLibraryContent(masterCopiesList)", "master copies with their content",
            root => Libraries(root).SelectMany(l => Children(l.Library, "masterCopies", "masterCopy", l.Name, "folderPath"))),
        new("libraryFolder", "library", "TiaLibraryContent(foldersList)", "folders of the type and master copy trees",
            root => Libraries(root).SelectMany(l => Folders(l.Library, l.Name))),
        new("typeInstance", "library", "TiaProjectLibrary(instancesList)", "typed instances in the project (blocks, faceplate containers ...) with version state",
            root => Array(root, "library.instances").Select(i => Entry("typeInstance", Text(i, "device"), Text(i, "name"), null, i))),
        new("graphic", "project", "TiaProject(graphicList)", "project graphics (name, format, size; the image data only with detail full)",
            root => Project(root, "graphics", "graphic", null, null)),

        // Hardware, network, user management
        new("device", "hardware", "TiaDevice(list)", "devices (stations) with hardware parameters",
            root => Array(root, "project.devices").Select(d => Entry("device", null, Text(d, "name"), Text(d, "group"), d))),
        new("deviceItem", "hardware", "TiaDevice(getDetails)", "modules and interfaces of the devices with addresses",
            root => Array(root, "project.devices").SelectMany(d => Children(d["hardware"] as JsonObject, "items", "deviceItem", Text(d, "name"), null))),
        new("subnet", "network", "TiaNetworkSubnet(list)", "subnets with parameters",
            root => Project(root, "network.subnets", "subnet", null, null)),
        new("ioSystem", "network", "TiaNetworkIoSystem(list)", "IO systems with controller and devices",
            root => Project(root, "network.ioSystems", "ioSystem", null, null)),
        new("syncDomain", "network", "TiaNetworkSubnet(syncDomainList)", "sync domains with participants",
            root => Project(root, "network.syncDomains", "syncDomain", null, null)),
        new("connection", "network", "TiaNetwork(connectionList)", "network connections (HMI connections, S7 connections ...)",
            root => Project(root, "network.connections", "connection", null, null)),
        new("portLink", "network", "TiaNetwork(portsDiscover)", "port interconnections (name = both ports)",
            root => PortLinks(root)),
        new("umacUser", "umac", "TiaUmacUser(usersList)", "project users with roles",
            root => Project(root, "umac.users", "umacUser", null, null)),
        new("umacRole", "umac", "TiaUmacRole(list)", "project roles with rights",
            root => Project(root, "umac.roles", "umacRole", null, null)),
    };

    /// <summary>The kind with this name or alias (case-insensitive); null when none.</summary>
    public static CatalogKind? Find(string name)
    {
        return Kinds.FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)
            || k.Aliases.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)));
    }

    public static CatalogKind Require(string? name)
    {
        if (name == null)
        {
            throw new ReaderArgumentException("objectKind is required. Kinds: " + KindNames() + ".");
        }

        return Find(name) ?? throw new ReaderArgumentException("Unknown objectKind '" + name + "'. Kinds: " + KindNames() + ".");
    }

    public static string KindNames()
    {
        return string.Join(", ", Kinds.Select(k => k.Name));
    }

    /// <summary>The objects of a kind, optionally only those of one device, PLC, HMI or library (owner).</summary>
    public static IEnumerable<CatalogEntry> Objects(JsonObject root, CatalogKind kind, string? device)
    {
        var all = kind.Enumerate(root).Where(e => !string.IsNullOrEmpty(e.Name));
        return device == null ? all : all.Where(e => MatchesDevice(root, e, device));
    }

    /// <summary>
    /// True when the entry belongs to the device filter: its owner is the PLC, HMI or library of that name, or the device
    /// that holds that PLC or HMI. Project-wide objects without owner (subnets, roles) always match.
    /// </summary>
    private static bool MatchesDevice(JsonObject root, CatalogEntry entry, string device)
    {
        if (entry.Owner == null)
        {
            return true;
        }

        if (ReaderOperations.Same(entry.Owner, device))
        {
            return true;
        }

        // A device name selects its PLCs and HMIs.
        return Array(root, "project.devices")
            .Where(d => ReaderOperations.Same(Text(d, "name"), device))
            .Any(d => Array(d, "plcs").Concat(Array(d, "hmi")).Any(s => ReaderOperations.Same(Text(s, "name"), entry.Owner)));
    }

    /// <summary>Kinds (with count) that have an object of this name, for NOT_FOUND hints.</summary>
    public static IEnumerable<(string Kind, string? Owner, string Name)> FindByName(JsonObject root, NameSelector names, string? exceptKind)
    {
        foreach (var kind in Kinds.Where(k => !string.Equals(k.Name, exceptKind, StringComparison.Ordinal)))
        {
            IEnumerable<CatalogEntry> entries;
            try
            {
                entries = kind.Enumerate(root).ToList();
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            foreach (var entry in entries.Where(e => !string.IsNullOrEmpty(e.Name) && names.Matches(e.Name)))
            {
                yield return (kind.Name, entry.Owner, entry.Name);
            }
        }
    }

    // ----- tree helpers --------------------------------------------------------------------------------------------

    internal static string? Text(JsonNode? node, string key)
    {
        return node is JsonObject o && o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }

    /// <summary>The array at a dotted path ("project.network.subnets"); empty when it is missing.</summary>
    internal static IEnumerable<JsonObject> Array(JsonNode? node, string path)
    {
        JsonNode? current = node;
        foreach (var part in path.Split('.'))
        {
            current = current is JsonObject o ? o[part] : null;
        }

        return current is JsonArray array ? array.OfType<JsonObject>() : Enumerable.Empty<JsonObject>();
    }

    private static CatalogEntry Entry(string kind, string? owner, string? name, string? folder, JsonNode node)
    {
        return new CatalogEntry(kind, owner, name ?? string.Empty, string.IsNullOrEmpty(folder) ? null : folder, node);
    }

    private static IEnumerable<(string Name, JsonObject Plc)> Plcs(JsonObject root)
    {
        return Array(root, "project.devices").SelectMany(d => Array(d, "plcs")).Select(p => (Text(p, "name") ?? string.Empty, p));
    }

    private static IEnumerable<(string Name, JsonObject Hmi)> Hmis(JsonObject root)
    {
        return Array(root, "project.devices").SelectMany(d => Array(d, "hmi")).Select(h => (Text(h, "name") ?? string.Empty, h));
    }

    private static IEnumerable<(string Name, JsonObject Library)> Libraries(JsonObject root)
    {
        return Array(root, "library.libraries").Select(l => (Text(l, "name") ?? string.Empty, l));
    }

    private static IEnumerable<CatalogEntry> Children(JsonObject? parent, string key, string kind, string? owner, string? folderKey, string nameKey = "name")
    {
        return Array(parent, key).Select(c => Entry(kind, owner, Text(c, nameKey), folderKey == null ? null : Text(c, folderKey), c));
    }

    /// <summary>Elements of the arrays inside the elements of an array (tags of tag tables); folder = the outer name.</summary>
    private static IEnumerable<CatalogEntry> Nested(JsonObject parent, string outerKey, string innerKey, string kind, string? owner)
    {
        foreach (var outer in Array(parent, outerKey))
        {
            var folder = Text(outer, "name");
            foreach (var inner in Array(outer, innerKey))
            {
                yield return Entry(kind, owner, Text(inner, "name"), folder, inner);
            }
        }
    }

    private static IEnumerable<CatalogEntry> Single(JsonObject parent, string key, string kind, string owner)
    {
        if (parent[key] is JsonObject value)
        {
            yield return Entry(kind, owner, owner, null, value);
        }
    }

    /// <summary>Project-wide lists; owner from ownerKey (the PLC name of PLC alarms), folder from folderKey.</summary>
    private static IEnumerable<CatalogEntry> Project(JsonObject root, string path, string kind, string? ownerKey, string? folderKey)
    {
        return Array(root, "project." + path).Select(o => Entry(kind, ownerKey == null ? null : Text(o, ownerKey), Text(o, "name"), folderKey == null ? null : Text(o, folderKey), o));
    }

    private static IEnumerable<CatalogEntry> TypeVersions(JsonObject library, string libraryName)
    {
        foreach (var type in Array(library, "types"))
        {
            var typeName = Text(type, "name");
            foreach (var version in Array(type, "versions"))
            {
                yield return Entry("libraryTypeVersion", libraryName, typeName + " " + Text(version, "version"), Text(type, "folderPath"), version);
            }
        }
    }

    private static IEnumerable<CatalogEntry> Folders(JsonObject library, string libraryName)
    {
        var stack = new Stack<JsonObject>(Array(library, "systemFolders").Reverse());
        while (stack.Count > 0)
        {
            var folder = stack.Pop();
            var path = Text(folder, "path");
            yield return Entry("libraryFolder", libraryName, string.IsNullOrEmpty(path) ? Text(folder, "name") : path, Text(folder, "subtype"), folder);
            foreach (var child in Array(folder, "folders").Reverse())
            {
                stack.Push(child);
            }
        }
    }

    private static IEnumerable<CatalogEntry> PortLinks(JsonObject root)
    {
        if (root["project"]?["network"]?["portLinks"] is not JsonArray links)
        {
            yield break;
        }

        foreach (var link in links.OfType<JsonArray>())
        {
            var ends = link.Select(e => e?.ToString() ?? string.Empty).ToList();
            yield return Entry("portLink", null, string.Join(" <-> ", ends), null, new JsonObject
            {
                ["name"] = string.Join(" <-> ", ends),
                ["ports"] = new JsonArray(ends.Select(e => (JsonNode)e).ToArray())
            });
        }
    }
}
