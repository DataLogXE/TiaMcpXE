// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;

namespace TiaMcpXE.UI;

/// <summary>One selectable color scheme: the base tokens; translucent surfaces are derived in <see cref="UiThemes.Apply"/>.</summary>
internal sealed class UiTheme
{
    public UiTheme(string id, string name, bool isDark, IDictionary<string, string> colors)
    {
        Id = id;
        Name = name;
        IsDark = isDark;
        Colors = colors.ToDictionary(c => c.Key, c => (MediaColor)ColorConverter.ConvertFromString(c.Value));
    }

    public UiTheme(string id, string name, bool isDark, IDictionary<string, MediaColor> colors)
    {
        Id = id;
        Name = name;
        IsDark = isDark;
        Colors = new Dictionary<string, MediaColor>(colors);
    }

    public string Id { get; }

    public string Name { get; }

    public bool IsDark { get; }

    /// <summary>Token name without prefix (e.g. "Surface") → color.</summary>
    public IReadOnlyDictionary<string, MediaColor> Colors { get; }

    /// <summary>The display name (drop-down text search and screen readers).</summary>
    public override string ToString() => Name;
}

/// <summary>
/// The built-in color schemes of the UI. XAML references the tokens as DynamicResource (<c>Color.*</c>, <c>Brush.*</c>),
/// so <see cref="Apply"/> switches the whole UI at runtime; the choice is stored per user.
/// </summary>
internal static class UiThemes
{
    /// <summary>Tokens that exist as both <c>Color.X</c> and <c>Brush.X</c>.</summary>
    private static readonly string[] BaseTokens =
    {
        "WindowBgSolid", "Surface", "SurfaceRaised", "SurfaceInset", "Selection", "Border", "BorderSubtle",
        "Text", "TextMuted", "Accent", "Link", "ScrollTrack", "ScrollThumb", "ScrollThumbHover",
    };

    /// <summary>Tokens that exist only as <c>Brush.X</c>.</summary>
    private static readonly string[] BrushOnlyTokens = { "Hover", "Success", "Warning", "Error", "Info" };

    public const string DefaultId = "graphite";

    public static readonly IReadOnlyList<UiTheme> All = new[]
    {
        new UiTheme("graphite", "Graphite", true, new Dictionary<string, string>
        {
            ["WindowBgSolid"] = "#17181C", ["Surface"] = "#1C1D22", ["SurfaceRaised"] = "#24262C", ["SurfaceInset"] = "#131418",
            ["Selection"] = "#253033", ["Border"] = "#2F3138", ["BorderSubtle"] = "#26282E", ["Hover"] = "#202227",
            ["Text"] = "#E8E9EC", ["TextMuted"] = "#9A9DA6", ["Accent"] = "#5FB3B0", ["Link"] = "#7FA8D8",
            ["ScrollTrack"] = "#17181C", ["ScrollThumb"] = "#3A3D45", ["ScrollThumbHover"] = "#4A4E57",
            ["Success"] = "#6CC58F", ["Warning"] = "#D6B25E", ["Error"] = "#E07B7B", ["Info"] = "#7D808A",
        }),
        new UiTheme("slate", "Slate", true, new Dictionary<string, string>
        {
            ["WindowBgSolid"] = "#161A21", ["Surface"] = "#1B2029", ["SurfaceRaised"] = "#232A35", ["SurfaceInset"] = "#12161C",
            ["Selection"] = "#22324A", ["Border"] = "#2E3643", ["BorderSubtle"] = "#262D38", ["Hover"] = "#1F2530",
            ["Text"] = "#E4E8EE", ["TextMuted"] = "#96A0AE", ["Accent"] = "#7AA2D6", ["Link"] = "#8FB4E3",
            ["ScrollTrack"] = "#161A21", ["ScrollThumb"] = "#38414F", ["ScrollThumbHover"] = "#47525F",
            ["Success"] = "#6CC58F", ["Warning"] = "#D6B25E", ["Error"] = "#E07B7B", ["Info"] = "#7F8A98",
        }),
        new UiTheme("frost", "Frost", true, new Dictionary<string, string>
        {
            ["WindowBgSolid"] = "#2B303B", ["Surface"] = "#2E3440", ["SurfaceRaised"] = "#3B4252", ["SurfaceInset"] = "#272C36",
            ["Selection"] = "#3E4A5C", ["Border"] = "#434C5E", ["BorderSubtle"] = "#394050", ["Hover"] = "#343B48",
            ["Text"] = "#ECEFF4", ["TextMuted"] = "#A3ACBC", ["Accent"] = "#88C0D0", ["Link"] = "#81A1C1",
            ["ScrollTrack"] = "#2B303B", ["ScrollThumb"] = "#4C566A", ["ScrollThumbHover"] = "#5A657B",
            ["Success"] = "#A3BE8C", ["Warning"] = "#EBCB8B", ["Error"] = "#D2737D", ["Info"] = "#8A93A3",
        }),
        new UiTheme("sand", "Sand", true, new Dictionary<string, string>
        {
            ["WindowBgSolid"] = "#1A1816", ["Surface"] = "#201E1B", ["SurfaceRaised"] = "#2A2723", ["SurfaceInset"] = "#151311",
            ["Selection"] = "#3A3025", ["Border"] = "#35312C", ["BorderSubtle"] = "#2C2925", ["Hover"] = "#25221F",
            ["Text"] = "#ECE6DD", ["TextMuted"] = "#A39A8E", ["Accent"] = "#C9A46A", ["Link"] = "#D1B07C",
            ["ScrollTrack"] = "#1A1816", ["ScrollThumb"] = "#45403A", ["ScrollThumbHover"] = "#555049",
            ["Success"] = "#8DBF7A", ["Warning"] = "#D9B25B", ["Error"] = "#D9786B", ["Info"] = "#8F877C",
        }),
        CreateWindowsTheme(),
        new UiTheme("light", "Light", false, new Dictionary<string, string>
        {
            ["WindowBgSolid"] = "#F3F4F6", ["Surface"] = "#FFFFFF", ["SurfaceRaised"] = "#EEF0F3", ["SurfaceInset"] = "#F8F9FA",
            ["Selection"] = "#DCEBEC", ["Border"] = "#D5D9DF", ["BorderSubtle"] = "#E3E6EA", ["Hover"] = "#ECEFF2",
            ["Text"] = "#1D2127", ["TextMuted"] = "#5E6670", ["Accent"] = "#1F7F86", ["Link"] = "#2D6CB0",
            ["ScrollTrack"] = "#F3F4F6", ["ScrollThumb"] = "#C3C8CF", ["ScrollThumbHover"] = "#A9AFB8",
            ["Success"] = "#2E8B57", ["Warning"] = "#A87B12", ["Error"] = "#C2413A", ["Info"] = "#6B7380",
        }),
    };

    /// <summary>
    /// The standard WPF/Windows look: built from <see cref="SystemColors"/> (window, control, highlight, gray text),
    /// so it follows the Windows color settings, including high contrast.
    /// </summary>
    private static UiTheme CreateWindowsTheme()
    {
        var window = SystemColors.WindowColor;
        var highlight = SystemColors.HighlightColor;
        return new UiTheme("windows", "Windows", false, new Dictionary<string, MediaColor>
        {
            ["WindowBgSolid"] = window,
            ["Surface"] = SystemColors.ControlColor,
            ["SurfaceRaised"] = SystemColors.ControlLightColor,
            ["SurfaceInset"] = window,
            ["Selection"] = Blend(window, highlight, 0.22),
            ["Border"] = SystemColors.ControlDarkColor,
            ["BorderSubtle"] = SystemColors.ControlLightColor,
            ["Hover"] = Blend(window, highlight, 0.10),
            ["Text"] = SystemColors.WindowTextColor,
            ["TextMuted"] = SystemColors.GrayTextColor,
            ["Accent"] = highlight,
            ["Link"] = SystemColors.HotTrackColor,
            ["ScrollTrack"] = SystemColors.ControlColor,
            ["ScrollThumb"] = SystemColors.ControlDarkColor,
            ["ScrollThumbHover"] = SystemColors.ControlDarkDarkColor,
            ["Success"] = MediaColor.FromRgb(0x10, 0x7C, 0x10),
            ["Warning"] = MediaColor.FromRgb(0x9D, 0x5D, 0x00),
            ["Error"] = MediaColor.FromRgb(0xC4, 0x2B, 0x1C),
            ["Info"] = SystemColors.GrayTextColor,
        });
    }

    private static MediaColor Blend(MediaColor background, MediaColor color, double amount) =>
        MediaColor.FromRgb(
            (byte)(background.R + (color.R - background.R) * amount),
            (byte)(background.G + (color.G - background.G) * amount),
            (byte)(background.B + (color.B - background.B) * amount));

    /// <summary>Raised after <see cref="Apply"/> so code-created brushes can be rebuilt.</summary>
    public static event EventHandler ThemeChanged;

    public static UiTheme Current { get; private set; }

    private static string SettingsPath => TiaMcpXE.Bridge.TiaMcpUserData.FilePath("ui-theme.txt");

    public static UiTheme Find(string id) =>
        All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The stored scheme, or the default when none (or an unknown one) is stored.</summary>
    public static UiTheme LoadSaved()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                return Find(File.ReadAllText(SettingsPath).Trim()) ?? Find(DefaultId);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not read the UI color scheme: " + ex.Message);
        }

        return Find(DefaultId);
    }

    /// <summary>Writes all color tokens of <paramref name="theme"/> into the application resources.</summary>
    public static void Apply(UiTheme theme, bool save)
    {
        var resources = Application.Current.Resources;
        foreach (var token in BaseTokens)
        {
            var color = theme.Colors[token];
            resources["Color." + token] = color;
            resources["Brush." + token] = Frozen(color);
        }

        foreach (var token in BrushOnlyTokens)
        {
            resources["Brush." + token] = Frozen(theme.Colors[token]);
        }

        var accent = theme.Colors["Accent"];
        var error = theme.Colors["Error"];
        var link = theme.Colors["Link"];
        resources["Brush.AccentSurface"] = Frozen(accent, 0x1F);
        resources["Brush.AccentSurfaceHover"] = Frozen(accent, 0x2E);
        resources["Brush.AccentBorder"] = Frozen(accent, 0x4D);
        resources["Brush.ErrorSurface"] = Frozen(error, 0x1A);
        resources["Brush.ErrorBorder"] = Frozen(error, 0x59);
        resources["Brush.ErrorChip"] = Frozen(error, 0x33);
        resources["Brush.InfoSurface"] = Frozen(link, 0x14);
        resources["Brush.InfoBorder"] = Frozen(link, 0x4D);

        Current = theme;
        if (save)
        {
            Save(theme);
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void Save(UiTheme theme)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            File.WriteAllText(SettingsPath, theme.Id);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not store the UI color scheme: " + ex.Message);
        }
    }

    private static SolidColorBrush Frozen(MediaColor color, byte alpha = 0xFF)
    {
        var brush = new SolidColorBrush(MediaColor.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
}
