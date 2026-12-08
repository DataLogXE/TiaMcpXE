// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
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

        Loaded += async (s, e) => await LoadReleasesAsync();
        Closing += UpdateDialog_OnClosing;
    }

    /// <summary>True when the updater waits for TiaMcpXE to exit and then installs the selected release.</summary>
    public bool InstallScheduled { get; private set; }

    private ReleaseItem Selected => ReleaseList.SelectedItem as ReleaseItem;

    private async System.Threading.Tasks.Task LoadReleasesAsync()
    {
        SetBusy(true, "Loading releases from GitHub…");
        try
        {
            var releases = await GitHubReleaseUpdater.ListReleasesAsync(PrereleaseCheckBox.IsChecked == true, _cts.Token);
            var items = releases.Select(r => new ReleaseItem(r, _current)).ToList();
            ReleaseList.ItemsSource = items;
            ReleaseList.SelectedItem = items.FirstOrDefault(i => i.Comparison > 0) ?? items.FirstOrDefault(i => i.Comparison == 0) ?? items.FirstOrDefault();
            SetBusy(false, items.Count == 0
                ? "No installable release found (a release needs the Velopack asset " + GitHubReleaseUpdater.FeedAssetName + ")."
                : items.Any(i => i.Comparison > 0) ? "A newer version is available." : "You have the newest version.");
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "");
        }
        catch (Exception ex)
        {
            ReleaseList.ItemsSource = null;
            SetBusy(false, "Could not load the releases: " + ex.Message);
        }
    }

    private async void InstallButton_OnClick(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || _busy)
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

        SetBusy(true, "Downloading " + item.Release.DisplayVersion + "…");
        DownloadProgress.Value = 0;
        DownloadProgress.Visibility = Visibility.Visible;
        try
        {
            var scheduled = await GitHubReleaseUpdater.DownloadAndScheduleInstallAsync(
                item.Release,
                p => Dispatcher.BeginInvoke(new Action(() => DownloadProgress.Value = p)),
                _cts.Token);
            if (!scheduled)
            {
                SetBusy(false, item.Release.DisplayVersion + " is already installed.");
                return;
            }

            InstallScheduled = true;
            StatusText.Text = "Installing " + item.Release.DisplayVersion + ": TiaMcpXE closes and starts again…";
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "Download cancelled.");
        }
        catch (Exception ex)
        {
            SetBusy(false, "Update failed: " + ex.Message);
        }
        finally
        {
            DownloadProgress.Visibility = Visibility.Collapsed;
        }
    }

    private async void RefreshButton_OnClick(object sender, RoutedEventArgs e) => await LoadReleasesAsync();

    private async void PrereleaseCheckBox_OnClick(object sender, RoutedEventArgs e) => await LoadReleasesAsync();

    private void ReleaseList_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var item = Selected;
        NotesTextBox.Text = item == null
            ? ""
            : (string.IsNullOrWhiteSpace(item.Release.Notes) ? "(No release notes.)" : item.Release.Notes.Replace("\r\n", "\n").Replace("\n", Environment.NewLine))
              + (string.IsNullOrEmpty(item.Release.HtmlUrl) ? "" : Environment.NewLine + Environment.NewLine + item.Release.HtmlUrl);
        UpdateInstallButton();
    }

    private void UpdateDialog_OnClosing(object sender, CancelEventArgs e)
    {
        if (_busy && !InstallScheduled)
        {
            _cts.Cancel();
        }
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        StatusText.Text = status;
        RefreshButton.IsEnabled = !busy;
        PrereleaseCheckBox.IsEnabled = !busy;
        ReleaseList.IsEnabled = !busy;
        if (!busy && _cts.IsCancellationRequested)
        {
            _cts = new CancellationTokenSource();
        }

        UpdateInstallButton();
    }

    private void UpdateInstallButton()
    {
        var item = Selected;
        InstallButton.IsEnabled = !_busy && _installed && item != null && item.Comparison != 0;
        InstallButton.Content = item == null || item.Comparison == 0
            ? "Install"
            : (item.Comparison > 0 ? "Update to " : "Go back to ") + item.Release.DisplayVersion;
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

                if (!string.IsNullOrWhiteSpace(Release.Name) && Release.Name.Trim() != Release.Tag)
                {
                    parts.Add(Release.Name.Trim());
                }

                return string.Join(" · ", parts);
            }
        }
    }
}
