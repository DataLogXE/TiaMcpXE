// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenPEData;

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
        "guid", "uid", "refId", "memberId", "id"
    };

    public static JsonObject Run(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var pattern = request.Text("pattern")
            ?? throw new ReaderArgumentException("search needs pattern: the text or regular expression to find.");
        var isRegex = request.Flag("regex");
        var matcher = BuildMatcher(pattern, isRegex);
        var kinds = ParseKinds(request.Text("kinds"));
        var maxHits = (int)request.Number("maxItems", DefaultMaxHits, 1, 100000);
        var device = request.Text("device");

        var content = project.GetContent(cancellationToken);
        var devices = content.Devices
            .Where(d => device == null
                || ReaderOperations.Same(d.Name, device)
                || d.Plcs.Any(p => ReaderOperations.Same(p.Name, device))
                || d.Hmis.Any(h => ReaderOperations.Same(h.Name, device)))
            .ToList();
        if (devices.Count == 0)
        {
            throw new ReaderNotFoundException(
                "No device, PLC or HMI '" + device + "'. Devices: " + ReaderOperations.Join(content.Devices.Select(d => d.Name)) + ".");
        }

        var hits = new JsonArray();
        var hitCount = 0;
        var objectCount = 0;
        var searched = 0;
        var perKind = new JsonObject();
        foreach (var kind in kinds)
        {
            var kindHits = 0;
            foreach (var (owner, name, item) in ReaderOperations.ContentObjects(devices, kind))
            {
                cancellationToken.ThrowIfCancellationRequested();
                searched++;
                var before = hitCount;
                var group = (item.Json as JsonObject)?["group"] is JsonValue g && g.TryGetValue<string>(out var groupText) ? groupText : null;
                Walk(item.Json, string.Empty, matcher, (path, line, text) =>
                {
                    hitCount++;
                    if (hits.Count >= maxHits)
                    {
                        return;
                    }

                    var hit = new JsonObject { ["device"] = owner, ["kind"] = kind, ["object"] = name };
                    if (!string.IsNullOrEmpty(group))
                    {
                        hit["group"] = group;
                    }

                    hit["path"] = path;
                    if (line > 0)
                    {
                        hit["line"] = line;
                    }

                    hit["text"] = text.Length > MaxTextLength ? text.Substring(0, MaxTextLength) + "..." : text;
                    hits.Add(hit);
                });
                if (hitCount > before)
                {
                    objectCount++;
                    kindHits += hitCount - before;
                }
            }

            if (kindHits > 0)
            {
                perKind[kind] = kindHits;
            }
        }

        return new JsonObject
        {
            ["pattern"] = pattern,
            ["regex"] = isRegex,
            ["searchedObjects"] = searched,
            ["hitCount"] = hitCount,
            ["objectCount"] = objectCount,
            ["hitsByKind"] = perKind,
            ["truncated"] = hitCount > hits.Count,
            ["hits"] = hits
        };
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

    private static string[] ParseKinds(string? text)
    {
        if (text == null)
        {
            return Kinds;
        }

        IEnumerable<string> given;
        if (text.StartsWith('['))
        {
            try
            {
                given = ((JsonNode.Parse(text) as JsonArray) ?? new JsonArray()).Select(n => n?.ToString() ?? string.Empty).ToList();
            }
            catch (JsonException ex)
            {
                throw new ReaderArgumentException("kinds is no JSON array of strings: " + ex.Message);
            }
        }
        else
        {
            given = text.Split(',');
        }

        var kinds = new List<string>();
        foreach (var entry in given.Select(k => k.Trim()).Where(k => k.Length > 0))
        {
            var kind = Kinds.FirstOrDefault(k => string.Equals(k, entry, StringComparison.OrdinalIgnoreCase))
                ?? throw new ReaderArgumentException("Unknown kind '" + entry + "'. Kinds: " + string.Join(", ", Kinds) + ".");
            if (!kinds.Contains(kind))
            {
                kinds.Add(kind);
            }
        }

        if (kinds.Count == 0)
        {
            throw new ReaderArgumentException("kinds is empty. Kinds: " + string.Join(", ", Kinds) + ".");
        }

        return kinds.ToArray();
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
            foreach (var key in new[] { "name", "section" })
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
