// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json.Nodes;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// fields of list and get: the parts of each object to keep. A field is a top-level key ("typeKind"), a path
/// ("version.scripts") or a key that only occurs deeper ("scripts" finds version.scripts); a deeper key is searched in
/// objects, not inside arrays, and every place it occurs is kept. name and owner always stay. Fields that matched in no
/// object are reported in <c>unknownFields</c> with the names that exist, instead of leaving an empty result unexplained.
/// </summary>
internal sealed class FieldProjection
{
    private const int MaxValidFields = 80;

    private readonly List<string> _fields;
    private readonly HashSet<string> _matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _available = new SortedSet<string>(Comparer<string>.Create((x, y) =>
    {
        // top-level names first, then the paths
        var depth = x.Count(c => c == '.').CompareTo(y.Count(c => c == '.'));
        return depth != 0 ? depth : string.CompareOrdinal(x, y);
    }));

    private FieldProjection(List<string> fields)
    {
        _fields = fields;
    }

    /// <summary>The projection of the fields argument (comma-separated or JSON array); null keeps everything.</summary>
    public static FieldProjection? Parse(string? text)
    {
        var list = ReaderObjects.SplitList(text, "fields");
        return list == null ? null : new FieldProjection(list);
    }

    public JsonNode Apply(JsonNode node)
    {
        if (node is not JsonObject item)
        {
            return node;
        }

        CollectNames(item, string.Empty, 0);
        var kept = new JsonObject();
        foreach (var key in new[] { "name", "owner" })
        {
            if (item[key] is { } value)
            {
                kept[key] = value.DeepClone();
            }
        }

        foreach (var field in _fields)
        {
            var paths = Find(item, field).ToList();
            if (paths.Count > 0)
            {
                _matched.Add(field);
            }

            foreach (var path in paths)
            {
                Set(kept, path, Get(item, path)!.DeepClone());
            }
        }

        return kept;
    }

    /// <summary>Adds unknownFields and validFields to the result when a field matched in none of the objects.</summary>
    public void Report(JsonObject result)
    {
        var unknown = _fields.Where(f => !_matched.Contains(f)).ToList();
        if (unknown.Count == 0 || result["returned"] is JsonValue returned && returned.GetValue<int>() == 0)
        {
            return;
        }

        result["unknownFields"] = new JsonArray(unknown.Select(f => (JsonNode)f).ToArray());
        result["validFields"] = new JsonArray(_available.Take(MaxValidFields).Select(f => (JsonNode)f).ToArray());
        result["fieldsHint"] = "fields takes top-level names, paths such as version.scripts or a name that occurs deeper; "
            + "validFields lists the names of these objects.";
    }

    /// <summary>The paths of a field in the object: the path itself, the top-level key, or every deeper object key.</summary>
    private static IEnumerable<string[]> Find(JsonObject item, string field)
    {
        if (field.Contains('.'))
        {
            var path = field.Split('.');
            if (Get(item, path) != null)
            {
                yield return Resolve(item, path);
            }

            yield break;
        }

        var top = Key(item, field);
        if (top != null)
        {
            yield return new[] { top };
            yield break;
        }

        foreach (var path in Deeper(item, field, new List<string>()))
        {
            yield return path;
        }
    }

    private static IEnumerable<string[]> Deeper(JsonObject node, string field, List<string> prefix)
    {
        foreach (var pair in node)
        {
            if (pair.Value is not JsonObject child)
            {
                continue;
            }

            prefix.Add(pair.Key);
            var key = Key(child, field);
            if (key != null)
            {
                yield return prefix.Append(key).ToArray();
            }
            else
            {
                foreach (var path in Deeper(child, field, prefix))
                {
                    yield return path;
                }
            }

            prefix.RemoveAt(prefix.Count - 1);
        }
    }

    /// <summary>The key of the object as it is written, matched without case; null when absent.</summary>
    private static string? Key(JsonObject node, string name)
    {
        return node.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The path with the keys as written in the object.</summary>
    private static string[] Resolve(JsonObject item, string[] path)
    {
        var result = new string[path.Length];
        JsonNode? current = item;
        for (var i = 0; i < path.Length; i++)
        {
            var node = (JsonObject)current!;
            result[i] = Key(node, path[i])!;
            current = node[result[i]];
        }

        return result;
    }

    private static JsonNode? Get(JsonObject item, string[] path)
    {
        JsonNode? current = item;
        foreach (var part in path)
        {
            if (current is not JsonObject node)
            {
                return null;
            }

            var key = Key(node, part);
            if (key == null)
            {
                return null;
            }

            current = node[key];
        }

        return current;
    }

    private static void Set(JsonObject target, string[] path, JsonNode value)
    {
        var node = target;
        for (var i = 0; i < path.Length - 1; i++)
        {
            if (node[path[i]] is not JsonObject child)
            {
                child = new JsonObject();
                node[path[i]] = child;
            }

            node = child;
        }

        node[path[path.Length - 1]] = value;
    }

    /// <summary>Top-level names and paths two levels deep, for validFields.</summary>
    private void CollectNames(JsonObject node, string prefix, int depth)
    {
        foreach (var pair in node)
        {
            var name = prefix + pair.Key;
            _available.Add(name);
            if (depth < 1 && pair.Value is JsonObject child)
            {
                CollectNames(child, name + ".", depth + 1);
            }
        }
    }
}
