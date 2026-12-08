// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Ends a worker when its orchestrator ends, however the orchestrator ended (closed window, crash, kill): a dedicated
    /// background thread waits on the orchestrator's process handle, runs <c>onParentGone</c> (orderly session end) on
    /// its own thread, and terminates the worker after <c>gracePeriod</c> even if that is stuck in Openness.
    /// </summary>
    public sealed class ParentProcessWatch : IDisposable
    {
        /// <summary>Default time the worker gets to end its session before it terminates itself.</summary>
        public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromSeconds(10);

        private readonly Process _parent;
        private readonly Action _onParentGone;
        private readonly Action _terminate;
        private readonly Action<string> _log;
        private readonly TimeSpan _gracePeriod;
        private readonly ManualResetEvent _disposed = new ManualResetEvent(false);
        private readonly Thread _thread;
        private int _fired;

        /// <param name="parentProcessId">Orchestrator process id from the command line.</param>
        /// <param name="onParentGone">Orderly end of the session; must return or is cut off after the grace period.</param>
        /// <param name="gracePeriod">Time for <paramref name="onParentGone"/>.</param>
        /// <param name="log">Worker log.</param>
        /// <param name="terminate">Hard end of the worker; default kills the current process.</param>
        public ParentProcessWatch(int parentProcessId, Action onParentGone, TimeSpan gracePeriod, Action<string> log, Action terminate = null)
        {
            _onParentGone = onParentGone ?? throw new ArgumentNullException(nameof(onParentGone));
            _log = log ?? (_ => { });
            _gracePeriod = gracePeriod;
            _terminate = terminate ?? (() => Process.GetCurrentProcess().Kill());
            ParentProcessId = parentProcessId;

            // Opening the handle now pins the process: a later reuse of the id by another process cannot fool the wait.
            try
            {
                _parent = Process.GetProcessById(parentProcessId);
            }
            catch (ArgumentException)
            {
                _parent = null;
            }

            _thread = new Thread(Watch) { IsBackground = true, Name = "TiaMcpXE parent watch" };
            _thread.Start();
        }

        public int ParentProcessId { get; }

        /// <summary>True once the orchestrator was found gone.</summary>
        public bool ParentGone => Volatile.Read(ref _fired) == 1;

        private void Watch()
        {
            if (_parent != null)
            {
                using (var exited = new ManualResetEvent(false) { SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(_parent.Handle, false) })
                {
                    if (WaitHandle.WaitAny(new WaitHandle[] { exited, _disposed }) == 1)
                    {
                        return;
                    }
                }
            }

            Fire();
        }

        private void Fire()
        {
            if (Interlocked.Exchange(ref _fired, 1) == 1)
            {
                return;
            }

            _log("Orchestrator process " + ParentProcessId + " is gone; ending the session (at most "
                 + (int)_gracePeriod.TotalSeconds + " s), then the worker exits.");
            var orderly = new Thread(() =>
            {
                try
                {
                    _onParentGone();
                }
                catch (Exception ex)
                {
                    _log("Ending the session after the orchestrator ended failed: " + ex.Message);
                }
            })
            {
                IsBackground = true,
                Name = "TiaMcpXE orderly end"
            };
            orderly.Start();
            if (!orderly.Join(_gracePeriod))
            {
                _log("Session end did not finish within " + (int)_gracePeriod.TotalSeconds + " s; terminating the worker.");
            }

            _terminate();
        }

        public void Dispose()
        {
            _disposed.Set();
        }
    }
}
