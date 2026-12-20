// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>The waiting "Openness access" dialog is reported only while a scan still sees it.</summary>
    [TestClass]
    [DoNotParallelize]
    public sealed class TiaOpennessAccessDialogPendingTests
    {
        [TestCleanup]
        public void Cleanup()
        {
            TiaOpennessAccessDialogHandler.ClearPendingDialog();
        }

        [TestMethod]
        public void ScanWithoutDialogClearsTheWaitingDialog()
        {
            TiaOpennessAccessDialogHandler.RecordScan(true, false);
            var since = TiaOpennessAccessDialogHandler.PendingDialogSinceUtc;
            Assert.IsNotNull(since);

            TiaOpennessAccessDialogHandler.RecordScan(true, false);
            Assert.AreEqual(since, TiaOpennessAccessDialogHandler.PendingDialogSinceUtc, "A further scan keeps the first time.");

            TiaOpennessAccessDialogHandler.RecordScan(false, false);
            Assert.IsNull(TiaOpennessAccessDialogHandler.PendingDialogSinceUtc, "Answered with \"Yes to all\": no dialog any more.");
        }

        [TestMethod]
        public void DialogNotConfirmedByARecentScanIsNotReported()
        {
            var now = DateTime.UtcNow;
            TiaOpennessAccessDialogHandler.SetPendingDialogSinceForTest(now - TimeSpan.FromHours(2), now - TimeSpan.FromHours(1));
            Assert.IsNull(TiaOpennessAccessDialogHandler.GetPendingDialogSince(now), "No scan has seen it for an hour.");

            TiaOpennessAccessDialogHandler.SetPendingDialogSinceForTest(now - TimeSpan.FromHours(2), now);
            Assert.AreEqual(now - TimeSpan.FromHours(2), TiaOpennessAccessDialogHandler.GetPendingDialogSince(now), "Seen just now: still waiting.");
        }

        [TestMethod]
        public void StoppingTheWatcherForgetsTheWaitingDialog()
        {
            var options = new TiaConnectOptions
            {
                OpennessAccessDialogPollInterval = TimeSpan.FromSeconds(60),
                OpennessAccessDialogIdlePollInterval = TimeSpan.FromSeconds(60),
            };

            var watcher = TiaOpennessAccessDialogHandler.StartBackgroundWatcher(options, _ => { });
            try
            {
                // Let the first scan pass; the next one would come only after a minute.
                Thread.Sleep(1500);
                TiaOpennessAccessDialogHandler.SetPendingDialogSinceForTest(DateTime.UtcNow - TimeSpan.FromSeconds(10));
                Assert.IsNotNull(TiaOpennessAccessDialogHandler.PendingDialogSinceUtc);
            }
            finally
            {
                watcher.Dispose();
            }

            Assert.IsNull(TiaOpennessAccessDialogHandler.PendingDialogSinceUtc, "No watcher reports the dialog any more.");
        }
    }
}
