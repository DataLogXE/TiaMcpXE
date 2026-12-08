// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Session health of the attached TIA Portal process: liveness via the OS process handle, reset after session
    /// loss, and automatic attach when exactly one suitable TIA Portal process runs.
    /// (No bridge handler blocks in this file; handlers live in TiaBridgeService.cs.)
    /// </summary>
    public sealed partial class TiaBridgeService
    {
        private static readonly TimeSpan AutoAttachCooldown = TimeSpan.FromSeconds(30);

        private Process _attachedProcess;
        private string _attachedBy;
        private SessionLossInfo _lastSessionLoss;
        private bool _autoAttachSuppressed;
        private int? _autoAttachFailedProcessId;
        private DateTime _autoAttachFailedUtc;

        private sealed class SessionLossInfo
        {
            public int? ProcessId;
            public DateTime DetectedUtc;
            public string Reason;
        }

        internal static bool AutoAttachEnabled
        {
            get
            {
                var raw = Environment.GetEnvironmentVariable("TIA_MCP_AUTO_ATTACH");
                return !(raw == "0" || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>Remembers how the session was established and opens a handle for cheap liveness checks.</summary>
        private void TrackAttachedProcess(string attachedBy)
        {
            Process process = null;
            if (_attachedProcessId.HasValue)
            {
                try
                {
                    process = Process.GetProcessById(_attachedProcessId.Value);
                }
                catch (ArgumentException)
                {
                    // Process already gone; the next liveness check reports the loss.
                }
                catch (InvalidOperationException)
                {
                    // Process exited between lookup and access.
                }
            }

            lock (_sync)
            {
                _attachedProcess?.Dispose();
                _attachedProcess = process;
                _attachedBy = attachedBy;
                _autoAttachSuppressed = false;
                _idleDetached = null;
                _lastKnownProcessId = _attachedProcessId ?? _lastKnownProcessId;
            }
        }

        private void ClearTrackedProcess(bool suppressAutoAttach)
        {
            lock (_sync)
            {
                _attachedProcess?.Dispose();
                _attachedProcess = null;
                _attachedBy = null;
                if (suppressAutoAttach)
                {
                    // An explicit disconnect or terminate also cancels the pending re-attach after idle detach.
                    _autoAttachSuppressed = true;
                    _idleDetached = null;
                }
            }
        }

        /// <summary>True when the tracked TIA Portal process has exited (handle-based, no Openness call).</summary>
        private bool HasAttachedProcessExited()
        {
            lock (_sync)
            {
                if (_attachedProcess == null)
                {
                    return false;
                }

                try
                {
                    return _attachedProcess.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// Health for status output: alive, lost (process exited, not yet reset), idleDetached (released after inactivity,
        /// the next call re-attaches), or none.
        /// </summary>
        private string SessionHealth
        {
            get
            {
                if (_tiaPortalInstance == null)
                {
                    lock (_sync)
                    {
                        return _idleDetached != null ? "idleDetached" : "none";
                    }
                }

                return HasAttachedProcessExited() ? "lost" : "alive";
            }
        }

        private object LastSessionLossInfo
        {
            get
            {
                var loss = _lastSessionLoss;
                return loss == null
                    ? null
                    : new
                    {
                        processId = loss.ProcessId,
                        detectedAt = loss.DetectedUtc.ToString("o", CultureInfo.InvariantCulture),
                        reason = loss.Reason
                    };
            }
        }

        /// <summary>Resets the session when the attached process exited (STA only). Returns true when a loss was detected.</summary>
        private bool DetectSessionLoss()
        {
            if (_tiaPortalInstance == null || !HasAttachedProcessExited())
            {
                return false;
            }

            ResetLostSession("TIA Portal process " + _attachedProcessId + " exited.");
            return true;
        }

        /// <summary>Drops a dead session without touching TIA (STA only).</summary>
        private void ResetLostSession(string reason)
        {
            var processId = _attachedProcessId;
            try
            {
                DetachConfirmationHandler();
            }
            catch (Exception ex)
            {
                WriteLog("Detaching confirmation handler after session loss failed: " + ex.Message);
            }

            lock (_sync)
            {
                try
                {
                    (_tiaPortalInstance as IDisposable)?.Dispose();
                }
                catch (Exception ex)
                {
                    WriteLog("Disposing the lost TIA Portal session failed: " + ex.Message);
                }

                _tiaPortalInstance = null;
                _ownedByBridge = false;
                _attachedProcessId = null;
                _portalMode = null;
                _cachedOpenProjectCount = null;
                _lastSessionLoss = new SessionLossInfo { ProcessId = processId, DetectedUtc = DateTime.UtcNow, Reason = reason };
            }

            ClearTrackedProcess(suppressAutoAttach: false);
            SimaticMlModelCache.Shared.ClearScope(_cacheScope);
            WriteLog("TIA session lost: " + reason);
        }

        /// <summary>
        /// Attaches automatically when policy allows (STA only). Returns false with a reason when no attach happened.
        /// </summary>
        private bool TryAutoAttach(out string reason)
        {
            bool suppressed;
            int? cooldownPid;
            lock (_sync)
            {
                suppressed = _autoAttachSuppressed;
                cooldownPid = _autoAttachFailedProcessId.HasValue && DateTime.UtcNow - _autoAttachFailedUtc < AutoAttachCooldown
                    ? _autoAttachFailedProcessId
                    : null;
            }

            List<(int ProcessId, string Mode)> processes;
            try
            {
                processes = ListTiaProcesses();
            }
            catch (Exception ex)
            {
                reason = "Listing TIA Portal processes failed: " + TiaOpennessExceptionClassifier.Unwrap(ex).Message;
                return false;
            }

            // A session pinned to one process (multi-client routing) re-attaches to that process after an idle detach, even
            // when other TIA processes run ("2 TIA Portal processes are running" after idle detach).
            var pinned = PinnedProcessId;
            var decision = pinned.HasValue && processes.Exists(p => p.ProcessId == pinned.Value) && !suppressed && cooldownPid != pinned
                ? new TiaAutoAttachPolicy.Decision { Attach = true, ProcessId = pinned.Value, Mode = processes.Find(p => p.ProcessId == pinned.Value).Mode }
                : TiaAutoAttachPolicy.Decide(processes, AutoAttachEnabled, suppressed, cooldownPid);
            if (!decision.Attach)
            {
                reason = decision.Reason;
                return false;
            }

            NotifyOpennessDialogActivityStart();
            try
            {
                AttachToProcess(decision.ProcessId, 5000);
                TrackAttachedProcess("auto");
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    _autoAttachFailedProcessId = decision.ProcessId;
                    _autoAttachFailedUtc = DateTime.UtcNow;
                }

                reason = "Auto-attach to TIA Portal process " + decision.ProcessId + " failed: "
                    + TiaOpennessExceptionClassifier.Unwrap(ex).Message;
                WriteLog(reason);
                return false;
            }
            finally
            {
                NotifyOpennessDialogActivityEnd();
            }

            var notice = "Auto-attached to TIA Portal process " + decision.ProcessId + " (" + decision.Mode + ").";
            TiaMcpCallContext.AddNotice(notice);
            WriteLog(notice);
            reason = null;
            return true;
        }

        /// <summary>Running TIA Portal processes (id, mode) via static <c>TiaPortal.GetProcesses</c>.</summary>
        private List<(int ProcessId, string Mode)> ListTiaProcesses()
        {
            var getProcesses = _tiaPortalType.GetMethod("GetProcesses", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (getProcesses == null)
            {
                throw new InvalidOperationException("TiaPortal.GetProcesses() is not available in loaded Openness assembly.");
            }

            var result = new List<(int, string)>();
            if (getProcesses.Invoke(null, null) is System.Collections.IEnumerable processCollection)
            {
                foreach (var process in processCollection)
                {
                    if (process == null)
                    {
                        continue;
                    }

                    var processType = process.GetType();
                    var id = GetIntProperty(processType, process, "Id");
                    if (id.HasValue)
                    {
                        result.Add((id.Value, GetStringProperty(processType, process, "Mode")));
                    }
                }
            }

            return result;
        }
    }
}
