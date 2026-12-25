// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// PlcSimRuntime partial: every call into the Simulation Runtime API runs on one thread of its own. With calls from
    /// changing thread-pool threads the API misbehaved: an instance interface reported HasDisplay false on another thread,
    /// cycle time monitoring was refused in STOP, and the third display key press hung for good.
    /// </summary>
    public sealed partial class PlcSimRuntime
    {
        private readonly BlockingCollection<Task<object>> _apiQueue = StartApiThread();

        private static BlockingCollection<Task<object>> StartApiThread()
        {
            var queue = new BlockingCollection<Task<object>>();
            var thread = new Thread(() =>
            {
                foreach (var work in queue.GetConsumingEnumerable())
                {
                    work.RunSynchronously();
                }
            })
            {
                IsBackground = true,
                Name = "TiaPlcSim Simulation Runtime API"
            };
            thread.Start();
            return queue;
        }

        /// <summary>Runs <paramref name="call"/> on the API thread and waits for it; exceptions pass unchanged.</summary>
        private object OnApiThread(Func<object> call)
        {
            if (Thread.CurrentThread.Name == "TiaPlcSim Simulation Runtime API")
            {
                return call();
            }

            var work = new Task<object>(call);
            _apiQueue.Add(work);
            try
            {
                work.Wait();
            }
            catch (AggregateException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            }

            return work.Result;
        }
    }
}
