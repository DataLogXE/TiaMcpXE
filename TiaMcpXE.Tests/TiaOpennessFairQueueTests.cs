// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Round robin between MCP clients on one TIA instance.</summary>
    [TestClass]
    public sealed class TiaOpennessFairQueueTests
    {
        private static TiaOpennessStaThread.WorkItem Item(List<string> log, string text)
        {
            return new TiaOpennessStaThread.WorkItem { Run = () => log.Add(text) };
        }

        [TestMethod]
        public void ClientsTakeTurnsAndKeepTheirOwnOrder()
        {
            var log = new List<string>();
            var scheduler = new TiaOpennessStaThread.FairScheduler();
            foreach (var i in Enumerable.Range(1, 4))
            {
                scheduler.Enqueue("busy", Item(log, "busy" + i));
            }

            scheduler.Enqueue("other", Item(log, "other1"));
            scheduler.Enqueue("other", Item(log, "other2"));

            TiaOpennessStaThread.WorkItem next;
            while ((next = scheduler.DequeueNext()) != null)
            {
                next.Run();
            }

            CollectionAssert.AreEqual(new[] { "busy1", "other1", "busy2", "other2", "busy3", "busy4" }, log);
            Assert.AreEqual(0, scheduler.Count);
        }

        [TestMethod]
        public void ClientThatStartsQueuingWhileAnotherRunsGetsTheNextTurn()
        {
            var log = new List<string>();
            var scheduler = new TiaOpennessStaThread.FairScheduler();
            foreach (var i in Enumerable.Range(1, 4))
            {
                scheduler.Enqueue("busy", Item(log, "busy" + i));
            }

            scheduler.DequeueNext().Run(); // busy1 is running when the other clients arrive
            scheduler.Enqueue("first", Item(log, "first1"));
            scheduler.Enqueue("second", Item(log, "second1"));
            scheduler.Enqueue("first", Item(log, "first2"));

            TiaOpennessStaThread.WorkItem next;
            while ((next = scheduler.DequeueNext()) != null)
            {
                next.Run();
            }

            CollectionAssert.AreEqual(new[] { "busy1", "first1", "second1", "busy2", "first2", "busy3", "busy4" }, log);
        }

        [TestMethod]
        public void ClientWithOneCallAtATimeAlternatesWithABusyClient()
        {
            var log = new List<string>();
            var scheduler = new TiaOpennessStaThread.FairScheduler();
            foreach (var i in Enumerable.Range(1, 3))
            {
                scheduler.Enqueue("busy", Item(log, "busy" + i));
            }

            // An LLM sends its next call only after the previous one returned.
            for (var i = 1; i <= 2; i++)
            {
                scheduler.DequeueNext().Run();
                scheduler.Enqueue("llm", Item(log, "llm" + i));
                scheduler.DequeueNext().Run();
            }

            scheduler.DequeueNext().Run();
            CollectionAssert.AreEqual(new[] { "busy1", "llm1", "busy2", "llm2", "busy3" }, log);
            Assert.AreEqual(0, scheduler.Count);
        }

        [TestMethod]
        public void CancelledItemsAreSkipped()
        {
            var log = new List<string>();
            var scheduler = new TiaOpennessStaThread.FairScheduler();
            var cancelled = Item(log, "a1");
            scheduler.Enqueue("a", cancelled);
            scheduler.Enqueue("a", Item(log, "a2"));
            Assert.IsTrue(cancelled.TryCancel());

            scheduler.DequeueNext().Run();
            Assert.IsNull(scheduler.DequeueNext());
            CollectionAssert.AreEqual(new[] { "a2" }, log);
        }

        /// <summary>
        /// A client with long calls delays a short read of another client on the same instance by at most the
        /// call that is running. Measured on the STA thread the worker runs Openness on (the worker forwards the client id
        /// of every call, see <c>WorkerHost.ForwardingObserver</c>), with six queued 300 ms calls of the busy client.
        /// </summary>
        [TestMethod]
        public async Task ShortReadWaitsForAtMostTheRunningCallOfAnotherClient()
        {
            const int longCallMs = 300;
            var busy = new ClientCall("busy-llm");
            var reader = new ClientCall("reading-llm");
            using (var sta = new TiaOpennessStaThread())
            {
                var firstStarted = new ManualResetEventSlim(false);
                var longCalls = Enumerable.Range(0, 6)
                    .Select(i => sta.RunAsync(() =>
                    {
                        firstStarted.Set();
                        Thread.Sleep(longCallMs);
                        return i;
                    }, CancellationToken.None, busy, "long"))
                    .ToList();
                Assert.IsTrue(firstStarted.Wait(5000));

                var watch = System.Diagnostics.Stopwatch.StartNew();
                await sta.RunAsync(() => 0, CancellationToken.None, reader, "short");
                var waited = watch.ElapsedMilliseconds;
                var pendingLongCalls = longCalls.Count(t => !t.IsCompleted);

                var report = "Short read of a second client waited " + waited + " ms behind " + longCalls.Count + " queued "
                             + longCallMs + " ms calls; " + pendingLongCalls + " long calls were still pending.";
                Console.WriteLine(report);
                Assert.IsTrue(waited < longCallMs + 150, report + " A short read waits at most for the running call.");
                Assert.IsTrue(pendingLongCalls >= 5, report + " The read must not wait for the queue of the busy client.");
                await Task.WhenAll(longCalls);
            }
        }

        private sealed class ClientCall : ITiaCallObserver, ITiaClientCall
        {
            public ClientCall(string id)
            {
                Client = new McpClientContext(id, id);
            }

            public McpClientContext Client { get; }

            public int? TargetProcessId { get; set; }

            public void OnStarted()
            {
            }

            public void OnCompleted()
            {
            }
        }

        [TestMethod]
        public void StaThreadRunsQueuedWorkOfSeveralClients()
        {
            using (var sta = new TiaOpennessStaThread())
            {
                var gate = new ManualResetEventSlim(false);
                var order = new List<int>();
                var first = sta.RunAsync(() => { gate.Wait(); return 0; });
                var tasks = Enumerable.Range(1, 5).Select(i => sta.RunAsync(() => { lock (order) { order.Add(i); } return i; })).ToList();
                gate.Set();
                Task.WaitAll(tasks.Cast<Task>().Concat(new[] { (Task)first }).ToArray(), 10000);
                CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, order);
            }
        }
    }
}
