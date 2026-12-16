// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// Operations kinds, list and get: every object kind of <see cref="ObjectCatalog"/> addressed like in the Openness
/// tools, with name selection (name, JSON array, wildcard), detail, field projection and paging.
/// </summary>
internal static class ReaderObjects
{
    private const int DefaultListItems = 200;
    private const int DefaultGetItems = 20;
    private const int MaxSummaryText = 160;

    /// <summary>Keys that hold large binary or style data; summary and interface leave them out.</summary>
    private static readonly HashSet<string> BulkKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "data", "templates", "raw", "parameters"
    };

    /// <summary>kinds: every object kind with area, Openness equivalent and the number of objects in this file.</summary>
    public static JsonObject Kinds(JsonObject root, ReaderRequest request)
    {
        var device = request.Text("device");
        var kinds = new JsonArray();
        foreach (var kind in ObjectCatalog.Kinds)
        {
            kinds.Add(new JsonObject
            {
                ["objectKind"] = kind.Name,
                ["area"] = kind.Area,
                ["count"] = ObjectCatalog.Objects(root, kind, device).Count(),
                ["openness"] = kind.Openness,
                ["description"] = kind.Description
            });
        }

        return new JsonObject { ["kinds"] = kinds };
    }

    /// <summary>list: the objects of one kind as summaries (scalar fields and counts), paged.</summary>
    public static JsonObject List(JsonObject root, ReaderRequest request)
    {
        var kind = ObjectCatalog.Require(request.Text("objectKind"));
        var entries = Select(root, kind, request, required: false);
        var fields = FieldProjection.Parse(request.Text("fields"));
        var result = Page(entries, request, DefaultListItems, kind, e => fields?.Apply(Summary(e)) ?? Summary(e));
        fields?.Report(result);
        return result;
    }

    /// <summary>get: the objects of one kind in detail (summary, interface or full), paged.</summary>
    public static JsonObject Get(JsonObject root, ReaderRequest request)
    {
        var kind = ObjectCatalog.Require(request.Text("objectKind"));
        if (request.Text("name") == null)
        {
            throw new ReaderArgumentException("get needs name: one name, a JSON array of names or a wildcard (list shows the names).");
        }

        var detail = request.Text("detail") ?? "full";
        if (detail != "full" && detail != "interface" && detail != "summary")
        {
            throw new ReaderArgumentException("detail must be summary, interface or full, not '" + detail + "'.");
        }

        var entries = Select(root, kind, request, required: true);
        var fields = FieldProjection.Parse(request.Text("fields"));
        var include = Include(request.Text("include"));
        var result = Page(entries, request, DefaultGetItems, kind, e =>
        {
            var node = Detail(root, e, detail, request, include);
            return fields?.Apply(node) ?? node;
        });
        result["detail"] = detail;
        fields?.Report(result);
        return result;
    }

    /// <summary>The objects of the kind that name (required) and device select; NOT_FOUND names other kinds with the name.</summary>
    internal static List<CatalogEntry> SelectEntries(JsonObject root, CatalogKind kind, ReaderRequest request)
    {
        if (request.Text("name") == null)
        {
            throw new ReaderArgumentException("name is required: one name, a JSON array of names or a wildcard (list shows the names).");
        }

        return Select(root, kind, request, required: true, operation: "render");
    }

    /// <summary>The objects of the kind that match name and device; NOT_FOUND names other kinds that have the name.</summary>
    private static List<CatalogEntry> Select(JsonObject root, CatalogKind kind, ReaderRequest request, bool required, string operation = "get")
    {
        var device = request.Text("device");
        var all = ObjectCatalog.Objects(root, kind, device).ToList();
        var nameText = request.Text("name");
        if (nameText == null)
        {
            return all;
        }

        var names = NameSelector.Parse(nameText);
        var matches = all.Where(e => names.Matches(e.Name)).ToList();
        if (matches.Count > 0 || (!required && names.HasWildcard))
        {
            return matches;
        }

        throw NotFound(root, kind.Name, names, all.Select(e => e.Name), device, operation);
    }

    /// <summary>NOT_FOUND with the kinds that do have an object of that name.</summary>
    internal static ReaderNotFoundException NotFound(JsonObject root, string kind, NameSelector names, IEnumerable<string> available, string? device, string operation = "get")
    {
        var elsewhere = ObjectCatalog.FindByName(root, names, kind)
            .Where(e => operation != "render" || e.Kind == "screen" || e.Kind == "faceplate")
            .Take(8)
            .ToList();
        var message = "No " + kind + " '" + names.Text + "'" + (device == null ? string.Empty : " in '" + device + "'") + ".";
        if (elsewhere.Count > 0)
        {
            message += " Found as: " + string.Join("; ", elsewhere.Select(e => e.Kind + " '" + e.Name + "'" + (e.Owner == null ? string.Empty : " (" + e.Owner + ")")))
                + ". " + (operation == "render" ? "Draw" : "Read") + " it with TiaProjectFile(" + operation + ") with objectKind=" + elsewhere[0].Kind
                + " and name=" + elsewhere[0].Name + ".";
        }
        else
        {
            message += " Available: " + ReaderOperations.Join(available) + ".";
        }

        return new ReaderNotFoundException(message);
    }

    private static JsonObject Page(List<CatalogEntry> entries, ReaderRequest request, int defaultMax, CatalogKind kind, Func<CatalogEntry, JsonNode> render)
    {
        var maxItems = (int)request.Number("maxItems", defaultMax, 1, 100000);
        var offset = Cursor(request.Text("cursor"), entries.Count);
        var page = entries.Skip(offset).Take(maxItems).ToList();
        var result = new JsonObject
        {
            ["objectKind"] = kind.Name,
            ["count"] = entries.Count,
            ["offset"] = offset,
            ["returned"] = page.Count,
            ["items"] = new JsonArray(page.Select(render).ToArray())
        };
        if (offset + page.Count < entries.Count)
        {
            result["nextCursor"] = (offset + page.Count).ToString(CultureInfo.InvariantCulture);
        }

        var nameText = request.Text("name");
        if (nameText != null)
        {
            var missing = NameSelector.Parse(nameText).Missing(entries.Select(e => e.Name)).ToArray();
            if (missing.Length > 0)
            {
                result["missing"] = new JsonArray(missing.Select(m => (JsonNode)m).ToArray());
            }
        }

        return result;
    }

    internal static int Cursor(string? cursor, int count)
    {
        if (cursor == null)
        {
            return 0;
        }

        if (!int.TryParse(cursor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) || offset < 0)
        {
            throw new ReaderArgumentException("cursor must be the nextCursor of an earlier result, not '" + cursor + "'.");
        }

        return Math.Min(offset, count);
    }

    /// <summary>A compact view: name, owner, folder, the scalar fields (short texts) and the counts of the arrays.</summary>
    internal static JsonObject Summary(CatalogEntry entry)
    {
        var result = Header(entry);
        if (entry.Node is not JsonObject item)
        {
            return result;
        }

        foreach (var pair in item)
        {
            if (result.ContainsKey(pair.Key) || BulkKeys.Contains(pair.Key))
            {
                continue;
            }

            switch (pair.Value)
            {
                case JsonArray array:
                    // instances next to instanceCount: the object already carries the count under its own name.
                    if (!(pair.Key.EndsWith('s') && item.ContainsKey(pair.Key[..^1] + "Count")))
                    {
                        result[pair.Key + "Count"] = array.Count;
                    }

                    break;
                case JsonObject obj when IsMultilingual(obj):
                    if (obj.Count > 0)
                    {
                        result[pair.Key] = obj.DeepClone();
                    }

                    break;
                case JsonValue value when value.TryGetValue<string>(out var text):
                    result[pair.Key] = text.Length > MaxSummaryText ? text.Substring(0, MaxSummaryText) + "..." : text;
                    break;
                case JsonValue value:
                    result[pair.Key] = value.DeepClone();
                    break;
            }
        }

        if (entry.Kind == "libraryType")
        {
            result["typeKind"] = LibraryTypeKind(ObjectCatalog.Text(item, "type"), ObjectCatalog.Text(item, "category"));
        }

        if (entry.Kind == "screen" && ObjectCatalog.Text(item, "kind") is { } screenKind)
        {
            result["screenKind"] = screenKind;
        }

        return result;
    }

    private static JsonObject Header(CatalogEntry entry)
    {
        var header = new JsonObject { ["name"] = entry.Name };
        if (entry.Owner != null)
        {
            header["owner"] = entry.Owner;
        }

        if (entry.Folder != null)
        {
            header["folder"] = entry.Folder;
        }

        return header;
    }

    /// <summary>A map of culture names to texts ({"de-DE": "..."}).</summary>
    private static bool IsMultilingual(JsonObject obj)
    {
        return obj.All(p => p.Value is JsonValue v && v.TryGetValue<string>(out _) && (p.Key.Length == 5 && p.Key[2] == '-' || p.Key.All(char.IsDigit)));
    }

    /// <summary>The readable kind of a library type from the internal type name (Openness shows most as LibraryType).</summary>
    internal static string LibraryTypeKind(string? type, string? category)
    {
        if (category == "system")
        {
            return "system";
        }

        return type switch
        {
            "FaceplateLibraryTypeData" => "unifiedFaceplate",
            "ImageLibraryTypeData" => "graphic",
            "TextListLibraryTypeData" => "textList",
            "HmiScreenModuleTypeObjectData" => "classicFaceplate",
            "ScriptModuleLibraryTypeData" => "scriptModule",
            "HmiUdtTypeData" => "hmiUdt",
            "HmiStyleTypeData" => "style",
            "UserTypeDataByCopyTypeObject" => "plcDataType",
            "CodeBlockDataByCopyTypeObject" => "block",
            null => "unknown",
            _ => type.EndsWith("Data", StringComparison.Ordinal) ? char.ToLowerInvariant(type[0]) + type.Substring(1, type.Length - 5) : type
        };
    }

    private static JsonNode Detail(JsonObject root, CatalogEntry entry, string detail, ReaderRequest request, HashSet<string> include)
    {
        if (entry.Kind == "faceplate")
        {
            return FaceplateView.Build(root, entry, detail, request, include);
        }

        if (detail == "summary")
        {
            return Summary(entry);
        }

        var node = entry.Node.DeepClone();
        if (node is JsonObject item)
        {
            if (detail == "interface")
            {
                // The definition without bulk data: a block without networks, a graphic without its image data.
                item.Remove("networks");
                foreach (var key in BulkKeys)
                {
                    item.Remove(key);
                }
            }

            if (entry.Kind == "libraryType")
            {
                item["typeKind"] = LibraryTypeKind(ObjectCatalog.Text(item, "type"), ObjectCatalog.Text(item, "category"));
            }

            if (entry.Owner != null && !item.ContainsKey("owner"))
            {
                item["owner"] = entry.Owner;
            }

            ScriptText.AddResolved(item);
        }

        return node;
    }

    private static HashSet<string> Include(string? text)
    {
        return new HashSet<string>(SplitList(text, "include") ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
    }

    internal static List<string>? SplitList(string? text, string argument)
    {
        if (text == null)
        {
            return null;
        }

        IEnumerable<string> parts;
        if (text.TrimStart().StartsWith('['))
        {
            try
            {
                parts = ((JsonNode.Parse(text) as JsonArray) ?? new JsonArray()).Select(n => n?.ToString() ?? string.Empty).ToList();
            }
            catch (JsonException ex)
            {
                throw new ReaderArgumentException(argument + " is no JSON array of strings: " + ex.Message);
            }
        }
        else
        {
            parts = text.Split(',');
        }

        var list = parts.Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        return list.Count == 0 ? null : list;
    }
}
