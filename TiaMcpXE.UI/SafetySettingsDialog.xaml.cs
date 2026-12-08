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
/// Edits the allow list of PLC addresses (<see cref="AllowedTargetAddresses"/>). Addresses and descriptions are saved to
/// its file; the Allow ticks stay in memory only, so they are cleared at every start of the app. Automatic answers to
/// TIA Portal dialogs are no UI settings (the Openness access dialog is confirmed only by a development switch).
/// </summary>
public partial class SafetySettingsDialog : Window
{
    private readonly ObservableCollection<AllowedAddressRow> _rows = new();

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

        AddressGrid.ItemsSource = _rows;
        OpenFileLink.ToolTip = AllowedTargetAddresses.FilePath;
        _rows.CollectionChanged += (s, e) => UpdateEmptyHint();
        UpdateEmptyHint();
    }

    private void UpdateEmptyHint() =>
        EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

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

        try
        {
            AllowedTargetAddresses.WriteFile(rows.Select(r => new AllowedTargetAddresses.Entry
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
