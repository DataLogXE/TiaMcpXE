// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Diagnostics only: probes the TIA Portal main window with <c>IsHungAppWindow</c> (no window messages, no Openness,
    /// no UI Automation) and logs when it stops and resumes responding, together with a bridge state snapshot.
    /// Disable with environment variable <c>TIA_MCP_HANG_WATCH=0</c>. An optional callback runs on the probe thread when a
    /// hang starts (the bridge uses it to release an idle session, see <see cref="DetachOnHangEnvironmentVariable"/>).
    /// </summary>
    public sealed class TiaHangWatchdog : IDisposable
    {
        public const string EnvironmentVariable = "TIA_MCP_HANG_WATCH";

        /// <summary>Set to 0 to keep an idle attached session when TIA hangs (default: release it).</summary>
        public const string DetachOnHangEnvironmentVariable = "TIA_MCP_HANG_DETACH";

        private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan RepeatInterval = TimeSpan.FromSeconds(60);

        private readonly Func<int?> _processIdProvider;
        private readonly Func<string> _describeBridgeState;
        private readonly Action<string> _log;
        private readonly Action<int> _onHangStarted;
        private readonly TiaHangTracker _tracker = new TiaHangTracker();
        private readonly object _gate = new object();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Thread _thread;
        private DateTime _lastHangReportUtc;
        private bool _probeErrorLogged;
        private bool _disposed;

        public TiaHangWatchdog(
            Func<int?> processIdProvider,
            Func<string> describeBridgeState,
            Action<string> log,
            Action<int> onHangStarted = null)
        {
            _onHangStarted = onHangStarted;
            _processIdProvider = processIdProvider ?? throw new ArgumentNullException(nameof(processIdProvider));
            _describeBridgeState = describeBridgeState ?? (() => string.Empty);
            _log = log ?? (_ => { });
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "TiaHangWatchdog"
            };
            _thread.Start();
        }

        public static bool EnabledFromEnvironment
        {
            get
            {
                var raw = Environment.GetEnvironmentVariable(EnvironmentVariable);
                return !(raw == "0" || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase));
            }
        }

        public static bool DetachOnHangFromEnvironment
        {
            get
            {
                var raw = Environment.GetEnvironmentVariable(DetachOnHangEnvironmentVariable);
                return !(raw == "0" || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>Since when the watched TIA process does not respond; null while it responds.</summary>
        public DateTime? HungSinceUtc
        {
            get
            {
                lock (_gate)
                {
                    return _tracker.HungSinceUtc;
                }
            }
        }

        /// <summary>JSON-safe status for TiaInstance(info) / TiaServer(status).</summary>
        public object GetStatus()
        {
            // The probe takes a new process only every few seconds; report the current one right after start/attach.
            int? current;
            try
            {
                current = _processIdProvider();
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                _log("TIA hang watch: process id lookup failed: " + ex.Message);
                current = null;
            }

            lock (_gate)
            {
                var sameProcess = current == _tracker.ProcessId;
                return new
                {
                    enabled = true,
                    processId = current ?? _tracker.ProcessId,
                    hung = sameProcess && _tracker.HungSinceUtc.HasValue,
                    hungSince = sameProcess ? Format(_tracker.HungSinceUtc) : null,
                    hangCount = _tracker.HangCount,
                    lastHangEndedAt = Format(_tracker.LastHangEndedUtc),
                    lastHangDurationMs = _tracker.LastHangDuration.HasValue
                        ? (long?)_tracker.LastHangDuration.Value.TotalMilliseconds
                        : null
                };
            }
        }

        private void Run()
        {
            var token = _cts.Token;
            while (!token.WaitHandle.WaitOne(ProbeInterval))
            {
                try
                {
                    Probe();
                }
                catch (Exception ex)
                {
                    if (!_probeErrorLogged)
                    {
                        _probeErrorLogged = true;
                        _log("TIA hang watch: probe failed: " + ex.Message);
                    }
                }
            }
        }

        private void Probe()
        {
            var processId = _processIdProvider();
            var hung = processId.HasValue ? IsMainWindowHung(processId.Value) : null;
            var now = DateTime.UtcNow;
            TiaHangTracker.Transition transition;
            DateTime? hungSince;
            TimeSpan? duration;
            lock (_gate)
            {
                transition = _tracker.Observe(processId, hung, now);
                hungSince = _tracker.HungSinceUtc;
                duration = _tracker.LastHangDuration;
            }

            switch (transition)
            {
                case TiaHangTracker.Transition.HangStarted:
                    _lastHangReportUtc = now;
                    _log("TIA hang: TIA Portal process " + processId + " stopped responding (main window hung for more than " + TiaHangTracker.DefaultMinimumHangDuration.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s). "
                        + _describeBridgeState());
                    if (processId.HasValue)
                    {
                        _onHangStarted?.Invoke(processId.Value);
                    }

                    break;
                case TiaHangTracker.Transition.HangEnded:
                    _log("TIA hang ended: TIA Portal main window responds again after "
                        + (duration?.TotalSeconds ?? 0).ToString("0.0", CultureInfo.InvariantCulture) + " s. " + _describeBridgeState());
                    break;
                default:
                    if (hungSince.HasValue && now - _lastHangReportUtc >= RepeatInterval)
                    {
                        _lastHangReportUtc = now;
                        _log("TIA hang continues: TIA Portal process " + processId + " not responding for "
                            + (now - hungSince.Value).TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s. "
                            + _describeBridgeState());
                    }

                    break;
            }
        }

        /// <summary>True/false for the process main window; null when the process or its main window is gone.</summary>
        private static bool? IsMainWindowHung(int processId)
        {
            try
            {
                // MainWindowHandle enumerates windows only; no process handle rights needed (TIA may run elevated).
                using (var process = Process.GetProcessById(processId))
                {
                    var window = process.MainWindowHandle;
                    return window == IntPtr.Zero ? (bool?)null : IsHungAppWindow(window);
                }
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static string Format(DateTime? utc)
        {
            return utc?.ToString("o", CultureInfo.InvariantCulture);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cts.Cancel();
            if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(5)))
            {
                _log("TIA hang watch: probe thread did not stop within 5 s.");
            }

            _cts.Dispose();
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsHungAppWindow(IntPtr hWnd);
    }
}
