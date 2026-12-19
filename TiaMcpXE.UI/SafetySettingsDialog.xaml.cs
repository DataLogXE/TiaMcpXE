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
/// Edits the allow lists of PLC addresses (<see cref="AllowedTargetAddresses"/>) and of Multiuser project servers
/// (<see cref="AllowedProjectServers"/>). Entries and descriptions are saved to their files; the Allow ticks stay in memory only, so they are cleared at every start of the app. Automatic answers to
/// TIA Portal dialogs are no UI settings (the Openness access dialog is confirmed only by a development switch).
/// </summary>
public partial class SafetySettingsDialog : Window
{
    private readonly ObservableCollection<AllowedAddressRow> _rows = new();

    private readonly ObservableCollection<AllowedAddressRow> _serverRows = new();

    public SafetySettingsDialog()
    {
        InitializeComponent();
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);

        var allowed = AllowedTargetAddresses.Allowed;
        try
        {
            foreach (var entry in AllowedTargetAddresses.ReadFile())
            {
                _rows.Add(new AllowedAddressRow
                {
                    Address = entry.Address,
                    Description = entry.Description,
                    Allow = allowed.Contains(entry.Address.Trim(), StringComparer.OrdinalIgnoreCase)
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

        AddressGrid.ItemsSource = _rows;
        ServerGrid.ItemsSource = _serverRows;
        OpenFileLink.ToolTip = AllowedTargetAddresses.FilePath;
        _rows.CollectionChanged += (s, e) => UpdateEmptyHint();
        _serverRows.CollectionChanged += (s, e) => UpdateEmptyHint();
        UpdateEmptyHint();
    }

    private void UpdateEmptyHint()
    {
        EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ServerEmptyHint.Visibility = _serverRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
        var path = AllowedTargetAddresses.FilePath;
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
        var rows = _rows.Where(r => !string.IsNullOrWhiteSpace(r.Address)).ToList();
        var invalid = rows.Where(r => !AllowedTargetAddresses.IsValidEntry(r.Address)).Select(r => r.Address.Trim()).ToList();
        if (invalid.Count > 0)
        {
            ShowValidation("Not an IPv4 address or CIDR network: " + string.Join(", ", invalid));
            return;
        }

        var servers = _serverRows.Where(r => !string.IsNullOrWhiteSpace(r.Address)).ToList();
        var invalidServers = servers.Where(r => !AllowedProjectServers.IsValidEntry(r.Address)).Select(r => r.Address.Trim()).ToList();
        if (invalidServers.Count > 0)
        {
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
        AllowedTargetAddresses.SetAllowed(rows.Where(r => r.Allow).Select(r => r.Address));
        AllowedProjectServers.SetAllowed(servers.Where(r => r.Allow).Select(r => r.Address));
        DialogResult = true;
    }

    private void ShowValidation(string text)
    {
        ValidationText.Text = text;
        ValidationText.Visibility = Visibility.Visible;
    }
}

/// <summary>One row of the allow list grid.</summary>
internal sealed class AllowedAddressRow : INotifyPropertyChanged
{
    private bool _allow;
    private string _address = string.Empty;
    private string _description = string.Empty;

    public event PropertyChangedEventHandler PropertyChanged;

    public bool Allow
    {
        get => _allow;
        set => Set(ref _allow, value);
    }

    public string Address
    {
        get => _address;
        set => Set(ref _address, value ?? string.Empty);
    }

    public string Description
    {
        get => _description;
        set => Set(ref _description, value ?? string.Empty);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (!Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
