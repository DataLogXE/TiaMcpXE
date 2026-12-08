// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaOpennessStaThreadTests
    {
        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

        [TestMethod]
        public async Task WorkRunsInFifoOrder()
        {
            using (var sta = new TiaOpennessStaThread())
            {
                var order = new ConcurrentQueue<int>();
                var tasks = new List<Task<int>>();
                for (var i = 0; i < 20; i++)
                {
                    var n = i;
                    tasks.Add(sta.RunAsync(() =>
                    {
                        order.Enqueue(n);
                        return n;
                    }));
                }

                await Task.WhenAll(tasks).ConfigureAwait(false);
                CollectionAssert.AreEqual(Range(20), order.ToArray());
            }
        }

        [TestMethod]
        public async Task ObserverFiresOnStaThreadInOrder()
        {
            using (var sta = new TiaOpennessStaThread())
            {
                var observer = new RecordingObserver();
                var workThread = await sta.RunAsync(() => Thread.CurrentThread.ManagedThreadId, default, observer, "test.method")
                    .ConfigureAwait(false);

                CollectionAssert.AreEqual(new[] { "started", "completed" }, observer.Events.ToArray());
                Assert.AreEqual(workThread, observer.StartedThreadId);
                Assert.AreEqual(workThread, observer.CompletedThreadId);
            }
        }

        [TestMethod]
        public async Task ContinuationDoesNotRunOnStaThread()
        {
            using (var sta = new TiaOpennessStaThread())
            {
                var staThreadId = await sta.RunAsync(() => Thread.CurrentThread.ManagedThreadId).ConfigureAwait(false);
                Assert.AreNotEqual(staThreadId, Thread.CurrentThread.ManagedThreadId, "await continuation must leave the STA thread.");
                Assert.AreNotEqual(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
            }
        }

        [TestMethod]
        public async Task CancelledQueuedItemCompletesBeforeBlockingItemIsReleased()
        {
            using (var sta = new TiaOpennessStaThread())
            using (var gate = new ManualResetEventSlim(false))
            using (var cts = new CancellationTokenSource())
            {
                var started = new ManualResetEventSlim(false);
                var blocking = sta.RunAsync(() =>
                {
                    started.Set();
                    gate.Wait();
                    return 1;
                });
                Assert.IsTrue(started.Wait(Wait));

                var executed = false;
                var queued = sta.RunAsync(() =>
                {
                    executed = true;
                    return 2;
                }, cts.Token);
                Assert.AreEqual(1, sta.PendingCount);

                cts.Cancel();
                var finished = await Task.WhenAny(queued, Task.Delay(Wait)).ConfigureAwait(false);
                Assert.AreSame(queued, finished, "Cancelled queued item must complete while the STA is still blocked.");
                Assert.IsTrue(queued.IsCanceled);
                Assert.AreEqual(0, sta.PendingCount);

                gate.Set();
                Assert.AreEqual(1, await blocking.ConfigureAwait(false));
                Assert.IsFalse(executed);
            }
        }

        [TestMethod]
        public async Task ExposesRunningWorkAndQueueDepth()
        {
            using (var sta = new TiaOpennessStaThread())
            using (var gate = new ManualResetEventSlim(false))
            {
                Assert.IsTrue(sta.IsIdle);
                var started = new ManualResetEventSlim(false);
                var blocking = sta.RunAsync(() =>
                {
                    started.Set();
                    gate.Wait();
                    return 0;
                }, default, null, "tia.project.compile");
                Assert.IsTrue(started.Wait(Wait));
                var queued = sta.RunAsync(() => 0);

                Assert.IsFalse(sta.IsIdle);
                Assert.AreEqual("tia.project.compile", sta.CurrentWorkName);
                Assert.IsNotNull(sta.CurrentWorkStartedUtc);
                Assert.AreEqual(1, sta.PendingCount);

                gate.Set();
                await Task.WhenAll(blocking, queued).ConfigureAwait(false);
                Assert.IsTrue(SpinWait.SpinUntil(() => sta.IsIdle, Wait));
                Assert.IsNull(sta.CurrentWorkName);
            }
        }

        private static int[] Range(int count)
        {
            var values = new int[count];
            for (var i = 0; i < count; i++)
            {
                values[i] = i;
            }

            return values;
        }

        private sealed class RecordingObserver : ITiaCallObserver
        {
            public ConcurrentQueue<string> Events { get; } = new ConcurrentQueue<string>();

            public int StartedThreadId { get; private set; }

            public int CompletedThreadId { get; private set; }

            public void OnStarted()
            {
                StartedThreadId = Thread.CurrentThread.ManagedThreadId;
                Events.Enqueue("started");
            }

            public void OnCompleted()
            {
                CompletedThreadId = Thread.CurrentThread.ManagedThreadId;
                Events.Enqueue("completed");
            }
        }
    }
}
