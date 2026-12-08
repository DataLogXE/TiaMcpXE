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
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI;

/// <summary>
/// Operation table: one row per tool operation of <see cref="McpToolRegistry.Tools"/>, one
/// column per installed TIA Portal version, each cell measured against that version's Openness through
/// <see cref="TiaSessionRouter.GetCapabilityMatrixAsync"/> and the features of <see cref="TiaVersionCapabilities"/>.
/// Rows with the most checkmarks come first; the grid filters, sorts and copies (Ctrl+C) like a table.
/// </summary>
public partial class CapabilitiesDialog : Window
{
    private const string Available = "✓";
    private const string Partly = "(✓)";
    private const string NotAvailable = "–";
    private const string NotChecked = "?";

    private readonly TiaSessionRouter _router;
    private ICollectionView _view;
    private string[] _filterTokens = Array.Empty<string>();

    public CapabilitiesDialog(TiaSessionRouter router)
    {
        _router = router;
        InitializeComponent();
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);
        Loaded += async (s, e) =>
        {
            FilterBox.Focus();
            try
            {
                var columns = await _router.GetCapabilityMatrixAsync();
                Fill(columns);
                UpdateStatus(columns);
            }
            catch (Exception ex) when (ex is TiaMcpException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                StatusText.Text = "The versions could not be checked: " + ex.Message;
            }
        };
    }

    /// <summary>One operation with its mark per version, in the order of the version columns.</summary>
    public sealed class OperationRow
    {
        public string Tool { get; set; }

        public string Operation { get; set; }

        public string ObjectKind { get; set; }

        public string Summary { get; set; }

        /// <summary>What older versions cannot do, with the version that can; empty when every version can.</summary>
        public string Limit { get; set; }

        public string[] Marks { get; set; }

        /// <summary>Full checkmarks count 2, partial ones 1 (sort key).</summary>
        public int Score { get; set; }

        public int Order { get; set; }

        internal string SearchText { get; set; }
    }

    private void Fill(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        var rows = BuildRows(columns)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Order)
            .ToList();

        MatrixGrid.Columns.Clear();
        MatrixGrid.Columns.Add(TextColumn("Tool", nameof(OperationRow.Tool), 150, "WrapTextStyle"));
        MatrixGrid.Columns.Add(TextColumn("Operation", nameof(OperationRow.Operation), 170, "WrapTextStyle"));
        if (rows.Any(r => !string.IsNullOrEmpty(r.ObjectKind)))
        {
            MatrixGrid.Columns.Add(TextColumn("Object kind", nameof(OperationRow.ObjectKind), 90, "MutedWrapTextStyle"));
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var path = nameof(OperationRow.Marks) + "[" + i.ToString(CultureInfo.InvariantCulture) + "]";
            var column = TextColumn(columns[i].Version, path, 56, "MarkTextStyle");
            column.CanUserResize = false;
            MatrixGrid.Columns.Add(column);
        }

        MatrixGrid.Columns.Add(TextColumn("Limit", nameof(OperationRow.Limit), 260, "MutedWrapTextStyle"));
        MatrixGrid.Columns.Add(TextColumn("Summary", nameof(OperationRow.Summary), 0, "MutedWrapTextStyle"));

        _view = CollectionViewSource.GetDefaultView(rows);
        _view.Filter = item => Matches((OperationRow)item);
        MatrixGrid.ItemsSource = _view;
    }

    private static IEnumerable<OperationRow> BuildRows(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        var order = 0;
        foreach (var tool in McpToolRegistry.Tools)
        {
            foreach (var op in tool.Operations)
            {
                var features = TiaVersionCapabilities.Features
                    .Where(f => f.Methods.Contains(op.BridgeMethod, StringComparer.Ordinal))
                    .ToList();
                var marks = columns.Select(c => Mark(c, features)).ToArray();
                var limit = string.Join("; ", features.Select(f =>
                    "needs " + f.SinceLabel + " or newer" + (f.Scope == null ? string.Empty : " (" + f.Scope + ")")));
                var row = new OperationRow
                {
                    Tool = tool.Name,
                    Operation = op.Operation,
                    ObjectKind = op.ObjectKind ?? string.Empty,
                    Summary = op.Summary,
                    Limit = limit,
                    Marks = marks,
                    Score = marks.Sum(m => m == Available ? 2 : m == Partly ? 1 : 0),
                    Order = order++
                };
                row.SearchText = string.Join(
                    "\n",
                    new[] { row.Tool, row.Operation, row.ObjectKind, row.Summary, row.Limit }
                        .Concat(columns.Select((c, i) => c.Version + " " + marks[i]))
                        .Concat(marks));
                yield return row;
            }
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

    private DataGridTextColumn TextColumn(string header, string path, double width, string elementStyle)
    {
        return new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding(path),
            SortMemberPath = path,
            Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
            MinWidth = width > 0 ? Math.Min(width, 56) : 160,
            ElementStyle = (Style)FindResource(elementStyle)
        };
    }

    private bool Matches(OperationRow row)
    {
        return _filterTokens.All(token => row.SearchText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        _filterTokens = FilterBox.Text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (_view == null)
        {
            return;
        }

        _view.Refresh();
        StatusText.Text = CountText();
    }

    private void UpdateStatus(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        if (columns.Count == 0)
        {
            StatusText.Text = "No TIA Portal version with Openness is installed.";
            return;
        }

        var notChecked = columns.Where(c => c.Missing == null).Select(c => c.Version + ": " + c.Error).ToList();
        StatusText.Text = CountText() + " Checked: " + string.Join(", ", columns.Where(c => c.Missing != null).Select(c => c.Version)) + "."
                          + (notChecked.Count == 0 ? string.Empty : " Not checked: " + string.Join("; ", notChecked));
    }

    private string CountText()
    {
        var total = ((IEnumerable<OperationRow>)((CollectionView)_view).SourceCollection).Count();
        var shown = _view.Cast<object>().Count();
        return shown == total
            ? total.ToString(CultureInfo.InvariantCulture) + " operations."
            : shown.ToString(CultureInfo.InvariantCulture) + " of " + total.ToString(CultureInfo.InvariantCulture) + " operations.";
    }
}
