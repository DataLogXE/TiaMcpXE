// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// The real worker session: one <see cref="TiaBridgeService"/> with its own Openness STA thread. Besides the bridge
    /// methods it answers worker control methods (<c>worker.*</c>) that the in-process router calls as C# members.
    /// </summary>
    public sealed class BridgeWorkerTarget : IWorkerSessionTarget
    {
        /// <summary>Sets <c>pinnedProcessId</c> and <c>cacheScope</c> of the session before its first attach.</summary>
        public const string ConfigureMethod = "worker.configure";

        /// <summary>Number of open projects (<c>count</c>, null when unknown).</summary>
        public const string OpenProjectCountMethod = "worker.openProjectCount";

        /// <summary>Locations of the loaded <c>Siemens.*</c> assemblies (diagnostics; proves one Openness version per worker).</summary>
        public const string LoadedAssembliesMethod = "worker.loadedAssemblies";

        /// <summary>
        /// Openness access test in the worker, so a "Yes to all" in the access dialog is remembered for
        /// <c>TiaMcpXE.Worker.exe</c>, the program that attaches. Stages arrive as notices with <see cref="AccessTestStagePrefix"/>.
        /// </summary>
        public const string AccessTestMethod = "worker.accessTest";

        public const string AccessTestStagePrefix = "accessTestStage:";

        /// <summary>
        /// <c>TiaPortal.GetProcesses</c> of the worker's TIA version without attaching (mode, project, attached Openness
        /// clients); the orchestrator lists instances of versions it does not load itself through a worker of that version.
        /// </summary>
        public const string ProcessSnapshotsMethod = "worker.processSnapshots";

        /// <summary>Feature ids of <see cref="TiaVersionCapabilities"/> that the worker's Openness lacks.</summary>
        public const string CapabilitiesMethod = "worker.capabilities";

        /// <summary>Which of the Openness type names in <c>names</c> (separated by ';') the worker's Openness lacks.</summary>
        public const string MissingTypesMethod = "worker.missingTypes";

        private readonly TiaBridgeService _bridge;
        private int _shutdown;
        private int _ownedProcessId;
        private readonly ManualResetEventSlim _shutdownDone = new ManualResetEventSlim(false);

        public BridgeWorkerTarget(TiaBridgeService bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _bridge.LogReceived += OnBridgeLog;
        }

        public event EventHandler<string> LogReceived;

        public async Task<object> ExecuteAsync(string method, IDictionary<string, string> arguments, CancellationToken cancellationToken, ITiaCallObserver observer)
        {
            if (string.Equals(method, ConfigureMethod, StringComparison.Ordinal))
            {
                var args = new StringLookupArgs(arguments);
                _bridge.PinnedProcessId = args.AsInt("pinnedProcessId");
                var scope = args.Get("cacheScope", null);
                if (!string.IsNullOrEmpty(scope))
                {
                    await _bridge.AssignCacheScopeAsync(scope).ConfigureAwait(false);
                }

                return new { configured = true };
            }

            if (string.Equals(method, AccessTestMethod, StringComparison.Ordinal))
            {
                var args = new StringLookupArgs(arguments);
                var sink = observer as ITiaCallContextSink;
                var progress = new InlineProgress(stage => sink?.AddNotice(AccessTestStagePrefix + stage));
                var test = await _bridge.TestOpennessAccessAsync(args.AsInt("processId"), progress, cancellationToken).ConfigureAwait(false);
                return new
                {
                    outcome = test.Outcome.ToString(),
                    message = test.Message,
                    startedNewInstance = test.StartedNewInstance,
                    processes = test.Processes.Select(p => new { processId = p.ProcessId, mode = p.Mode }).ToArray()
                };
            }

            if (string.Equals(method, ProcessSnapshotsMethod, StringComparison.Ordinal))
            {
                var snapshots = await _bridge.ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
                return new
                {
                    items = snapshots.Select(s => new
                    {
                        processId = s.ProcessId,
                        mode = s.Mode,
                        projectPath = s.ProjectPath,
                        attachedClientProcessIds = s.AttachedClientProcessIds.ToArray()
                    }).ToArray()
                };
            }

            if (string.Equals(method, LoadedAssembliesMethod, StringComparison.Ordinal))
            {
                return new
                {
                    assemblies = AppDomain.CurrentDomain.GetAssemblies()
                        .Where(a => !a.IsDynamic && a.GetName().Name.StartsWith("Siemens.", StringComparison.OrdinalIgnoreCase))
                        .Select(a => a.Location)
                        .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
                        .ToArray()
                };
            }

            if (string.Equals(method, CapabilitiesMethod, StringComparison.Ordinal))
            {
                return new
                {
                    version = TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel,
                    missing = TiaVersionCapabilities.MissingInThisProcess()
                };
            }

            if (string.Equals(method, MissingTypesMethod, StringComparison.Ordinal))
            {
                var resolve = TiaVersionCapabilities.LoadedOpennessTypeResolver();
                var names = (arguments != null && arguments.TryGetValue("names", out var raw) ? raw : string.Empty)
                    .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                return new { missing = names.Where(n => resolve(n.Trim()) == null).ToArray() };
            }

            if (string.Equals(method, OpenProjectCountMethod, StringComparison.Ordinal))
            {
                return new { count = await _bridge.ReadOpenProjectCountAsync(cancellationToken).ConfigureAwait(false) };
            }

            return await _bridge.ExecuteMcpInstanceMethodAsync(method, arguments, cancellationToken, observer).ConfigureAwait(false);
        }

        public WorkerSessionState CaptureState()
        {
            RememberOwnedProcess();
            return new WorkerSessionState
            {
                ConnectionState = _bridge.ConnectionState.ToString(),
                ActiveDllPath = _bridge.ActiveDllPath,
                BridgeReady = _bridge.IsBridgeReady,
                PortalConnected = _bridge.IsPortalConnected,
                AttachedProcessId = _bridge.AttachedProcessId,
                PortalOwned = _bridge.IsPortalOwnedByBridge,
                PortalMode = _bridge.PortalMode,
                StaQueueDepth = _bridge.StaQueueDepth,
                StaCurrentWorkName = _bridge.StaCurrentWorkName,
                TiaStatus = _bridge.GetTiaStatus()
            };
        }

        /// <summary>
        /// Ends the session. <paramref name="save"/> true saves and false discards the open projects of an instance the
        /// worker started, which is then closed (an explicit client decision). Null (orchestrator gone, UI closed) leaves
        /// every TIA instance open ; a foreign instance is only detached.
        /// </summary>
        public void Shutdown(bool? save)
        {
            if (Interlocked.Exchange(ref _shutdown, 1) == 1)
            {
                // Another path (parent watch, pipe end, shutdown message) is ending the session: wait for it, otherwise the
                // worker would return from Main and the process would end in the middle of closing TIA Portal.
                _shutdownDone.Wait();
                return;
            }

            RememberOwnedProcess();
            var owned = Volatile.Read(ref _ownedProcessId);
            var ownedRunning = owned != 0 && IsRunning(owned);
            try
            {
                if (ownedRunning && save.HasValue)
                {
                    EndOwnedInstance(save.Value, owned);
                }
            }
            catch (Exception ex)
            {
                Log("Ending the TIA instance failed: " + ex.Message);
            }
            finally
            {
                try
                {
                    if (ownedRunning && !save.HasValue)
                    {
                        // A TIA instance stays open unless a client closes the instance or the
                        // project by command. Disposing the TiaPortal this worker started would close a TIA without project,
                        // so the worker ends without it; an instance with user interface keeps running.
                        Log("Leaving TIA Portal process " + owned + " open; the worker ends without closing it.");
                    }
                    else
                    {
                        _bridge.Dispose();
                    }
                }
                finally
                {
                    _shutdownDone.Set();
                }
            }
        }

        /// <summary>
        /// Remembers the TIA process this worker started: the bridge forgets its ownership on an idle detach, but the
        /// worker still has to know it when it ends (to leave it open without disposing the TiaPortal, or to close it on a save decision).
        /// </summary>
        private void RememberOwnedProcess()
        {
            if (_bridge.IsPortalOwnedByBridge && _bridge.AttachedProcessId is int pid)
            {
                Volatile.Write(ref _ownedProcessId, pid);
            }
        }

        private static bool IsRunning(int processId)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    return !process.HasExited;
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Closes an instance the worker started after an explicit save decision of a client.</summary>
        private void EndOwnedInstance(bool save, int processId)
        {
            // Listing projects re-attaches a pinned session after an idle detach.
            var projects = ReadOpenProjects();
            foreach (var project in projects)
            {
                var args = new Dictionary<string, string> { ["path"] = project.Path };
                if (save)
                {
                    args["save"] = "true";
                }
                else
                {
                    args["discardChanges"] = "true";
                }

                Run("tia.project.close", args);
            }

            // Releasing a started TiaPortal usually closes TIA; when it does not, the main window is closed (no project is
            // open any more), and only a TIA that ignores that is ended hard, within the parent watch grace period.
            Run("tia.instance.disconnect", null);
            TiaProcessCloser.Close(processId, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), Log);
        }

        private List<(string Path, bool? Unsaved)> ReadOpenProjects()
        {
            var list = (JsonElement)TiaBridgeResultMaterializer.Materialize(Run("tia.project.list", null));
            var result = new List<(string, bool?)>();
            if (!list.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var item in items.EnumerateArray())
            {
                var path = item.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                bool? unsaved = null;
                if (item.TryGetProperty("unsavedChanges", out var u) && (u.ValueKind == JsonValueKind.True || u.ValueKind == JsonValueKind.False))
                {
                    unsaved = u.GetBoolean();
                }

                if (path != null)
                {
                    result.Add((path, unsaved));
                }
            }

            return result;
        }

        private object Run(string method, IDictionary<string, string> arguments)
        {
            return _bridge.ExecuteMcpInstanceMethodAsync(method, arguments, CancellationToken.None).GetAwaiter().GetResult();
        }

        private void OnBridgeLog(object sender, string line)
        {
            LogReceived?.Invoke(this, line);
        }

        private void Log(string line)
        {
            LogReceived?.Invoke(this, line);
        }

        public void Dispose()
        {
            Shutdown(null);
            _bridge.LogReceived -= OnBridgeLog;
        }

        /// <summary>Reports on the calling (STA) thread; <see cref="Progress{T}"/> would post to the thread pool and lose the order.</summary>
        private sealed class InlineProgress : IProgress<TiaOpennessAccessTestStage>
        {
            private readonly Action<TiaOpennessAccessTestStage> _report;

            public InlineProgress(Action<TiaOpennessAccessTestStage> report)
            {
                _report = report;
            }

            public void Report(TiaOpennessAccessTestStage value)
            {
                _report(value);
            }
        }
    }
}
