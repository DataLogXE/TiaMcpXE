// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// The script text of WinCC Unified as the TIA Portal editor shows it, from the token text the reader decodes: internal
/// placeholders of global modules replaced by the module and member names, control characters before method names
/// removed. This text is always in <c>codeResolved</c>; the raw text stays in <c>code</c> only where it differs.
/// </summary>
internal static class ScriptText
{
    // #<id>:<n><Module>#<id>@GlobalReference.#<id>:<n><guid>#<Function>#_ScriptModuleLibraryVersionFunctionResolver_
    private static readonly Regex LibraryFunction = new Regex(
        @"#\d+:\d(?<module>[^#\s""'@]+)#\d+@GlobalReference\.#\d+:\d[0-9a-fA-F-]{36}#(?<function>[^#\s]+)#_ScriptModuleLibraryVersionFunctionResolver_",
        RegexOptions.CultureInvariant);

    // #<id>:<n><Module>#<id>@GlobalReference  (followed by .member)
    private static readonly Regex GlobalReference = new Regex(
        @"#\d+:\d(?<module>[^#\s""'@]+)#\d+@GlobalReference", RegexOptions.CultureInvariant);

    // import * as #<id>:<n><Module>@GlobalAlias from "<id>"
    private static readonly Regex ImportAlias = new Regex(
        @"import\s+\*\s+as\s+#\d+:\d(?<module>[^#\s""'@]+)@GlobalAlias\s+from\s+(?<quote>[""'])(?<source>[^""']*)\k<quote>",
        RegexOptions.CultureInvariant);

    // #<id>:<n><Module>@GlobalAlias anywhere else
    private static readonly Regex GlobalAlias = new Regex(
        @"#\d+:\d(?<module>[^#\s""'@]+)@GlobalAlias", RegexOptions.CultureInvariant);

    private static readonly Regex AnyPlaceholder = new Regex(@"#\d+:\d[^\s]*@Global\w+", RegexOptions.CultureInvariant);

    /// <summary>The resolved text; null when <paramref name="code"/> is null.</summary>
    public static string? Resolve(string? code)
    {
        if (code == null)
        {
            return null;
        }

        var text = RemoveControlCharacters(code);
        text = LibraryFunction.Replace(text, m => m.Groups["module"].Value + "." + m.Groups["function"].Value);
        text = GlobalReference.Replace(text, m => m.Groups["module"].Value);
        text = ImportAlias.Replace(text, m =>
        {
            var module = m.Groups["module"].Value;
            var source = m.Groups["source"].Value;
            // The source is an internal number in the file; the editor names the module.
            var shown = source.Length > 0 && source.All(char.IsDigit) ? module : source;
            return "import * as " + module + " from " + m.Groups["quote"].Value + shown + m.Groups["quote"].Value;
        });
        return GlobalAlias.Replace(text, m => m.Groups["module"].Value);
    }

    /// <summary>True when the resolved text still has an internal placeholder (a form not known yet).</summary>
    public static bool HasPlaceholder(string? text)
    {
        return text != null && AnyPlaceholder.IsMatch(text);
    }

    /// <summary>Removes C0 control characters except tab, line feed and carriage return.</summary>
    internal static string RemoveControlCharacters(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c >= ' ' || c == '\t' || c == '\n' || c == '\r')
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Puts the script text of a node in the form every caller can rely on: <c>codeResolved</c> always (the text as the TIA
    /// editor shows it); <c>code</c>, the raw text, only where it differs from it. Returns the node.
    /// </summary>
    public static JsonObject SetCode(JsonObject node, string? code)
    {
        if (code == null)
        {
            node.Remove("code");
            return node;
        }

        var resolved = Resolve(code)!;
        node["codeResolved"] = resolved;
        if (string.Equals(resolved, code, StringComparison.Ordinal))
        {
            node.Remove("code");
        }
        else
        {
            node["code"] = code;
        }

        return node;
    }

    /// <summary>
    /// Applies <see cref="SetCode"/> to every string "code" in a tree (scripts of items, events, dynamizations, global
    /// definitions) and returns how many scripts it found.
    /// </summary>
    public static int AddResolved(JsonNode? node)
    {
        var found = 0;
        switch (node)
        {
            case JsonObject item:
                foreach (var pair in item.ToList())
                {
                    found += AddResolved(pair.Value);
                }

                if (item["code"] is JsonValue code && code.TryGetValue<string>(out var text) && !item.ContainsKey("codeResolved"))
                {
                    SetCode(item, text);
                    found++;
                }

                break;
            case JsonArray array:
                foreach (var element in array)
                {
                    found += AddResolved(element);
                }

                break;
        }

        return found;
    }
}
