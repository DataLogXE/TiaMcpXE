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
    /// <summary>
    /// Queued read-only calls run between the items of a running read-only bulk loop, writes and a client's later
    /// calls behind its own write keep waiting, and a cancelled loop reports where it stopped.
    /// </summary>
    [TestClass]
    public sealed class TiaReadInterleaveTests
    {
        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

        [TestMethod]
        public async Task QueuedReadRunsBetweenItemsOfRunningReadLoop()
        {
            using (var sta = new TiaOpennessStaThread())
            using (var queuedGate = new ManualResetEventSlim(false))
            {
                var order = new ConcurrentQueue<string>();
                var loop = sta.RunAsync(
                    () =>
                    {
                        using (TiaMcpCallContext.Enter(null, CancellationToken.None, null, () => sta.RunQueuedReadOnlyCalls()))
                        {
                            Assert.IsTrue(queuedGate.Wait(Wait));
                            for (var i = 0; i < 3; i++)
                            {
                                order.Enqueue("item" + i);
                                TiaMcpCallContext.ReportProgress(i, 3);
                                TiaMcpCallContext.StopRequested();
                            }

                            return sta.CurrentWorkName;
                        }
                    },
                    default,
                    Call("a", readOnly: true),
                    "tia.search");

                var read = sta.RunAsync(
                    () =>
                    {
                        order.Enqueue("read");
                        return sta.CurrentWorkName;
                    },
                    default,
                    Call("b", readOnly: true),
                    "tia.get");
                queuedGate.Set();

                Assert.AreEqual("tia.get", await read.ConfigureAwait(false), "The read runs as the current work while it runs.");
                Assert.AreEqual("tia.search", await loop.ConfigureAwait(false), "The loop's work name is restored after the read.");
                CollectionAssert.AreEqual(new[] { "item0", "read", "item1", "item2" }, order.ToArray());
            }
        }

        [TestMethod]
        public async Task QueuedWriteWaitsForRunningReadLoop()
        {
            using (var sta = new TiaOpennessStaThread())
            using (var queuedGate = new ManualResetEventSlim(false))
            {
                var order = new ConcurrentQueue<string>();
                var interleaved = -1;
                var loop = sta.RunAsync(
                    () =>
                    {
                        Assert.IsTrue(queuedGate.Wait(Wait));
                        interleaved = sta.RunQueuedReadOnlyCalls();
                        order.Enqueue("loop");
                        return 0;
                    },
                    default,
                    Call("a", readOnly: true));
                var write = sta.RunAsync(
                    () =>
                    {
                        order.Enqueue("write");
                        return 0;
                    },
                    default,
                    Call("b", readOnly: false));
                queuedGate.Set();

                await Task.WhenAll(loop, write).ConfigureAwait(false);
                Assert.AreEqual(0, interleaved);
                CollectionAssert.AreEqual(new[] { "loop", "write" }, order.ToArray());
            }
        }

        [TestMethod]
        public async Task ReadBehindOwnWriteDoesNotOvertakeIt()
        {
            using (var sta = new TiaOpennessStaThread())
            using (var queuedGate = new ManualResetEventSlim(false))
            {
                var order = new ConcurrentQueue<string>();
                var interleaved = -1;
                var loop = sta.RunAsync(
                    () =>
                    {
                        Assert.IsTrue(queuedGate.Wait(Wait));
                        interleaved = sta.RunQueuedReadOnlyCalls();
                        order.Enqueue("loop");
                        return 0;
                    },
                    default,
                    Call("a", readOnly: true));
                var tasks = new List<Task<int>>
                {
                    sta.RunAsync(() => Record(order, "b.write"), default, Call("b", readOnly: false)),
                    sta.RunAsync(() => Record(order, "b.read"), default, Call("b", readOnly: true)),
                    sta.RunAsync(() => Record(order, "c.read"), default, Call("c", readOnly: true))
                };
                queuedGate.Set();

                await Task.WhenAll(tasks).ConfigureAwait(false);
                await loop.ConfigureAwait(false);
                Assert.AreEqual(1, interleaved, "Only the read of client c is at the head of its queue.");
                CollectionAssert.AreEqual(new[] { "c.read", "loop", "b.write", "b.read" }, order.ToArray());
            }
        }

        [TestMethod]
        public async Task NonReadOnlyCallDoesNotInterleave()
        {
            using (var sta = new TiaOpennessStaThread())
            using (var queuedGate = new ManualResetEventSlim(false))
            {
                var interleaved = -1;
                var loop = sta.RunAsync(
                    () =>
                    {
                        Assert.IsTrue(queuedGate.Wait(Wait));
                        using (TiaMcpCallContext.Enter(null, CancellationToken.None))
                        {
                            TiaMcpCallContext.StopRequested();
                        }

                        interleaved = sta.PendingCount;
                        return 0;
                    },
                    default,
                    Call("a", readOnly: false));
                var read = sta.RunAsync(() => 0, default, Call("b", readOnly: true));
                queuedGate.Set();

                await Task.WhenAll(loop, read).ConfigureAwait(false);
                Assert.AreEqual(1, interleaved, "Without a runQueuedReads hook the read stays queued.");
            }
        }

        [TestMethod]
        public void StopRequestedReportsWhereTheLoopStopped()
        {
            var call = Call("a", readOnly: true);
            using (var cts = new CancellationTokenSource())
            using (TiaMcpCallContext.Enter(call, cts.Token))
            {
                TiaMcpCallContext.ReportProgress(0, 5, "Screen_1");
                Assert.IsFalse(TiaMcpCallContext.StopRequested());
                TiaMcpCallContext.ReportProgress(1, 5, "Screen_2");
                cts.Cancel();
                Assert.IsTrue(TiaMcpCallContext.StopRequested());
                TiaMcpCallContext.ReportProgress(5, 5, null);
                Assert.IsTrue(TiaMcpCallContext.StopRequested());
            }

            Assert.IsNotNull(call.StoppedAt);
            Assert.AreEqual(1, call.StoppedAt.Done);
            Assert.AreEqual(5, call.StoppedAt.Total);
            Assert.IsNotNull(McpJsonRpcDispatcher.BuildStoppedField(call));
            Assert.IsNull(McpJsonRpcDispatcher.BuildStoppedField(Call("b", readOnly: true)));
        }

        private static int Record(ConcurrentQueue<string> order, string entry)
        {
            order.Enqueue(entry);
            return 0;
        }

        private static McpBridgeCall Call(string clientId, bool readOnly)
        {
            return new McpBridgeCall("TiaTest", "op", null, "tia.test", null, new McpClientContext(clientId))
            {
                IsReadOnly = readOnly
            };
        }
    }
}
