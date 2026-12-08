// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// A router session whose <see cref="TiaBridgeService"/> runs in a <c>TiaMcpXE.Worker</c> process. State members answer
    /// from the last state the worker reported (after every call and every heartbeat); calls travel over the worker pipe.
    /// A lost worker turns every call into <c>SESSION_LOST</c>.
    /// </summary>
    internal sealed class WorkerTiaSession : ITiaSession
    {
        private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(15);

        private readonly WorkerConnection _connection;
        private readonly object _pinGate = new object();
        private int? _pinnedProcessId;
        private int _disposed;

        private WorkerTiaSession(WorkerConnection connection)
        {
            _connection = connection;
            _connection.LogReceived += (_, line) => LogReceived?.Invoke(this, line);
            _connection.StateChanged += OnConnectionStateChanged;
        }

        public event EventHandler<string> LogReceived;

        /// <summary>Raised once when the worker process is gone (crash, kill, shutdown).</summary>
        public event EventHandler<string> WorkerLost;

        /// <summary>Process id of the worker (diagnostics, chaos tests).</summary>
        public int? WorkerProcessId => _connection.Process?.Id ?? _connection.Hello?.ProcessId;

        public bool IsWorkerAlive => _connection.State != WorkerConnectionState.Lost;

        /// <summary>False while the worker misses its heartbeat (it may be stuck in native Openness code).</summary>
        public bool IsResponsive => _connection.State == WorkerConnectionState.Ready;

        public string TiaVersion => _connection.Hello?.TiaVersion;

        public int? PinnedProcessId { get { lock (_pinGate) { return _pinnedProcessId; } } }

        public bool IsPortalConnected => IsWorkerAlive && (State?.PortalConnected ?? false);

        public bool IsPortalOwnedByBridge => State?.PortalOwned ?? false;

        public int? AttachedProcessId => IsWorkerAlive ? State?.AttachedProcessId : null;

        public string PortalMode => State?.PortalMode;

        public int StaQueueDepth => State?.StaQueueDepth ?? 0;

        public string StaCurrentWorkName => State?.StaCurrentWorkName;

        /// <summary>Kept for the router; the worker writes its own log under <c>logs\workers</c>.</summary>
        public string DiagnosticsLogDirectory { get; set; }

        private WorkerSessionState State => _connection.LastState;

        /// <summary>Starts a worker for <paramref name="opennessDllPath"/>, pinned to <paramref name="pinnedProcessId"/>.</summary>
        public static async Task<WorkerTiaSession> StartAsync(
            string workerExecutablePath,
            string opennessDllPath,
            int? pinnedProcessId,
            string cacheScope,
            CancellationToken cancellationToken)
        {
            var connection = await WorkerConnection.StartAsync(new WorkerStartInfo
            {
                ExecutablePath = workerExecutablePath,
                OpennessDllPath = opennessDllPath,
                Environment = new Dictionary<string, string>
                {
                    // The orchestrator runs the only access dialog watcher; a watcher per worker would click the same dialog.
                    ["TIA_OPENNESS_NO_AUTO_DISMISS"] = "1"
                }
            }, cancellationToken).ConfigureAwait(false);

            var session = new WorkerTiaSession(connection);
            try
            {
                await session.ConfigureAsync(pinnedProcessId, cacheScope).ConfigureAwait(false);
                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        public Task PinAsync(int? processId)
        {
            return ConfigureAsync(processId, null);
        }

        private async Task ConfigureAsync(int? pinnedProcessId, string cacheScope)
        {
            var args = new Dictionary<string, string>();
            if (pinnedProcessId.HasValue)
            {
                args["pinnedProcessId"] = pinnedProcessId.Value.ToString(CultureInfo.InvariantCulture);
            }

            if (!string.IsNullOrEmpty(cacheScope))
            {
                args["cacheScope"] = cacheScope;
            }

            await _connection.CallAsync(BridgeWorkerTarget.ConfigureMethod, args, CancellationToken.None).ConfigureAwait(false);
            lock (_pinGate)
            {
                _pinnedProcessId = pinnedProcessId;
            }
        }

        public TiaStatusSnapshot GetTiaStatus()
        {
            if (!IsWorkerAlive)
            {
                return new TiaStatusSnapshot
                {
                    State = "notAttached",
                    ProcessId = PinnedProcessId,
                    Summary = "Worker ended: " + (_connection.LostReason ?? "unknown reason") + "."
                };
            }

            return State?.TiaStatus ?? new TiaStatusSnapshot { State = "notAttached", ProcessId = PinnedProcessId };
        }

        public Task<object> ExecuteMcpInstanceMethodAsync(
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken,
            ITiaCallObserver observer)
        {
            return _connection.CallAsync(method, arguments, cancellationToken, observer);
        }

        /// <summary>TIA processes of this worker's version as Openness sees them, without attaching.</summary>
        public async Task<List<TiaProcessSnapshot>> ListProcessSnapshotsAsync(CancellationToken cancellationToken)
        {
            var result = (JsonElement)await _connection.CallAsync(BridgeWorkerTarget.ProcessSnapshotsMethod, null, cancellationToken).ConfigureAwait(false);
            var list = new List<TiaProcessSnapshot>();
            foreach (var item in result.GetProperty("items").EnumerateArray())
            {
                list.Add(new TiaProcessSnapshot
                {
                    ProcessId = item.GetProperty("processId").GetInt32(),
                    Mode = item.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String ? mode.GetString() : null,
                    ProjectPath = item.TryGetProperty("projectPath", out var path) && path.ValueKind == JsonValueKind.String ? path.GetString() : null,
                    AttachedClientProcessIds = item.TryGetProperty("attachedClientProcessIds", out var ids) && ids.ValueKind == JsonValueKind.Array
                        ? ids.EnumerateArray().Select(i => i.GetInt32()).ToArray()
                        : Array.Empty<int>(),
                    Version = TiaVersion
                });
            }

            return list;
        }

        public async Task<int?> ReadOpenProjectCountAsync(CancellationToken cancellationToken = default)
        {
            var result = await _connection.CallAsync(BridgeWorkerTarget.OpenProjectCountMethod, null, cancellationToken).ConfigureAwait(false);
            return result is JsonElement element && element.TryGetProperty("count", out var count) && count.ValueKind == JsonValueKind.Number
                ? count.GetInt32()
                : (int?)null;
        }

        /// <summary>
        /// Openness access test inside the worker (the program that attaches, so "Yes to all" covers the worker). The
        /// orchestrator's dialog watcher holds its automatic answer back meanwhile, so the user answers the dialog.
        /// </summary>
        public async Task<TiaOpennessAccessTestResult> TestOpennessAccessAsync(
            int? processId,
            IProgress<TiaOpennessAccessTestStage> progress,
            IEnumerable<int> runningTiaProcessIds,
            CancellationToken cancellationToken)
        {
            var args = new Dictionary<string, string>();
            if (processId.HasValue)
            {
                args["processId"] = processId.Value.ToString(CultureInfo.InvariantCulture);
            }

            using (processId.HasValue
                       ? TiaOpennessAccessDialogHandler.PauseAutoDismissForProcess(processId.Value)
                       : TiaOpennessAccessDialogHandler.PauseAutoDismissForNewProcesses(runningTiaProcessIds))
            {
                var result = (JsonElement)await _connection.CallAsync(
                    BridgeWorkerTarget.AccessTestMethod,
                    args,
                    cancellationToken,
                    new StageObserver(progress)).ConfigureAwait(false);
                var processes = result.TryGetProperty("processes", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.EnumerateArray().Select(p => (p.GetProperty("processId").GetInt32(), p.TryGetProperty("mode", out var m) ? m.GetString() : null)).ToList()
                    : new List<(int, string)>();
                return new TiaOpennessAccessTestResult(
                    (TiaOpennessAccessTestOutcome)Enum.Parse(typeof(TiaOpennessAccessTestOutcome), result.GetProperty("outcome").GetString()),
                    result.GetProperty("message").GetString(),
                    processes,
                    result.TryGetProperty("startedNewInstance", out var started) && started.ValueKind == JsonValueKind.True);
            }
        }

        private void OnConnectionStateChanged(object sender, WorkerConnectionState state)
        {
            if (state == WorkerConnectionState.Lost)
            {
                WorkerLost?.Invoke(this, _connection.LostReason);
            }
            else
            {
                LogReceived?.Invoke(this, state == WorkerConnectionState.Unresponsive
                    ? "Worker " + WorkerProcessId + " does not answer its heartbeat."
                    : "Worker " + WorkerProcessId + " answers again.");
            }
        }

        /// <summary>Ends the worker without a save decision: unsaved work stays open in TIA Portal.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            _connection.ShutdownAsync(null, DisposeTimeout).GetAwaiter().GetResult();
            _connection.Dispose();
        }

        /// <summary>Turns the stage notices of <see cref="BridgeWorkerTarget.AccessTestMethod"/> into progress reports.</summary>
        private sealed class StageObserver : ITiaCallObserver, ITiaCallContextSink
        {
            private readonly IProgress<TiaOpennessAccessTestStage> _progress;

            public StageObserver(IProgress<TiaOpennessAccessTestStage> progress)
            {
                _progress = progress;
            }

            public void OnStarted()
            {
            }

            public void OnCompleted()
            {
            }

            public void AddNotice(string notice)
            {
                if (_progress != null
                    && notice != null
                    && notice.StartsWith(BridgeWorkerTarget.AccessTestStagePrefix, StringComparison.Ordinal)
                    && Enum.TryParse(notice.Substring(BridgeWorkerTarget.AccessTestStagePrefix.Length), out TiaOpennessAccessTestStage stage))
                {
                    _progress.Report(stage);
                }
            }

            public void RecordDefault(string key, string value)
            {
            }

            public void ReportProgress(int done, int total, string current)
            {
            }
        }
    }
}
