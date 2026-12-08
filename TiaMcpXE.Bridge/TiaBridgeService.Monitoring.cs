// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Background monitoring while Openness is loaded: idle detach of attached TIA sessions with automatic re-attach on
    /// the next call (<see cref="TiaIdleDetachPolicy"/>), and the TIA hang watchdog (<see cref="TiaHangWatchdog"/>).
    /// </summary>
    public sealed partial class TiaBridgeService
    {
        private static readonly TimeSpan IdleDetachCheckInterval = TimeSpan.FromSeconds(1);

        private readonly TimeSpan? _idleDetachDelay =
            TiaIdleDetachPolicy.ParseDelay(Environment.GetEnvironmentVariable(TiaIdleDetachPolicy.EnvironmentVariable));

        private Timer _idleDetachTimer;
        private TiaHangWatchdog _hangWatchdog;
        private long _lastMcpActivityTicks;
        private int _idleDetachQueued;
        private IdleDetachInfo _idleDetached;
        private int? _lastKnownProcessId;

        private sealed class IdleDetachInfo
        {
            public int ProcessId;
            public string AttachedBy;
            public DateTime DetachedUtc;
        }

        private DateTime LastMcpActivityUtc => new DateTime(Interlocked.Read(ref _lastMcpActivityTicks), DateTimeKind.Utc);

        private void MarkMcpActivity()
        {
            Interlocked.Exchange(ref _lastMcpActivityTicks, DateTime.UtcNow.Ticks);
        }

        private void StartMonitoring()
        {
            StopMonitoring();
            MarkMcpActivity();
            if (_idleDetachDelay.HasValue)
            {
                _idleDetachTimer = new Timer(OnIdleDetachTick, null, IdleDetachCheckInterval, IdleDetachCheckInterval);
                WriteLog("Idle detach: on, attached TIA sessions are released after "
                    + _idleDetachDelay.Value.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)
                    + " s without MCP calls and re-attached on the next call (" + TiaIdleDetachPolicy.EnvironmentVariable + "=0 disables).");
            }
            else
            {
                WriteLog("Idle detach: off (" + TiaIdleDetachPolicy.EnvironmentVariable + ").");
            }

            if (TiaHangWatchdog.EnabledFromEnvironment)
            {
                var detachOnHang = TiaHangWatchdog.DetachOnHangFromEnvironment;
                _hangWatchdog = new TiaHangWatchdog(
                    GetWatchedProcessId,
                    DescribeBridgeStateForDiagnostics,
                    WriteLog,
                    detachOnHang ? OnTiaHangStarted : (Action<int>)null);
                WriteLog("TIA hang watch: on (" + TiaHangWatchdog.EnvironmentVariable + "=0 disables); "
                    + (detachOnHang
                        ? "an idle attached session is released when TIA hangs (" + TiaHangWatchdog.DetachOnHangEnvironmentVariable + "=0 keeps it)."
                        : "sessions are kept when TIA hangs (" + TiaHangWatchdog.DetachOnHangEnvironmentVariable + ")."));
            }
        }

        private void StopMonitoring()
        {
            var timer = Interlocked.Exchange(ref _idleDetachTimer, null);
            timer?.Dispose();
            var watchdog = Interlocked.Exchange(ref _hangWatchdog, null);
            watchdog?.Dispose();
        }

        /// <summary>Timer callback (thread pool): cheap check without Openness; queues the detach on the STA when due.</summary>
        private void OnIdleDetachTick(object state)
        {
            try
            {
                if (_disposed || !IsIdleDetachDue())
                {
                    return;
                }

                if (Interlocked.Exchange(ref _idleDetachQueued, 1) == 1)
                {
                    return;
                }

                _sta.RunAsync(
                    () =>
                    {
                        try
                        {
                            IdleDetachCore();
                        }
                        finally
                        {
                            Volatile.Write(ref _idleDetachQueued, 0);
                        }

                        return 0;
                    },
                    CancellationToken.None,
                    null,
                    "idle.detach").ContinueWith(
                    t => WriteLog("Idle detach failed: " + TiaOpennessExceptionClassifier.Unwrap(t.Exception).Message),
                    TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (ObjectDisposedException)
            {
                // Bridge shutdown raced with the timer; StopMonitoring disposes the timer right after.
                Volatile.Write(ref _idleDetachQueued, 0);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _idleDetachQueued, 0);
                WriteLog("Idle detach check failed: " + ex.Message);
            }
        }

        private bool IsIdleDetachDue()
        {
            bool attached;
            bool owned;
            lock (_sync)
            {
                attached = _tiaPortalInstance != null;
                owned = _ownedByBridge;
            }

            return TiaIdleDetachPolicy.IsDue(_idleDetachDelay, attached, owned, _sta.IsIdle, LastMcpActivityUtc, DateTime.UtcNow);
        }

        /// <summary>Releases the attached session (STA only) when still idle; the TIA Portal process keeps running.</summary>
        private void IdleDetachCore()
        {
            int? processId;
            string attachedBy;
            bool attached;
            bool owned;
            lock (_sync)
            {
                processId = _attachedProcessId;
                attachedBy = _attachedBy;
                attached = _tiaPortalInstance != null;
                owned = _ownedByBridge;
            }

            // The running item is this one, so a pending count above zero means an MCP call waits behind it.
            if (!processId.HasValue
                || _sta.PendingCount > 0
                || !TiaIdleDetachPolicy.IsDue(_idleDetachDelay, attached, owned, staIdle: true, LastMcpActivityUtc, DateTime.UtcNow)
                || DetectSessionLoss())
            {
                return;
            }

            var idleSeconds = (DateTime.UtcNow - LastMcpActivityUtc).TotalSeconds;
            DisconnectPortalSessionCore(keepModelCache: true);
            lock (_sync)
            {
                _idleDetached = new IdleDetachInfo
                {
                    ProcessId = processId.Value,
                    AttachedBy = attachedBy ?? "auto",
                    DetachedUtc = DateTime.UtcNow
                };
            }

            WriteLog("Idle detach: released TIA Portal process " + processId.Value + " after "
                + idleSeconds.ToString("0", CultureInfo.InvariantCulture) + " s without MCP calls; the next call re-attaches.");
        }

        /// <summary>
        /// Hang watch callback (probe thread): TIA stopped responding while the bridge holds an attached session. When no
        /// MCP call runs, the session is released like an idle detach (the next call re-attaches); stopping the MCP server
        /// was the only way to free TIA in such hangs. Sessions the bridge started itself are kept (disposing them would
        /// close TIA).
        /// </summary>
        private void OnTiaHangStarted(int processId)
        {
            try
            {
                bool attached;
                bool owned;
                int? attachedProcessId;
                lock (_sync)
                {
                    attached = _tiaPortalInstance != null;
                    owned = _ownedByBridge;
                    attachedProcessId = _attachedProcessId;
                }

                if (_disposed || !attached || attachedProcessId != processId)
                {
                    return;
                }

                if (owned || !_sta.IsIdle)
                {
                    WriteLog("TIA hang: session to TIA Portal process " + processId + " kept ("
                        + (owned ? "started by this server" : "an MCP call is running") + ").");
                    return;
                }

                if (Interlocked.Exchange(ref _idleDetachQueued, 1) == 1)
                {
                    return;
                }

                _sta.RunAsync(
                    () =>
                    {
                        try
                        {
                            HangDetachCore(processId);
                        }
                        finally
                        {
                            Volatile.Write(ref _idleDetachQueued, 0);
                        }

                        return 0;
                    },
                    CancellationToken.None,
                    null,
                    "hang.detach").ContinueWith(
                    t => WriteLog("TIA hang: releasing the session failed: " + TiaOpennessExceptionClassifier.Unwrap(t.Exception).Message),
                    TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (ObjectDisposedException)
            {
                Volatile.Write(ref _idleDetachQueued, 0);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _idleDetachQueued, 0);
                WriteLog("TIA hang: releasing the session failed: " + ex.Message);
            }
        }

        /// <summary>Releases the attached session after a TIA hang (STA only) unless an MCP call queued meanwhile.</summary>
        private void HangDetachCore(int processId)
        {
            string attachedBy;
            lock (_sync)
            {
                if (_tiaPortalInstance == null || _ownedByBridge || _attachedProcessId != processId)
                {
                    return;
                }

                attachedBy = _attachedBy;
            }

            if (_sta.PendingCount > 0)
            {
                WriteLog("TIA hang: session to TIA Portal process " + processId + " kept (an MCP call is queued).");
                return;
            }

            WriteLog("TIA hang: releasing the idle session to TIA Portal process " + processId + " so TIA can continue.");
            DisconnectPortalSessionCore(keepModelCache: true);
            lock (_sync)
            {
                _idleDetached = new IdleDetachInfo
                {
                    ProcessId = processId,
                    AttachedBy = attachedBy ?? "auto",
                    DetachedUtc = DateTime.UtcNow
                };
            }

            WriteLog("TIA hang: released TIA Portal process " + processId + "; the next call re-attaches.");
        }

        /// <summary>
        /// Re-attaches to the process released by idle detach (STA only), independent of the auto-attach policy.
        /// Returns false when nothing was idle-detached or the process is gone / refuses the attach.
        /// </summary>
        private bool TryReattachAfterIdleDetach()
        {
            IdleDetachInfo detached;
            lock (_sync)
            {
                detached = _idleDetached;
                _idleDetached = null;
            }

            if (detached == null)
            {
                return false;
            }

            string failure = null;
            NotifyOpennessDialogActivityStart();
            try
            {
                if (ListTiaProcesses().Any(p => p.ProcessId == detached.ProcessId))
                {
                    AttachToProcess(detached.ProcessId, 5000);
                    TrackAttachedProcess(detached.AttachedBy);
                }
                else
                {
                    failure = "TIA Portal process " + detached.ProcessId + " is no longer running.";
                }
            }
            catch (Exception ex)
            {
                failure = TiaOpennessExceptionClassifier.Unwrap(ex).Message;
            }
            finally
            {
                NotifyOpennessDialogActivityEnd();
            }

            if (failure != null)
            {
                var notice = "Re-attach after idle detach failed: " + failure;
                TiaMcpCallContext.AddNotice(notice);
                WriteLog(notice);
                return false;
            }

            WriteLog("Idle detach: re-attached to TIA Portal process " + detached.ProcessId + " after "
                + (DateTime.UtcNow - detached.DetachedUtc).TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s.");
            return true;
        }

        private object IdleDetachStatus
        {
            get
            {
                IdleDetachInfo detached;
                lock (_sync)
                {
                    detached = _idleDetached;
                }

                return new
                {
                    enabled = _idleDetachDelay.HasValue,
                    delaySeconds = _idleDetachDelay?.TotalSeconds,
                    detached = detached != null,
                    processId = detached?.ProcessId,
                    detachedAt = detached?.DetachedUtc.ToString("o", CultureInfo.InvariantCulture)
                };
            }
        }

        private int? GetWatchedProcessId()
        {
            lock (_sync)
            {
                return _attachedProcessId ?? _idleDetached?.ProcessId ?? _lastKnownProcessId;
            }
        }

        /// <summary>One-line bridge state for hang diagnostics; any thread, never touches Openness.</summary>
        private string DescribeBridgeStateForDiagnostics()
        {
            var now = DateTime.UtcNow;
            bool attached;
            int? processId;
            string attachedBy;
            bool owned;
            IdleDetachInfo detached;
            lock (_sync)
            {
                attached = _tiaPortalInstance != null;
                processId = _attachedProcessId;
                attachedBy = _attachedBy;
                owned = _ownedByBridge;
                detached = _idleDetached;
            }

            var text = new StringBuilder("Bridge state: session=");
            if (attached)
            {
                text.Append("attached to ").Append(processId).Append(" (").Append(attachedBy ?? "?").Append(owned ? ", owned" : string.Empty).Append(')');
            }
            else if (detached != null)
            {
                text.Append("idle-detached from ").Append(detached.ProcessId).Append(' ').Append(Ago(now, detached.DetachedUtc));
            }
            else
            {
                text.Append("none");
            }

            var started = _sta.CurrentWorkStartedUtc;
            text.Append("; sta=").Append(started.HasValue
                ? "busy " + (_sta.CurrentWorkName ?? "?") + " for " + (now - started.Value).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s"
                : "idle");
            text.Append(", queue ").Append(_sta.PendingCount);

            var lastCompleted = _sta.LastCompletedUtc;
            text.Append("; lastCall=").Append(lastCompleted.HasValue
                ? (_sta.LastCompletedWorkName ?? "?") + " ended " + Ago(now, lastCompleted.Value)
                : "none");
            text.Append("; lastMcpActivity=").Append(Ago(now, LastMcpActivityUtc));

            var eventUtc = _confirmationHandler.LastEventUtc;
            text.Append("; lastOpennessEvent=").Append(eventUtc.HasValue ? Ago(now, eventUtc.Value) + " " + _confirmationHandler.LastEvent : "none");

            var dialogUtc = TiaOpennessAccessDialogHandler.LastDismissalUtc;
            text.Append("; lastAccessDialog=").Append(dialogUtc.HasValue ? Ago(now, dialogUtc.Value) + " " + TiaOpennessAccessDialogHandler.LastDismissal : "none");
            text.Append("; accessDialogWatcher=").Append(_opennessDialogWatcher != null ? "on" : "off");
            return text.ToString();
        }

        private static string Ago(DateTime nowUtc, DateTime utc)
        {
            return (nowUtc - utc).TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s ago";
        }
    }
}
