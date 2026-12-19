// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json.Nodes;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// get with objectKind faceplate: one Unified faceplate type in one answer, sized for a model. The selected version
/// (default version unless <c>version</c> is given) with interface, local tags, items, the script module and all scripts
/// (of the items and of the faceplate itself) as one flat list with codeResolved, the dependencies and the instances in the screens.
/// </summary>
internal static class FaceplateView
{
    private const int DefaultInstances = 50;

    public static JsonObject Build(JsonObject root, CatalogEntry entry, string detail, ReaderRequest request, HashSet<string> include)
    {
        var type = (JsonObject)entry.Node;
        var versions = ObjectCatalog.Array(type, "versions").ToList();
        var result = new JsonObject
        {
            ["name"] = entry.Name,
            ["folder"] = entry.Folder,
            ["library"] = entry.Owner,
            ["typeGuid"] = type["typeGuid"]?.DeepClone(),
            ["isObsolete"] = type["isObsolete"]?.DeepClone(),
            ["defaultVersion"] = type["defaultVersion"]?.DeepClone(),
            ["latestVersion"] = type["latestVersion"]?.DeepClone(),
            ["instanceCount"] = type["instanceCount"]?.DeepClone(),
            ["versions"] = new JsonArray(versions.Select(v => (JsonNode)new JsonObject
            {
                ["version"] = v["version"]?.DeepClone(),
                ["state"] = v["state"]?.DeepClone(),
                ["isDefault"] = v["isDefault"]?.DeepClone(),
                ["scripts"] = v["scripts"]?.DeepClone(),
                ["instances"] = (v["instances"] as JsonArray)?.Count ?? 0
            }).ToArray())
        };

        var wanted = request.Text("version");
        IEnumerable<JsonObject> selected;
        if (string.Equals(wanted, "all", StringComparison.OrdinalIgnoreCase))
        {
            selected = versions;
        }
        else
        {
            var name = wanted ?? ObjectCatalog.Text(type, "defaultVersion") ?? ObjectCatalog.Text(type, "latestVersion");
            var version = versions.FirstOrDefault(v => string.Equals(ObjectCatalog.Text(v, "version"), name, StringComparison.OrdinalIgnoreCase))
                ?? (wanted == null ? versions.LastOrDefault() : null);
            if (version == null)
            {
                throw new ReaderNotFoundException("Faceplate '" + entry.Name + "' has no version '" + wanted + "'. Versions: "
                    + ReaderOperations.Join(versions.Select(v => ObjectCatalog.Text(v, "version") ?? string.Empty)) + ".");
            }

            selected = new[] { version };
        }

        var includeKeys = request.Flag("includeKeys");
        var built = selected.Select(v => (JsonNode)Version(v, detail, includeKeys)).ToArray();
        if (built.Length == 1)
        {
            result["version"] = built[0];
        }
        else
        {
            result["versionDetails"] = new JsonArray(built);
        }

        if (detail != "summary" || include.Contains("instances"))
        {
            result["instances"] = Instances(type, request, include);
        }

        result["readNext"] = "Instances in a screen: get with objectKind screen and the screen name; where a member or tag is used: "
            + "search with pattern and kinds faceplate,screen.";
        return result;
    }

    private static JsonObject Version(JsonObject version, string detail, bool includeKeys)
    {
        var content = version["content"] as JsonObject;
        var node = new JsonObject
        {
            ["version"] = version["version"]?.DeepClone(),
            ["state"] = version["state"]?.DeepClone(),
            ["isDefault"] = version["isDefault"]?.DeepClone(),
            ["comment"] = version["comment"]?.DeepClone(),
            ["minimumTargetDeviceVersion"] = version["minimumTargetDeviceVersion"]?.DeepClone(),
            ["width"] = content?["width"]?.DeepClone(),
            ["height"] = content?["height"]?.DeepClone(),
            ["interface"] = content?["interface"]?.DeepClone(),
            ["localTags"] = version["localTags"]?.DeepClone(),
            ["unresolvedTags"] = version["unresolvedTags"]?.DeepClone(),
            ["dependsOn"] = version["dependsOn"]?.DeepClone(),
            ["usedBy"] = version["usedBy"]?.DeepClone()
        };

        var items = ObjectCatalog.Array(content, "items").ToList();
        var scripts = new JsonArray();
        var embedded = 0;
        foreach (var item in items)
        {
            var itemName = ObjectCatalog.Text(item, "name") ?? "?";
            foreach (var ev in ObjectCatalog.Array(item, "events"))
            {
                if (ObjectCatalog.Text(ev, "code") == null && !string.Equals(ObjectCatalog.Text(ev, "language"), "JavaScript", StringComparison.Ordinal))
                {
                    continue;
                }

                embedded++;
                scripts.Add(Script("item " + itemName, "event " + ObjectCatalog.Text(ev, "name"), ev));
            }

            foreach (var dyn in ObjectCatalog.Array(item, "dynamizations"))
            {
                if (ObjectCatalog.Text(dyn, "code") == null)
                {
                    continue;
                }

                embedded++;
                scripts.Add(Script("item " + itemName, "dynamization " + ObjectCatalog.Text(dyn, "property"), dyn));
            }
        }

        // The scripts of the faceplate itself: its events (e.g. OnLoaded) and the script dynamizations of its own
        // properties, which run on a change of the trigger tags or properties.
        foreach (var ev in ObjectCatalog.Array(content, "events"))
        {
            if (ObjectCatalog.Text(ev, "code") == null)
            {
                continue;
            }

            embedded++;
            scripts.Add(Script("faceplate", "event " + ObjectCatalog.Text(ev, "name"), ev));
        }

        foreach (var dyn in ObjectCatalog.Array(content, "dynamizations"))
        {
            if (ObjectCatalog.Text(dyn, "code") == null)
            {
                continue;
            }

            embedded++;
            scripts.Add(Script("faceplate", "dynamization " + ObjectCatalog.Text(dyn, "property"), dyn));
        }

        if (content?["scriptModule"] is JsonObject module && module["globalDefinitions"] is JsonObject definitions)
        {
            foreach (var pair in definitions)
            {
                if (pair.Value is JsonValue value && value.TryGetValue<string>(out var code) && !IsEmptyTemplate(code))
                {
                    scripts.Add(Script("scriptModule", "globalDefinitions." + pair.Key, new JsonObject { ["language"] = module["language"]?.DeepClone(), ["code"] = code }));
                }
            }
        }

        node["scripts"] = scripts;
        var inFile = version["scripts"] is JsonValue count && count.TryGetValue<long>(out var n) ? n : (long?)null;
        var counts = new JsonObject { ["inFile"] = inFile, ["listed"] = embedded, ["globalDefinitions"] = scripts.Count - embedded };
        var skipped = version["scriptsSkipped"] as JsonArray;
        if (skipped != null && skipped.Count > 0)
        {
            // The reader names each script it could not assign to the faceplate or one of its items, with the reason.
            counts["skipped"] = skipped.Count;
            counts["skippedScripts"] = skipped.DeepClone();
        }
        else if (inFile.HasValue && inFile.Value > embedded)
        {
            counts["skipped"] = inFile.Value - embedded;
            counts["note"] = "The file holds " + inFile.Value + " embedded scripts of this version; " + embedded + " are attached to the "
                + "faceplate or its items and listed. The TIA Portal editor shows the others.";
        }

        node["scriptCount"] = counts;
        node["itemCount"] = items.Count;
        switch (detail)
        {
            case "full":
                node["items"] = new JsonArray(items.Select(i => (JsonNode)Item(i, full: true, includeKeys)).ToArray());
                AddLayers(node, content, items, includeKeys);
                break;
            case "interface":
                node["items"] = new JsonArray(items.Select(i => (JsonNode)Item(i, full: false, includeKeys)).ToArray());
                break;
            default:
                node.Remove("localTags");
                node["scripts"] = new JsonArray(scripts.OfType<JsonObject>().Select(s => (JsonNode)new JsonObject
                {
                    ["source"] = s["source"]?.DeepClone(),
                    ["trigger"] = s["trigger"]?.DeepClone(),
                    ["lines"] = (ObjectCatalog.Text(s, "codeResolved") ?? string.Empty).Split('\n').Length
                }).ToArray());
                break;
        }

        return node;
    }

    /// <summary>The empty definition areas TIA Portal creates (comment lines only).</summary>
    private static bool IsEmptyTemplate(string code)
    {
        return code.Split('\n').Select(l => l.Trim()).All(l => l.Length == 0 || l.StartsWith("//", StringComparison.Ordinal));
    }

    /// <summary>One entry of scripts[]: where it is, what starts it, codeResolved (code only where the raw text differs).</summary>
    private static JsonObject Script(string source, string trigger, JsonObject script)
    {
        var node = new JsonObject
        {
            ["source"] = source,
            ["trigger"] = trigger,
            ["language"] = script["language"]?.DeepClone()
        };
        if (script["trigger"] is JsonObject triggeredBy && triggeredBy.Count > 0)
        {
            node["triggeredBy"] = triggeredBy.DeepClone();
        }

        ScriptText.SetCode(node, ObjectCatalog.Text(script, "code"));
        if (script["references"] is JsonObject references && references.Count > 0)
        {
            node["references"] = new JsonArray(references.Select(r => r.Value?.ToString()).Where(v => v != null).Distinct().Select(v => (JsonNode)v!).ToArray());
        }

        return node;
    }

    /// <summary>
    /// The layers that say something: those with items and those with an own name (TIA creates 32 named Layer_0 to
    /// Layer_31, in German Ebene_0 ...), with the hidden and the active layer; includeKeys gives all of them.
    /// </summary>
    private static void AddLayers(JsonObject node, JsonObject? content, List<JsonObject> items, bool includeKeys)
    {
        if (content?["layers"] is not JsonArray layers)
        {
            return;
        }

        if (includeKeys)
        {
            node["layers"] = layers.DeepClone();
            return;
        }

        var used = items
            .Select(i => i["layerIndex"] is JsonValue v && v.TryGetValue<int>(out var index) ? index : -1)
            .Where(i => i >= 0)
            .GroupBy(i => i)
            .ToDictionary(g => g.Key, g => g.Count());
        var shown = new JsonArray();
        for (var i = 0; i < layers.Count; i++)
        {
            var name = layers[i]?.ToString();
            // The default names depend on the editing language (Layer_3, Ebene_3 ...): <word>_<index>.
            var renamed = name == null || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[^_]+_" + i + "$");
            if (used.TryGetValue(i, out var itemCount) || renamed)
            {
                shown.Add(new JsonObject { ["index"] = i, ["name"] = name, ["items"] = itemCount });
            }
        }

        node["layers"] = shown;
        node["layerCount"] = layers.Count;
        foreach (var key in new[] { "hiddenLayers", "activeLayer" })
        {
            if (content[key] is { } value && !(value is JsonArray a && a.Count == 0))
            {
                node[key] = value.DeepClone();
            }
        }
    }

    /// <summary>An item without the script code (it is in scripts[]); interface detail keeps the geometry only.</summary>
    private static JsonObject Item(JsonObject item, bool full, bool includeKeys)
    {
        var node = new JsonObject
        {
            ["name"] = item["name"]?.DeepClone(),
            ["type"] = item["type"]?.DeepClone(),
            ["left"] = item["left"]?.DeepClone(),
            ["top"] = item["top"]?.DeepClone(),
            ["width"] = item["width"]?.DeepClone(),
            ["height"] = item["height"]?.DeepClone()
        };
        if (item["containedType"] is JsonValue contained)
        {
            node["containedType"] = contained.DeepClone();
        }

        if (!full)
        {
            return node;
        }

        // parts (sub-objects such as fonts with internal ids) and the internal ids of the properties only with includeKeys
        foreach (var key in new[] { "text", "tags", "properties", "parts", "interface", "layerIndex", "zIndex", "parent" })
        {
            if (key == "parts" && !includeKeys)
            {
                continue;
            }

            if (item[key] is { } value && !(value is JsonObject o && o.Count == 0) && !(value is JsonArray a && a.Count == 0))
            {
                var copy = value.DeepClone();
                if (key == "properties" && !includeKeys && copy is JsonObject properties)
                {
                    foreach (var internalKey in properties.Select(p => p.Key).Where(k => k.StartsWith("_", StringComparison.Ordinal)).ToList())
                    {
                        properties.Remove(internalKey);
                    }
                }

                node[key] = copy;
            }
        }

        var dynamizations = ObjectCatalog.Array(item, "dynamizations")
            .Select(d =>
            {
                var copy = (JsonObject)d.DeepClone();
                if (copy.Remove("code"))
                {
                    copy["script"] = "see scripts[]";
                }

                return (JsonNode)copy;
            })
            .ToArray();
        if (dynamizations.Length > 0)
        {
            node["dynamizations"] = new JsonArray(dynamizations);
        }

        var events = ObjectCatalog.Array(item, "events").Select(e => (JsonNode)new JsonObject
        {
            ["name"] = e["name"]?.DeepClone(),
            ["language"] = e["language"]?.DeepClone(),
            ["script"] = "see scripts[]"
        }).ToArray();
        if (events.Length > 0)
        {
            node["events"] = new JsonArray(events);
        }

        return node;
    }

    private static JsonObject Instances(JsonObject type, ReaderRequest request, HashSet<string> include)
    {
        var all = ObjectCatalog.Array(type, "instances").ToList();
        var max = (int)request.Number("maxInstances", DefaultInstances, 1, 100000);
        var withInterface = include.Contains("instanceInterface");
        var items = all.Take(max).Select(i =>
        {
            var node = new JsonObject
            {
                ["name"] = i["name"]?.DeepClone(),
                ["screen"] = i["screen"]?.DeepClone(),
                ["device"] = i["device"]?.DeepClone(),
                ["version"] = i["versionState"]?["version"]?.DeepClone(),
                ["outdated"] = i["versionState"]?["outdated"]?.DeepClone()
            };
            if (withInterface)
            {
                node["interface"] = i["interface"]?.DeepClone();
                node["usedTags"] = i["usedTags"]?.DeepClone();
                node["events"] = i["events"]?.DeepClone();
                ScriptText.AddResolved(node);
            }

            return (JsonNode)node;
        }).ToArray();
        var result = new JsonObject { ["count"] = all.Count, ["items"] = new JsonArray(items) };
        if (all.Count > max)
        {
            result["truncated"] = true;
            result["note"] = "maxInstances limits the list (default " + DefaultInstances + ").";
        }

        if (!withInterface)
        {
            result["hint"] = "include instanceInterface adds the interface values, used tags and event scripts of each instance.";
        }

        return result;
    }
}
