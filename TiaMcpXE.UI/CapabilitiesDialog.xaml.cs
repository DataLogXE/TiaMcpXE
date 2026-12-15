// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI;

/// <summary>
/// Operation table: one row per tool operation of <see cref="McpToolRegistry.Tools"/> with the engine that carries it out
/// (<see cref="McpToolRegistry.EngineOf"/>: Openness or OpenPEData) and one column per TIA Portal version (always V19, V20
/// and V21). Installed versions are probed against their Openness through <see cref="TiaSessionRouter.GetCapabilityMatrixAsync"/>;
/// the others show the stored measurement of <see cref="TiaVersionCapabilities"/>, dimmed and labelled as reference.
/// The grid filters, sorts and copies (Ctrl+C) like a table.
/// </summary>
public partial class CapabilitiesDialog : Window
{
    private const string Available = "✓";
    private const string Partly = "(✓)";
    private const string NotAvailable = "–";
    private const string NotChecked = "?";
    private const string Runs = "●";

    private readonly TiaSessionRouter _router;
    private ICollectionView _view;
    private List<OperationRow> _rows = new List<OperationRow>();
    private IReadOnlyList<Tile> _operationTiles = Array.Empty<Tile>();
    private string[] _filterTokens = Array.Empty<string>();

    public CapabilitiesDialog(TiaSessionRouter router)
    {
        _router = router;
        InitializeComponent();
        FitToWorkArea();
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);
        Loaded += async (s, e) =>
        {
            FilterBox.Focus();
            try
            {
                var columns = await _router.GetCapabilityMatrixAsync();
                Fill(columns);
            }
            catch (Exception ex) when (ex is TiaMcpException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                StatusText.Text = "The versions could not be checked.";
                StatusText.ToolTip = ex.Message;
                ShowEmpty("The versions could not be checked: " + ex.Message);
            }
        };
    }

    /// <summary>Keeps the window inside the screen's work area (small screens, taskbar), with a small margin.</summary>
    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(480, area.Width - 32));
        Height = Math.Min(Height, Math.Max(360, area.Height - 32));
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
    }

    /// <summary>One operation with its engine and its mark per version, in the order of the version columns.</summary>
    public sealed class OperationRow
    {
        public string Tool { get; set; }

        public string Operation { get; set; }

        public string ObjectKind { get; set; }

        public string Summary { get; set; }

        /// <summary>Full documentation of the operation (tooltip of the summary).</summary>
        public string Description { get; set; }

        /// <summary>Engine and bridge method in one line (tooltip of the summary).</summary>
        public string EngineText { get; set; }

        /// <summary>What older versions cannot do, with the version that can; empty when every version can.</summary>
        public string Limit { get; set; }

        public McpOperationEngine Engine { get; set; }

        /// <summary>● when the operation runs live through Openness.</summary>
        public string Openness { get; set; }

        /// <summary>● when the operation reads project files offline through OpenPEData.</summary>
        public string OpenPEData { get; set; }

        /// <summary>● when the server answers the operation itself (status, docs, jobs, batch, S7-PLCSIM).</summary>
        public string BuiltIn { get; set; }

        public string[] Marks { get; set; }

        /// <summary>True when the marks differ between the versions.</summary>
        public bool VersionDependent { get; set; }

        internal string SearchText { get; set; }
    }

    /// <summary>Header of an engine or version column; <see cref="ToString"/> is what Ctrl+C copies.</summary>
    public sealed class ColumnHeader
    {
        public string Label { get; set; }

        public string Sub { get; set; }

        public string Tip { get; set; }

        public bool IsReference { get; set; }

        public override string ToString() => Label;
    }

    /// <summary>One summary tile above the table.</summary>
    public sealed class Tile
    {
        public string Title { get; set; }

        public string Badge { get; set; }

        /// <summary>Live, Reference or null (accent).</summary>
        public string BadgeKind { get; set; }

        public string Value { get; set; }

        public string ValueSuffix { get; set; }

        public string Caption { get; set; }

        public string Tip { get; set; }
    }

    private void Fill(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        _rows = BuildRows(columns).ToList();

        MatrixGrid.Columns.Clear();
        MatrixGrid.Columns.Add(TextColumn("Tool", nameof(OperationRow.Tool), 130, "WrapTextStyle"));
        MatrixGrid.Columns.Add(TextColumn("Operation", nameof(OperationRow.Operation), 175, "MonoTextStyle"));
        if (_rows.Any(r => !string.IsNullOrEmpty(r.ObjectKind)))
        {
            MatrixGrid.Columns.Add(TextColumn("Object kind", nameof(OperationRow.ObjectKind), 114, "MutedWrapTextStyle"));
        }

        MatrixGrid.Columns.Add(MarkColumn(
            new ColumnHeader
            {
                Label = "Openness",
                Sub = "live",
                Tip = "Runs in an open TIA Portal through its Openness API: reads and changes the project directly."
            },
            nameof(OperationRow.Openness),
            80,
            "EngineTextStyle"));
        MatrixGrid.Columns.Add(MarkColumn(
            new ColumnHeader
            {
                Label = "OpenPEData",
                Sub = "offline",
                Tip = "Reads saved project and library files without TIA Portal, in seconds, even while the project is open elsewhere (TiaProjectFile)."
            },
            nameof(OperationRow.OpenPEData),
            88,
            "EngineTextStyle"));

        MatrixGrid.Columns.Add(MarkColumn(
            new ColumnHeader
            {
                Label = "Built-in",
                Sub = "server",
                Tip = "Answered by TiaMcpXE itself: status, docs, jobs, batch and S7-PLCSIM. Needs neither Openness nor a project file."
            },
            nameof(OperationRow.BuiltIn),
            70,
            "EngineTextStyle"));

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var path = nameof(OperationRow.Marks) + "[" + i.ToString(CultureInfo.InvariantCulture) + "]";
            MatrixGrid.Columns.Add(MarkColumn(VersionHeader(column), path, 60, column.Probed ? "MarkTextStyle" : "ReferenceMarkTextStyle"));
        }

        var note = TextColumn("Version note", nameof(OperationRow.Limit), -120, "NoteTextStyle");
        note.Width = new DataGridLength(0.7, DataGridLengthUnitType.Star);
        MatrixGrid.Columns.Add(note);
        var summary = TextColumn("Summary", nameof(OperationRow.Summary), -160, "SummaryTextStyle");
        summary.Width = new DataGridLength(1.3, DataGridLengthUnitType.Star);
        MatrixGrid.Columns.Add(summary);

        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = item => Matches((OperationRow)item);
        MatrixGrid.ItemsSource = _view;

        _operationTiles = BuildTiles(columns);
        FillKinds(columns);
        ApplyMainView();
    }

    private static IEnumerable<OperationRow> BuildRows(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        foreach (var tool in McpToolRegistry.Tools)
        {
            foreach (var op in tool.Operations)
            {
                var features = TiaVersionCapabilities.Features
                    .Where(f => f.Methods.Contains(op.BridgeMethod, StringComparer.Ordinal))
                    .ToList();
                var marks = columns.Select(c => Mark(c, features)).ToArray();
                var limit = string.Join("; ", features.Select(f =>
                    "Needs " + f.SinceLabel + "+" + (f.Scope == null ? string.Empty : ": " + f.Scope)));
                var engine = McpToolRegistry.EngineOf(op);
                var row = new OperationRow
                {
                    Tool = tool.Name,
                    Operation = op.Operation,
                    ObjectKind = op.ObjectKind ?? string.Empty,
                    Summary = op.Summary,
                    Description = op.Description.Trim() + (op.Destructive ? " Destructive operation." : string.Empty),
                    EngineText = EngineLabel(engine) + " · " + op.BridgeMethod,
                    Limit = limit,
                    Engine = engine,
                    Openness = engine == McpOperationEngine.Openness ? Runs : string.Empty,
                    OpenPEData = engine == McpOperationEngine.OpenPEData ? Runs : string.Empty,
                    BuiltIn = engine == McpOperationEngine.Server ? Runs : string.Empty,
                    Marks = marks,
                    VersionDependent = features.Count > 0
                };
                row.SearchText = string.Join(
                    "\n",
                    new[] { row.Tool, row.Operation, row.ObjectKind, row.Summary, row.Limit, engine.ToString() }
                        .Concat(columns.Select((c, i) => c.Version + " " + marks[i]))
                        .Concat(marks));
                yield return row;
            }
        }
    }

    private static string EngineLabel(McpOperationEngine engine)
    {
        switch (engine)
        {
            case McpOperationEngine.Openness:
                return "Openness, live in TIA Portal";
            case McpOperationEngine.OpenPEData:
                return "OpenPEData, without TIA Portal (project files, CPU)";
            default:
                return "Built-in, answered by the server";
        }
    }

    /// <summary>Mark of one operation in one version: missing features without a scope make it unavailable.</summary>
    private static string Mark(TiaVersionCapabilityColumn column, IReadOnlyList<TiaVersionCapabilities.Feature> features)
    {
        if (column.Missing == null)
        {
            return NotChecked;
        }

        var missing = features.Where(f => column.Missing.Contains(f.Id)).ToList();
        if (missing.Count == 0)
        {
            return Available;
        }

        return missing.Any(f => f.Scope == null) ? NotAvailable : Partly;
    }

    private static ColumnHeader VersionHeader(TiaVersionCapabilityColumn column)
    {
        if (column.Probed)
        {
            return new ColumnHeader
            {
                Label = column.Version,
                Sub = "probed",
                Tip = "Probed just now against the Openness API of the installed TIA Portal " + column.Version + "."
            };
        }

        return new ColumnHeader
        {
            Label = column.Version,
            Sub = "reference",
            IsReference = true,
            Tip = ReferenceReason(column)
        };
    }

    private static string ReferenceReason(TiaVersionCapabilityColumn column)
    {
        if (column.Missing == null)
        {
            return "Could not be probed: " + column.Error;
        }

        return (column.Installed
                   ? "Installed, but the probe failed (" + column.Error + "). "
                   : "Not installed on this PC. ")
               + "The marks come from the stored measurement of the " + column.Version + " Openness API.";
    }

    private static IReadOnlyList<Tile> BuildTiles(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        var rows = McpToolRegistry.Tools.SelectMany(t => t.Operations).ToList();
        var tiles = new List<Tile>
        {
            new Tile
            {
                Title = "OPENNESS",
                Badge = "LIVE",
                Value = Count(rows.Count(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.Openness)),
                ValueSuffix = "operations",
                Caption = "Live in the open TIA Portal",
                Tip = "Read and change the project while TIA Portal runs, through its official Openness API."
            },
            new Tile
            {
                Title = "OPENPEDATA",
                Badge = "OFFLINE",
                Value = Count(rows.Count(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.OpenPEData)),
                ValueSuffix = "operations",
                Caption = "Project files, no TIA needed",
                Tip = "TiaProjectFile reads saved V19 to V21 projects, libraries and archives without TIA Portal and never changes them."
            },
            new Tile
            {
                Title = "BUILT-IN",
                Badge = "SERVER",
                Value = Count(rows.Count(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.Server)),
                ValueSuffix = "operations",
                Caption = "Status, docs, jobs, PLCSIM",
                Tip = "Answered by TiaMcpXE itself, without Openness or a project file."
            }
        };

        foreach (var column in columns)
        {
            var marks = rows.Select(o => Mark(column, TiaVersionCapabilities.Features
                .Where(f => f.Methods.Contains(o.BridgeMethod, StringComparer.Ordinal)).ToList())).ToList();
            var full = marks.Count(m => m == Available);
            var partly = marks.Count(m => m == Partly);
            var missing = marks.Count(m => m == NotAvailable);
            var unknown = marks.Count(m => m == NotChecked);
            tiles.Add(new Tile
            {
                Title = "TIA PORTAL " + column.Version,
                Badge = column.Probed ? "PROBED" : column.Installed ? "NOT PROBED" : "NOT INSTALLED",
                BadgeKind = column.Probed ? "Live" : "Reference",
                Value = Count(full),
                ValueSuffix = "/ " + Count(marks.Count),
                Caption = full == marks.Count
                    ? "Everything works"
                    : string.Join(" · ", new[]
                    {
                        partly > 0 ? Count(partly) + " partly" : null,
                        missing > 0 ? Count(missing) + " need newer" : null,
                        unknown > 0 ? Count(unknown) + " unknown" : null
                    }.Where(p => p != null)),
                Tip = column.Probed
                    ? "Probed just now against the installed Openness API."
                    : ReferenceReason(column)
            });
        }

        return tiles;
    }

    private static string Count(int value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private DataGridTextColumn TextColumn(string header, string path, double width, string elementStyle)
    {
        return new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding(path),
            SortMemberPath = path,
            // A negative width is a star column that shares the rest of the row, with that minimum width.
            Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
            MinWidth = width > 0 ? Math.Min(width, 60) : -width,
            ElementStyle = (Style)FindResource(elementStyle)
        };
    }

    private DataGridTextColumn MarkColumn(ColumnHeader header, string path, double width, string elementStyle)
    {
        var column = TextColumn(header.Label, path, width, elementStyle);
        column.Header = header;
        column.HeaderTemplate = (DataTemplate)FindResource("TwoLineHeaderTemplate");
        column.HeaderStyle = (Style)FindResource("CenteredHeaderStyle");
        column.CanUserResize = false;
        column.MinWidth = width;
        return column;
    }

    private bool Matches(OperationRow row)
    {
        if (ViewOpenness.IsChecked == true && row.Engine != McpOperationEngine.Openness)
        {
            return false;
        }

        if (ViewOpenPEData.IsChecked == true && row.Engine != McpOperationEngine.OpenPEData)
        {
            return false;
        }

        if (ViewBuiltIn.IsChecked == true && row.Engine != McpOperationEngine.Server)
        {
            return false;
        }

        if (ViewDifferences.IsChecked == true && !row.VersionDependent)
        {
            return false;
        }

        return _filterTokens.All(token => row.SearchText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        _filterTokens = FilterBox.Text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        Refresh();
    }

    private void OnViewChanged(object sender, RoutedEventArgs e)
    {
        Refresh();
    }

    private void OnMainViewChanged(object sender, RoutedEventArgs e)
    {
        if (FilterBox != null && FilterBox.Text.Length > 0)
        {
            // Each view searches its own rows: a search of one view would only empty the other.
            FilterBox.Text = string.Empty;
        }

        ApplyMainView();
    }

    private bool KindViewActive => ByKind?.IsChecked == true;

    /// <summary>Shows the object kind view or the operation view: grid, quick views, tiles, legend and hint.</summary>
    private void ApplyMainView()
    {
        if (KindGrid == null || OperationChips == null)
        {
            return;
        }

        var kinds = KindViewActive;
        KindGrid.Visibility = kinds ? Visibility.Visible : Visibility.Collapsed;
        MatrixGrid.Visibility = kinds ? Visibility.Collapsed : Visibility.Visible;
        KindChips.Visibility = kinds ? Visibility.Visible : Visibility.Collapsed;
        OperationChips.Visibility = kinds ? Visibility.Collapsed : Visibility.Visible;
        TileStrip.ItemsSource = kinds ? _kindTiles : _operationTiles;
        SubtitleText.Text = kinds
            ? "Every object kind of a TIA project: what Openness does live in TIA Portal, what OpenPEData reads offline from the file, and in which version."
            : "Every MCP operation as AI clients call it, the engine behind it and the TIA Portal versions it supports.";
        HintText.Text = kinds
            ? "Hover an object kind for its operations. Ctrl+C copies the selected rows as a table."
            : "Hover a summary for the full description. Ctrl+C copies the selected rows. AI clients get the same data with TiaInstance(capabilities).";
        var legend = kinds ? Visibility.Visible : Visibility.Collapsed;
        LegendCountGlyph.Visibility = legend;
        LegendCountText.Visibility = legend;
        LegendOfflineGlyph.Visibility = legend;
        LegendOfflineText.Visibility = legend;
        Refresh();
    }

    private void Refresh()
    {
        if (KindViewActive)
        {
            if (_kindView == null)
            {
                return;
            }

            _kindView.Refresh();
            ScrollToTop(KindGrid);
            UpdateKindStatus();
            return;
        }

        if (_view == null)
        {
            return;
        }

        _view.Refresh();
        ScrollToTop(MatrixGrid);
        UpdateStatus();
    }

    /// <summary>A new filter starts at the first row instead of somewhere in the middle.</summary>
    private static void ScrollToTop(DataGrid grid)
    {
        // Offset 0 rather than the first row: with groups, the first group header sits above the first row.
        FindScrollViewer(grid)?.ScrollToTop();
    }

    private static ScrollViewer FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }

            var nested = FindScrollViewer(child);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private void UpdateStatus()
    {
        var total = _rows.Count;
        var shown = _view.Cast<object>().Count();
        StatusText.Text = shown == total
            ? Count(total) + " operations"
            : Count(shown) + " of " + Count(total) + " operations";
        if (shown > 0)
        {
            EmptyText.Visibility = Visibility.Collapsed;
            return;
        }

        ShowEmpty(_filterTokens.Length > 0
            ? "Nothing matches “" + FilterBox.Text.Trim() + "” in this view."
            : "No operation in this view.");
    }

    private void ShowEmpty(string text)
    {
        EmptyText.Text = text;
        EmptyText.Visibility = Visibility.Visible;
    }
}
