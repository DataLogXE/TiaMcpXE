// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Receives start/end notifications of one queued STA work item (queue vs. execution timing).
    /// Both callbacks run on the STA thread and must not throw.
    /// </summary>
    public interface ITiaCallObserver
    {
        void OnStarted();

        void OnCompleted();
    }

    /// <summary>
    /// Single dedicated STA thread with a <see cref="Dispatcher"/> for COM (TIA Openness) work.
    /// Work items run strictly one at a time, FIFO per MCP client and round robin between clients; queue depth and the
    /// running item are observable so status queries can be answered without waiting behind long Openness calls.
    /// </summary>
    public sealed class TiaOpennessStaThread : IDisposable
    {
        private readonly object _gate = new object();
        private readonly FairScheduler _scheduler = new FairScheduler();
        private bool _pumpScheduled;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _dispatcherReady = new(false);
        private Dispatcher _dispatcher;
        private bool _disposed;
        private int _pendingCount;
        private int _running;
        private int _interleaveDepth;
        private string _currentWorkName;
        private long _currentWorkStartedTicks;
        private string _lastCompletedWorkName;
        private long _lastCompletedTicks;

        public TiaOpennessStaThread()
        {
            _thread = new Thread(StaThreadMain)
            {
                IsBackground = true,
                Name = "TiaOpennessSta"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_dispatcherReady.Wait(TimeSpan.FromSeconds(30)))
            {
                throw new InvalidOperationException("TIA Openness STA thread did not start.");
            }
        }

        /// <summary>Number of queued work items that have not started yet.</summary>
        public int PendingCount => Volatile.Read(ref _pendingCount);

        /// <summary>True when no work item is running or queued.</summary>
        public bool IsIdle => Volatile.Read(ref _running) == 0 && PendingCount == 0;

        /// <summary>Name of the running work item (e.g. bridge method), or null when idle or unnamed.</summary>
        public string CurrentWorkName => Volatile.Read(ref _running) == 0 ? null : Volatile.Read(ref _currentWorkName);

        /// <summary>UTC start time of the running work item, or null when idle.</summary>
        public DateTime? CurrentWorkStartedUtc
        {
            get
            {
                if (Volatile.Read(ref _running) == 0)
                {
                    return null;
                }

                var ticks = Interlocked.Read(ref _currentWorkStartedTicks);
                return ticks == 0 ? (DateTime?)null : new DateTime(ticks, DateTimeKind.Utc);
            }
        }

        /// <summary>Name of the most recently finished work item (null when unnamed or none finished yet).</summary>
        public string LastCompletedWorkName => Volatile.Read(ref _lastCompletedWorkName);

        /// <summary>UTC end time of the most recently finished work item, or null when none finished yet.</summary>
        public DateTime? LastCompletedUtc
        {
            get
            {
                var ticks = Interlocked.Read(ref _lastCompletedTicks);
                return ticks == 0 ? (DateTime?)null : new DateTime(ticks, DateTimeKind.Utc);
            }
        }

        /// <summary>True when the caller already runs on this STA thread.</summary>
        public bool IsCurrentThread => Thread.CurrentThread == _thread;

        private void StaThreadMain()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _dispatcherReady.Set();
            Dispatcher.Run();
        }

        /// <summary>
        /// Queues <paramref name="action"/> on the STA thread. Cancellation removes a still-queued item
        /// immediately; a running item cannot be interrupted. Continuations of the returned task never run
        /// on the STA thread, so result processing does not delay the next Openness call.
        /// </summary>
        public Task<T> RunAsync<T>(
            Func<T> action,
            CancellationToken cancellationToken = default,
            ITiaCallObserver observer = null,
            string name = null)
        {
            ThrowIfDisposed();
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_dispatcher.HasShutdownStarted)
            {
                tcs.SetException(new ObjectDisposedException(nameof(TiaOpennessStaThread)));
                return tcs.Task;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }

            Interlocked.Increment(ref _pendingCount);
            var registration = default(CancellationTokenRegistration);
            var item = new WorkItem { ReadOnly = (observer as ITiaCallControl)?.IsReadOnly == true };
            item.Run = () =>
                {
                    Interlocked.Decrement(ref _pendingCount);
                    registration.Dispose();
                    if (cancellationToken.IsCancellationRequested)
                    {
                        tcs.TrySetCanceled();
                        return;
                    }

                    // A read that runs inside the loop of a running call (RunQueuedReadOnlyCalls) restores that call's state.
                    var outerRunning = Volatile.Read(ref _running);
                    var outerName = Volatile.Read(ref _currentWorkName);
                    var outerStartedTicks = Interlocked.Read(ref _currentWorkStartedTicks);
                    Volatile.Write(ref _currentWorkName, name);
                    Interlocked.Exchange(ref _currentWorkStartedTicks, DateTime.UtcNow.Ticks);
                    Volatile.Write(ref _running, 1);
                    observer?.OnStarted();
                    try
                    {
                        var result = action();
                        observer?.OnCompleted();
                        tcs.TrySetResult(result);
                    }
                    catch (Exception ex)
                    {
                        observer?.OnCompleted();
                        tcs.TrySetException(ex);
                    }
                    finally
                    {
                        Volatile.Write(ref _lastCompletedWorkName, name);
                        Interlocked.Exchange(ref _lastCompletedTicks, DateTime.UtcNow.Ticks);
                        Volatile.Write(ref _running, outerRunning);
                        Volatile.Write(ref _currentWorkName, outerRunning == 0 ? null : outerName);
                        Interlocked.Exchange(ref _currentWorkStartedTicks, outerRunning == 0 ? 0 : outerStartedTicks);
                    }
                };

            if (cancellationToken.CanBeCanceled)
            {
                registration = cancellationToken.Register(
                    () =>
                {
                    // Only a still queued item is withdrawn; a running item finishes normally.
                    if (item.TryCancel())
                    {
                        Interlocked.Decrement(ref _pendingCount);
                        tcs.TrySetCanceled();
                    }
                });
            }

            Enqueue(QueueKeyOf(observer), item);
            return tcs.Task;
        }

        /// <summary>
        /// The fairness key of a call: the MCP client that sent it. Calls without a client (connect, monitoring, internal
        /// steps) share the empty key.
        /// </summary>
        internal static string QueueKeyOf(ITiaCallObserver observer)
        {
            return (observer as ITiaClientCall)?.Client?.Id ?? string.Empty;
        }

        /// <summary>
        /// Queues one item per client and lets the clients take turns (round robin), so a client with many calls does not
        /// make another client on the same TIA instance wait for all of them. Within one client the order stays
        /// FIFO. One item runs per dispatcher operation, so the dispatcher stays responsive between items.
        /// </summary>
        private void Enqueue(string key, WorkItem item)
        {
            lock (_gate)
            {
                _scheduler.Enqueue(key, item);
                if (_pumpScheduled)
                {
                    return;
                }

                _pumpScheduled = true;
            }

            _dispatcher.BeginInvoke(new Action(Pump), null);
        }

        /// <summary>
        /// Runs queued read-only calls inline, between two items of the bulk loop of the read-only call running now
        /// (reads waited minutes behind a script search). Only the head of each client's queue is taken, so a
        /// client's read never overtakes its own earlier write; calls queued while these run wait for the next check point.
        /// Must be called on the STA thread from a running read-only call; nested reads do not interleave further.
        /// </summary>
        public int RunQueuedReadOnlyCalls()
        {
            if (!IsCurrentThread || _interleaveDepth > 0 || Volatile.Read(ref _running) == 0)
            {
                return 0;
            }

            var ran = 0;
            _interleaveDepth++;
            try
            {
                int budget;
                lock (_gate)
                {
                    budget = _scheduler.Count;
                }

                while (ran < budget && !_dispatcher.HasShutdownStarted)
                {
                    WorkItem next;
                    lock (_gate)
                    {
                        next = _scheduler.DequeueNext(item => item.ReadOnly);
                    }

                    if (next == null)
                    {
                        break;
                    }

                    next.Run();
                    ran++;
                }
            }
            finally
            {
                _interleaveDepth--;
            }

            return ran;
        }

        private void Pump()
        {
            WorkItem next;
            lock (_gate)
            {
                next = _scheduler.DequeueNext();
                if (next == null)
                {
                    _pumpScheduled = false;
                    return;
                }
            }

            try
            {
                next.Run();
            }
            finally
            {
                bool more;
                lock (_gate)
                {
                    more = _scheduler.Count > 0;
                    _pumpScheduled = more;
                }

                if (more && !_dispatcher.HasShutdownStarted)
                {
                    _dispatcher.BeginInvoke(new Action(Pump), null);
                }
            }
        }

        /// <summary>One queued work item; started or cancelled exactly once.</summary>
        internal sealed class WorkItem
        {
            private int _state;

            public Action Run { get; set; }

            /// <summary>The call only reads; it may run inside the bulk loop of a running read-only call.</summary>
            public bool ReadOnly { get; set; }

            public bool IsCancelled => Volatile.Read(ref _state) == 2;

            public bool TryStart()
            {
                return Interlocked.CompareExchange(ref _state, 1, 0) == 0;
            }

            public bool TryCancel()
            {
                return Interlocked.CompareExchange(ref _state, 2, 0) == 0;
            }
        }

        /// <summary>Per-key FIFO queues served round robin; skips items cancelled while queued. Not thread-safe.</summary>
        internal sealed class FairScheduler
        {
            private readonly Dictionary<string, Queue<WorkItem>> _queues = new Dictionary<string, Queue<WorkItem>>(StringComparer.Ordinal);
            private readonly LinkedList<string> _turns = new LinkedList<string>();

            /// <summary>
            /// The client that had the last turn and still has calls queued (its node at the end of the round), or null. A
            /// client that starts queuing goes in before it: otherwise the client of the running call would get the next
            /// turn again, and a new client would wait for two of its calls instead of one (measured).
            /// </summary>
            private LinkedListNode<string> _lastServed;

            public int Count => _queues.Values.Sum(q => q.Count);

            public void Enqueue(string key, WorkItem item)
            {
                if (!_queues.TryGetValue(key, out var queue))
                {
                    queue = new Queue<WorkItem>();
                    _queues[key] = queue;
                    if (_lastServed != null && _lastServed.List == _turns)
                    {
                        _turns.AddBefore(_lastServed, key);
                    }
                    else
                    {
                        _turns.AddLast(key);
                    }
                }

                queue.Enqueue(item);
            }

            /// <summary>The next item to run (already marked started), or null when nothing runnable is queued.</summary>
            public WorkItem DequeueNext()
            {
                while (_turns.Count > 0)
                {
                    var key = _turns.First.Value;
                    _turns.RemoveFirst();
                    var queue = _queues[key];
                    WorkItem found = null;
                    while (queue.Count > 0 && found == null)
                    {
                        var candidate = queue.Dequeue();
                        if (candidate.TryStart())
                        {
                            found = candidate;
                        }
                    }

                    if (queue.Count > 0)
                    {
                        var node = _turns.AddLast(key);
                        if (found != null)
                        {
                            _lastServed = node;
                        }
                    }
                    else
                    {
                        _queues.Remove(key);
                        if (found != null)
                        {
                            _lastServed = null;
                        }
                    }

                    if (found != null)
                    {
                        return found;
                    }
                }

                return null;
            }

            /// <summary>
            /// The first queue head in round-robin order that <paramref name="canRun"/> accepts (already marked started), or
            /// null. Heads that are not accepted stay where they are, so each client's order is kept.
            /// </summary>
            public WorkItem DequeueNext(Func<WorkItem, bool> canRun)
            {
                foreach (var key in _turns.ToList())
                {
                    var queue = _queues[key];
                    while (queue.Count > 0 && queue.Peek().IsCancelled)
                    {
                        queue.Dequeue();
                    }

                    WorkItem found = null;
                    if (queue.Count > 0 && canRun(queue.Peek()))
                    {
                        var candidate = queue.Dequeue();
                        found = candidate.TryStart() ? candidate : null;
                    }

                    if (queue.Count == 0)
                    {
                        _turns.Remove(key);
                        _queues.Remove(key);
                    }
                    else if (found != null)
                    {
                        // The client had its turn: move it to the end like DequeueNext does.
                        _turns.Remove(key);
                        _lastServed = _turns.AddLast(key);
                    }

                    if (found != null)
                    {
                        return found;
                    }
                }

                return null;
            }
        }

        public Task RunAsync(Action action, CancellationToken cancellationToken = default)
        {
            return RunAsync(
                () =>
            {
                action();
                return 0;
            },
                cancellationToken);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(TiaOpennessStaThread));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_dispatcher == null)
            {
                return;
            }

            try
            {
                if (!_dispatcher.HasShutdownFinished)
                {
                    _dispatcher.InvokeShutdown();
                }
            }
            catch
            {
                // ignore
            }

            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(TimeSpan.FromSeconds(30));
            }
        }
    }
}
