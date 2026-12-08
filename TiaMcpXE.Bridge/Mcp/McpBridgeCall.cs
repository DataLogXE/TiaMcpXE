// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One routed <c>tools/call</c> on its way to the bridge: identity, arguments, queue/execution timestamps
    /// (reported by the STA thread through <see cref="ITiaCallObserver"/>), and notices, defaulted arguments and
    /// progress reported by the Openness operation through <see cref="TiaMcpCallContext"/>.
    /// </summary>
    public sealed class McpBridgeCall : ITiaCallObserver, ITiaCallContextSink, ITiaClientCall, ITiaCallControl
    {
        private static long _sequence;

        private readonly object _gate = new object();
        private readonly List<string> _notices = new List<string>();
        private readonly Dictionary<string, string> _defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly long _createdTimestamp = Stopwatch.GetTimestamp();
        private long _startedTimestamp;
        private long _completedTimestamp;
        private McpCallProgress _progress;
        private McpCallProgress _stoppedAt;
        private int? _targetProcessId;

        public McpBridgeCall(
            string toolName,
            string operation,
            string objectKind,
            string bridgeMethod,
            IDictionary<string, string> arguments,
            McpClientContext client = null)
        {
            Id = Interlocked.Increment(ref _sequence);
            Client = client ?? new McpClientContext(McpClientContext.DefaultId);
            ToolName = toolName;
            Operation = operation;
            ObjectKind = objectKind;
            BridgeMethod = bridgeMethod;
            Arguments = arguments ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            CreatedUtc = DateTime.UtcNow;
        }

        public long Id { get; }

        public string ToolName { get; }

        public string Operation { get; }

        public string ObjectKind { get; }

        public string BridgeMethod { get; }

        public IDictionary<string, string> Arguments { get; }

        public DateTime CreatedUtc { get; }

        /// <summary>MCP client that issued the call (default context when the transport has no identity).</summary>
        public McpClientContext Client { get; }

        /// <summary>Raised (on the routing thread) when <see cref="TargetProcessId"/> gets a new value.</summary>
        public event Action<McpBridgeCall> TargetProcessIdChanged;

        /// <summary>TIA Portal process the session router sent the call to; null until routed.</summary>
        public int? TargetProcessId
        {
            get
            {
                lock (_gate)
                {
                    return _targetProcessId;
                }
            }

            set
            {
                lock (_gate)
                {
                    if (_targetProcessId == value)
                    {
                        return;
                    }

                    _targetProcessId = value;
                }

                TargetProcessIdChanged?.Invoke(this);
            }
        }

        public bool HasStarted => Interlocked.Read(ref _startedTimestamp) != 0;

        public bool HasCompleted => Interlocked.Read(ref _completedTimestamp) != 0;

        /// <summary>Time spent waiting in the STA queue; null until the call started.</summary>
        public long? QueueMs
        {
            get
            {
                var started = Interlocked.Read(ref _startedTimestamp);
                return started == 0 ? (long?)null : ToMs(started - _createdTimestamp);
            }
        }

        /// <summary>Execution time on the STA thread; null until the call completed.</summary>
        public long? ExecMs
        {
            get
            {
                var started = Interlocked.Read(ref _startedTimestamp);
                var completed = Interlocked.Read(ref _completedTimestamp);
                return started == 0 || completed == 0 ? (long?)null : ToMs(completed - started);
            }
        }

        /// <summary>Milliseconds since the call was routed; frozen when the call completed.</summary>
        public long ElapsedMs
        {
            get
            {
                var completed = Interlocked.Read(ref _completedTimestamp);
                return ToMs((completed == 0 ? Stopwatch.GetTimestamp() : completed) - _createdTimestamp);
            }
        }

        /// <summary>Milliseconds of execution so far (running) or in total (completed); null before start.</summary>
        public long? RunningMs
        {
            get
            {
                var started = Interlocked.Read(ref _startedTimestamp);
                if (started == 0)
                {
                    return null;
                }

                var completed = Interlocked.Read(ref _completedTimestamp);
                return ToMs((completed == 0 ? Stopwatch.GetTimestamp() : completed) - started);
            }
        }

        public IReadOnlyList<string> Notices
        {
            get
            {
                lock (_gate)
                {
                    return _notices.ToArray();
                }
            }
        }

        public IReadOnlyDictionary<string, string> Defaults
        {
            get
            {
                lock (_gate)
                {
                    return _defaults.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                }
            }
        }

        public McpCallProgress Progress
        {
            get
            {
                lock (_gate)
                {
                    return _progress;
                }
            }
        }

        /// <summary>
        /// The operation only reads (registry flag); its bulk loops let queued read-only calls of the same TIA instance
        /// run between items.
        /// </summary>
        public bool IsReadOnly { get; set; }

        /// <summary>Where the bulk loop of this call stopped after cancellation (result is partial); null otherwise.</summary>
        public McpCallProgress StoppedAt
        {
            get
            {
                lock (_gate)
                {
                    return _stoppedAt;
                }
            }
        }

        public void ReportStopped(int done, int total)
        {
            lock (_gate)
            {
                _stoppedAt = _stoppedAt ?? new McpCallProgress(done, total, null);
            }
        }

        public void OnStarted()
        {
            Interlocked.CompareExchange(ref _startedTimestamp, Stopwatch.GetTimestamp(), 0);
        }

        public void OnCompleted()
        {
            OnStarted();
            Interlocked.CompareExchange(ref _completedTimestamp, Stopwatch.GetTimestamp(), 0);
        }

        public void AddNotice(string notice)
        {
            lock (_gate)
            {
                if (!_notices.Contains(notice))
                {
                    _notices.Add(notice);
                }
            }
        }

        public void RecordDefault(string key, string value)
        {
            lock (_gate)
            {
                _defaults[key] = value ?? string.Empty;
            }
        }

        public void ReportProgress(int done, int total, string current)
        {
            lock (_gate)
            {
                _progress = new McpCallProgress(done, total, current);
            }
        }

        private static long ToMs(long stopwatchTicks)
        {
            return (long)(stopwatchTicks * 1000.0 / Stopwatch.Frequency);
        }
    }

    /// <summary>Progress snapshot of a long bridge loop (e.g. bulk export).</summary>
    public sealed class McpCallProgress
    {
        public McpCallProgress(int done, int total, string current)
        {
            Done = done;
            Total = total;
            Current = current;
        }

        public int Done { get; }

        public int Total { get; }

        public string Current { get; }
    }
}
