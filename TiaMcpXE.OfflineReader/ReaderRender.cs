// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using OpenPEData.Projects.Tia.Rendering;
using OpenPEData.Projects.Tia.Rendering.Elements;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// render: screens (WinCC Unified and Classic) and Unified faceplate types as SVG images, drawn by the renderer of
/// OpenPEData from the saved project (values from the project, not from a runtime). Each image is written to
/// <c>targetPath</c> (a file of the same name there is replaced); with inline the SVG text is in the result as well,
/// with elements the items as the renderer placed them (name, type, position, members of groups and containers).
/// </summary>
internal static class ReaderRender
{
    private const int MaxImages = 50;
    private const int MaxInlineChars = 200000;

    public static JsonObject Run(JsonObject root, ReaderRequest request)
    {
        var kindName = request.Text("objectKind") ?? throw new ReaderArgumentException("objectKind is required: screen or faceplate.");
        var kind = ObjectCatalog.Require(kindName);
        if (kind.Name != "screen" && kind.Name != "faceplate")
        {
            throw new ReaderArgumentException("render draws objectKind screen or faceplate, not '" + kindName + "'.");
        }

        var targetPath = request.Text("targetPath") ?? throw new ReaderArgumentException("render needs targetPath, the folder for the images.");
        var entries = ReaderObjects.SelectEntries(root, kind, request);
        if (entries.Count > MaxImages)
        {
            throw new ReaderArgumentException("name selects " + entries.Count + " " + kind.Name + "s; render draws at most " + MaxImages
                + " per call. Narrow name or device.");
        }

        var options = new ImageOptions
        {
            Scale = Scale(request.Text("scale")),
            Language = request.Text("language"),
            RuntimeVisibility = request.Flag("runtimeVisibility"),
            InScreenWindow = request.Flag("inScreenWindow")
        };
        var version = request.Text("version");
        var inline = request.Flag("inline");
        var elements = request.Flag("elements");
        var elementProperties = request.Flag("elementProperties");
        var target = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(target);
        var renderer = new HmiRenderer(root);
        var items = new JsonArray();
        var failed = new JsonArray();
        var usedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            try
            {
                var screen = kind.Name == "screen"
                    ? renderer.LoadScreen(entry.Owner, entry.Name, options)
                    : renderer.LoadFaceplate(entry.Name, version, options);
                var svg = screen.Drawing.ToSvg(options.Scale);
                var file = Path.Combine(target, UniqueFileName(FileName(entry, kind.Name == "faceplate" ? version : null), usedFiles));
                var replaced = File.Exists(file);
                File.WriteAllText(file, svg, new UTF8Encoding(false));
                var node = new JsonObject
                {
                    ["name"] = entry.Name,
                    ["owner"] = entry.Owner,
                    ["file"] = file,
                    ["width"] = (int)Math.Ceiling(screen.Width * options.Scale),
                    ["height"] = (int)Math.Ceiling(screen.Height * options.Scale),
                    ["notRendered"] = new JsonArray(screen.NotRendered.Select(n => (JsonNode)n).ToArray())
                };
                if (replaced)
                {
                    node["replacedFile"] = true;
                }

                if (inline)
                {
                    node["svg"] = svg.Length <= MaxInlineChars
                        ? svg
                        : null;
                    if (svg.Length > MaxInlineChars)
                    {
                        node["svgNote"] = "The SVG has " + svg.Length + " characters (embedded images); read it from file.";
                    }
                }

                if (elements)
                {
                    node["elementCount"] = screen.Descendants().Count();
                    node["elements"] = new JsonArray(screen.Items.Select(i => (JsonNode)Element(i, elementProperties)).ToArray());
                }

                items.Add(node);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException && ex is not IOException
                && ex is not UnauthorizedAccessException)
            {
                // One object the renderer cannot draw must not cost the images of the others.
                var reason = ex is KeyNotFoundException || ex is InvalidOperationException
                    ? ex.Message
                    : ex.GetType().Name + ": " + ex.Message;
                failed.Add(new JsonObject { ["name"] = entry.Name, ["owner"] = entry.Owner, ["reason"] = reason });
            }
        }

        if (items.Count == 0 && failed.Count > 0)
        {
            throw new ReaderArgumentException("No image could be drawn: " + string.Join("; ", failed.Select(f => f!["name"] + ": " + f["reason"])));
        }

        return new JsonObject
        {
            ["objectKind"] = kind.Name,
            ["format"] = "svg",
            ["targetPath"] = target,
            ["count"] = items.Count,
            ["items"] = items,
            ["failed"] = failed,
            ["note"] = "Drawn from the saved project with design-time values (no runtime values); items in notRendered are drawn "
                + "as a frame with their name. A file of the same name in targetPath is replaced."
        };
    }

    private static double Scale(string? text)
    {
        if (text == null)
        {
            return 1;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) || scale < 0.1 || scale > 8)
        {
            throw new ReaderArgumentException("scale must be a number from 0.1 to 8, not '" + text + "'.");
        }

        return scale;
    }

    /// <summary>One item as the renderer placed it: name, type, position and size, and the items below it.</summary>
    private static JsonObject Element(ItemElement item, bool withProperties)
    {
        var node = new JsonObject { ["name"] = item.Name, ["type"] = item.Type };
        foreach (var (key, property) in new[] { ("left", "Left"), ("top", "Top"), ("width", "Width"), ("height", "Height") })
        {
            if (item.Properties[property] is JsonValue value && value.TryGetValue<double>(out var number))
            {
                node[key] = Math.Round(number, 2);
            }
        }

        if (item.Visual == null)
        {
            node["drawn"] = false;
        }

        if (withProperties)
        {
            node["properties"] = item.Properties.DeepClone();
        }

        if (item.Children.Count > 0)
        {
            node["children"] = new JsonArray(item.Children.Select(c => (JsonNode)Element(c, withProperties)).ToArray());
        }

        return node;
    }

    /// <summary>Two objects of one call never share a file: the second gets _2 before the extension.</summary>
    private static string UniqueFileName(string fileName, HashSet<string> used)
    {
        var candidate = fileName;
        for (var i = 2; !used.Add(candidate); i++)
        {
            candidate = Path.GetFileNameWithoutExtension(fileName) + "_" + i.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(fileName);
        }

        return candidate;
    }

    /// <summary>owner_name.svg (faceplate: name_version.svg) with characters a file name cannot hold replaced.</summary>
    private static string FileName(CatalogEntry entry, string? version)
    {
        var name = entry.Kind == "screen" && entry.Owner != null ? entry.Owner + "_" + entry.Name : entry.Name;
        if (version != null)
        {
            name += "_" + version;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            builder.Append(invalid.Contains(c) ? '_' : c);
        }

        return builder + ".svg";
    }
}
