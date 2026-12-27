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
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI;

/// <summary>
/// Object kind view: one row per object kind of <see cref="TiaObjectKindCatalog"/>, grouped by area. Openness columns count
/// the registry operations per action (read, create, change, delete); OpenPEData columns show what TiaProjectFile reads
/// from the file; the version columns summarize the marks of the kind's Openness operations.
/// </summary>
public partial class CapabilitiesDialog
{
    private const string None = "·";

    private const double KindColumnWidth = 240;

    private ICollectionView _kindView;
    private List<KindRow> _kindRows = new List<KindRow>();
    private IReadOnlyList<Tile> _kindTiles = Array.Empty<Tile>();

    /// <summary>One object kind with both engines and its mark per version.</summary>
    public sealed class KindRow
    {
        /// <summary>Area key for the quick views, e.g. PLC.</summary>
        public string Area { get; set; }

        /// <summary>Group header, e.g. "PLC".</summary>
        public string AreaTitle { get; set; }

        public string Name { get; set; }

        public string Label { get; set; }

        public bool OnlyOffline { get; set; }

        /// <summary>Openness only exports and imports the kind as a whole; OpenPEData reads each object.</summary>
        public bool BulkOnly { get; set; }

        public string Read { get; set; }

        public string Create { get; set; }

        public string Change { get; set; }

        public string Delete { get; set; }

        public string OfflineRead { get; set; }

        public string OfflineSearch { get; set; }

        public string OfflineXref { get; set; }

        public string OfflineCompare { get; set; }

        public string[] Marks { get; set; }

        public string Limit { get; set; }

        public string Description { get; set; }

        /// <summary>Tooltip lines: per action the Openness operations by tool, then the offline operations.</summary>
        public IReadOnlyList<DetailLine> Details { get; set; }

        internal int OpennessCount { get; set; }

        internal string SearchText { get; set; }

        /// <summary>Copied by Ctrl+C in the first column.</summary>
        public override string ToString() => Label;
    }

    /// <summary>One line of the object kind tooltip: a caption (e.g. "Read · 21") and the operations.</summary>
    public sealed class DetailLine
    {
        public string Caption { get; set; }

        public string Text { get; set; }

        public bool Offline { get; set; }
    }

    /// <summary>Short names of the version-dependent features for the version note.</summary>
    private static readonly Dictionary<string, string> FeatureShortNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["dataBlockSnapshots"] = "DB snapshots",
        ["blockWriteProtection"] = "write protection",
        ["plcSimulationSettings"] = "PLCSIM settings",
        ["communicationConnections"] = "HW connections",
        ["blockTitleComment"] = "title and comment",
        ["simaticSdDocuments"] = "SD documents",
        ["libraryTypesFromDocuments"] = "types from SD",
        ["expressionDynamizations"] = "expression dynamizations",
        ["alarmTextParameterFields"] = "text parameter fields"
    };

    private void FillKinds(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        _kindRows = TiaObjectKindCatalog.Kinds.Select(k => BuildKindRow(k, columns)).ToList();
        foreach (var group in _kindRows.GroupBy(r => r.Area).ToList())
        {
            var title = group.Key;
            foreach (var row in group)
            {
                row.AreaTitle = title;
            }
        }

        KindGrid.Columns.Clear();
        KindGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Object kind",
            CellTemplate = (DataTemplate)FindResource("KindCellTemplate"),
            SortMemberPath = nameof(KindRow.Label),
            ClipboardContentBinding = new Binding(nameof(KindRow.Label)),
            // Fits the longest label with its badge ("ProDiag supervision", export/import); not smaller, or the badge is cut off.
            Width = new DataGridLength(KindColumnWidth),
            MinWidth = KindColumnWidth
        });

        AddCount("Read", "Openness", "Live reads: list, get, export, search, validate.", nameof(KindRow.Read));
        AddCount("Create", "Openness", "Live creation: create, add, import, copy, instantiate.", nameof(KindRow.Create));
        AddCount("Change", "Openness", "Live changes: set, rename, edit, connect, compile, download.", nameof(KindRow.Change));
        AddCount("Delete", "Openness", "Live removal: delete, remove, discard, clean up.", nameof(KindRow.Delete));
        AddOffline("Read", "Reads every object of the kind from the saved file: list, get, content.", nameof(KindRow.OfflineRead));
        AddOffline("Search", "Finds text in names, comments, code, texts and scripts.", nameof(KindRow.OfflineSearch));
        AddOffline("Xref", "Cross references as TIA Portal computed them (XRef.db).", nameof(KindRow.OfflineXref));
        AddOffline("Compare", "Differences between two project files.", nameof(KindRow.OfflineCompare));

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var path = nameof(KindRow.Marks) + "[" + i.ToString(CultureInfo.InvariantCulture) + "]";
            KindGrid.Columns.Add(MarkColumn(VersionHeader(column), path, 60, column.Probed ? "MarkTextStyle" : "ReferenceMarkTextStyle"));
        }

        var note = TextColumn("Version note", nameof(KindRow.Limit), -140, "NoteTrimTextStyle");
        KindGrid.Columns.Add(note);

        var source = new ListCollectionView(_kindRows);
        source.GroupDescriptions.Add(new PropertyGroupDescription(nameof(KindRow.AreaTitle)));
        source.Filter = item => MatchesKind((KindRow)item);
        _kindView = source;
        KindGrid.ItemsSource = _kindView;

        _kindTiles = BuildKindTiles(columns);
    }

    private void AddCount(string label, string sub, string tip, string path)
    {
        KindGrid.Columns.Add(MarkColumn(new ColumnHeader { Label = label, Sub = sub, Tip = "Openness, live in TIA Portal. " + tip + " The number counts the operations." }, path, 66, "CountTextStyle"));
    }

    private void AddOffline(string label, string tip, string path)
    {
        KindGrid.Columns.Add(MarkColumn(new ColumnHeader { Label = label, Sub = "OpenPEData", Tip = "OpenPEData, offline without TIA Portal. " + tip }, path, 72, "OfflineMarkTextStyle"));
    }

    private static KindRow BuildKindRow(TiaObjectKind kind, IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        var operations = kind.OpennessOperations(McpToolRegistry.Tools);
        var tools = McpToolRegistry.Tools
            .SelectMany(t => t.Operations.Select(o => (Tool: t.Name, Op: o)))
            .Where(x => operations.Contains(x.Op))
            .ToList();
        var byAction = operations.GroupBy(TiaObjectKindCatalog.ActionOf).ToDictionary(g => g.Key, g => g.Count());
        string Number(ObjectKindAction action) => byAction.TryGetValue(action, out var n) ? n.ToString(CultureInfo.InvariantCulture) : None;

        var features = TiaVersionCapabilities.Features
            .Where(f => f.Methods.Any(m => operations.Any(o => o.BridgeMethod == m)))
            .ToList();
        var marks = columns.Select(c => KindMark(c, operations)).ToArray();
        var limit = string.Join(" · ", features
            .GroupBy(f => f.SinceLabel)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key + "+ " + string.Join(", ", g.Select(ShortFeature).Distinct())));

        var details = new List<DetailLine>();
        if (tools.Count == 0)
        {
            details.Add(new DetailLine { Caption = "Openness", Text = "No API for this kind." });
        }
        else if (kind.BulkOnly)
        {
            details.Add(new DetailLine { Caption = "Openness", Text = "Export and import of the whole set as a file only; no list or read per object." });
        }
        else
        {
            foreach (var group in tools.GroupBy(x => TiaObjectKindCatalog.ActionOf(x.Op)).OrderBy(g => g.Key))
            {
                details.Add(new DetailLine
                {
                    Caption = group.Key + " · " + group.Count().ToString(CultureInfo.InvariantCulture),
                    Text = string.Join("\n", group
                        .GroupBy(x => x.Tool)
                        .Select(t => t.Key + ": " + string.Join(", ", t.Select(x => x.Op.Operation).Distinct())))
                });
            }
        }

        details.Add(new DetailLine
        {
            Caption = "Offline",
            Offline = true,
            Text = "TiaProjectFile: list, get, search, content" + (kind.Xref ? ", xref" : string.Empty) + (kind.Compare ? ", compare" : string.Empty)
                   + "\nobjectKind " + kind.Name + ", any TIA Portal V19 to V21 file"
        });

        var row = new KindRow
        {
            Area = AreaGroup(kind.Area),
            Name = kind.Name,
            Label = kind.Label,
            OnlyOffline = kind.OnlyOffline,
            BulkOnly = kind.BulkOnly,
            Read = Number(ObjectKindAction.Read),
            Create = Number(ObjectKindAction.Create),
            Change = Number(ObjectKindAction.Change),
            Delete = Number(ObjectKindAction.Delete),
            OfflineRead = Available,
            OfflineSearch = Available,
            OfflineXref = kind.Xref ? Available : None,
            OfflineCompare = kind.Compare ? Available : None,
            Marks = marks,
            Limit = limit,
            Description = kind.Description,
            Details = details,
            OpennessCount = operations.Count
        };
        row.SearchText = string.Join(
            "\n",
            new[] { row.Area, row.Name, row.Label, kind.Description, row.Limit, kind.OnlyOffline ? "only offline" : string.Empty, kind.BulkOnly ? "export import only" : string.Empty }
                .Concat(details.Select(d => d.Text)));
        return row;
    }

    /// <summary>Short name of a version-dependent feature for the version note.</summary>
    private static string ShortFeature(TiaVersionCapabilities.Feature feature)
    {
        if (FeatureShortNames.TryGetValue(feature.Id, out var shortName))
        {
            return shortName;
        }

        if (feature.Scope != null)
        {
            var cut = feature.Scope.IndexOf(';');
            return cut > 0 ? feature.Scope.Substring(0, cut) : feature.Scope;
        }

        var text = feature.Description;
        var end = text.IndexOfAny(new[] { '(', '.', ':' });
        return (end > 0 ? text.Substring(0, end) : text).Trim();
    }

    /// <summary>
    /// Mark of a kind in one version: ✓ when every Openness operation works, – when none does, (✓) in between. Kinds that
    /// only OpenPEData reads work with project files of every supported version.
    /// </summary>
    private static string KindMark(TiaVersionCapabilityColumn column, IReadOnlyList<McpToolOperation> operations)
    {
        if (operations.Count == 0)
        {
            return Available;
        }

        var marks = operations
            .Select(o => Mark(column, TiaVersionCapabilities.Features.Where(f => f.Methods.Contains(o.BridgeMethod, StringComparer.Ordinal)).ToList()))
            .ToList();
        if (marks.Any(m => m == NotChecked))
        {
            return NotChecked;
        }

        if (marks.All(m => m == Available))
        {
            return Available;
        }

        return marks.All(m => m == NotAvailable) ? NotAvailable : Partly;
    }

    private static string AreaGroup(string area)
    {
        switch (area)
        {
            case "Project":
            case "Library":
                return "LIBRARY & PROJECT";
            case "Hardware":
            case "Network":
                return "HARDWARE & NETWORK";
            case "UMAC":
                return "USER MANAGEMENT";
            default:
                return area.ToUpperInvariant();
        }
    }

    private IReadOnlyList<Tile> BuildKindTiles(IReadOnlyList<TiaVersionCapabilityColumn> columns)
    {
        var total = _kindRows.Count;
        var live = _kindRows.Count(r => !r.OnlyOffline && !r.BulkOnly);
        var bulk = _kindRows.Count(r => r.BulkOnly);
        var offlineOnly = _kindRows.Where(r => r.OnlyOffline).Select(r => r.Label).ToList();
        var opennessOps = McpToolRegistry.Tools.SelectMany(t => t.Operations).Count(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.Openness);
        var offlineOps = McpToolRegistry.Tools.SelectMany(t => t.Operations).Count(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.OpenPEData);
        var tiles = new List<Tile>
        {
            new Tile
            {
                Title = "OPENNESS",
                Badge = "LIVE",
                Value = Count(live),
                ValueSuffix = "/ " + Count(total) + " kinds",
                Caption = "+" + Count(bulk) + " via export/import only",
                Tip = "Openness reads and changes " + Count(live) + " object kinds object by object in the open TIA Portal, with "
                      + Count(opennessOps) + " operations from read to delete. " + Count(bulk)
                      + " more kinds (PLC alarm classes, PLC text lists, ProDiag supervisions) it only exports and imports as a whole file."
            },
            new Tile
            {
                Title = "OPENPEDATA",
                Badge = "OFFLINE",
                Value = Count(total),
                ValueSuffix = "/ " + Count(total) + " kinds",
                Caption = Count(offlineOps) + " ops cover all kinds",
                Tip = "TiaProjectFile reads every object kind from the saved V19 to V21 project file, without TIA Portal, "
                      + "with generic operations (list, get, search, content) and objectKind. It never changes the file."
            },
            new Tile
            {
                Title = "ONLY OFFLINE",
                Badge = "OFFLINE",
                Value = Count(offlineOnly.Count),
                ValueSuffix = "kinds",
                Caption = string.Join(", ", _kindRows.Where(r => r.OnlyOffline).Select(r => r.Name)),
                Tip = "Openness has no API for these kinds; OpenPEData reads them from the file: " + string.Join(", ", offlineOnly)
                      + ". Kinds that Openness only exports and imports as a whole are marked “export/import” in the table."
            }
        };

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var marks = _kindRows.Select(r => r.Marks[i]).ToList();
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
                ValueSuffix = "/ " + Count(marks.Count) + " kinds",
                Caption = full == marks.Count
                    ? "Everything works"
                    : string.Join(" · ", new[]
                    {
                        partly > 0 ? Count(partly) + " partly" : null,
                        missing > 0 ? Count(missing) + " need newer" : null,
                        unknown > 0 ? Count(unknown) + " unknown" : null
                    }.Where(p => p != null)),
                Tip = column.Probed
                    ? "Probed just now against the installed Openness API. A kind is partly available when some of its operations need a newer version."
                    : ReferenceReason(column)
            });
        }

        return tiles;
    }

    private bool MatchesKind(KindRow row)
    {
        if (AreaPlc.IsChecked == true && row.Area != "PLC")
        {
            return false;
        }

        if (AreaHmi.IsChecked == true && row.Area != "HMI")
        {
            return false;
        }

        if (AreaLibrary.IsChecked == true && row.Area != "LIBRARY & PROJECT")
        {
            return false;
        }

        if (AreaHardware.IsChecked == true && row.Area != "HARDWARE & NETWORK")
        {
            return false;
        }

        if (AreaUmac.IsChecked == true && row.Area != "USER MANAGEMENT")
        {
            return false;
        }

        if (AreaOffline.IsChecked == true && !row.OnlyOffline && !row.BulkOnly)
        {
            return false;
        }

        return _filterTokens.All(token => row.SearchText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private void UpdateKindStatus()
    {
        var total = _kindRows.Count;
        var shown = _kindView.Cast<object>().Count();
        StatusText.Text = shown == total
            ? Count(total) + " object kinds"
            : Count(shown) + " of " + Count(total) + " object kinds";
        if (shown > 0)
        {
            EmptyText.Visibility = Visibility.Collapsed;
            return;
        }

        ShowEmpty(_filterTokens.Length > 0
            ? "Nothing matches “" + FilterBox.Text.Trim() + "” in this view."
            : "No object kind in this view.");
    }
}
