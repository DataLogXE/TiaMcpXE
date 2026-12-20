// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Background watch for the Siemens "Openness Zugriff" / "Openness access" dialog. Uses UI Automation
    /// first, then standard Win32 button / BM_CLICK. Official alternatives: Windows group "Siemens TIA Openness"
    /// and signed host apps per Siemens documentation.
    /// </summary>
    public static class TiaOpennessAccessDialogHandler
    {
        private const int BmClick = 0x00F5;
        private const int MaxTextLength = 512;
        private const int PostClickSettleMs = 350;
        private const int MaxChildTextSamples = 220;

        private static string _lastDismissal;
        private static long _lastDismissalTicks;
        private static long _pendingSinceTicks;
        private static long _pendingSeenTicks;
        private static int _pauseCount;

        /// <summary>
        /// UTC time since which an Openness access dialog is visible and the watcher could not confirm it (e.g. on a locked
        /// Windows session, test run 2), or null. Attach calls block until the user answers it.
        /// </summary>
        public static DateTime? PendingDialogSinceUtc => GetPendingDialogSince(DateTime.UtcNow);

        /// <summary>
        /// A scan that saw the dialog counts only this long: when no scan has confirmed it since (watcher stopped, scan
        /// hangs or keeps failing), the dialog is no longer reported, so calls after the answer are not shown as blocked.
        /// </summary>
        internal static TimeSpan PendingSeenLifetime => new TimeSpan(Interlocked.Read(ref _pendingSeenLifetimeTicks));

        private static readonly TimeSpan MinPendingSeenLifetime = TimeSpan.FromSeconds(15);
        private static long _pendingSeenLifetimeTicks = MinPendingSeenLifetime.Ticks;

        /// <summary>Three idle scans, at least 15 s, so a slow idle interval does not hide a dialog that still waits.</summary>
        private static void SetPendingSeenLifetime(TimeSpan idlePoll)
        {
            var lifetime = TimeSpan.FromTicks(idlePoll.Ticks * 3);
            Interlocked.Exchange(ref _pendingSeenLifetimeTicks, (lifetime > MinPendingSeenLifetime ? lifetime : MinPendingSeenLifetime).Ticks);
        }

        internal static DateTime? GetPendingDialogSince(DateTime nowUtc)
        {
            var ticks = Interlocked.Read(ref _pendingSinceTicks);
            if (ticks == 0)
            {
                return null;
            }

            var seen = Interlocked.Read(ref _pendingSeenTicks);
            if (seen == 0 || nowUtc - new DateTime(seen, DateTimeKind.Utc) > PendingSeenLifetime)
            {
                return null;
            }

            return new DateTime(ticks, DateTimeKind.Utc);
        }

        /// <summary>Sets or clears <see cref="PendingDialogSinceUtc"/> as a scan would (unit tests).</summary>
        internal static void SetPendingDialogSinceForTest(DateTime? sinceUtc, DateTime? lastSeenUtc = null)
        {
            Interlocked.Exchange(ref _pendingSeenTicks, sinceUtc.HasValue ? (lastSeenUtc ?? DateTime.UtcNow).Ticks : 0);
            Interlocked.Exchange(ref _pendingSinceTicks, sinceUtc?.Ticks ?? 0);
        }

        /// <summary>Records the outcome of one scan; a scan that failed counts as "no dialog seen".</summary>
        internal static void RecordScan(bool dialogVisible, bool dismissed)
        {
            if (!dialogVisible || dismissed)
            {
                ClearPendingDialog();
            }
            else
            {
                var now = DateTime.UtcNow.Ticks;
                Interlocked.Exchange(ref _pendingSeenTicks, now);
                Interlocked.CompareExchange(ref _pendingSinceTicks, now, 0);
            }
        }

        /// <summary>Forgets a waiting dialog, e.g. when the watcher that reported it stops.</summary>
        internal static void ClearPendingDialog()
        {
            Interlocked.Exchange(ref _pendingSinceTicks, 0);
            Interlocked.Exchange(ref _pendingSeenTicks, 0);
        }

        /// <summary>Button and method of the most recent dismissed Openness access dialog (diagnostics), or null.</summary>
        public static string LastDismissal => Volatile.Read(ref _lastDismissal);

        /// <summary>UTC time of the most recent dismissed Openness access dialog, or null.</summary>
        public static DateTime? LastDismissalUtc
        {
            get
            {
                var ticks = Interlocked.Read(ref _lastDismissalTicks);
                return ticks == 0 ? (DateTime?)null : new DateTime(ticks, DateTimeKind.Utc);
            }
        }

        /// <summary>True while a pause holds the watcher back for some dialog (the user answers it).</summary>
        public static bool IsAutoDismissPaused => Volatile.Read(ref _pauseCount) > 0;

        private const string TiaPortalProcessName = "Siemens.Automation.Portal";
        private static readonly object PauseSync = new object();
        private static readonly List<PauseScope> Pauses = new List<PauseScope>();

        /// <summary>
        /// Stops the background watcher from clicking the dialog of TIA Portal process <paramref name="processId"/> until
        /// the returned handle is disposed, so the user can answer it (e.g. "Yes to all"). Dialogs of other TIA Portal
        /// processes are still confirmed, so parallel MCP calls on other instances are not held up.
        /// </summary>
        public static IDisposable PauseAutoDismissForProcess(int processId)
        {
            return AddPause(new PauseScope(processId, null));
        }

        /// <summary>
        /// Like <see cref="PauseAutoDismissForProcess"/> for a TIA Portal that is about to be started: holds back dialogs
        /// of TIA Portal processes not in <paramref name="existingProcessIds"/>. The caller makes sure no other start runs
        /// meanwhile (see TiaBridgeService portal start gate).
        /// </summary>
        public static IDisposable PauseAutoDismissForNewProcesses(IEnumerable<int> existingProcessIds)
        {
            return AddPause(new PauseScope(null, new HashSet<int>(existingProcessIds ?? Array.Empty<int>())));
        }

        private static IDisposable AddPause(PauseScope scope)
        {
            lock (PauseSync)
            {
                Pauses.Add(scope);
            }

            Interlocked.Increment(ref _pauseCount);
            return new PauseHandle(scope);
        }

        /// <summary>
        /// True when a pause holds back a dialog owned by <paramref name="ownerProcessId"/>. A dialog whose owner is not
        /// a TIA Portal process (or unknown) is held back by any pause, as before scoped pauses.
        /// </summary>
        internal static bool IsPausedForOwner(int? ownerProcessId, bool ownerIsTiaPortal)
        {
            lock (PauseSync)
            {
                if (Pauses.Count == 0)
                {
                    return false;
                }

                if (!ownerProcessId.HasValue || !ownerIsTiaPortal)
                {
                    return true;
                }

                foreach (var pause in Pauses)
                {
                    if (pause.Matches(ownerProcessId.Value))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private sealed class PauseScope
        {
            private readonly int? _processId;
            private readonly HashSet<int> _existingProcessIds;

            public PauseScope(int? processId, HashSet<int> existingProcessIds)
            {
                _processId = processId;
                _existingProcessIds = existingProcessIds;
            }

            public bool Matches(int ownerProcessId)
            {
                return _processId.HasValue
                    ? _processId.Value == ownerProcessId
                    : !_existingProcessIds.Contains(ownerProcessId);
            }
        }

        private sealed class PauseHandle : IDisposable
        {
            private readonly PauseScope _scope;
            private int _disposed;

            public PauseHandle(PauseScope scope)
            {
                _scope = scope;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    lock (PauseSync)
                    {
                        Pauses.Remove(_scope);
                    }

                    Interlocked.Decrement(ref _pauseCount);
                }
            }
        }

        private static void RecordDismissal(string description)
        {
            Volatile.Write(ref _lastDismissal, description);
            Interlocked.Exchange(ref _lastDismissalTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>
        /// Starts a background STA <see cref="System.Threading.Thread"/> (UI Automation) that polls for the dialog
        /// and invokes the button per <see cref="TiaConnectOptions.GetEffectiveOpennessAccessDialogAction"/>, unless that is
        /// <see cref="TiaOpennessAccessDialogAction.None"/>. Dispose to cancel.
        /// </summary>
        public static IDisposable StartBackgroundWatcher(TiaConnectOptions options, Action<string> log)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            var sink = log ?? (Action<string>)(_ => { });
            var action = options.GetEffectiveOpennessAccessDialogAction();
            var off = Environment.GetEnvironmentVariable("TIA_OPENNESS_NO_AUTO_DISMISS");
            if (string.Equals(off, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(off, "true", StringComparison.OrdinalIgnoreCase))
            {
                return NoopDisposable.Instance;
            }

            // Without the development switch the watcher only observes: it never clicks, but reports a dialog waiting
            // for the user (PendingDialogSinceUtc) so a blocked attach is visible in TiaInstance(info).
            return new Session(sink, options, action);
        }

        /// <summary>
        /// Notifies the running watcher (if any) that an active connect/open phase started so that
        /// scanning runs at <see cref="TiaConnectOptions.OpennessAccessDialogPollInterval"/> rather than the idle interval.
        /// </summary>
        public static void NotifyActivityStart(IDisposable watcher)
        {
            (watcher as Session)?.NotifyActivityStart();
        }

        /// <summary>Notifies the running watcher that the active connect/open phase ended.</summary>
        public static void NotifyActivityEnd(IDisposable watcher)
        {
            (watcher as Session)?.NotifyActivityEnd();
        }

        private sealed class NoopDisposable : IDisposable
        {
            public static readonly NoopDisposable Instance = new NoopDisposable();
            public void Dispose()
            {
            }
        }

        private sealed class Session : IDisposable
        {
            private readonly CancellationTokenSource _cts;
            private readonly Thread _uiThread;
            private readonly TimeSpan _activePoll;
            private readonly TimeSpan _idlePoll;
            private readonly TimeSpan _activeWindow;
            private long _lastActivityTicksUtc;
            private bool _disposed;

            public Session(Action<string> log, TiaConnectOptions options, TiaOpennessAccessDialogAction action)
            {
                _cts = new CancellationTokenSource();
                _activePoll = ClampPositive(options.OpennessAccessDialogPollInterval, TimeSpan.FromMilliseconds(750));
                _idlePoll = ClampPositive(options.OpennessAccessDialogIdlePollInterval, TimeSpan.FromMilliseconds(3000));
                if (_idlePoll < _activePoll)
                {
                    _idlePoll = _activePoll;
                }

                _activeWindow = ClampPositive(options.OpennessAccessDialogActiveWindow, TimeSpan.FromSeconds(60));
                SetPendingSeenLifetime(_idlePoll);
                Volatile.Write(ref _lastActivityTicksUtc, DateTime.UtcNow.Ticks);

                log(action == TiaOpennessAccessDialogAction.None
                    ? "Openness access: watcher observes only; the user answers the dialog (TIA_OPENNESS_AUTO_DISMISS=1 confirms it, development only)."
                    : "Openness access: DEVELOPMENT watcher on (STA), action=" + action
                        + ", active=" + (int)_activePoll.TotalMilliseconds + " ms"
                        + ", idle=" + (int)_idlePoll.TotalMilliseconds + " ms"
                        + " (set TIA_OPENNESS_NO_AUTO_DISMISS=1 to disable).");
                _uiThread = new Thread(() => WatcherLoop(log, action, _cts.Token, this))
                {
                    IsBackground = true,
                };
                _uiThread.SetApartmentState(ApartmentState.STA);
                _uiThread.Start();
            }

            public void NotifyActivityStart()
            {
                Volatile.Write(ref _lastActivityTicksUtc, DateTime.UtcNow.Ticks);
            }

            public void NotifyActivityEnd()
            {
                // Don't reset to zero immediately; keep _activeWindow grace for trailing dialogs.
                Volatile.Write(ref _lastActivityTicksUtc, DateTime.UtcNow.Ticks);
            }

            internal int GetCurrentPollMs()
            {
                var lastTicks = Volatile.Read(ref _lastActivityTicksUtc);
                var elapsed = DateTime.UtcNow - new DateTime(lastTicks, DateTimeKind.Utc);
                var poll = elapsed <= _activeWindow ? _activePoll : _idlePoll;
                return (int)Math.Max(1, Math.Min(60000, poll.TotalMilliseconds));
            }

            private static TimeSpan ClampPositive(TimeSpan value, TimeSpan fallback)
            {
                return value > TimeSpan.Zero ? value : fallback;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                try
                {
                    _cts.Cancel();
                }
                catch
                {
                    // ignored
                }

                if (_uiThread != null && _uiThread.IsAlive)
                {
                    if (!_uiThread.Join(8000))
                    {
                        // avoid abort on net48: leave background thread; token is cancelled
                    }
                }

                try
                {
                    _cts.Dispose();
                }
                catch
                {
                    // ignored
                }

                // No scan reports the dialog any more; a stale value made every later call look blocked by it.
                ClearPendingDialog();
            }
        }

        private static void WatcherLoop(
            Action<string> log,
            TiaOpennessAccessDialogAction action,
            CancellationToken token,
            Session session)
        {
            var pendingLogged = false;
            while (true)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    // While paused the scan still runs without clicking, so a waiting dialog is reported (a paused watcher hid the dialog and the call waited 73 min without blockedBy).
                    TryDismissAllMatching(action, log);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // A failed scan cannot confirm the dialog; keeping the old value reported it after it was answered.
                    RecordScan(false, false);
                    if (!pendingLogged)
                    {
                        log("Openness access dialog: scan error: " + ex.Message);
                        pendingLogged = true;
                    }
                }

                var pollMs = session.GetCurrentPollMs();
                if (token.WaitHandle.WaitOne(pollMs))
                {
                    return;
                }
            }
        }

        private static bool TryDismissAllMatching(TiaOpennessAccessDialogAction action, Action<string> log)
        {
            var list = new List<IntPtr>(4);
            EnumWindows(
                (hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd) || hWnd == IntPtr.Zero)
                {
                    return true;
                }

                TryGetWindowTitle(hWnd, out var title);
                if (!IsPotentialOpennessDialog(hWnd, title) || IsWindowOfAnotherProgram(hWnd))
                {
                    return true;
                }

                list.Add(hWnd);
                return true;
            },
                IntPtr.Zero);

            var dismissed = false;
            var waiting = false;
            foreach (var hWnd in list)
            {
                if (action == TiaOpennessAccessDialogAction.None || IsPausedForWindow(hWnd))
                {
                    waiting = true;
                    continue;
                }

                if (TryDismissOnWindow(hWnd, action, log))
                {
                    dismissed = true;
                }
                else
                {
                    waiting = true;
                }
            }

            // Reports a dialog that still waits for the user (paused or not clickable) even when another one was confirmed.
            RecordScan(waiting, false);
            return dismissed;
        }

        /// <summary>
        /// True when the window surely belongs to a program that is not from Siemens, e.g. a browser, editor or chat
        /// window whose title happens to name the dialog. An owner that cannot be read counts as possible TIA Portal.
        /// </summary>
        private static bool IsWindowOfAnotherProgram(IntPtr hWnd)
        {
            GetWindowThreadProcessId(hWnd, out var ownerPid);
            if (ownerPid == 0)
            {
                return false;
            }

            try
            {
                using (var process = System.Diagnostics.Process.GetProcessById((int)ownerPid))
                {
                    return IsForeignProcessName(process.ProcessName);
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        internal static bool IsForeignProcessName(string processName)
        {
            return !string.IsNullOrEmpty(processName)
                && !processName.StartsWith("Siemens.", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPausedForWindow(IntPtr hWnd)
        {
            if (!IsAutoDismissPaused)
            {
                return false;
            }

            GetWindowThreadProcessId(hWnd, out var ownerPid);
            if (ownerPid == 0)
            {
                return IsPausedForOwner(null, false);
            }

            bool isTiaPortal;
            try
            {
                using (var process = System.Diagnostics.Process.GetProcessById((int)ownerPid))
                {
                    isTiaPortal = string.Equals(process.ProcessName, TiaPortalProcessName, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (ArgumentException)
            {
                // The owner ended meanwhile; hold the dialog back like an unknown owner.
                isTiaPortal = false;
            }

            return IsPausedForOwner((int)ownerPid, isTiaPortal);
        }

        private static bool IsOpennessAccessTitle(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return false;
            }

            var t = title.Trim();
            if (t.Length == 0)
            {
                return false;
            }

            var hasOpenness = t.IndexOf("Openness", StringComparison.OrdinalIgnoreCase) >= 0;
            var hasAccessWord =
                t.IndexOf("Zugriff", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("Access", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("Zugang", StringComparison.OrdinalIgnoreCase) >= 0;

            if (hasOpenness && hasAccessWord)
            {
                return true;
            }

            if (t.IndexOf("Siemens", StringComparison.OrdinalIgnoreCase) >= 0
                && t.IndexOf("TIA", StringComparison.OrdinalIgnoreCase) >= 0
                && (t.IndexOf("application", StringComparison.OrdinalIgnoreCase) >= 0
                    || t.IndexOf("Anwendung", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }

            if (hasOpenness && t.IndexOf("security", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (hasOpenness && t.IndexOf("Sicherheit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private static bool IsPotentialOpennessDialog(IntPtr hWnd, string title)
        {
            if (IsOpennessAccessTitle(title))
            {
                return true;
            }

            if (!TryGetClassNameManaged(hWnd, out var cls))
            {
                return false;
            }

            // Siemens dialogs are often standard dialog windows with generic or delayed title updates.
            if (!string.Equals(cls, "#32770", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return HasOpennessMarkersInWindowText(hWnd);
        }

        private static bool HasOpennessMarkersInWindowText(IntPtr hWnd)
        {
            var texts = new List<string>(64);

            if (TryGetWindowText(hWnd, out var ownText))
            {
                texts.Add(ownText);
            }

            EnumChildWindows(
                hWnd,
                (child, _) =>
                {
                    if (texts.Count >= MaxChildTextSamples)
                    {
                        return false;
                    }

                    if (TryGetWindowText(child, out var childText))
                    {
                        texts.Add(childText);
                    }

                    return true;
                },
                IntPtr.Zero);

            var joined = string.Join(" ", texts).ToLowerInvariant();
            if (joined.Length == 0)
            {
                return false;
            }

            return joined.Contains("openness")
                && (joined.Contains("zugriff")
                    || joined.Contains("access")
                    || joined.Contains("security")
                    || joined.Contains("sicherheit"));
        }

        private static bool TryDismissOnWindow(
            IntPtr hWnd,
            TiaOpennessAccessDialogAction action,
            Action<string> log)
        {
            if (TryUiaInvokeButton(hWnd, action, log, out var uiaName))
            {
                if (WaitForWindowToClose(hWnd, PostClickSettleMs))
                {
                    RecordDismissal(uiaName + " (UIA)");
                    log("Openness access dialog dismissed: " + uiaName + " (UIA).");
                    return true;
                }

                log("Openness access dialog: UIA click on '" + uiaName + "' did not close window yet; retrying.");
            }

            if (TryWin32ClickButton(hWnd, action, out var w32Name))
            {
                if (WaitForWindowToClose(hWnd, PostClickSettleMs))
                {
                    RecordDismissal(w32Name + " (Win32)");
                    log("Openness access dialog dismissed: " + w32Name + " (Win32).");
                    return true;
                }

                log("Openness access dialog: Win32 click on '" + w32Name + "' did not close window yet; retrying.");
            }

            return false;
        }

        private static bool TryUiaInvokeButton(
            IntPtr hWnd,
            TiaOpennessAccessDialogAction action,
            Action<string> log,
            out string invokeName)
        {
            invokeName = null;
            try
            {
                var root = AutomationElement.FromHandle(hWnd);
                if (root == null)
                {
                    return false;
                }

                return TryInvokeMatchingButtonInSubtree(root, action, log, out invokeName);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryInvokeMatchingButtonInSubtree(
            AutomationElement root,
            TiaOpennessAccessDialogAction action,
            Action<string> log,
            out string nameOut)
        {
            if (TryInvokeByControlType(root, action, log, ControlType.Button, out nameOut))
            {
                return true;
            }

            if (TryInvokeInDescendantsAnyControl(root, action, log, out nameOut))
            {
                return true;
            }

            return false;
        }

        private static bool TryInvokeByControlType(
            AutomationElement root,
            TiaOpennessAccessDialogAction action,
            Action<string> log,
            ControlType controlType,
            out string nameOut)
        {
            nameOut = null;
            var list = new List<AutomationElement>();
            WalkByControlType(root, controlType, list);
            return TryInvokeFromElementList(list, action, log, out nameOut);
        }

        private static bool TryInvokeInDescendantsAnyControl(
            AutomationElement root,
            TiaOpennessAccessDialogAction action,
            Action<string> log,
            out string nameOut)
        {
            nameOut = null;
            AutomationElementCollection all;
            try
            {
                all = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
            }
            catch
            {
                return false;
            }

            if (all == null)
            {
                return false;
            }

            const int cap = 800;
            var nmax = all.Count;
            if (nmax > cap)
            {
                nmax = cap;
            }

            var list = new List<AutomationElement>(nmax);
            for (int i = 0; i < nmax; i++)
            {
                list.Add(all[i]);
            }

            return TryInvokeFromElementList(list, action, log, out nameOut);
        }

        private static bool TryInvokeFromElementList(
            IReadOnlyList<AutomationElement> list,
            TiaOpennessAccessDialogAction action,
            Action<string> log,
            out string nameOut)
        {
            nameOut = null;
            foreach (var el in list)
            {
                string n;
                try
                {
                    n = el.Current.Name ?? string.Empty;
                }
                catch
                {
                    continue;
                }

                if (!MatchesActionButton(n, action))
                {
                    continue;
                }

                if (TryInvokeElement(el, out var err))
                {
                    nameOut = n;
                    return true;
                }

                if (action == TiaOpennessAccessDialogAction.AcceptAndRemember && !string.IsNullOrEmpty(err))
                {
                    log("Openness access: invoke failed for remember button (" + err + "). Running as administrator may be required for a remembered allow.");
                }
            }

            return false;
        }

        private static void WalkByControlType(AutomationElement root, ControlType controlType, List<AutomationElement> outList)
        {
            var find = new PropertyCondition(AutomationElement.ControlTypeProperty, controlType);
            AutomationElementCollection all;
            try
            {
                all = root.FindAll(TreeScope.Descendants, find);
            }
            catch
            {
                return;
            }

            if (all == null)
            {
                return;
            }

            for (int i = 0; i < all.Count; i++)
            {
                outList.Add(all[i]);
            }
        }

        private static bool MatchesActionButton(string name, TiaOpennessAccessDialogAction action)
        {
            var t = (name ?? string.Empty).Trim();
            var n = NormalizeLabelForMatch(t);
            switch (action)
            {
                case TiaOpennessAccessDialogAction.AcceptOnce:
                    if ((n.Contains("alle") && n.Contains("ja"))
                        || (n.Contains("all") && n.Contains("yes")))
                    {
                        return false;
                    }

                    return n == "ja"
                        || n.StartsWith("ja")
                        || n == "yes"
                        || n.StartsWith("yes")
                        || n == "ok"
                        || n == "allow"
                        || n.StartsWith("allow");
                case TiaOpennessAccessDialogAction.AcceptAndRemember:
                    return (n.Contains("ja") && n.Contains("alle"))
                        || (n.Contains("yes") && n.Contains("all"))
                        || n.Contains("yestoall")
                        || n.Contains("alwaysallow")
                        || n.Contains("allowalways");
                default:
                    return false;
            }
        }

        private static string NormalizeLabelForMatch(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                }
            }

            return sb.ToString();
        }

        private static bool TryInvokeElement(AutomationElement el, out string error)
        {
            error = null;
            try
            {
                object p;
                try
                {
                    p = el.GetCurrentPattern(InvokePattern.Pattern);
                }
                catch
                {
                    p = null;
                }

                if (p is InvokePattern inv)
                {
                    inv.Invoke();
                    return true;
                }

                error = "no Invoke pattern";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            return false;
        }

        private static bool TryWin32ClickButton(
            IntPtr rootHwnd,
            TiaOpennessAccessDialogAction action,
            out string nameOut)
        {
            nameOut = null;
            var hit = new List<IntPtr>();
            MatchChildWin32Rec(rootHwnd, action, hit);
            foreach (var b in hit)
            {
                if (!IsWindowEnabled(b))
                {
                    continue;
                }

                if (TryGetWindowText(b, out var t))
                {
                    if (TryClickButtonHandle(rootHwnd, b))
                    {
                        nameOut = t;
                        return true;
                    }
                }
            }

            if (TryWin32ClickButtonFlat(rootHwnd, action, out nameOut))
            {
                return true;
            }

            return false;
        }

        private static bool MatchChildWin32Rec(IntPtr hWnd, TiaOpennessAccessDialogAction action, List<IntPtr> hit)
        {
            if (!IsWindowVisible(hWnd) || hWnd == IntPtr.Zero)
            {
                return true;
            }

            if (TryGetWindowText(hWnd, out var txt) && MatchesActionButton(txt, action) && GetButtonLikeClass(hWnd))
            {
                hit.Add(hWnd);
            }

            EnumChildWindows(
                hWnd,
                (child, lParam) =>
            {
                MatchChildWin32Rec(child, action, hit);
                return true;
            },
                IntPtr.Zero);
            return true;
        }

        private static bool GetButtonLikeClass(IntPtr h)
        {
            if (!TryGetClassNameManaged(h, out var cls) || string.IsNullOrEmpty(cls))
            {
                return false;
            }

            if (string.Equals(cls, "Button", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (cls.IndexOf("BUTTON", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private static bool TryWin32ClickButtonFlat(
            IntPtr hWnd,
            TiaOpennessAccessDialogAction action,
            out string nameOut)
        {
            nameOut = null;
            string foundText = null;
            EnumChildWindows(
                hWnd,
                (child, l) =>
            {
                if (TryGetWindowText(child, out var txt) && MatchesActionButton(txt, action) && GetButtonLikeClass(child))
                {
                    if (TryClickButtonHandle(hWnd, child))
                    {
                        foundText = txt;
                        return false;
                    }
                }

                return true;
            },
                IntPtr.Zero);
            nameOut = foundText;
            return foundText != null;
        }

        private static bool TryClickButtonHandle(IntPtr rootHwnd, IntPtr buttonHwnd)
        {
            if (buttonHwnd == IntPtr.Zero || !IsWindow(buttonHwnd) || !IsWindowEnabled(buttonHwnd))
            {
                return false;
            }

            try
            {
                SetForegroundWindow(rootHwnd);
            }
            catch
            {
                // best effort only
            }

            SendMessage(buttonHwnd, BmClick, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(40);
            if (!IsWindow(buttonHwnd))
            {
                return true;
            }

            PostMessage(buttonHwnd, BmClick, IntPtr.Zero, IntPtr.Zero);
            return true;
        }

        private static bool TryGetWindowText(IntPtr h, out string text)
        {
            var sb = new StringBuilder(MaxTextLength);
            if (GetWindowText(h, sb, MaxTextLength) == 0 && sb.Length == 0)
            {
                text = null;
                return false;
            }

            text = sb.ToString();
            return !string.IsNullOrEmpty(text);
        }

        private static bool TryGetClassNameManaged(IntPtr h, out string cls)
        {
            var sb = new StringBuilder(MaxTextLength);
            if (GetClassNameNative(h, sb, MaxTextLength) == 0)
            {
                cls = null;
                return false;
            }

            cls = sb.ToString();
            return !string.IsNullOrEmpty(cls);
        }

        private static bool TryGetWindowTitle(IntPtr hWnd, out string title)
        {
            if (!IsWindow(hWnd))
            {
                title = null;
                return false;
            }

            var len = GetWindowTextLength(hWnd);
            if (len <= 0)
            {
                title = null;
                return false;
            }

            var cap = len + 1;
            if (cap > 4096)
            {
                cap = 4096;
            }

            var sb = new StringBuilder(cap);
            if (GetWindowText(hWnd, sb, cap) == 0)
            {
                title = null;
                return false;
            }

            title = sb.ToString();
            return !string.IsNullOrEmpty(title);
        }

        private static bool WaitForWindowToClose(IntPtr hWnd, int timeoutMs)
        {
            if (!IsWindow(hWnd) || !IsWindowVisible(hWnd))
            {
                return true;
            }

            var waited = 0;
            const int sliceMs = 50;
            while (waited < timeoutMs)
            {
                Thread.Sleep(sliceMs);
                waited += sliceMs;
                if (!IsWindow(hWnd) || !IsWindowVisible(hWnd))
                {
                    return true;
                }
            }

            return !IsWindow(hWnd) || !IsWindowVisible(hWnd);
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode, SetLastError = true)]
        private delegate bool EnumWindowProcDelegate(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
        private static extern int GetClassNameNative(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(
            IntPtr hWndParent,
            EnumWindowProcDelegate lpfn,
            IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowProcDelegate lpfn, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    }
}
