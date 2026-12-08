// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    public enum McpJobStatus
    {
        Queued,
        Running,
        Succeeded,
        Failed,
        Cancelled
    }

    /// <summary>
    /// One bridge call tracked as a job. Calls that finish within the wait time are answered inline and forgotten;
    /// calls that take longer are detached and keep their outcome (result text or error) for later retrieval.
    /// </summary>
    public sealed class McpJob
    {
        private readonly object _gate = new object();
        private string _resultText;
        private McpToolError _error;
        private bool _outcomeStored;

        internal McpJob(string id, McpBridgeCall call, Task<object> task, CancellationTokenSource cts)
        {
            Id = id;
            Call = call;
            Task = task;
            Cts = cts;
        }

        public string Id { get; }

        public McpBridgeCall Call { get; }

        public Task<object> Task { get; }

        internal CancellationTokenSource Cts { get; }

        public bool Detached { get; private set; }

        public bool CancelRequested { get; internal set; }

        public bool ResultFetched { get; internal set; }

        public DateTime? CompletedUtc { get; private set; }

        public McpJobStatus Status
        {
            get
            {
                if (!Task.IsCompleted)
                {
                    return Call.HasStarted ? McpJobStatus.Running : McpJobStatus.Queued;
                }

                if (Task.IsCanceled)
                {
                    return McpJobStatus.Cancelled;
                }

                if (Task.IsFaulted)
                {
                    return Task.Exception?.InnerException is OperationCanceledException
                        ? McpJobStatus.Cancelled
                        : McpJobStatus.Failed;
                }

                // A bulk loop that stopped after TiaJob(cancel) returns its partial result normally.
                return Call.StoppedAt != null ? McpJobStatus.Cancelled : McpJobStatus.Succeeded;
            }
        }

        /// <summary>Stored error of a failed detached job (null otherwise).</summary>
        public McpToolError Error
        {
            get
            {
                lock (_gate)
                {
                    return _error;
                }
            }
        }

        /// <summary>Stored result text of a succeeded detached job (null otherwise).</summary>
        public string ResultText
        {
            get
            {
                lock (_gate)
                {
                    return _resultText;
                }
            }
        }

        internal void MarkCompleted(Func<McpJob, string> buildText)
        {
            lock (_gate)
            {
                CompletedUtc = CompletedUtc ?? DateTime.UtcNow;
                if (Detached)
                {
                    StoreOutcome(buildText);
                }
            }
        }

        internal void MarkDetached(Func<McpJob, string> buildText)
        {
            lock (_gate)
            {
                Detached = true;
                if (Task.IsCompleted)
                {
                    CompletedUtc = CompletedUtc ?? DateTime.UtcNow;
                    StoreOutcome(buildText);
                }
            }
        }

        private void StoreOutcome(Func<McpJob, string> buildText)
        {
            if (_outcomeStored)
            {
                return;
            }

            _outcomeStored = true;
            if (Task.Status == TaskStatus.RanToCompletion)
            {
                _resultText = buildText(this);
            }
            else
            {
                _error = McpErrorMapper.Map(
                    (Exception)Task.Exception?.InnerException ?? new OperationCanceledException(),
                    Call.ToolName,
                    Call.Operation);
            }
        }
    }

    /// <summary>
    /// Tracks bridge calls as jobs: every call gets a record while it is queued or running; calls exceeding the wait
    /// time are detached and retained (bounded count, time-based expiry) until fetched via TiaJob(result).
    /// </summary>
    public sealed class McpJobManager : IDisposable
    {
        private static long _sequence;

        private readonly object _gate = new object();
        private readonly Dictionary<string, McpJob> _jobs = new Dictionary<string, McpJob>(StringComparer.OrdinalIgnoreCase);
        private readonly McpDispatcherOptions _options;
        private readonly Func<McpJob, string> _buildResultText;
        private bool _disposed;

        public McpJobManager(McpDispatcherOptions options, Func<McpJob, string> buildResultText)
        {
            _options = options ?? new McpDispatcherOptions();
            _buildResultText = buildResultText ?? throw new ArgumentNullException(nameof(buildResultText));
        }

        /// <summary>Registers <paramref name="call"/> and starts it with a job-owned cancellation token.</summary>
        public McpJob Start(McpBridgeCall call, Func<CancellationToken, Task<object>> invoke)
        {
            McpJob job;
            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(McpJobManager));
                }

                EvictLocked();
                var pending = _jobs.Values.Count(j => !j.Task.IsCompleted);
                if (pending >= _options.MaxPendingJobs)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.Busy,
                        "Too many pending TIA calls (" + pending + "). Wait for running jobs before starting new calls.",
                        "Check TiaJob(list) and fetch outcomes with TiaJob(result); avoid parallel TIA calls.");
                }

                var cts = new CancellationTokenSource();
                Task<object> task;
                try
                {
                    task = invoke(cts.Token) ?? Task.FromResult<object>(null);
                }
                catch (Exception ex)
                {
                    task = Task.FromException<object>(ex);
                }

                job = new McpJob(NewJobId(), call, task, cts);
                _jobs[job.Id] = job;
            }

            job.Task.ContinueWith(
                _ =>
                {
                    job.MarkCompleted(_buildResultText);
                    if (job.Detached)
                    {
                        var error = job.Error;
                        var resultText = job.ResultText;
                        _options.Log.Write(
                            "INFO",
                            "job.complete",
                            ("job", job.Id),
                            ("tool", job.Call.ToolName),
                            ("op", job.Call.Operation),
                            ("instance", job.Call.TargetProcessId),
                            ("status", job.Status),
                            ("execMs", job.Call.ExecMs),
                            ("errorCode", error?.Code),
                            ("message", error?.Message),
                            ("hint", error?.Hint),
                            ("result", resultText == null ? null : new McpLogDetail(resultText)));
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return job;
        }

        /// <summary>
        /// A queued or running job with the same tool, operation, objectKind and arguments as <paramref name="call"/>
        /// (waitMs is not an argument), or null. Live test: a model repeated a typeSearch that had returned a
        /// jobId, and TIA Portal searched the catalog twice.
        /// </summary>
        public McpJob FindPendingDuplicate(McpBridgeCall call)
        {
            if (call == null)
            {
                return null;
            }

            lock (_gate)
            {
                return _jobs.Values
                    .Where(j => !j.Task.IsCompleted && !j.CancelRequested && IsSameCall(j.Call, call))
                    .OrderBy(j => j.Call.Id)
                    .FirstOrDefault();
            }
        }

        internal static bool IsSameCall(McpBridgeCall a, McpBridgeCall b)
        {
            // Only calls of the same client are joined: two clients with the same arguments may be bound to different TIA
            // instances, and joining handed one client the other's project (reference run 2).
            if (!string.Equals(a.Client?.Id, b.Client?.Id, StringComparison.Ordinal)
                || !string.Equals(a.ToolName, b.ToolName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(a.Operation, b.Operation, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(a.ObjectKind ?? string.Empty, b.ObjectKind ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                || a.Arguments.Count != b.Arguments.Count)
            {
                return false;
            }

            foreach (var pair in a.Arguments)
            {
                if (!b.Arguments.TryGetValue(pair.Key, out var other) || !string.Equals(pair.Value, other, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Keeps the job after the inline wait expired so its outcome can be fetched later.</summary>
        public void Detach(McpJob job)
        {
            job.MarkDetached(_buildResultText);
            _options.Log.Write("INFO", "job.detach", ("job", job.Id), ("tool", job.Call.ToolName), ("op", job.Call.Operation));
        }

        /// <summary>Drops a job whose outcome was delivered inline.</summary>
        public void Forget(McpJob job)
        {
            lock (_gate)
            {
                if (!job.Detached)
                {
                    _jobs.Remove(job.Id);
                }
            }
        }

        public bool TryGet(string id, out McpJob job)
        {
            lock (_gate)
            {
                EvictLocked();
                return _jobs.TryGetValue((id ?? string.Empty).Trim(), out job);
            }
        }

        /// <summary>
        /// Requests cancellation: a queued job is removed from the TIA queue; a running Openness call continues,
        /// but bulk loops observe the token at their next item. Returns true when the job will not run.
        /// </summary>
        public bool Cancel(McpJob job)
        {
            if (job.Task.IsCompleted)
            {
                return false;
            }

            var wasQueued = !job.Call.HasStarted;
            job.CancelRequested = true;
            try
            {
                job.Cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            _options.Log.Write("INFO", "job.cancel", ("job", job.Id), ("queued", wasQueued));
            return wasQueued;
        }

        /// <summary>All tracked jobs in creation order (inline calls in flight and retained detached jobs).</summary>
        public IReadOnlyList<McpJob> Snapshot()
        {
            lock (_gate)
            {
                EvictLocked();
                return _jobs.Values.OrderBy(j => j.Call.Id).ToArray();
            }
        }

        /// <summary>
        /// Zero-based position among queued jobs bound for the same TIA process (each session has its own STA queue;
        /// approximation of its order); null when not queued.
        /// </summary>
        public int? QueuePosition(McpJob job)
        {
            if (job.Status != McpJobStatus.Queued)
            {
                return null;
            }

            var target = job.Call.TargetProcessId;
            var queued = Snapshot().Where(j => j.Status == McpJobStatus.Queued && j.Call.TargetProcessId == target).ToList();
            var index = queued.IndexOf(job);
            return index < 0 ? (int?)null : index;
        }

        private void EvictLocked()
        {
            var now = DateTime.UtcNow;
            var expired = _jobs.Values
                .Where(j => j.Task.IsCompleted && j.CompletedUtc.HasValue && now - j.CompletedUtc.Value > _options.JobRetention)
                .Select(j => j.Id)
                .ToList();
            var completedDetached = _jobs.Values
                .Where(j => j.Detached && j.Task.IsCompleted && !expired.Contains(j.Id))
                .OrderBy(j => j.CompletedUtc ?? DateTime.MinValue)
                .ToList();
            var overflow = completedDetached.Count - _options.MaxRetainedJobs;
            if (overflow > 0)
            {
                expired.AddRange(completedDetached.Take(overflow).Select(j => j.Id));
            }

            foreach (var id in expired)
            {
                if (_jobs.TryGetValue(id, out var job))
                {
                    _jobs.Remove(id);
                    _options.Log.Write("INFO", "job.evict", ("job", id), ("fetched", job.ResultFetched));
                }
            }
        }

        private static string NewJobId()
        {
            var bytes = new byte[2];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            return "j" + Interlocked.Increment(ref _sequence) + "-" + BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }

        public void Dispose()
        {
            List<McpJob> pending;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                pending = _jobs.Values.Where(j => !j.Task.IsCompleted).ToList();
            }

            foreach (var job in pending)
            {
                try
                {
                    job.Cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Completed concurrently.
                }
            }
        }
    }
}
