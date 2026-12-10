// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// The names an argument selects: one name, a JSON array of names, each exact or with the wildcards * and ?.
/// Names compare without case.
/// </summary>
internal sealed class NameSelector
{
    private readonly List<(string Text, Regex? Pattern)> _entries;

    private NameSelector(string text, List<(string Text, Regex? Pattern)> entries)
    {
        Text = text;
        _entries = entries;
    }

    /// <summary>The names as given, for messages.</summary>
    public string Text { get; }

    public static NameSelector Parse(string text)
    {
        var names = new List<string>();
        if (text.StartsWith('['))
        {
            JsonNode? parsed;
            try
            {
                parsed = JsonNode.Parse(text);
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ReaderArgumentException("The list of names is no JSON array of strings: " + ex.Message);
            }

            foreach (var entry in (parsed as JsonArray) ?? new JsonArray())
            {
                var name = entry is JsonValue value && value.TryGetValue<string>(out var given) ? given.Trim() : null;
                if (string.IsNullOrEmpty(name))
                {
                    throw new ReaderArgumentException("The list of names must hold non-empty strings only.");
                }

                names.Add(name);
            }

            if (names.Count == 0)
            {
                throw new ReaderArgumentException("The list of names is empty.");
            }
        }
        else
        {
            names.Add(text);
        }

        var entries = names
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => (n, n.Contains('*') || n.Contains('?') ? Wildcard(n) : null))
            .ToList();
        return new NameSelector(string.Join(", ", names), entries);
    }

    /// <summary>True when one of the names has a wildcard.</summary>
    public bool HasWildcard => _entries.Any(e => e.Pattern != null);

    public bool Matches(string name)
    {
        return _entries.Any(e => Matches(e, name));
    }

    /// <summary>The given names and wildcards that none of the found names matches.</summary>
    public IEnumerable<string> Missing(IEnumerable<string> found)
    {
        var all = found.ToList();
        return _entries.Where(e => !all.Any(n => Matches(e, n))).Select(e => e.Text);
    }

    private static bool Matches((string Text, Regex? Pattern) entry, string name)
    {
        return entry.Pattern != null
            ? entry.Pattern.IsMatch(name)
            : string.Equals(entry.Text, name, StringComparison.OrdinalIgnoreCase);
    }

    private static Regex Wildcard(string text)
    {
        var pattern = "^" + Regex.Escape(text).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }
}
