// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenPEData;
using OpenPEData.Projects.Tia;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// Operation search: finds a text or a regular expression in every string of the blocks, tag tables, data types,
/// screens and HMI tag tables (names, comments, code, addresses, texts, scripts) and reports where each hit is.
/// </summary>
internal static class ReaderSearch
{
    /// <summary>The kinds of objects search and compare walk, in the order of their results.</summary>
    internal static readonly string[] Kinds = { "block", "tagTable", "dataType", "screen", "hmiTagTable" };

    private const int DefaultMaxHits = 200;

    private const int MaxTextLength = 300;

    /// <summary>Identifiers of the file format: no text a person wrote, so no hit is reported in them.</summary>
    private static readonly HashSet<string> SkippedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "guid", "uid", "refId", "memberId", "id", "typeGuid", "versionGuid", "data", "raw", "key"
    };

    /// <summary>Kinds that search leaves out unless kinds names them, with the reason.</summary>
    internal static readonly IReadOnlyDictionary<string, string> NotSearchedByDefault = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["plcTag"] = "covered by tagTable",
        ["hmiTag"] = "covered by hmiTagTable",
        ["libraryTypeVersion"] = "covered by libraryType and faceplate",
        ["typeInstance"] = "covered by block and screen",
        ["libraryFolder"] = "folder names only",
        ["graphic"] = "image data; name it in kinds to search graphic names",
        ["style"] = "style values and render templates; name it in kinds to search them",
        ["device"] = "covered by deviceItem; name it in kinds to search device parameters"
    };

    public static JsonObject Run(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var pattern = request.Text("pattern")
            ?? throw new ReaderArgumentException("search needs pattern: the text or regular expression to find.");
        var isRegex = request.Flag("regex");
        var matcher = BuildMatcher(pattern, isRegex);
        var maxHits = (int)request.Number("maxItems", DefaultMaxHits, 1, 100000);
        var device = request.Text("device");
        var root = ReaderOperations.Root(project, cancellationToken);
        var (kinds, notSearched) = ParseKinds(request.Text("kinds"));

        if (device != null && !ObjectCatalog.Kinds.Any(k => ObjectCatalog.Objects(root, k, device).Any(e => e.Owner != null)))
        {
            throw new ReaderNotFoundException(
                "No device, PLC, HMI or library '" + device + "'. Devices: "
                + ReaderOperations.Join(ObjectCatalog.Array(root, "project.devices").Select(d => ObjectCatalog.Text(d, "name") ?? string.Empty)) + ".");
        }

        var offset = ReaderObjects.Cursor(request.Text("cursor"), int.MaxValue);
        var hits = new JsonArray();
        var hitCount = 0;
        var objectCount = 0;
        var searched = 0;
        var perKind = new JsonObject();
        foreach (var kind in kinds)
        {
            var kindHits = 0;
            foreach (var entry in ObjectCatalog.Objects(root, kind, device))
            {
                cancellationToken.ThrowIfCancellationRequested();
                searched++;
                var before = hitCount;
                void Report(string path, int line, string text)
                {
                    hitCount++;
                    if (hitCount <= offset || hits.Count >= maxHits)
                    {
                        return;
                    }

                    var hit = new JsonObject { ["device"] = entry.Owner, ["kind"] = kind.Name, ["object"] = entry.Name };
                    if (!string.IsNullOrEmpty(entry.Folder))
                    {
                        hit["group"] = entry.Folder;
                    }

                    hit["path"] = path;
                    if (line > 0)
                    {
                        hit["line"] = line;
                    }

                    hit["text"] = text.Length > MaxTextLength ? text.Substring(0, MaxTextLength) + "..." : text;
                    hits.Add(hit);
                }

                // The name itself counts as a hit (a faceplate, alarm or role found by its name).
                if (matcher(entry.Name))
                {
                    Report("name", 0, entry.Name);
                }

                Walk(entry.Node, string.Empty, matcher, (path, line, text) =>
                {
                    if (path != "name")
                    {
                        Report(path, line, text);
                    }
                });
                if (hitCount > before)
                {
                    objectCount++;
                    kindHits += hitCount - before;
                }
            }

            if (kindHits > 0)
            {
                perKind[kind.Name] = kindHits;
            }
        }

        var result = new JsonObject
        {
            ["pattern"] = pattern,
            ["regex"] = isRegex,
            ["searchedKinds"] = new JsonArray(kinds.Select(k => (JsonNode)k.Name).ToArray()),
            ["notSearchedKinds"] = new JsonArray(notSearched.Select(n => (JsonNode)new JsonObject { ["kind"] = n.Kind, ["reason"] = n.Reason }).ToArray()),
            ["searchedObjects"] = searched,
            ["hitCount"] = hitCount,
            ["objectCount"] = objectCount,
            ["hitsByKind"] = perKind,
            ["truncated"] = hitCount > offset + hits.Count,
            ["hits"] = hits
        };
        if (hitCount > offset + hits.Count)
        {
            result["nextCursor"] = (offset + hits.Count).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return result;
    }

    private static Func<string, bool> BuildMatcher(string pattern, bool isRegex)
    {
        if (!isRegex)
        {
            return text => text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
        }

        Regex regex;
        try
        {
            regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        }
        catch (ArgumentException ex)
        {
            throw new ReaderArgumentException("pattern is no valid regular expression: " + ex.Message);
        }

        return text =>
        {
            try
            {
                return regex.IsMatch(text);
            }
            catch (RegexMatchTimeoutException)
            {
                throw new ReaderArgumentException("The regular expression takes too long on one text; simplify pattern.");
            }
        };
    }

    private static (List<CatalogKind> Kinds, List<(string Kind, string Reason)> NotSearched) ParseKinds(string? text)
    {
        var given = ReaderObjects.SplitList(text, "kinds");
        if (given == null)
        {
            return (
                ObjectCatalog.Kinds.Where(k => !NotSearchedByDefault.ContainsKey(k.Name)).ToList(),
                NotSearchedByDefault.Select(p => (p.Key, p.Value)).ToList());
        }

        var kinds = new List<CatalogKind>();
        foreach (var entry in given)
        {
            var kind = ObjectCatalog.Find(entry)
                ?? throw new ReaderArgumentException("Unknown kind '" + entry + "'. Kinds: " + ObjectCatalog.KindNames() + ".");
            if (!kinds.Contains(kind))
            {
                kinds.Add(kind);
            }
        }

        return (kinds, ObjectCatalog.Kinds.Where(k => !kinds.Contains(k)).Select(k => (k.Name, "not in kinds")).ToList());
    }

    private static void Walk(JsonNode? node, string path, Func<string, bool> matcher, Action<string, int, string> report)
    {
        switch (node)
        {
            case JsonObject item:
                foreach (var pair in item)
                {
                    if (!SkippedKeys.Contains(pair.Key))
                    {
                        Walk(pair.Value, path.Length == 0 ? pair.Key : path + "." + pair.Key, matcher, report);
                    }
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    Walk(array[i], path + "[" + ElementLabel(array[i], i) + "]", matcher, report);
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                if (text.IndexOf('\n') < 0)
                {
                    if (matcher(text))
                    {
                        report(path, 0, text);
                    }

                    break;
                }

                var lines = text.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].TrimEnd('\r');
                    if (matcher(line))
                    {
                        report(path, i + 1, line.Trim());
                    }
                }

                break;
        }
    }

    /// <summary>The name (or interface section) of an array element when it has one, else its index property, else its position.</summary>
    internal static string ElementLabel(JsonNode? element, int position)
    {
        if (element is JsonObject item)
        {
            foreach (var key in new[] { "name", "section", "version", "property" })
            {
                if (item[key] is JsonValue name && name.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }

            if (item["index"] is JsonValue index && index.GetValueKind() == JsonValueKind.Number)
            {
                return index.ToJsonString();
            }
        }

        return position.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
