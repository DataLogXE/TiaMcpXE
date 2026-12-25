// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    public enum TiaOpennessAccessTestOutcome
    {
        /// <summary>The attach or start succeeded: the user allowed the access (or it was already allowed permanently).</summary>
        Confirmed,

        /// <summary>Several TIA Portal processes run; the caller must pass one of <see cref="TiaOpennessAccessTestResult.Processes"/>.</summary>
        ProcessSelectionRequired,

        /// <summary>The test cannot run in the current state (e.g. the bridge itself started the connected instance).</summary>
        NotPossible,

        /// <summary>The attach or start failed, or the access was denied.</summary>
        Failed
    }

    /// <summary>Step the access test is waiting in (reported before the blocking Openness call).</summary>
    public enum TiaOpennessAccessTestStage
    {
        /// <summary>Attaching to a running TIA Portal; the access dialog appears now.</summary>
        Attaching,

        /// <summary>No TIA Portal was running: starting one with user interface; the access dialog follows.</summary>
        Starting
    }

    /// <summary>Outcome of <see cref="TiaBridgeService.TestOpennessAccessAsync"/>.</summary>
    public sealed class TiaOpennessAccessTestResult
    {
        public TiaOpennessAccessTestResult(
            TiaOpennessAccessTestOutcome outcome,
            string message,
            IReadOnlyList<(int ProcessId, string Mode)> processes,
            bool startedNewInstance = false)
        {
            Outcome = outcome;
            Message = message ?? string.Empty;
            Processes = processes ?? Array.Empty<(int, string)>();
            StartedNewInstance = startedNewInstance;
        }

        public TiaOpennessAccessTestOutcome Outcome { get; }

        public string Message { get; }

        public IReadOnlyList<(int ProcessId, string Mode)> Processes { get; }

        /// <summary>True when the test started TIA Portal; that instance stays open and connected.</summary>
        public bool StartedNewInstance { get; }
    }

    /// <summary>
    /// Openness access test: attaches to a running TIA Portal process (or starts one when none runs) with the automatic
    /// dismissal of the "Openness access" dialog paused, so the user can answer it ("Yes to all" remembers the bridge
    /// and stops the dialog on later connections).
    /// </summary>
    public sealed partial class TiaBridgeService
    {
        /// <summary>TiaPortal.GetProcess timeout; the following Attach waits for the user's answer to the dialog.</summary>
        private const int AccessTestGetProcessTimeoutMs = 10000;

        /// <summary>
        /// Runs the access test on the Openness STA (queued behind running MCP calls). Without
        /// <paramref name="processId"/> the single running TIA Portal process is used, or TIA Portal is started with user
        /// interface when none runs. A session that was attached before is attached again afterwards; otherwise an attach
        /// made only for the test is released right away. A started instance stays connected (releasing it would close it).
        /// </summary>
        public Task<TiaOpennessAccessTestResult> TestOpennessAccessAsync(
            int? processId,
            IProgress<TiaOpennessAccessTestStage> progress = null,
            CancellationToken cancellationToken = default)
        {
            return _sta.RunAsync(() => TestOpennessAccessCore(processId, progress), cancellationToken, null, "openness.access.test");
        }

        private TiaOpennessAccessTestResult TestOpennessAccessCore(int? requestedProcessId, IProgress<TiaOpennessAccessTestStage> progress)
        {
            EnsureBridgeReady();
            var processes = ListTiaProcesses();
            if (processes.Count == 0)
            {
                return StartForAccessTest(processes, progress);
            }

            int processId;
            if (requestedProcessId.HasValue)
            {
                if (processes.All(p => p.ProcessId != requestedProcessId.Value))
                {
                    return new TiaOpennessAccessTestResult(
                        TiaOpennessAccessTestOutcome.Failed,
                        "The selected TIA Portal instance is no longer running.",
                        processes);
                }

                processId = requestedProcessId.Value;
            }
            else if (processes.Count > 1)
            {
                return new TiaOpennessAccessTestResult(
                    TiaOpennessAccessTestOutcome.ProcessSelectionRequired,
                    processes.Count + " TIA Portal instances are running; choose one.",
                    processes);
            }
            else
            {
                processId = processes[0].ProcessId;
            }

            bool wasAttached;
            bool owned;
            int? previousProcessId;
            string previousAttachedBy;
            lock (_sync)
            {
                wasAttached = _tiaPortalInstance != null;
                owned = _ownedByBridge;
                previousProcessId = _attachedProcessId;
                previousAttachedBy = _attachedBy;
            }

            if (wasAttached && owned)
            {
                return new TiaOpennessAccessTestResult(
                    TiaOpennessAccessTestOutcome.NotPossible,
                    "The connected TIA Portal was started by the bridge, so its access is already granted. "
                    + "Releasing it would close TIA Portal, so the test does not run.",
                    processes);
            }

            if (wasAttached)
            {
                // An existing session already passed the dialog; release it so the attach below asks again.
                DisconnectPortalSessionCore(keepModelCache: true);
            }

            WriteLog("Openness access test: attaching to TIA Portal process " + processId
                + " with auto-confirm paused. Answer the Openness access dialog in TIA Portal (\"Yes to all\" stops it for later connections).");
            progress?.Report(TiaOpennessAccessTestStage.Attaching);
            try
            {
                using (TiaOpennessAccessDialogHandler.PauseAutoDismissForProcess(processId))
                {
                    AttachToProcess(processId, AccessTestGetProcessTimeoutMs);
                }

                VerifyAttachedSession(previousAttachedBy);
            }
            catch (Exception ex)
            {
                var inner = TiaOpennessExceptionClassifier.Unwrap(ex);
                var reason = inner.Message;
                WriteLog("Openness access test failed for TIA Portal process " + processId + ": " + inner);
                if (_tiaPortalInstance != null)
                {
                    // Attached, but a step after it failed: leave no half-usable session behind.
                    DisconnectPortalSessionCore(keepModelCache: true);
                }

                return new TiaOpennessAccessTestResult(TiaOpennessAccessTestOutcome.Failed, reason, processes);
            }

            if (wasAttached && previousProcessId == processId)
            {
                // Keep the session the MCP client was using.
                TrackAttachedProcess(previousAttachedBy ?? "attach");
            }
            else
            {
                // Only the access was tested: release the session; the next MCP call attaches as usual.
                DisconnectPortalSessionCore(keepModelCache: true);
            }

            WriteLog("Openness access test: access to TIA Portal process " + processId + " granted.");
            return new TiaOpennessAccessTestResult(TiaOpennessAccessTestOutcome.Confirmed, "Access to TIA Portal granted.", processes);
        }

        /// <summary>
        /// Runs the steps TiaInstance(attach) does after Attach(), so the test does not report access while a real attach
        /// fails. Keeps the auto-attach suppression, which tracking a process would lift.
        /// </summary>
        private void VerifyAttachedSession(string attachedBy)
        {
            bool suppressed;
            lock (_sync)
            {
                suppressed = _autoAttachSuppressed;
            }

            try
            {
                TrackAttachedProcess(attachedBy ?? "attach");
                BuildInstanceInfo();
            }
            finally
            {
                lock (_sync)
                {
                    _autoAttachSuppressed = suppressed;
                }
            }

            if (_tiaPortalInstance == null)
            {
                throw new InvalidOperationException("The TIA Portal process ended during the access test.");
            }
        }

        /// <summary>No TIA Portal runs: starts one with user interface (as TiaInstance start) so the access dialog appears.</summary>
        private TiaOpennessAccessTestResult StartForAccessTest(
            IReadOnlyList<(int ProcessId, string Mode)> processes,
            IProgress<TiaOpennessAccessTestStage> progress)
        {
            bool attached;
            lock (_sync)
            {
                attached = _tiaPortalInstance != null;
            }

            if (attached)
            {
                // Stale session of a TIA Portal that is gone.
                DisconnectPortalSessionCore(keepModelCache: true);
            }

            WriteLog("Openness access test: no TIA Portal is running; starting one with user interface and auto-confirm paused. "
                + "Answer the Openness access dialog in TIA Portal (\"Yes to all\" stops it for later connections).");
            progress?.Report(TiaOpennessAccessTestStage.Starting);
            try
            {
                // Exclusive start gate: while the user answers, no other start may add a TIA Portal whose dialog the
                // pause below would hold back too; other starts wait, attaches to running instances go on.
                PortalStartGate.EnterWriteLock();
                try
                {
                    var existing = ListTiaProcesses().Select(p => p.ProcessId).ToList();
                    using (TiaOpennessAccessDialogHandler.PauseAutoDismissForNewProcesses(existing))
                    {
                        StartNewPortalInstanceCore(withUi: true);
                    }
                }
                finally
                {
                    PortalStartGate.ExitWriteLock();
                }

                TrackAttachedProcess("start");
            }
            catch (Exception ex)
            {
                var reason = TiaOpennessExceptionClassifier.Unwrap(ex).Message;
                WriteLog("Openness access test: starting TIA Portal failed: " + reason);
                CloseInstanceStartedForAccessTest();
                return new TiaOpennessAccessTestResult(TiaOpennessAccessTestOutcome.Failed, reason, processes);
            }

            WriteLog("Openness access test: TIA Portal started and access granted; the instance stays open and connected.");
            return new TiaOpennessAccessTestResult(
                TiaOpennessAccessTestOutcome.Confirmed,
                "Access to TIA Portal granted.",
                ListTiaProcesses(),
                startedNewInstance: true);
        }

        /// <summary>Best effort after a failed start: releases a half-created instance (disposing a started one closes it).</summary>
        private void CloseInstanceStartedForAccessTest()
        {
            bool attached;
            lock (_sync)
            {
                attached = _tiaPortalInstance != null;
            }

            if (!attached)
            {
                return;
            }

            try
            {
                DisconnectPortalSessionCore(keepModelCache: true);
            }
            catch (Exception ex)
            {
                WriteLog("Openness access test: closing the started TIA Portal failed: " + TiaOpennessExceptionClassifier.Unwrap(ex).Message);
            }
        }
    }
}
