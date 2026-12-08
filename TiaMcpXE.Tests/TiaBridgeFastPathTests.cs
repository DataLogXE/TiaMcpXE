// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Status queries must answer while a long Openness call occupies the STA thread.</summary>
    [TestClass]
    public sealed class TiaBridgeFastPathTests
    {
        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

        [TestMethod]
        public async Task PingStatusAndInfoAnswerWhileStaIsBlocked()
        {
            using (var bridge = new TiaBridgeService())
            using (var gate = new ManualResetEventSlim(false))
            using (var started = new ManualResetEventSlim(false))
            {
                var blocking = bridge.Sta.RunAsync(() =>
                {
                    started.Set();
                    gate.Wait();
                    return 0;
                }, default, null, "tia.project.compile");
                Assert.IsTrue(started.Wait(Wait));

                try
                {
                    var ping = await WithTimeout(bridge.ExecuteMcpInstanceMethodAsync("server.ping", null, CancellationToken.None)).ConfigureAwait(false);
                    Assert.AreEqual("pong", ((JsonElement)ping).GetProperty("message").GetString());

                    var status = (JsonElement)await WithTimeout(bridge.ExecuteMcpInstanceMethodAsync("server.status", null, CancellationToken.None)).ConfigureAwait(false);
                    Assert.IsTrue(status.GetProperty("staBusy").GetBoolean());
                    Assert.AreEqual("tia.project.compile", status.GetProperty("staCurrentMethod").GetString());
                    Assert.IsTrue(status.GetProperty("snapshot").GetBoolean());

                    var info = (JsonElement)await WithTimeout(bridge.ExecuteMcpInstanceMethodAsync("tia.instance.info", null, CancellationToken.None)).ConfigureAwait(false);
                    Assert.IsTrue(info.GetProperty("snapshot").GetBoolean());
                    Assert.IsFalse(info.GetProperty("sessionConnected").GetBoolean());
                }
                finally
                {
                    gate.Set();
                    await blocking.ConfigureAwait(false);
                }
            }
        }

        [TestMethod]
        public async Task ObserverReportsStartAndCompletionForFastPath()
        {
            using (var bridge = new TiaBridgeService())
            {
                var observer = new CountingObserver();
                await bridge.ExecuteMcpInstanceMethodAsync("server.ping", null, CancellationToken.None, observer).ConfigureAwait(false);
                Assert.AreEqual(1, observer.Started);
                Assert.AreEqual(1, observer.Completed);
            }
        }

        private static async Task<object> WithTimeout(Task<object> task)
        {
            var finished = await Task.WhenAny(task, Task.Delay(Wait)).ConfigureAwait(false);
            Assert.AreSame(task, finished, "Call must not wait behind the blocked STA thread.");
            return await task.ConfigureAwait(false);
        }

        private sealed class CountingObserver : ITiaCallObserver
        {
            public int Started;
            public int Completed;

            public void OnStarted()
            {
                Interlocked.Increment(ref Started);
            }

            public void OnCompleted()
            {
                Interlocked.Increment(ref Completed);
            }
        }
    }
}
