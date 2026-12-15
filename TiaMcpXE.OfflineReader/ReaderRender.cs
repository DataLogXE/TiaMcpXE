// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using OpenPEData.Rendering;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// render: screens (WinCC Unified and Classic) and Unified faceplate types as SVG images, drawn by the renderer of
/// OpenPEData from the saved project (values from the project, not from a runtime). Each image is written to
/// <c>targetPath</c>; with inline the SVG text is in the result as well.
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
        var target = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(target);
        var renderer = new HmiRenderer(root);
        var items = new JsonArray();
        var failed = new JsonArray();
        foreach (var entry in entries)
        {
            try
            {
                var image = kind.Name == "screen"
                    ? renderer.RenderScreen(entry.Owner, entry.Name, options)
                    : renderer.RenderFaceplate(entry.Name, version, options);
                var file = Path.Combine(target, FileName(entry, kind.Name == "faceplate" ? version : null));
                image.Save(file);
                var node = new JsonObject
                {
                    ["name"] = entry.Name,
                    ["owner"] = entry.Owner,
                    ["file"] = file,
                    ["width"] = image.Width,
                    ["height"] = image.Height,
                    ["notRendered"] = new JsonArray(image.NotRendered.Select(n => (JsonNode)n).ToArray())
                };
                if (inline)
                {
                    node["svg"] = image.Svg.Length <= MaxInlineChars
                        ? image.Svg
                        : null;
                    if (image.Svg.Length > MaxInlineChars)
                    {
                        node["svgNote"] = "The SVG has " + image.Svg.Length + " characters (embedded images); read it from file.";
                    }
                }

                items.Add(node);
            }
            catch (Exception ex) when (ex is KeyNotFoundException || ex is InvalidOperationException)
            {
                failed.Add(new JsonObject { ["name"] = entry.Name, ["owner"] = entry.Owner, ["reason"] = ex.Message });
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
                + "as a frame with their name."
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
