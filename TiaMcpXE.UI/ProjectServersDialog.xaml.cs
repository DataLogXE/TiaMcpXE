// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI;

/// <summary>
/// Project servers (settings menu): edits the allow list of Multiuser project servers (<see cref="AllowedProjectServers"/>),
/// with a Read, a Write and a Delete tick per server. Entries and descriptions are saved to the file; the ticks stay
/// in memory only, so they are cleared at every start of the app. The connections of every TIA Portal version are read
/// (<see cref="TiaSessionRouter.ScanProjectServersAsync"/>: settings files, else running instances) and added unticked and
/// marked, one row per host:port.
/// </summary>
public partial class ProjectServersDialog : Window
{
    private readonly ObservableCollection<AllowedAddressRow> _serverRows = new();

    private readonly TiaSessionRouter _router;

    private readonly CancellationTokenSource _scanCancel = new();

    private bool _scanRunning;

    /// <param name="router">Sessions of the TIA Portal instances, the fallback when a settings file cannot be read; null reads none.</param>
    public ProjectServersDialog(TiaSessionRouter router)
    {
        _router = router;
        InitializeComponent();

        // The dialog sizes itself to its content; on a small screen it must not grow beyond the work area.
        MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 24);
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);

        var allowedRead = AllowedProjectServers.Allowed;
        var allowedWrite = AllowedProjectServers.AllowedWrite;
        var allowedDelete = AllowedProjectServers.AllowedDelete;
        try
        {
            foreach (var entry in AllowedProjectServers.ReadFile())
            {
                _serverRows.Add(new AllowedAddressRow
                {
                    Address = entry.Address,
                    Description = entry.Description,
                    Allow = AllowedProjectServers.IsValidEntry(entry.Address)
                        && allowedRead.Contains(AllowedProjectServers.Normalize(entry.Address), StringComparer.OrdinalIgnoreCase),
                    Write = AllowedProjectServers.IsValidEntry(entry.Address)
                        && allowedWrite.Contains(AllowedProjectServers.Normalize(entry.Address), StringComparer.OrdinalIgnoreCase),
                    Delete = AllowedProjectServers.IsValidEntry(entry.Address)
                        && allowedDelete.Contains(AllowedProjectServers.Normalize(entry.Address), StringComparer.OrdinalIgnoreCase)
                });
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ShowValidation("Reading the project server list failed: " + ex.Message);
        }

        ServerGrid.ItemsSource = _serverRows;
        _serverRows.CollectionChanged += (s, e) => UpdateEmptyHint();
        UpdateEmptyHint();

        // The settings files and instances that are attached already are read without asking (no Openness access dialog);
        // the button also attaches running instances of a version whose settings file could not be read.
        Closed += (s, e) => _scanCancel.Cancel();
        LoadServersButton.IsEnabled = _router != null;
        Loaded += async (s, e) => await ScanServersAsync(attach: false);
    }

    private async void LoadServers_OnClick(object sender, RoutedEventArgs e) => await ScanServersAsync(attach: true);

    /// <summary>
    /// Reads the project server connections of every TIA Portal version (settings files, else running instances) and adds
    /// a row, unticked and marked, for every remote server the list does not cover yet. One row per host:port, whatever
    /// names the TIA versions give it.
    /// </summary>
    private async Task ScanServersAsync(bool attach)
    {
        if (_router == null)
        {
            ShowServerStatus(string.Empty);
            return;
        }

        if (_scanRunning)
        {
            return;
        }

        _scanRunning = true;
        LoadServersButton.IsEnabled = false;
        ShowServerStatus("Reading TIA Portal\u2026");
        try
        {
            var scan = await _router.ScanProjectServersAsync(attach, _scanCancel.Token);
            var suggestions = ProjectServerDiscovery.Suggest(scan.Servers, _serverRows.Select(r => r.Address));
            AllowedAddressRow first = null;
            foreach (var suggestion in suggestions)
            {
                var row = new AllowedAddressRow
                {
                    Address = suggestion.Address,
                    Description = suggestion.Description,
                    Discovered = true,
                    RequestNote = "From TIA Portal; not allowed until ticked"
                };
                _serverRows.Add(row);
                first ??= row;
            }

            if (first != null)
            {
                ServerGrid.ScrollIntoView(first);
            }

            ShowServerStatus(DescribeScan(scan, suggestions.Count));
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed.
        }
        catch (Exception ex) when (!(ex is OutOfMemoryException))
        {
            ShowServerStatus("Reading TIA Portal failed: " + ex.Message);
        }
        finally
        {
            _scanRunning = false;
            if (IsLoaded)
            {
                LoadServersButton.IsEnabled = true;
            }
        }
    }

    private static string DescribeScan(ProjectServerScanResult scan, int added)
    {
        var parts = new System.Collections.Generic.List<string>();
        var remote = scan.Servers.Where(s => !s.Local).Select(s => s.Host + ":" + s.Port).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (scan.ReadVersions.Count > 0)
        {
            parts.Add(string.Join(", ", scan.ReadVersions.Distinct(StringComparer.OrdinalIgnoreCase)) + ": "
                + (remote == 1 ? "1 server" : remote + " servers")
                + (added == 0 ? ", none new." : ", " + added + " new."));
        }
        else if (scan.NotAttached == 0 && scan.Errors.Count == 0)
        {
            parts.Add("No project servers found in TIA Portal.");
        }

        if (scan.NotAttached > 0)
        {
            parts.Add("Load reads " + (scan.NotAttached == 1 ? "1 running TIA Portal" : scan.NotAttached + " running TIA Portals")
                + " through Openness.");
        }

        if (scan.Errors.Count > 0)
        {
            parts.Add("Not read: " + string.Join("; ", scan.Errors));
        }

        return string.Join(" ", parts);
    }

    private void ShowServerStatus(string text)
    {
        ServerStatusText.Text = text;
        ServerStatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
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

    private void UpdateEmptyHint()
    {
        ServerEmptyHint.Visibility = _serverRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var servers = _serverRows.Where(r => !string.IsNullOrWhiteSpace(r.Address)).ToList();
        var invalidServers = servers.Where(r => !AllowedProjectServers.IsValidEntry(r.Address)).Select(r => r.Address.Trim()).ToList();
        if (invalidServers.Count > 0)
        {
            ShowValidation("Not a host with optional port: " + string.Join(", ", invalidServers));
            return;
        }

        try
        {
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
        AllowedProjectServers.SetAllowed(
            servers.Where(r => r.Allow).Select(r => r.Address),
            servers.Where(r => r.Write).Select(r => r.Address),
            servers.Where(r => r.Delete).Select(r => r.Address));
        DialogResult = true;
    }

    private void ShowValidation(string text)
    {
        ValidationText.Text = text;
        ValidationText.Visibility = Visibility.Visible;
    }
}
