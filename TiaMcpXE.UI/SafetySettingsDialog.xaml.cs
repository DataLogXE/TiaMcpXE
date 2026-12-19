// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI;

/// <summary>
/// Online access: edits the allow lists of PLC addresses (<see cref="AllowedTargetAddresses"/>) and of Multiuser project
/// servers (<see cref="AllowedProjectServers"/>). Every PLC address has a Read and a Write tick, allowed separately
/// (<see cref="AllowedTargetAddresses.OnlineAccess"/>). Entries and descriptions are saved to their files; the ticks stay
/// in memory only, so they are cleared at every start of the app. Addresses that calls were refused for
/// (<see cref="AllowedTargetAddresses.Requests"/>) are entered and marked, never ticked: allowing stays the decision of
/// the user. Automatic answers to
/// TIA Portal dialogs are no UI settings (the Openness access dialog is confirmed only by a development switch).
/// </summary>
public partial class SafetySettingsDialog : Window
{
    private readonly ObservableCollection<AllowedAddressRow> _rows = new();

    private readonly ObservableCollection<AllowedAddressRow> _serverRows = new();

    public SafetySettingsDialog()
    {
        InitializeComponent();

        // The dialog sizes itself to its content; on a small screen it must not grow beyond the work area.
        MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 24);
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);

        var allowed = AllowedTargetAddresses.Allowed;
        var allowedWrite = AllowedTargetAddresses.AllowedWrite;
        try
        {
            foreach (var entry in AllowedTargetAddresses.ReadFile())
            {
                _rows.Add(new AllowedAddressRow
                {
                    Address = entry.Address,
                    Description = entry.Description,
                    Allow = allowed.Contains(entry.Address.Trim(), StringComparer.OrdinalIgnoreCase),
                    Write = allowedWrite.Contains(entry.Address.Trim(), StringComparer.OrdinalIgnoreCase)
                });
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ShowValidation("Reading the allow list failed: " + ex.Message);
        }

        var allowedServers = AllowedProjectServers.Allowed;
        try
        {
            foreach (var entry in AllowedProjectServers.ReadFile())
            {
                _serverRows.Add(new AllowedAddressRow
                {
                    Address = entry.Address,
                    Description = entry.Description,
                    Allow = AllowedProjectServers.IsValidEntry(entry.Address)
                        && allowedServers.Contains(AllowedProjectServers.Normalize(entry.Address), StringComparer.OrdinalIgnoreCase)
                });
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ShowValidation("Reading the project server list failed: " + ex.Message);
        }

        AddRequests();
        AddressGrid.ItemsSource = _rows;
        ServerGrid.ItemsSource = _serverRows;
        OpenFileLink.ToolTip = AllowedTargetAddresses.FilePath;
        _rows.CollectionChanged += (s, e) => UpdateEmptyHint();
        _serverRows.CollectionChanged += (s, e) => UpdateEmptyHint();
        UpdateEmptyHint();
    }

    /// <summary>
    /// Marks the rows calls were refused for and adds a row for every refused address the list does not hold yet, so
    /// the user only has to tick Read or Write, as the refused call needs. A request that an entry covers as a network
    /// marks that entry.
    /// </summary>
    private void AddRequests()
    {
        var requests = AllowedTargetAddresses.Requests;
        if (requests.Count == 0)
        {
            return;
        }

        AllowedAddressRow first = null;
        foreach (var request in requests)
        {
            var ticks = request.NeedsRead && request.NeedsWrite ? "Read and Write" : request.NeedsWrite ? "Write" : "Read";
            var note = "Requested by " + (string.IsNullOrEmpty(request.Operation) ? "a call" : request.Operation)
                + " at " + request.RequestedUtc.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                + (request.Count > 1 ? " (" + request.Count + " calls)" : string.Empty);
            var row = _rows.FirstOrDefault(r => ((request.NeedsRead && !r.Allow) || (request.NeedsWrite && !r.Write))
                && AllowedTargetAddresses.Covers(r.Address, request.Address));
            if (row == null)
            {
                // The description is saved with the entry, so it names only what stays true (not time or count).
                row = new AllowedAddressRow
                {
                    Address = request.Address,
                    Description = "Requested by " + (string.IsNullOrEmpty(request.Operation) ? "a call" : request.Operation),
                    Suggested = true
                };
                _rows.Add(row);
            }

            _hadRequests = true;
            row.NeedsRead |= request.NeedsRead;
            row.NeedsWrite |= request.NeedsWrite;
            row.Waiting = true;
            row.RequestNote = note + ". Tick " + ticks + " and save to let the call through.";
            row.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(AllowedAddressRow.Waiting))
                {
                    UpdateRequestBanner();
                }
            };
            first ??= row;
        }

        _rows.CollectionChanged += (s, e) => UpdateRequestBanner();
        UpdateRequestBanner();
        Loaded += (s, e) =>
        {
            AddressGrid.SelectedItem = first;
            AddressGrid.ScrollIntoView(first);
        };
    }

    private bool _hadRequests;

    /// <summary>Names the rows that still wait for a tick; stays, with a shorter text, once every request is ticked.</summary>
    private void UpdateRequestBanner()
    {
        var waiting = _rows.Where(r => r.Waiting).Select(r => r.Address.Trim()).ToList();
        if (waiting.Count == 0)
        {
            // The banner keeps its place while requested rows are shown: rows that jump up after a tick are easy to miss with the mouse.
            if (_hadRequests)
            {
                RequestBannerText.Text = "Every requested address is ticked. Save to allow them; the refused call can then be repeated.";
                RequestBanner.Visibility = Visibility.Visible;
                return;
            }

            RequestBanner.Visibility = Visibility.Collapsed;
            return;
        }

        var addresses = string.Join(", ", waiting);
        RequestBannerText.Text = (waiting.Count == 1
                ? "A call was refused because " + addresses + " is not allowed. The address is marked below: tick Read (reading) or Write (download, writing values, RUN/STOP) as the row asks and save, then the call can be repeated."
                : "Calls were refused because these addresses are not allowed: " + addresses + ". They are marked below: tick Read or Write as each row asks for the ones you want and save.")
            + " Saving without a tick declines the request.";
        RequestBanner.Visibility = Visibility.Visible;
    }

    private void UpdateEmptyHint()
    {
        EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ServerEmptyHint.Visibility = _serverRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows the page of the selected tab; the other page stays hidden (not collapsed) and keeps the dialog height.</summary>
    private void Tab_OnChecked(object sender, RoutedEventArgs e)
    {
        if (PlcPage == null || ServerPage == null)
        {
            return;
        }

        var servers = ServerTab.IsChecked == true;
        PlcPage.Visibility = servers ? Visibility.Hidden : Visibility.Visible;
        ServerPage.Visibility = servers ? Visibility.Visible : Visibility.Hidden;
        OpenFileLink.ToolTip = servers ? AllowedProjectServers.FilePath : AllowedTargetAddresses.FilePath;
    }

    private void ServerGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RemoveServerButton.IsEnabled = ServerGrid.SelectedItem is AllowedAddressRow;

    private void AddServerRow_OnClick(object sender, RoutedEventArgs e)
    {
        var row = new AllowedAddressRow();
        _serverRows.Add(row);
        ServerGrid.SelectedItem = row;
        ServerGrid.ScrollIntoView(row);
    }

    private void RemoveServerRow_OnClick(object sender, RoutedEventArgs e)
    {
        if (ServerGrid.SelectedItem is AllowedAddressRow row)
        {
            _serverRows.Remove(row);
        }
    }

    private void AddressGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RemoveButton.IsEnabled = AddressGrid.SelectedItem is AllowedAddressRow;

    private void OpenFile_OnClick(object sender, RoutedEventArgs e)
    {
        var path = ServerTab.IsChecked == true ? AllowedProjectServers.FilePath : AllowedTargetAddresses.FilePath;
        try
        {
            if (File.Exists(path))
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            else
            {
                var folder = Path.GetDirectoryName(path);
                Directory.CreateDirectory(folder);
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
        {
            ShowValidation("Opening the folder failed: " + ex.Message);
        }
    }

    private void AddRow_OnClick(object sender, RoutedEventArgs e)
    {
        var row = new AllowedAddressRow();
        _rows.Add(row);
        AddressGrid.SelectedItem = row;
        AddressGrid.ScrollIntoView(row);
    }

    private void RemoveRow_OnClick(object sender, RoutedEventArgs e)
    {
        if (AddressGrid.SelectedItem is AllowedAddressRow row)
        {
            _rows.Remove(row);
        }
    }

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        // A suggestion the user neither ticked nor described stays a suggestion: it is not written to the file.
        var rows = _rows.Where(r => !string.IsNullOrWhiteSpace(r.Address) && !(r.Suggested && !r.Allow && !r.Write && !r.Edited)).ToList();
        var invalid = rows.Where(r => !AllowedTargetAddresses.IsValidEntry(r.Address)).Select(r => r.Address.Trim()).ToList();
        if (invalid.Count > 0)
        {
            PlcTab.IsChecked = true;
            ShowValidation("Not an IPv4 address or CIDR network: " + string.Join(", ", invalid));
            return;
        }

        var servers = _serverRows.Where(r => !string.IsNullOrWhiteSpace(r.Address)).ToList();
        var invalidServers = servers.Where(r => !AllowedProjectServers.IsValidEntry(r.Address)).Select(r => r.Address.Trim()).ToList();
        if (invalidServers.Count > 0)
        {
            ServerTab.IsChecked = true;
            ShowValidation("Not a host name with optional port (e.g. server.example:8735): " + string.Join(", ", invalidServers));
            return;
        }

        try
        {
            AllowedTargetAddresses.WriteFile(rows.Select(r => new AllowedTargetAddresses.Entry
            {
                Address = r.Address.Trim(),
                Description = r.Description
            }));
            AllowedProjectServers.WriteFile(servers.Select(r => new AllowedTargetAddresses.Entry
            {
                Address = r.Address.Trim(),
                Description = r.Description
            }));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ShowValidation("Saving failed: " + ex.Message);
            return;
        }

        // The ticks are never written to disk: they apply until TiaMcpXE ends.
        AllowedTargetAddresses.SetAllowed(rows.Where(r => r.Allow).Select(r => r.Address), rows.Where(r => r.Write).Select(r => r.Address));
        AllowedProjectServers.SetAllowed(servers.Where(r => r.Allow).Select(r => r.Address));

        // Save answers every request: ticked rows are allowed, removed and unticked ones are declined. A later call
        // to a declined address is refused again and asks again.
        AllowedTargetAddresses.DismissRequests();
        DialogResult = true;
    }

    private void ShowValidation(string text)
    {
        ValidationText.Text = text;
        ValidationText.Visibility = Visibility.Visible;
    }
}

/// <summary>
/// One row of the allow list grids. For a PLC address <see cref="Allow"/> is the Read tick and <see cref="Write"/> the
/// Write tick; a project server has the Allow tick only.
/// </summary>
internal sealed class AllowedAddressRow : INotifyPropertyChanged
{
    private bool _allow;
    private bool _write;
    private string _address = string.Empty;
    private string _description = string.Empty;

    public event PropertyChangedEventHandler PropertyChanged;

    private bool _waiting;
    private string _requestNote;

    /// <summary>Read tick of a PLC address (Allow tick of a project server).</summary>
    public bool Allow
    {
        get => _allow;
        set
        {
            Set(ref _allow, value);
            UpdateWaiting();
        }
    }

    /// <summary>Write tick of a PLC address: download, writing values, operating state, loading values into the CPU.</summary>
    public bool Write
    {
        get => _write;
        set
        {
            Set(ref _write, value);
            UpdateWaiting();
        }
    }

    /// <summary>A reading call was refused for this row's address.</summary>
    public bool NeedsRead { get; set; }

    /// <summary>A writing call was refused for this row's address.</summary>
    public bool NeedsWrite { get; set; }

    /// <summary>Ticked as the refused calls need: the row no longer waits for the user.</summary>
    private void UpdateWaiting()
    {
        var readMissing = NeedsRead && !_allow;
        var writeMissing = NeedsWrite && !_write;
        // A row from a request that names neither access (no request) ends waiting with any tick, as before.
        if (!NeedsRead && !NeedsWrite ? (_allow || _write) : (!readMissing && !writeMissing))
        {
            Waiting = false;
        }
    }

    public string Address
    {
        get => _address;
        set
        {
            Edited |= _initialized && !Equals(_address, value ?? string.Empty);
            Set(ref _address, value ?? string.Empty);
        }
    }

    public string Description
    {
        get => _description;
        set
        {
            Edited |= _initialized && !Equals(_description, value ?? string.Empty);
            Set(ref _description, value ?? string.Empty);
        }
    }

    /// <summary>A call was refused for this address and the row is not ticked yet (the row is highlighted).</summary>
    public bool Waiting
    {
        get => _waiting;
        set => Set(ref _waiting, value);
    }

    /// <summary>Tooltip of a waiting row: which call asked and when.</summary>
    public string RequestNote
    {
        get => _requestNote;
        set => Set(ref _requestNote, value);
    }

    /// <summary>The row was entered from a refused call, not by the user or from the file.</summary>
    public bool Suggested
    {
        get => _suggested;
        set
        {
            _suggested = value;
            _initialized = true;
        }
    }

    /// <summary>The user changed address or description of a suggested row, so it is kept even without a tick.</summary>
    public bool Edited { get; private set; }

    private bool _suggested;
    private bool _initialized;

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (!Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
