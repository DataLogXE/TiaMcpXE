// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Receives side information of a running bridge call: notices for the client, defaulted arguments,
    /// and progress of long loops. Implemented by the MCP layer (see <c>McpBridgeCall</c>).
    /// </summary>
    public interface ITiaCallContextSink
    {
        void AddNotice(string notice);

        void RecordDefault(string key, string value);

        void ReportProgress(int done, int total, string current);
    }

    /// <summary>
    /// Optional part of a call observer: whether the call only reads (queued reads may then run between the items of its
    /// bulk loop), and where a bulk loop stopped after cancellation. Implemented by the MCP layer (see <c>McpBridgeCall</c>).
    /// </summary>
    public interface ITiaCallControl
    {
        bool IsReadOnly { get; }

        void ReportStopped(int done, int total);
    }

    /// <summary>
    /// Ambient context of the bridge call running on the current (STA) thread. Openness operations use it to
    /// report notices/defaults/progress and to honor cancellation between items of bulk loops without
    /// threading extra parameters through every helper. All members are no-ops outside a call.
    /// </summary>
    public static class TiaMcpCallContext
    {
        [ThreadStatic]
        private static Frame _current;

        /// <summary>
        /// Activates a context for the current thread until the returned scope is disposed. <paramref name="runQueuedReads"/>
        /// (only for read-only calls) runs queued read-only calls of the same TIA instance; bulk loops invoke it between
        /// items through <see cref="StopRequested"/>.
        /// </summary>
        public static IDisposable Enter(
            ITiaCallContextSink sink,
            CancellationToken cancellationToken,
            int? tiaProcessId = null,
            Action runQueuedReads = null)
        {
            var frame = new Frame(sink, cancellationToken, _current) { TiaProcessId = tiaProcessId, RunQueuedReads = runQueuedReads };
            _current = frame;
            return frame;
        }

        /// <summary>The TIA Portal process the current call runs on; null outside a call or when not attached.</summary>
        public static int? TiaProcessId => _current?.TiaProcessId;

        /// <summary>Token of the current call; cancelled when the client or a job cancel requests it.</summary>
        public static CancellationToken CancellationToken => _current?.CancellationToken ?? CancellationToken.None;

        public static void ThrowIfCancellationRequested()
        {
            CancellationToken.ThrowIfCancellationRequested();
        }

        public static void AddNotice(string notice)
        {
            if (!string.IsNullOrWhiteSpace(notice))
            {
                _current?.Sink?.AddNotice(notice);
            }
        }

        public static void RecordDefault(string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                _current?.Sink?.RecordDefault(key, value);
            }
        }

        public static void ReportProgress(int done, int total, string current = null)
        {
            var frame = _current;
            if (frame == null)
            {
                return;
            }

            frame.Done = done;
            frame.Total = total;
            frame.Sink?.ReportProgress(done, total, current);
        }

        /// <summary>
        /// Check point between the items of a bulk loop (after <see cref="ReportProgress"/>): first lets queued read-only
        /// calls of the same TIA instance run when the current call only reads, so they do not wait for the whole loop;
        /// then returns true when the call was cancelled, recording once where the loop stopped so the result
        /// is reported as partial.
        /// </summary>
        public static bool StopRequested()
        {
            var frame = _current;
            if (frame == null)
            {
                return false;
            }

            frame.RunQueuedReads?.Invoke();
            if (!frame.CancellationToken.IsCancellationRequested)
            {
                return false;
            }

            if (!frame.StopReported)
            {
                frame.StopReported = true;
                (frame.Sink as ITiaCallControl)?.ReportStopped(frame.Done, frame.Total);
            }

            return true;
        }

        private sealed class Frame : IDisposable
        {
            private readonly Frame _previous;
            private bool _disposed;

            public Frame(ITiaCallContextSink sink, CancellationToken cancellationToken, Frame previous)
            {
                Sink = sink;
                CancellationToken = cancellationToken;
                _previous = previous;
            }

            public ITiaCallContextSink Sink { get; }

            public CancellationToken CancellationToken { get; }

            public int? TiaProcessId { get; set; }

            public Action RunQueuedReads { get; set; }

            public int Done { get; set; }

            public int Total { get; set; }

            public bool StopReported { get; set; }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                if (ReferenceEquals(_current, this))
                {
                    _current = _previous;
                }
            }
        }
    }
}
