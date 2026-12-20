// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MediaColor = System.Windows.Media.Color;
using System.Windows.Threading;
using TiaMcpXE.Bridge;
using TiaMcpXE.UI.Interop;

namespace TiaMcpXE.UI
{
    public partial class MainWindow : Window
    {
        private const double DefaultDetailWidth = 420;
        /// <summary>Set once an update was handed to the Velopack updater: closing then skips the confirmation already given.</summary>
        private bool _closingForUpdate;
        private const double DetailSplitterWidth = 10;
        private const double MinDetailWidth = 320;
        private static readonly string AllTabToolTipPrefix = "All TIA instances and server messages" + Environment.NewLine;
        private static readonly TimeSpan ShutdownCleanupTimeout = TimeSpan.FromSeconds(10);
        /// <summary>How long the tab of an ended session stays in the tab strip while it is not selected.</summary>
        private static readonly TimeSpan EndedTabGracePeriod = TimeSpan.FromMinutes(2);

        private enum ActivityFilter
        {
            All,
            Calls,
            Problems,
            System
        }

        private readonly TiaSessionRouter _bridge = new TiaSessionRouter(App.HttpPortOverride);

        /// <summary>MCP TCP port of this process: <c>--tcp-port</c> or the default; fixed until the app exits.</summary>
        private readonly int _tcpPort = App.TcpPortOverride ?? TiaMcpDefaults.TcpBridgePort;

        /// <summary>MCP HTTP port of this process: <c>--http-port</c> or the default; fixed until the app exits.</summary>
        private readonly int _httpPort = App.HttpPortOverride ?? TiaMcpDefaults.HttpMcpPort;

        private string HttpEndpointUrl => "http://" + TiaMcpDefaults.LoopbackHost + ":" + _httpPort + "/mcp";
        private readonly McpClientRegistry _clients = new McpClientRegistry();
        private readonly McpFileLog _mcpLog = McpFileLog.CreateDefault();

        /// <summary>Complete call record per MCP client and TIA instance (logs\transcripts); null when switched off.</summary>
        private readonly McpTranscriptLog _transcripts = McpTranscriptLog.CreateDefault();
        private readonly McpActivityFeed _feed = new McpActivityFeed();
        private readonly ActivityLogSink _activityLog;
        private readonly ICollectionView _activityView;
        private readonly DispatcherTimer _runningTimer;
        private readonly DispatcherTimer _searchDebounce;
        private readonly DispatcherTimer _tiaStatusTimer;
        private readonly string _defaultDllPath = TiaOpennessInstallPaths.GetPreferredEngineeringDllPathForUi();
        private McpLocalTcpServer _server;
        private UiMcpHttpServer _httpServer;
        private double _detailWidth = DefaultDetailWidth;
        private bool _accessTestRunning;
        private readonly ObservableCollection<ActivityInstanceTab> _instanceTabs = new ObservableCollection<ActivityInstanceTab>();
        private readonly ActivityInstanceTab _allTab = new ActivityInstanceTab(null);
        /// <summary>Tabs of ended sessions moved out of the tab strip into the "Ended" menu (ordered by process id).</summary>
        private readonly List<ActivityInstanceTab> _endedTabs = new List<ActivityInstanceTab>();
        private IReadOnlyList<TiaInstanceStatus> _instanceStatuses = Array.Empty<TiaInstanceStatus>();
        private ActivityFilter _filter = ActivityFilter.All;
        private int? _instanceFilter;
        private string _searchText = string.Empty;
        private bool _isServerRunning;
        private bool _serverHasError;
        private Action _reapplyAccessBanner;
        private bool _loadStartIssued;

        public MainWindow()
        {
            InitializeComponent();
            Title = "TIA MCP Bridge " + AppAssemblyInfo.DisplayVersionLabel;
            VersionText.Text = AppAssemblyInfo.DisplayVersionLabel;
            LicenseSummaryText.Text = "TiaMcpXE " + AppAssemblyInfo.DisplayVersionLabel + " · Mozilla Public License 2.0 · Copyright (c) 2026 DataLogXE";
            BuildThemeOptions();
            UiThemes.ThemeChanged += UiThemes_OnThemeChanged;
            FitToWorkArea();
            SourceInitialized += MainWindow_OnSourceInitialized;

            _activityLog = new ActivityLogSink(new CompositeMcpLog(_mcpLog, _transcripts), Dispatcher, _feed);
            _activityView = CollectionViewSource.GetDefaultView(_feed.Entries);
            _activityView.Filter = MatchesFilter;
            if (_activityView is ICollectionViewLiveShaping live && live.CanChangeLiveFiltering)
            {
                // Re-filter an entry when its outcome arrives (e.g. a running call that ends with an error).
                live.LiveFilteringProperties.Add(nameof(McpActivityEntry.Severity));
                live.LiveFilteringProperties.Add(nameof(McpActivityEntry.SearchText));
                // A running call moves into its instance tab once the router has picked the instance.
                live.LiveFilteringProperties.Add(nameof(McpActivityEntry.InstanceProcessId));
                live.IsLiveFiltering = true;
            }

            ((INotifyCollectionChanged)_activityView).CollectionChanged += ActivityView_OnCollectionChanged;
            _feed.PropertyChanged += Feed_OnPropertyChanged;
            _instanceTabs.Add(_allTab);
            InstanceTabsListBox.ItemsSource = _instanceTabs;
            InstanceTabsListBox.SelectedItem = _allTab;
            ActivityRoot.DataContext = _allTab;
            LogListBox.ItemsSource = _activityView;
            OpenLogFolderButton.IsEnabled = _mcpLog != null;

            // This DispatcherTimer constructor starts the timer; both only run on demand.
            _runningTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, RunningTimer_OnTick, Dispatcher);
            _runningTimer.Stop();
            _searchDebounce = new DispatcherTimer(TimeSpan.FromMilliseconds(180), DispatcherPriority.Input, SearchDebounce_OnTick, Dispatcher);
            _searchDebounce.Stop();
            // Status dots of the activity tabs: bridge state only, never a TIA call.
            _tiaStatusTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (s, e) => UpdateTiaStatus(), Dispatcher);

            _bridge.LogReceived += BridgeOnLogReceived;
            _bridge.ConnectionStateChanged += BridgeOnConnectionStateChanged;
            _clients.ClientRemoved += _bridge.ReleaseClient;
            _clients.IsInUse = _bridge.IsClientInUse;
            DetailPanel.CloseRequested += (s, e) => CloseDetails();
            Closing += (_, e) => e.Cancel = !_closingForUpdate && !ConfirmCloseWithHeadlessInstances();
            Closed += MainWindow_OnClosed;
            AllowedTargetAddresses.RequestsChanged += OnlineAccessRequestsChanged;

            HttpEndpointText.Text = HttpEndpointUrl;
            TcpEndpointText.Text = TiaMcpDefaults.LoopbackHost + ":" + _tcpPort;
            if (App.HttpPortOverride != null || App.TcpPortOverride != null)
            {
                Title += " (HTTP " + _httpPort + ")";
            }
            SetServerStatus(false, false);
            AppendLog("Openness DLL (auto): " + _defaultDllPath, McpActivitySeverity.Info, McpActivityCategory.Tia);
            AppendLog(TiaOpennessInstallPaths.DescribeVersionSelection(_defaultDllPath), McpActivitySeverity.Info, McpActivityCategory.Tia);
            AppendLog("Ready. On open, the local MCP TCP and MCP HTTP servers start automatically.");
            AppendLog("On server start the bridge is initialized (BridgeReady) without auto-starting TIA Portal.");
            AppendLog("TIA instances are controlled by the MCP client (e.g. TiaInstance list / attach / start).", McpActivitySeverity.Info, McpActivityCategory.Tia);
            UpdateActivityChrome();
        }

        private void MainWindow_OnSourceInitialized(object sender, EventArgs e)
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero)
            {
                return;
            }

            ApplyCaptionColors(h);
        }

        /// <summary>Colors the Windows title bar of a window (this one or a dialog) from the current color scheme.</summary>
        internal static void ApplyCaptionColors(IntPtr h)
        {
            var caption = ResolveThemeColor("Color.WindowBgSolid", MediaColor.FromRgb(0x17, 0x18, 0x1C));
            var text = ResolveThemeColor("Color.Text", Colors.White);
            var border = ResolveThemeColor("Color.BorderSubtle", caption);

            DwmCaptionHelper.ApplyToHwnd(h, caption, text, border, UiThemes.Current?.IsDark ?? true);
        }

        // ---- Color schemes ----

        /// <summary>Fills the color scheme drop-down of the settings popup; picking an entry applies and stores it.</summary>
        private void BuildThemeOptions()
        {
            ThemeComboBox.ItemsSource = UiThemes.All;
            ThemeComboBox.SelectedItem = UiThemes.Current;
        }

        private void ThemeComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ThemeComboBox.SelectedItem is UiTheme theme && theme != UiThemes.Current)
            {
                UiThemes.Apply(theme, save: true);
            }
        }

        /// <summary>Rebuilds the brushes this window creates in code from theme colors.</summary>
        private void UiThemes_OnThemeChanged(object sender, EventArgs e)
        {
            ApplyCaptionColors(new WindowInteropHelper(this).Handle);
            SetServerStatus(_isServerRunning, _serverHasError);
            if (AccessTestBanner.Visibility == Visibility.Visible)
            {
                _reapplyAccessBanner?.Invoke();
            }
        }

        /// <summary>Keeps the default size within the work area of small screens (centered by WindowStartupLocation).</summary>
        private void FitToWorkArea()
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Min(Width, area.Width * 0.92);
            Height = Math.Min(Height, area.Height * 0.92);
            MinWidth = Math.Min(MinWidth, Width);
            MinHeight = Math.Min(MinHeight, Height);
        }

        private static MediaColor ResolveThemeColor(string key, MediaColor fallback)
        {
            var obj = Application.Current?.TryFindResource(key);
            if (obj is MediaColor c)
            {
                return c;
            }

            if (obj is SolidColorBrush brush)
            {
                return brush.Color;
            }

            return fallback;
        }

        private async void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_loadStartIssued)
            {
                return;
            }

            _loadStartIssued = true;
            _ = CheckForNewerReleaseAsync();
            await StartServersOnLoadAsync();
        }

        private async Task StartServersOnLoadAsync()
        {
            if (_isServerRunning)
            {
                return;
            }

            // Both ports are fixed for the process (start arguments or defaults, range checked in App).
            var port = _tcpPort;
            var httpPort = _httpPort;
            if (httpPort == port)
            {
                AppendLog("TCP port and HTTP port must differ (--tcp-port / --http-port).", McpActivitySeverity.Error);
                SetServerStatus(false, true);
                return;
            }

            try
            {
                AppendLog("Starting server automatically...");
                _server = new McpLocalTcpServer(_bridge, port, null, TimeSpan.Zero, _clients);
                _server.Start();
                AppendLog("MCP-TCP: 127.0.0.1:" + port);
                _httpServer = new UiMcpHttpServer(httpPort, _bridge, message => AppendLog(message), _activityLog, _mcpLog?.Directory, _clients);
                if (_mcpLog != null)
                {
                    _bridge.DiagnosticsLogDirectory = _mcpLog.Directory;
                    AppendLog("MCP log directory: " + _mcpLog.Directory);
                }
                _httpServer.Start();
                SetServerStatus(true, false);
                AppendLog("MCP-HTTP: " + HttpEndpointUrl, McpActivitySeverity.Success);

                try
                {
                    await _bridge.ConnectAsync(_defaultDllPath, TiaConnectOptions.FromEnvironmentOrDefault());
                    AppendLog("Openness loaded. No active TIA session until TiaInstance attach/start is called.", McpActivitySeverity.Success, McpActivityCategory.Tia);
                    LogSafetySettingsNotice();
                }
                catch (Exception cex)
                {
                    AppendLog("Openness connect failed (MCP still running): " + cex.Message, McpActivitySeverity.Error, McpActivityCategory.Tia);
                }
            }
            catch (Exception ex)
            {
                _httpServer?.Dispose();
                _httpServer = null;
                _server?.Dispose();
                _server = null;
                try
                {
                    await _bridge.DisconnectAsync();
                }
                catch
                {
                    // ignored
                }
                SetServerStatus(false, true);
                AppendLog("Server start failed: " + ex.Message, McpActivitySeverity.Error);
                AppendLog("Diagnose: netstat -ano | findstr \":\"  (ports " + port + " TCP, " + httpPort
                    + " HTTP) — if a PID is shown, exit stale TiaMcpXE.UI processes, or start with --http-port / --tcp-port.",
                    McpActivitySeverity.Warning);
            }
        }

        private void MainWindow_OnClosed(object sender, EventArgs e)
        {
            // Unsubscribe first so the STA is never blocked on Dispatcher.Invoke during Dispose. The log sink stays
            // until the cleanup ended: it only posts to the dispatcher, and the shutdown lines (which TIA Portal
            // closes with the server) must reach the file log.
            AllowedTargetAddresses.RequestsChanged -= OnlineAccessRequestsChanged;
            _bridge.ConnectionStateChanged -= BridgeOnConnectionStateChanged;
            UiThemes.ThemeChanged -= UiThemes_OnThemeChanged;
            _runningTimer.Stop();
            _tiaStatusTimer.Stop();
            _searchDebounce.Stop();

            // Bounded shutdown: the bridge waits for the Openness STA (a running TIA call, a TIA dialog, or a slow
            // TiaPortal.Dispose), which could keep the closed window's process alive indefinitely. Program.Main
            // terminates the process once the WPF loop has ended, so abandoned cleanup work cannot hold it.
            var server = _server;
            var httpServer = _httpServer;
            _server = null;
            _httpServer = null;
            var tiaState = DescribeTiaStateForShutdown();
            var watch = Stopwatch.StartNew();
            var cleanup = Task.Run(() =>
            {
                DisposeOnShutdown("tcp", server);
                DisposeOnShutdown("http", httpServer);
                _clients.ClientRemoved -= _bridge.ReleaseClient;
                DisposeOnShutdown("clients", _clients);
                DisposeOnShutdown("bridge", _bridge);
            });
            if (cleanup.Wait(ShutdownCleanupTimeout))
            {
                _mcpLog?.Write("INFO", "ui.shutdown", ("durationMs", watch.ElapsedMilliseconds), ("tia", tiaState));
            }
            else
            {
                _mcpLog?.Write(
                    "WARN",
                    "ui.shutdown.timeout",
                    ("durationMs", watch.ElapsedMilliseconds),
                    ("tia", tiaState),
                    ("message", "Cleanup did not finish in time; the process exits anyway."));
            }

            _bridge.LogReceived -= BridgeOnLogReceived;
            _transcripts?.Dispose();
            _mcpLog?.Dispose();
        }

        private string DescribeTiaStateForShutdown()
        {
            try
            {
                return _bridge.GetTiaStatus().Summary;
            }
            catch (Exception ex)
            {
                return "status not available: " + ex.Message;
            }
        }

        private void DisposeOnShutdown(string component, IDisposable disposable)
        {
            if (disposable == null)
            {
                return;
            }

            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                _mcpLog?.Write("WARN", "ui.shutdown.error", ("component", component), ("message", ex.Message));
            }
        }

        private void BridgeOnLogReceived(object sender, string message)
        {
            // The sink writes the file log and posts the feed update with BeginInvoke: bridge logs run on the
            // Openness STA thread, and a synchronous Invoke would deadlock while the UI waits on the STA in Dispose.
            _activityLog.Write("INFO", "bridge", ("message", message));
        }

        private void BridgeOnConnectionStateChanged(object sender, TiaConnectionState state)
        {
            AppendLog("TIA state: " + state, McpActivitySeverity.Info, McpActivityCategory.Tia);
        }

        /// <summary>Adds a UI/server message to the activity log; safe to call from any thread.</summary>
        private void AppendLog(string message, McpActivitySeverity? severity = null, McpActivityCategory? category = null)
        {
            if (Dispatcher.HasShutdownStarted)
            {
                return;
            }

            var timestamp = DateTimeOffset.Now;
            if (Dispatcher.CheckAccess())
            {
                _feed.AddMessage(timestamp, message, severity, category ?? McpActivityCategory.System);
                return;
            }

            _ = Dispatcher.BeginInvoke(
                new Action(() => _feed.AddMessage(timestamp, message, severity, category ?? McpActivityCategory.System)),
                DispatcherPriority.Normal);
        }

        // ---- Activity log: filter, search, selection, detail window ----

        private bool MatchesFilter(object item)
        {
            if (!(item is McpActivityEntry entry))
            {
                return false;
            }

            if (_instanceFilter.HasValue && entry.InstanceProcessId != _instanceFilter)
            {
                return false;
            }

            switch (_filter)
            {
                case ActivityFilter.Calls when !entry.IsCall:
                case ActivityFilter.Problems when !entry.IsProblem:
                case ActivityFilter.System when entry.IsCall:
                    return false;
            }

            if (_searchText.Length == 0)
            {
                return true;
            }

            var haystack = entry.SearchText;
            return _searchText
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .All(term => haystack.IndexOf(term, StringComparison.Ordinal) >= 0);
        }

        private void Filter_OnChecked(object sender, RoutedEventArgs e)
        {
            if (_activityView == null)
            {
                return;
            }

            if (ReferenceEquals(sender, FilterCalls))
            {
                _filter = ActivityFilter.Calls;
            }
            else if (ReferenceEquals(sender, FilterProblems))
            {
                _filter = ActivityFilter.Problems;
            }
            else if (ReferenceEquals(sender, FilterSystem))
            {
                _filter = ActivityFilter.System;
            }
            else
            {
                _filter = ActivityFilter.All;
            }

            RefreshActivityView();
        }

        private void SearchTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
        {
            var hasText = SearchTextBox.Text.Length > 0;
            SearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            ClearSearchButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            _searchDebounce?.Stop();
            _searchDebounce?.Start();
        }

        private void SearchDebounce_OnTick(object sender, EventArgs e)
        {
            _searchDebounce.Stop();
            var text = SearchTextBox.Text.Trim().ToLowerInvariant();
            if (text == _searchText)
            {
                return;
            }

            _searchText = text;
            RefreshActivityView();
        }

        private void SearchTextBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && SearchTextBox.Text.Length > 0)
            {
                SearchTextBox.Clear();
                e.Handled = true;
            }
            else if (e.Key == Key.Down || e.Key == Key.Enter)
            {
                // Jump from the search box into the results.
                if (LogListBox.Items.Count > 0)
                {
                    if (LogListBox.SelectedIndex < 0)
                    {
                        LogListBox.SelectedIndex = 0;
                    }

                    FocusSelectedItem();
                }

                e.Handled = true;
            }
        }

        private void ClearSearch_OnClick(object sender, RoutedEventArgs e)
        {
            SearchTextBox.Clear();
            SearchTextBox.Focus();
        }

        private void ResetFilter_OnClick(object sender, RoutedEventArgs e)
        {
            SearchTextBox.Clear();
            _searchText = string.Empty;
            FilterAll.IsChecked = true;
            RefreshActivityView();
        }

        private void RefreshActivityView()
        {
            var selected = LogListBox.SelectedItem;
            _activityView.Refresh();
            if (selected != null && _activityView.Contains(selected))
            {
                LogListBox.SelectedItem = selected;
                LogListBox.ScrollIntoView(selected);
            }

            UpdateActivityChrome();
        }

        private void ActivityView_OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewStartingIndex == 0)
            {
                KeepScrollPositionAfterInsertAtTop();
            }

            UpdateActivityChrome();
        }

        /// <summary>
        /// New entries are inserted at the top. When the user has scrolled down to read older entries, shift the
        /// scroll offset so the visible rows stay where they are instead of moving under the mouse.
        /// </summary>
        private void KeepScrollPositionAfterInsertAtTop()
        {
            var scrollViewer = FindDescendant<ScrollViewer>(LogListBox);
            if (scrollViewer != null && scrollViewer.VerticalOffset > 0 && scrollViewer.CanContentScroll)
            {
                scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + 1);
            }
        }

        private void Feed_OnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            SyncInstanceTabs();
            if (_feed.RunningCount > 0 && !_runningTimer.IsEnabled)
            {
                _runningTimer.Start();
            }
            else if (_feed.RunningCount == 0 && _runningTimer.IsEnabled)
            {
                _runningTimer.Stop();
            }

            UpdateActivityChrome();
            UpdateTestConnectionButton();
        }

        private void RunningTimer_OnTick(object sender, EventArgs e)
        {
            _feed.Tick(DateTimeOffset.Now);
        }

        private void UpdateActivityChrome()
        {
            if (EmptyState == null || _activityView == null)
            {
                return;
            }

            var visible = LogListBox.Items.Count;
            var total = _feed.CountsFor(_instanceFilter).Total;
            var filtered = _filter != ActivityFilter.All || _searchText.Length > 0;

            EmptyState.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
            ResetFilterButton.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
            EmptyStateText.Text = total > 0
                ? "No entries match the current filter or search."
                : _instanceFilter.HasValue
                    ? "No activity for this TIA instance yet. Calls routed to it and its session events appear here."
                    : "No activity yet. Tool calls from MCP clients and TIA session events appear here.";
        }

        private void LogListBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsDetailOpen && LogListBox.SelectedItem is McpActivityEntry entry)
            {
                // The open detail aside follows the selection (arrow keys, filter changes).
                DetailPanel.ShowEntry(entry);
            }
        }

        private void LogItem_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem item && item.DataContext is McpActivityEntry entry)
            {
                LogListBox.SelectedItem = entry;
                ShowDetails(entry);
            }
        }

        private void LogListBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!(LogListBox.SelectedItem is McpActivityEntry entry))
            {
                return;
            }

            if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                ShowDetails(entry);
                e.Handled = true;
            }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                CopyEntryToClipboard(entry);
                e.Handled = true;
            }
        }

        private void MainWindow_OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchTextBox.Focus();
                SearchTextBox.SelectAll();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && IsDetailOpen && !SearchTextBox.IsKeyboardFocused)
            {
                CloseDetails();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && _instanceTabs.Count > 1)
            {
                var step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? -1 : 1;
                var index = InstanceTabsListBox.SelectedIndex < 0 ? 0 : InstanceTabsListBox.SelectedIndex;
                InstanceTabsListBox.SelectedIndex = (index + step + _instanceTabs.Count) % _instanceTabs.Count;
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers == ModifierKeys.Alt)
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                var chip = key == Key.D1 ? FilterAll
                    : key == Key.D2 ? FilterCalls
                    : key == Key.D3 ? FilterProblems
                    : key == Key.D4 ? FilterSystem
                    : null;
                if (chip != null)
                {
                    chip.IsChecked = true;
                    e.Handled = true;
                }
            }
        }

        private bool IsDetailOpen => DetailPanel.Visibility == Visibility.Visible;

        private void ShowDetails(McpActivityEntry entry)
        {
            DetailPanel.ShowEntry(entry);
            if (IsDetailOpen)
            {
                return;
            }

            DetailSplitterColumn.Width = new GridLength(DetailSplitterWidth);
            DetailColumn.MinWidth = MinDetailWidth;
            DetailColumn.Width = new GridLength(_detailWidth);
            DetailSplitter.Visibility = Visibility.Visible;
            DetailPanel.Visibility = Visibility.Visible;
        }

        /// <summary>Hides the detail aside (close button, Esc, clear) and returns the focus to the list.</summary>
        private void CloseDetails()
        {
            if (!IsDetailOpen)
            {
                return;
            }

            // Keep the width the user dragged to for the next opening.
            _detailWidth = Math.Max(MinDetailWidth, DetailColumn.ActualWidth);
            DetailPanel.Visibility = Visibility.Collapsed;
            DetailSplitter.Visibility = Visibility.Collapsed;
            DetailColumn.MinWidth = 0;
            DetailColumn.Width = new GridLength(0);
            DetailSplitterColumn.Width = new GridLength(0);
            if (LogListBox.SelectedIndex >= 0)
            {
                FocusSelectedItem();
            }
            else
            {
                LogListBox.Focus();
            }
        }

        private void FocusSelectedItem()
        {
            LogListBox.ScrollIntoView(LogListBox.SelectedItem);
            LogListBox.UpdateLayout();
            if (LogListBox.ItemContainerGenerator.ContainerFromIndex(LogListBox.SelectedIndex) is ListBoxItem container)
            {
                container.Focus();
            }
        }

        private void OpenLogFolder_OnClick(object sender, RoutedEventArgs e)
        {
            if (_mcpLog == null)
            {
                return;
            }

            try
            {
                System.IO.Directory.CreateDirectory(_mcpLog.Directory);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _mcpLog.Directory + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Could not open the log folder:\n" + _mcpLog.Directory + "\n\n" + ex.Message, "TiaMcpXE", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// Export menu: the activity list, or the complete conversation (call transcript) of the selected entry's client on
        /// its TIA instance, or of all clients on the instance of the open tab.
        /// </summary>
        private void ExportActivity_OnClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ExportActivityButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var listItem = new MenuItem { Header = "Activity list (JSON)" };
            listItem.Click += (_, __) => ExportActivityList();
            menu.Items.Add(listItem);

            var selected = LogListBox.SelectedItem as McpActivityEntry;
            var instance = selected?.InstanceProcessId ?? _instanceFilter;
            var clientItem = new MenuItem
            {
                Header = selected?.Client != null && instance.HasValue
                    ? "Conversation of " + selected.Client + " on TIA " + instance.Value
                    : "Conversation of one client (select a call in the list first)",
                IsEnabled = _transcripts != null && selected?.Client != null && instance.HasValue
            };
            clientItem.Click += (_, __) => ExportConversation(selected.Client, instance);
            menu.Items.Add(clientItem);

            var instanceItem = new MenuItem
            {
                Header = instance.HasValue ? "Conversation of all clients on TIA " + instance.Value : "Conversation of all clients on one instance (open its tab first)",
                IsEnabled = _transcripts != null && instance.HasValue
            };
            instanceItem.Click += (_, __) => ExportConversation(null, instance);
            menu.Items.Add(instanceItem);

            var folderItem = new MenuItem { Header = "Open transcripts folder", IsEnabled = _transcripts != null };
            folderItem.Click += (_, __) =>
            {
                System.IO.Directory.CreateDirectory(McpTranscriptLog.DefaultDirectory);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + McpTranscriptLog.DefaultDirectory + "\"");
            };
            menu.Items.Add(folderItem);

            menu.Items.Add(new Separator());
            var diagnosticsItem = new MenuItem { Header = "Diagnostics package: logs of the last hour (ZIP)…" };
            diagnosticsItem.Click += (_, __) => ExportDiagnosticsPackage();
            menu.Items.Add(diagnosticsItem);
            menu.IsOpen = true;
        }

        /// <summary>UI log, worker logs and transcripts of the last hour in one ZIP for a bug report.</summary>
        private void ExportDiagnosticsPackage()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save diagnostics package",
                FileName = "TiaMcpXE-diagnostics-" + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".zip",
                DefaultExt = ".zip",
                Filter = "ZIP (*.zip)|*.zip",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                _bridge.CreateDiagnosticsPackage(McpDiagnosticsPackage.DefaultMinutes, dialog.FileName);
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + dialog.FileName + "\"");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Could not write the diagnostics package:\n" + dialog.FileName + "\n\n" + ex.Message, "TiaMcpXE", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ExportConversation(string client, int? instance)
        {
            var now = DateTimeOffset.Now;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export conversation",
                FileName = "tiamcpxe-conversation-" + (instance.HasValue ? "tia" + instance.Value + "-" : string.Empty)
                           + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".json",
                DefaultExt = ".json",
                Filter = "JSON (*.json)|*.json",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                var export = McpTranscriptLog.Export(client, instance, 7, null, dialog.FileName);
                AppendLog("Exported the conversation of " + (client ?? "all clients") + " on TIA " + instance + " (" + export.CallCount
                          + " calls) to " + dialog.FileName + ".");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Could not export the conversation:\n" + dialog.FileName + "\n\n" + ex.Message, "TiaMcpXE", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ExportActivityList()
        {
            var now = DateTimeOffset.Now;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export activity",
                FileName = "tiamcpxe-activity-" + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".json",
                DefaultExt = ".json",
                Filter = "JSON (*.json)|*.json",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                System.IO.File.WriteAllText(dialog.FileName, _feed.ExportJson(now), new System.Text.UTF8Encoding(false));
                AppendLog("Exported " + _feed.TotalCount + " activity entries to " + dialog.FileName + ".");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Could not export the activity list:\n" + dialog.FileName + "\n\n" + ex.Message, "TiaMcpXE", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ClearLog_OnClick(object sender, RoutedEventArgs e)
        {
            CloseDetails();
            _feed.Clear();
            UpdateActivityChrome();
        }

        private async void CopyEntryToClipboard(McpActivityEntry entry)
        {
            if (!await ClipboardText.TrySetTextAsync(entry.ToText(), this))
            {
                AppendLog("Could not copy the entry: the clipboard is in use by another application.", McpActivitySeverity.Warning);
            }
        }

        private static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null)
            {
                return null;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                {
                    return match;
                }

                var nested = FindDescendant<T>(child);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        private void SetServerStatus(bool isRunning, bool hasError)
        {
            _isServerRunning = isRunning && !hasError;
            _serverHasError = hasError;
            var colorKey = hasError ? "Brush.Error" : isRunning ? "Brush.Success" : "Brush.Info";
            var color = ((SolidColorBrush)FindResource(colorKey)).Color;
            StatusText.Text = hasError ? "ERROR" : isRunning ? "RUNNING" : "STOPPED";
            StatusText.Foreground = new SolidColorBrush(color);
            ServerChip.Background = new SolidColorBrush(MediaColor.FromArgb(0x24, color.R, color.G, color.B));
            ServerChip.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(0x59, color.R, color.G, color.B));
            ServerPortsText.Text = "HTTP " + _httpPort + " · TCP " + _tcpPort;
            ServerPortsText.Visibility = _isServerRunning ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- TIA status (status dots of the activity tabs) ----

        /// <summary>
        /// Refreshes the status dots and tooltips of the activity tabs from the bridge state: the combined status on "All"
        /// (project, state, PID, last or running call), one status per instance tab.
        /// </summary>
        private void UpdateTiaStatus()
        {
            TiaStatusSnapshot status;
            try
            {
                status = _bridge.GetTiaStatus();
            }
            catch (Exception ex)
            {
                _allTab.SetStatus("All", _allTab.State, AllTabToolTipPrefix + "status not available: " + ex.Message);
                return;
            }

            var projects = status.Projects == null || status.Projects.Length == 0
                ? "no project"
                : status.Projects.Length == 1
                    ? status.Projects[0]
                    : status.Projects.Length + " projects (" + string.Join(", ", status.Projects) + ")";
            var pid = status.ProcessId.HasValue ? " · PID " + status.ProcessId.Value : string.Empty;
            string text;
            switch (status.State)
            {
                case "busy":
                    text = projects + " · busy: " + status.BusyOperation + Seconds(status.BusyElapsedMs) + pid;
                    break;
                case "released":
                    text = projects + " · released after idle (re-attaches on the next call)" + pid;
                    break;
                case "notResponding":
                    var since = status.NotRespondingSinceUtc.HasValue
                        ? (long)(DateTime.UtcNow - status.NotRespondingSinceUtc.Value).TotalMilliseconds
                        : (long?)null;
                    text = projects + " · not responding" + Seconds(since) + " (open dialog in TIA?)" + pid;
                    break;
                case "idle":
                    text = projects + " · idle" + pid + LastCallText(status);
                    break;
                default:
                    text = "not attached · attaches automatically when exactly one TIA Portal is running";
                    break;
            }

            var details = BuildTiaStatusToolTip(status);
            _allTab.SetStatus(
                "All",
                status.State ?? "notAttached",
                AllTabToolTipPrefix + text + (status.State == null || status.State == "notAttached" ? string.Empty : Environment.NewLine + details));
            try
            {
                _instanceStatuses = _bridge.GetInstanceStatuses();
            }
            catch (Exception ex)
            {
                // Same policy as the combined status above: keep the last known tabs, the next tick retries.
                Trace.TraceWarning("TIA instance status not available: " + ex.Message);
                return;
            }

            SyncInstanceTabs();
            if (SessionsPopup.IsOpen)
            {
                RefreshSessionsTable();
            }
        }

        // ---- Session table: clients, TIA instances, running calls, write leases ----

        private void SessionsToggle_OnChecked(object sender, RoutedEventArgs e)
        {
            RefreshSessionsTable();
        }

        private void RefreshSessionsTable()
        {
            var rows = McpSessionTable.Build(_instanceStatuses, DateTime.UtcNow);
            SessionsItems.ItemsSource = rows;
            SessionsEmptyText.Visibility = rows.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
            SessionsItems.Visibility = rows.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Process id of the session table row a context menu item belongs to; null for the header row.</summary>
        private static int? SessionRowProcessId(object sender)
        {
            return ((sender as FrameworkElement)?.DataContext as McpSessionRow)?.ProcessId;
        }

        private void SessionRestartWorker_OnClick(object sender, RoutedEventArgs e)
        {
            var processId = SessionRowProcessId(sender);
            if (!processId.HasValue)
            {
                return;
            }

            AppendLog(_bridge.RestartWorker(processId.Value), McpActivitySeverity.Info, McpActivityCategory.Tia);
            _instanceStatuses = _bridge.GetInstanceStatuses();
            RefreshSessionsTable();
        }

        private void SessionReleaseClients_OnClick(object sender, RoutedEventArgs e)
        {
            var processId = SessionRowProcessId(sender);
            if (!processId.HasValue)
            {
                return;
            }

            var answer = MessageBox.Show(
                this,
                "Release every MCP client binding of TIA Portal process " + processId.Value + "?\n\nTIA Portal and its projects stay open; "
                + "the clients are told on their next call and bind again with TiaInstance(acquire) or TiaInstance(attach).",
                "TiaMcpXE",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK)
            {
                return;
            }

            AppendLog(_bridge.ReleaseInstanceClients(processId.Value), McpActivitySeverity.Info, McpActivityCategory.Tia);
            _instanceStatuses = _bridge.GetInstanceStatuses();
            RefreshSessionsTable();
        }

        /// <summary>
        /// TIA instances stay open when the server closes, except instances without user
        /// interface, which end with their worker. Asks before closing when such an instance has a project open.
        /// </summary>
        private bool ConfirmCloseWithHeadlessInstances()
        {
            var headless = _bridge.GetInstanceStatuses()
                .Where(s => s.ProcessId.HasValue
                            && string.Equals(s.Mode, "WithoutUserInterface", StringComparison.OrdinalIgnoreCase)
                            && s.Status.Projects != null && s.Status.Projects.Length > 0)
                .ToList();
            if (headless.Count == 0)
            {
                return true;
            }

            var list = string.Join("\n", headless.Select(s => "TIA " + s.ProcessId + ": " + string.Join(", ", s.Status.Projects)));
            return MessageBox.Show(
                this,
                "These TIA Portal instances run without user interface and end with the server; unsaved changes in them are lost:\n\n"
                + list + "\n\nInstances with user interface stay open. Close the server anyway?",
                "TiaMcpXE",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }

        // ---- Activity log: one tab per TIA instance ----

        /// <summary>
        /// Keeps one tab per TIA instance that has a session or entries in the log (ordered by process id, after "All"),
        /// updates their status dots and counts, and drops tabs whose session ended and whose entries were cleared. Tabs
        /// of ended sessions move into the "Ended" menu once the user closes them or <see cref="EndedTabGracePeriod"/>
        /// has passed while they were not selected, so a long-running server does not collect a tab per TIA Portal ever seen.
        /// </summary>
        private void SyncInstanceTabs()
        {
            var statuses = _instanceStatuses.Where(s => s.ProcessId.HasValue).ToDictionary(s => s.ProcessId.Value);
            var ids = new SortedSet<int>(statuses.Keys);
            ids.UnionWith(_feed.InstanceIds);
            var known = _instanceTabs.Concat(_endedTabs).Where(t => t.ProcessId.HasValue).ToDictionary(t => t.ProcessId.Value);
            var selected = InstanceTabsListBox.SelectedItem as ActivityInstanceTab;
            var now = DateTime.UtcNow;
            var visible = new List<ActivityInstanceTab> { _allTab };
            var ended = new List<ActivityInstanceTab>();
            foreach (var id in ids)
            {
                if (!known.TryGetValue(id, out var tab))
                {
                    tab = new ActivityInstanceTab(id);
                }

                if (statuses.TryGetValue(id, out var instance))
                {
                    var status = instance.Status;
                    var project = status.Projects != null && status.Projects.Length > 0 ? status.Projects[0] : null;
                    tab.SetStatus(
                        project == null ? "PID " + id : project + " · PID " + id,
                        status.State ?? "notAttached",
                        BuildInstanceTabToolTip(id, instance));
                    tab.EndedAtUtc = null;
                    tab.IsDismissed = false;
                }
                else
                {
                    tab.SetStatus(tab.Header, ActivityInstanceTab.EndedState, "PID " + id + " · session ended (entries stay until the list is cleared)");
                    if (!tab.EndedAtUtc.HasValue)
                    {
                        tab.EndedAtUtc = now;
                    }
                }

                tab.SetCounts(_feed.CountsFor(id));
                var collapse = tab.IsEnded
                    && (tab.IsDismissed || (tab != selected && now - tab.EndedAtUtc.Value >= EndedTabGracePeriod));
                (collapse ? ended : visible).Add(tab);
            }

            // Update the bound collection in place (no Clear) so the selection survives when its tab stays.
            foreach (var gone in _instanceTabs.Except(visible).ToList())
            {
                _instanceTabs.Remove(gone);
            }

            for (var i = 0; i < visible.Count; i++)
            {
                var current = _instanceTabs.IndexOf(visible[i]);
                if (current < 0)
                {
                    _instanceTabs.Insert(i, visible[i]);
                }
                else if (current != i)
                {
                    _instanceTabs.Move(current, i);
                }
            }

            _endedTabs.Clear();
            _endedTabs.AddRange(ended);
            EndedTabsButton.Visibility = _endedTabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            EndedTabsCountText.Text = _endedTabs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            AutomationProperties.SetName(EndedTabsButton, "Ended TIA sessions, " + _endedTabs.Count + " in the menu");

            _allTab.SetCounts(_feed.CountsFor(null));
            if (InstanceTabsListBox.SelectedItem == null)
            {
                InstanceTabsListBox.SelectedItem = _allTab;
            }

            var shown = InstanceTabsListBox.SelectedItem as ActivityInstanceTab ?? _allTab;
            RunningBadge.Visibility = shown.RunningCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CloseInstanceTab_OnClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ActivityInstanceTab tab && tab.IsEnded)
            {
                tab.IsDismissed = true;
                SyncInstanceTabs();
            }
        }

        private void CloseEndedTabs_OnClick(object sender, RoutedEventArgs e)
        {
            foreach (var tab in _instanceTabs.Where(t => t.IsEnded))
            {
                tab.IsDismissed = true;
            }

            SyncInstanceTabs();
        }

        private void InstanceTabsListBox_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            CloseEndedTabsMenuItem.IsEnabled = _instanceTabs.Any(t => t.IsEnded);
        }

        /// <summary>Lists the ended sessions moved out of the tab strip; picking one brings its tab back and selects it.</summary>
        private void EndedTabsButton_OnClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = EndedTabsButton,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            menu.Items.Add(new MenuItem { Header = "Ended TIA sessions (entries stay until the list is cleared)", IsEnabled = false });
            foreach (var tab in _endedTabs)
            {
                var item = new MenuItem { Header = tab.Header + " · " + tab.TotalCount + " entries" };
                item.Click += (s, args) =>
                {
                    tab.IsDismissed = false;
                    tab.EndedAtUtc = DateTime.UtcNow;
                    SyncInstanceTabs();
                    InstanceTabsListBox.SelectedItem = tab;
                    InstanceTabsListBox.ScrollIntoView(tab);
                };
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        }

        private static string BuildInstanceTabToolTip(int processId, TiaInstanceStatus instance)
        {
            var status = instance.Status;
            var lines = new List<string> { "PID " + processId + " · " + StateWording(status) };
            if (status.ProjectPaths != null)
            {
                lines.AddRange(status.ProjectPaths.Where(p => !string.IsNullOrEmpty(p)));
            }

            if (!string.IsNullOrEmpty(status.Mode))
            {
                lines.Add("Mode: " + status.Mode);
            }

            lines.Add(instance.Clients.Count == 0 ? "No MCP client bound" : "Clients: " + string.Join(", ", instance.Clients));
            if (!string.IsNullOrEmpty(status.LastCall))
            {
                lines.Add("Last call: " + status.LastCall + (status.LastCallOk == false ? " (failed)" : " (ok)"));
            }

            return string.Join(Environment.NewLine, lines);
        }

        private static string StateWording(TiaStatusSnapshot status)
        {
            switch (status.State)
            {
                case "busy":
                    return "busy: " + status.BusyOperation + Seconds(status.BusyElapsedMs);
                case "released":
                    return "released after idle (re-attaches on the next call)";
                case "notResponding":
                    return "not responding (open dialog in TIA?)";
                case "idle":
                    return "idle";
                case "starting":
                    return "starting";
                default:
                    return "not attached";
            }
        }

        private void InstanceTabs_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_activityView == null)
            {
                return;
            }

            if (!(InstanceTabsListBox.SelectedItem is ActivityInstanceTab tab))
            {
                // The selected tab was removed (its session ended and the list was cleared): fall back to "All".
                _ = Dispatcher.BeginInvoke(new Action(() => InstanceTabsListBox.SelectedItem = _allTab), DispatcherPriority.Input);
                return;
            }

            _instanceFilter = tab.ProcessId;
            ActivityRoot.DataContext = tab;
            RunningBadge.Visibility = tab.RunningCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshActivityView();
        }

        private static string Seconds(long? ms)
        {
            return ms.HasValue ? " " + (ms.Value / 1000) + " s" : string.Empty;
        }

        private static string LastCallText(TiaStatusSnapshot status)
        {
            if (string.IsNullOrEmpty(status.LastCall))
            {
                return string.Empty;
            }

            var duration = status.LastCallMs.HasValue
                ? " " + (status.LastCallMs.Value / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s"
                : string.Empty;
            var ended = status.LastCallEndedUtc.HasValue ? " " + status.LastCallEndedUtc.Value.ToLocalTime().ToString("HH:mm:ss") : string.Empty;
            return " · last call: " + status.LastCall + duration + ended;
        }

        private static string BuildTiaStatusToolTip(TiaStatusSnapshot status)
        {
            var lines = new System.Collections.Generic.List<string>();
            if (status.ProjectPaths != null)
            {
                lines.AddRange(status.ProjectPaths.Where(p => !string.IsNullOrEmpty(p)));
            }

            if (!string.IsNullOrEmpty(status.Mode))
            {
                lines.Add("Mode: " + status.Mode);
            }

            if (!string.IsNullOrEmpty(status.LastCall))
            {
                lines.Add("Last call: " + status.LastCall + (status.LastCallOk == false ? " (failed)" : " (ok)"));
            }

            return lines.Count == 0 ? "No TIA Portal session" : string.Join(Environment.NewLine, lines);
        }

        // ---- Openness access test ----

        private async void TestConnection_OnClick(object sender, RoutedEventArgs e)
        {
            await RunAccessTestAsync(null);
        }

        /// <summary>
        /// Attaches to TIA Portal (or starts it when none runs) with auto-confirm paused so the user answers the Openness
        /// access dialog; several running TIA Portal processes are offered in a menu first.
        /// </summary>
        private async Task RunAccessTestAsync(int? processId)
        {
            if (_accessTestRunning)
            {
                return;
            }

            _accessTestRunning = true;
            UpdateTestConnectionButton();
            ShowAccessBanner(McpActivitySeverity.Running, "Connecting to TIA Portal\u2026", string.Empty, closable: false);
            var progress = new Progress<TiaOpennessAccessTestStage>(ShowAccessTestStage);

            TiaOpennessAccessTestResult result = null;
            try
            {
                result = await _bridge.TestOpennessAccessAsync(processId, progress);
            }
            catch (Exception ex)
            {
                var reason = TiaOpennessExceptionClassifier.Unwrap(ex).Message;
                AppendLog("Openness access test failed: " + reason, McpActivitySeverity.Error, McpActivityCategory.Tia);
                ShowAccessBanner(McpActivitySeverity.Error, "Connection test failed", reason);
            }
            finally
            {
                _accessTestRunning = false;
                UpdateTestConnectionButton();
            }

            if (result == null)
            {
                return;
            }

            switch (result.Outcome)
            {
                case TiaOpennessAccessTestOutcome.Confirmed:
                    ShowAccessBanner(McpActivitySeverity.Success, "Access to TIA Portal granted", string.Empty);
                    break;
                case TiaOpennessAccessTestOutcome.ProcessSelectionRequired:
                    AccessTestBanner.Visibility = Visibility.Collapsed;
                    ShowProcessChoice(result);
                    break;
                case TiaOpennessAccessTestOutcome.NotPossible:
                    ShowAccessBanner(McpActivitySeverity.Info, "Connection test not needed", result.Message);
                    break;
                default:
                    ShowAccessBanner(McpActivitySeverity.Error, "Connection test failed", result.Message);
                    break;
            }
        }

        /// <summary>Progress from the STA: what the user has to wait for before the dialog appears.</summary>
        private void ShowAccessTestStage(TiaOpennessAccessTestStage stage)
        {
            const string answer = "Choose \u201CYes to all\u201D so TIA Portal does not ask again on later connections "
                + "(the dialog may open behind other windows). Auto-confirm of this TIA Portal is paused until you answer; tool calls on other instances go on.";
            if (stage == TiaOpennessAccessTestStage.Starting)
            {
                ShowAccessBanner(
                    McpActivitySeverity.Running,
                    "Starting TIA Portal \u2013 then answer the Openness access dialog",
                    "No TIA Portal was running, so one is started; this takes a while. " + answer,
                    closable: false);
            }
            else
            {
                ShowAccessBanner(McpActivitySeverity.Running, "Answer the Openness access dialog in TIA Portal", answer, closable: false);
            }
        }

        private void ShowProcessChoice(TiaOpennessAccessTestResult result)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = TestConnectionButton,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            menu.Items.Add(new MenuItem { Header = "Test which TIA Portal instance?", IsEnabled = false });
            foreach (var process in result.Processes)
            {
                var processId = process.ProcessId;
                var item = new MenuItem { Header = "TIA Portal process " + processId + " (" + process.Mode + ")" };
                item.Click += async (s, e) => await RunAccessTestAsync(processId);
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        }

        private void UpdateTestConnectionButton()
        {
            if (TestConnectionButton == null)
            {
                return;
            }

            var callsRunning = _feed.RunningCount > 0;
            TestConnectionButton.IsEnabled = !_accessTestRunning && !callsRunning;
            TestConnectionButton.Content = _accessTestRunning ? "Waiting for TIA Portal\u2026" : "Test TIA connection";
            if (callsRunning && !_accessTestRunning)
            {
                TestConnectionButton.ToolTip = "Available again when the running tool calls have finished.";
            }
            else
            {
                TestConnectionButton.ToolTip = "Connects to the running TIA Portal (or starts one) so you can answer "
                    + "the Openness access dialog yourself. Choose \u201CYes to all\u201D and TIA Portal stops asking on later connections.";
            }
        }

        private void ShowAccessBanner(McpActivitySeverity kind, string title, string text, bool closable = true)
        {
            _reapplyAccessBanner = () => ShowAccessBanner(kind, title, text, closable);
            string glyph;
            string brushKey;
            byte backgroundAlpha = 0x1A;
            switch (kind)
            {
                case McpActivitySeverity.Running:
                    glyph = "\uE895";
                    brushKey = "Brush.Accent";
                    break;
                case McpActivitySeverity.Success:
                    glyph = "\uE73E";
                    brushKey = "Brush.Success";
                    break;
                case McpActivitySeverity.Warning:
                    glyph = "\uE7BA";
                    brushKey = "Brush.Warning";
                    break;
                case McpActivitySeverity.Error:
                    glyph = "\uE783";
                    brushKey = "Brush.Error";
                    backgroundAlpha = 0x26;
                    break;
                default:
                    glyph = "\uE946";
                    brushKey = "Brush.Link";
                    break;
            }

            var accent = ((SolidColorBrush)FindResource(brushKey)).Color;
            AccessTestBanner.Background = new SolidColorBrush(MediaColor.FromArgb(backgroundAlpha, accent.R, accent.G, accent.B));
            AccessTestBanner.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(0x66, accent.R, accent.G, accent.B));
            AccessTestGlyph.Text = glyph;
            AccessTestGlyph.Foreground = new SolidColorBrush(accent);
            AccessTestTitle.Text = title;
            AccessTestText.Text = text ?? string.Empty;
            AccessTestText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

            // A title-only message is centered; with a second line glyph and close button stay next to the title.
            var alignment = string.IsNullOrEmpty(text) ? VerticalAlignment.Center : VerticalAlignment.Top;
            AccessTestGlyph.VerticalAlignment = alignment;
            AccessTestGlyph.Margin = new Thickness(0, alignment == VerticalAlignment.Top ? 1 : 0, 12, 0);
            AccessTestTextPanel.VerticalAlignment = alignment;
            AccessTestCloseButton.VerticalAlignment = alignment;
            AccessTestCloseButton.Visibility = closable ? Visibility.Visible : Visibility.Collapsed;
            AccessTestGlyphRotation.BeginAnimation(
                RotateTransform.AngleProperty,
                kind == McpActivitySeverity.Running
                    ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever }
                    : null);
            AccessTestBanner.Visibility = Visibility.Visible;
        }

        private void AccessTestClose_OnClick(object sender, RoutedEventArgs e)
        {
            AccessTestGlyphRotation.BeginAnimation(RotateTransform.AngleProperty, null);
            AccessTestBanner.Visibility = Visibility.Collapsed;
        }

        private void ShowLicense_OnClick(object sender, RoutedEventArgs e)
        {
            SettingsToggle.IsChecked = false;
            new LicenseDialog { Owner = this }.ShowDialog();
        }

        private void ShowCapabilities_OnClick(object sender, RoutedEventArgs e)
        {
            SettingsToggle.IsChecked = false;
            new CapabilitiesDialog(_bridge) { Owner = this }.ShowDialog();
        }

        private void ShowSafetySettings_OnClick(object sender, RoutedEventArgs e)
        {
            SettingsToggle.IsChecked = false;
            var dialog = new SafetySettingsDialog { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                var allowed = AllowedTargetAddresses.Allowed;
                var allowedWrite = AllowedTargetAddresses.AllowedWrite;
                AppendLog("Online access saved; read allowed in this session: "
                    + (allowed.Count == 0 ? "no address" : string.Join(", ", allowed))
                    + "; write allowed: " + (allowedWrite.Count == 0 ? "no address" : string.Join(", ", allowedWrite))
                    + " (applies to the next call).");
            }

            UpdateOnlineAccessButton();
        }

        private void ShowProjectServers_OnClick(object sender, RoutedEventArgs e)
        {
            SettingsToggle.IsChecked = false;
            var dialog = new ProjectServersDialog(_bridge) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                AppendLog("Project servers saved; read allowed: "
                    + (AllowedProjectServers.Allowed.Count == 0 ? "none" : string.Join(", ", AllowedProjectServers.Allowed))
                    + "; write allowed: " + (AllowedProjectServers.AllowedWrite.Count == 0 ? "none" : string.Join(", ", AllowedProjectServers.AllowedWrite))
                    + "; delete allowed: " + (AllowedProjectServers.AllowedDelete.Count == 0 ? "none" : string.Join(", ", AllowedProjectServers.AllowedDelete))
                    + " (applies to the next call).");
            }
        }

        private int _onlineAccessRequestsShown;

        /// <summary>A call was refused for an address, or a request was answered (any thread).</summary>
        private void OnlineAccessRequestsChanged(object sender, EventArgs e)
        {
            if (Dispatcher.HasShutdownStarted)
            {
                return;
            }

            _ = Dispatcher.BeginInvoke(new Action(UpdateOnlineAccessButton), DispatcherPriority.Normal);
        }

        /// <summary>
        /// Shows on the Online access button how many addresses calls were refused for: accent style, the count and a
        /// slow pulse until the user opened the dialog and allowed or removed them. A new address is also logged once
        /// and flashes the taskbar entry, since the window is often behind the client that made the call.
        /// </summary>
        private void UpdateOnlineAccessButton()
        {
            var requests = AllowedTargetAddresses.Requests;
            if (requests.Count == 0)
            {
                _onlineAccessRequestsShown = 0;
                OnlineAccessButtonText.Text = "Online access";
                OnlineAccessButton.Style = (Style)FindResource("SecondaryButtonStyle");
                OnlineAccessButton.BeginAnimation(OpacityProperty, null);
                OnlineAccessButton.ClearValue(BackgroundProperty);
                OnlineAccessButton.ClearValue(BorderBrushProperty);
                OnlineAccessButton.ClearValue(BorderThicknessProperty);
                OnlineAccessButton.ClearValue(PaddingProperty);
                OnlineAccessButton.ClearValue(ForegroundProperty);
                OnlineAccessButton.ClearValue(FontWeightProperty);
                OnlineAccessButton.ToolTip = "PLC addresses that online access may reach (go online, download, upload, TiaPlcOnline). "
                    + "Nothing is allowed until you tick Read or Write.";
                AutomationProperties.SetName(OnlineAccessButton, "Online access");
                return;
            }

            var addresses = string.Join(", ", requests.Select(r => r.Address));
            OnlineAccessButtonText.Text = "Online access (" + requests.Count + ")";
            OnlineAccessButton.Style = (Style)FindResource("AccentButtonStyle");

            // The accent style alone is too close to the normal button: warning colour as fill, frame and text.
            var warning = ((SolidColorBrush)FindResource("Brush.Warning")).Color;
            var fill = new SolidColorBrush(MediaColor.FromArgb(0x59, warning.R, warning.G, warning.B));
            fill.Freeze();
            OnlineAccessButton.Background = fill;
            OnlineAccessButton.SetResourceReference(BorderBrushProperty, "Brush.Warning");
            OnlineAccessButton.BorderThickness = new Thickness(2);
            OnlineAccessButton.Padding = new Thickness(11, 5, 11, 5);
            OnlineAccessButton.FontWeight = FontWeights.SemiBold;
            OnlineAccessButton.ToolTip = "A call was refused because " + addresses + (requests.Count == 1 ? " is" : " are")
                + " not allowed. Click to allow " + (requests.Count == 1 ? "it" : "them") + ": the address is already entered, tick Read or Write as the row asks and save.";
            AutomationProperties.SetName(OnlineAccessButton, "Online access, " + requests.Count + " address" + (requests.Count == 1 ? string.Empty : "es") + " waiting");
            OnlineAccessButton.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(1.0, 0.55, new Duration(TimeSpan.FromMilliseconds(700)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });

            if (requests.Count > _onlineAccessRequestsShown)
            {
                var newest = requests[requests.Count - 1];
                AppendLog(
                    "Online access needed: " + (string.IsNullOrEmpty(newest.Operation) ? "a call" : newest.Operation) + " was refused because "
                    + newest.Address + " is not allowed for " + (newest.NeedsWrite ? "writing" : "reading") + ". Click Online access, tick "
                    + (newest.NeedsWrite ? "Write" : "Read") + " for the address and save.",
                    McpActivitySeverity.Warning,
                    McpActivityCategory.Tia);
                TaskbarFlash.Flash(this);
            }

            _onlineAccessRequestsShown = requests.Count;
        }

        /// <summary>
        /// Warns at startup when the development switch confirms the Openness access dialog, and notes that no PLC address
        /// is allowed until the user ticks Read or Write again.
        /// </summary>
        private void LogSafetySettingsNotice()
        {
            if (TiaConnectOptions.FromEnvironmentOrDefault().GetEffectiveOpennessAccessDialogAction() != TiaOpennessAccessDialogAction.None)
            {
                AppendLog(
                    "Development mode: the Openness access dialog is confirmed automatically (TIA_OPENNESS_AUTO_DISMISS). "
                    + "Do not use this outside development.",
                    McpActivitySeverity.Warning,
                    McpActivityCategory.Tia);
            }

            // The Read and Write ticks are never saved, so every start begins with all addresses refused.
            AppendLog(
                "Safety: online access is refused for every PLC address until you tick it under Online access: Read for reading "
                + "(go online, upload, compare, TiaPlcOnline reads), Write for writing (download, writing values, RUN/STOP).",
                McpActivitySeverity.Info,
                McpActivityCategory.Tia);
        }

        private async void CopyHttpEndpoint_OnClick(object sender, RoutedEventArgs e)
        {
            if (!await ClipboardText.TrySetTextAsync(HttpEndpointUrl, this))
            {
                AppendLog("Could not copy the MCP URL: the clipboard is in use by another application.", McpActivitySeverity.Warning);
            }
        }

        private void ShowCursorMcpConfig_OnClick(object sender, RoutedEventArgs e)
        {
            SettingsToggle.IsChecked = false;
            var dialog = new McpConfigDialog(
                CursorMcpConfig.BuildJson(_httpPort),
                CursorMcpConfig.BuildClaudeCodeCommand(_httpPort))
            {
                Owner = this,
            };
            dialog.ShowDialog();
        }

        // ---- Updates (Velopack, releases of the GitHub repository) ----

        /// <summary>
        /// Looks once at startup whether GitHub has a newer release than the installed one and then highlights the update
        /// button. Only for installed copies; failures (offline, rate limit) stay silent: the dialog shows them.
        /// </summary>
        private async Task CheckForNewerReleaseAsync()
        {
            var installed = GitHubReleaseUpdater.InstalledVersion;
            if (installed == null)
            {
                return;
            }

            try
            {
                var releases = await GitHubReleaseUpdater.ListReleasesAsync(includePrereleases: installed.IsPrerelease, System.Threading.CancellationToken.None);
                var newest = releases.FirstOrDefault();
                if (newest != null && newest.Version.CompareTo(installed) > 0)
                {
                    ShowUpdateAvailable(newest);
                }
            }
            catch (Exception ex)
            {
                Trace.TraceInformation("TiaMcpXE update check failed: " + ex.Message);
            }
        }

        private void ShowUpdateAvailable(GitHubReleaseInfo newest)
        {
            UpdateButtonText.Text = "Update to " + newest.DisplayVersion;
            UpdateButton.Style = (Style)FindResource("AccentButtonStyle");
            UpdateButton.ToolTip = "TiaMcpXE " + newest.DisplayVersion + " is available on GitHub. Click to update or to go back to an older version.";
        }

        private void ShowUpdates_OnClick(object sender, RoutedEventArgs e)
        {
            SettingsToggle.IsChecked = false;
            var dialog = new UpdateDialog(ConfirmCloseWithHeadlessInstances) { Owner = this };
            dialog.ShowDialog();
            if (!dialog.InstallScheduled)
            {
                return;
            }

            // The Velopack updater waits for this process to exit, installs the release and starts TiaMcpXE again.
            AppendLog("Installing an update: TiaMcpXE closes and starts again.");
            _closingForUpdate = true;
            Close();
        }
    }
}
