// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Navigation;
using Velopack;

namespace TiaMcpXE.UI;

/// <summary>
/// Lists the TiaMcpXE releases on GitHub and installs the selected one with Velopack: a newer one (update) or an older one
/// (go back). On success <see cref="InstallScheduled"/> is true and the caller closes the application, after which the
/// Velopack updater installs the release and restarts TiaMcpXE.
/// </summary>
public partial class UpdateDialog : Window
{
    private readonly SemanticVersion _current;
    private readonly bool _installed;
    private readonly Func<bool> _confirmClose;
    private CancellationTokenSource _cts = new CancellationTokenSource();
    private bool _busy;
    private bool _downloading;

    /// <param name="confirmClose">Asked before the download is handed to the updater; false cancels (e.g. unsaved headless TIA instances).</param>
    internal UpdateDialog(Func<bool> confirmClose)
    {
        InitializeComponent();
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);
        _confirmClose = confirmClose;
        _installed = GitHubReleaseUpdater.InstalledVersion != null;
        _current = GitHubReleaseUpdater.CurrentVersion;

        CurrentVersionText.Text = "Installed: TiaMcpXE " + (_current != null ? "V" + _current : AppAssemblyInfo.DisplayVersionLabel);
        SourceText.Text = "Releases from " + GitHubReleaseUpdater.RepositoryUrl
            + (_installed ? "" : Environment.NewLine + "This copy was not installed with the setup (e.g. started from Visual Studio), so it can list releases but not install them.");

        NotesViewer.AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(NotesViewer_OnRequestNavigate));
        Loaded += async (s, e) => await LoadReleasesAsync();
        Closing += UpdateDialog_OnClosing;
    }

    /// <summary>True when the updater waits for TiaMcpXE to exit and then installs the selected release.</summary>
    public bool InstallScheduled { get; private set; }

    private ReleaseItem Selected => ReleaseList.SelectedItem as ReleaseItem;

    private enum StatusKind
    {
        Normal,
        Success,
        Error,
    }

    private async System.Threading.Tasks.Task LoadReleasesAsync()
    {
        if (_busy)
        {
            return;
        }

        var token = _cts.Token;
        var previousTag = Selected?.Release.Tag;
        SetBusy(true, "Loading releases from GitHub…", StatusKind.Normal, indeterminate: true);
        try
        {
            var releases = await GitHubReleaseUpdater.ListReleasesAsync(PrereleaseCheckBox.IsChecked == true, token);
            var items = releases.Select(r => new ReleaseItem(r, _current)).ToList();
            ReleaseList.ItemsSource = items;
            ReleaseList.SelectedItem = items.FirstOrDefault(i => previousTag != null && i.Release.Tag == previousTag)
                ?? items.FirstOrDefault(i => i.Comparison > 0)
                ?? items.FirstOrDefault(i => i.Comparison == 0)
                ?? items.FirstOrDefault();
            if (ReleaseList.SelectedItem != null)
            {
                ReleaseList.ScrollIntoView(ReleaseList.SelectedItem);
            }

            var newest = items.FirstOrDefault(i => i.Comparison > 0);
            if (items.Count == 0)
            {
                SetBusy(false, "No installable release found on GitHub.", StatusKind.Normal);
            }
            else if (newest != null)
            {
                SetBusy(false, "A newer version is available: " + newest.Release.DisplayVersion + ".", StatusKind.Success);
            }
            else
            {
                SetBusy(false, items.Any(i => i.Comparison == 0) || _current == null
                    ? "You have the newest version."
                    : "No newer version found.", StatusKind.Normal);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SetBusy(false, "", StatusKind.Normal); // dialog closed while loading
        }
        catch (Exception ex)
        {
            // The list of an earlier successful load stays, so the user can still read the notes.
            SetBusy(false, "Could not load the releases: " + DescribeError(ex), StatusKind.Error);
        }
        finally
        {
            UpdateEmptyListText(failed: StatusText.Tag is StatusKind kind && kind == StatusKind.Error);
        }
    }

    private async void InstallButton_OnClick(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || _busy || !_installed || item.Comparison == 0)
        {
            return;
        }

        if (item.Comparison < 0 && MessageBox.Show(
                this,
                "Go back from V" + _current + " to the older version " + item.Release.DisplayVersion + "?\n\n"
                + "TiaMcpXE closes, installs " + item.Release.DisplayVersion + " and starts again. Settings and logs are kept.",
                "TiaMcpXE",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        if (!_confirmClose())
        {
            return;
        }

        var token = _cts.Token;
        _downloading = true;
        SetBusy(true, "Preparing " + item.Release.DisplayVersion + "…", StatusKind.Normal, indeterminate: true);
        try
        {
            var lastPercent = -1;
            var scheduled = await GitHubReleaseUpdater.DownloadAndScheduleInstallAsync(
                item.Release,
                p => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_downloading || p == lastPercent)
                    {
                        return;
                    }

                    lastPercent = p;
                    BusyProgress.IsIndeterminate = false;
                    BusyProgress.Value = Math.Max(0, Math.Min(100, p));
                    SetStatus("Downloading " + item.Release.DisplayVersion + "… " + Math.Max(0, Math.Min(100, p)) + " %", StatusKind.Normal);
                })),
                token);
            if (!scheduled)
            {
                _downloading = false;
                SetBusy(false, item.Release.DisplayVersion + " is already installed.", StatusKind.Normal);
                return;
            }

            InstallScheduled = true;
            _downloading = false;
            BusyProgress.IsIndeterminate = true;
            SetStatus("Installing " + item.Release.DisplayVersion + ": TiaMcpXE closes and starts again…", StatusKind.Normal);
            DialogResult = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _downloading = false;
            SetBusy(false, "Download cancelled.", StatusKind.Normal);
        }
        catch (Exception ex)
        {
            _downloading = false;
            SetBusy(false, "Update to " + item.Release.DisplayVersion + " failed: " + DescribeError(ex), StatusKind.Error);
        }
    }

    private async void RefreshButton_OnClick(object sender, RoutedEventArgs e) => await LoadReleasesAsync();

    private async void PrereleaseCheckBox_OnClick(object sender, RoutedEventArgs e) => await LoadReleasesAsync();

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => CloseOrCancelDownload();

    /// <summary>Close button and Esc: while downloading they stop the download and keep the dialog open, otherwise they close it.</summary>
    private void CloseOrCancelDownload()
    {
        if (_downloading)
        {
            _cts.Cancel();
            return;
        }

        if (!InstallScheduled)
        {
            Close();
        }
    }

    private async void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseOrCancelDownload();
        }
        else if (e.Key == Key.F5 && !_busy)
        {
            e.Handled = true;
            await LoadReleasesAsync();
        }
    }

    private void ReleaseList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var item = Selected;
        NotesViewer.Document = item == null
            ? new FlowDocument()
            : ReleaseNotesDocument.Build(item.Release.Notes, item.Release.HtmlUrl);
        UpdateInstallButton();
    }

    private void NotesViewer_OnRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        var uri = e.Uri;
        if (uri == null || !uri.IsAbsoluteUri
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeMailto))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
        {
            SetStatus("Could not open " + uri.AbsoluteUri + ": " + ex.Message, StatusKind.Error);
        }
    }

    private void UpdateDialog_OnClosing(object sender, CancelEventArgs e)
    {
        if (_busy && !InstallScheduled)
        {
            _cts.Cancel();
        }
    }

    private void SetBusy(bool busy, string status, StatusKind kind, bool indeterminate = false)
    {
        _busy = busy;
        SetStatus(status, kind);
        RefreshButton.IsEnabled = !busy;
        PrereleaseCheckBox.IsEnabled = !busy;
        ReleaseList.IsEnabled = !busy;
        BusyProgress.IsIndeterminate = busy && indeterminate;
        BusyProgress.Value = 0;
        BusyProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.Content = _downloading ? "Cancel" : "Close";
        CloseButton.ToolTip = _downloading ? "Stop the download" : null;
        if (!busy && _cts.IsCancellationRequested)
        {
            _cts.Dispose();
            _cts = new CancellationTokenSource();
        }

        if (busy)
        {
            UpdateEmptyListText(failed: false);
        }

        UpdateInstallButton();
    }

    private void SetStatus(string status, StatusKind kind)
    {
        StatusText.Text = status;
        StatusText.Tag = kind;
        StatusText.ToolTip = string.IsNullOrEmpty(status) ? null : status;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, kind switch
        {
            StatusKind.Error => "Brush.Error",
            StatusKind.Success => "Brush.Success",
            _ => "Brush.TextMuted",
        });
    }

    private void UpdateEmptyListText(bool failed)
    {
        var empty = ReleaseList.Items.Count == 0;
        EmptyListText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyListText.Text = _busy ? "Loading…"
            : failed ? "The releases could not be loaded.\nCheck the connection and press Refresh."
            : "No releases found.";
    }

    private void UpdateInstallButton()
    {
        var item = Selected;
        InstallButton.IsEnabled = !_busy && _installed && item != null && item.Comparison != 0;
        InstallButton.Content = item == null ? "Install"
            : item.Comparison == 0 ? "Installed"
            : (item.Comparison > 0 ? "Update to " : "Go back to ") + item.Release.DisplayVersion;
        InstallButton.ToolTip = item == null || item.Comparison == 0 ? null
            : !_installed ? "This copy was not installed with the setup, so it cannot install releases."
            : item.Comparison > 0 ? "Download " + item.Release.DisplayVersion + ", close TiaMcpXE, install it and start again."
            : "Download the older version " + item.Release.DisplayVersion + ", close TiaMcpXE, install it and start again.";
    }

    /// <summary>A readable reason: timeouts named as such, nested network errors (HttpRequestException → WebException → SocketException) flattened.</summary>
    private static string DescribeError(Exception ex)
    {
        if (ex is OperationCanceledException)
        {
            return "GitHub did not answer in time. Check the network connection and try again.";
        }

        var messages = new List<string>();
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is AggregateException aggregate && aggregate.InnerExceptions.Count == 1)
            {
                continue;
            }

            var message = (e.Message ?? "").Trim();
            if (message.Length > 0 && !messages.Any(m => m.IndexOf(message, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                messages.Add(message.EndsWith(".", StringComparison.Ordinal) ? message : message + ".");
            }
        }

        return messages.Count == 0 ? ex.GetType().Name : string.Join(" ", messages);
    }

    private sealed class ReleaseItem
    {
        public ReleaseItem(GitHubReleaseInfo release, SemanticVersion current)
        {
            Release = release;
            Comparison = current == null ? 1 : release.Version.CompareTo(current);
        }

        public GitHubReleaseInfo Release { get; }

        /// <summary>Greater than 0: newer than the installed version; 0: installed; less than 0: older.</summary>
        public int Comparison { get; }

        public string Title => Release.DisplayVersion;

        public string Badge => Comparison == 0 ? "installed" : Comparison > 0 ? "new" : "";

        public bool HasBadge => Badge.Length > 0;

        public bool IsNewer => Comparison > 0;

        public string Subtitle
        {
            get
            {
                var parts = new List<string>();
                if (Release.PublishedAt != null)
                {
                    parts.Add(Release.PublishedAt.Value.LocalDateTime.ToString("yyyy-MM-dd"));
                }

                if (Release.IsPrerelease)
                {
                    parts.Add("pre-release");
                }

                // The name only when it says more than the version (e.g. not "TiaMcpXE V0.1.1" for v0.1.1).
                var name = (Release.Name ?? "").Trim();
                var version = Release.Version.ToString();
                if (name.Length > 0 && name != Release.Tag && name.IndexOf(version, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    parts.Add(name);
                }

                return string.Join(" · ", parts);
            }
        }
    }
}
