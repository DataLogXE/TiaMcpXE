// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaHangTrackerTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);

        [TestMethod]
        public void HangStartsOnceAndEndsWhenResponsive()
        {
            var tracker = new TiaHangTracker(TimeSpan.Zero);
            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(42, false, T0));
            Assert.AreEqual(TiaHangTracker.Transition.HangStarted, tracker.Observe(42, true, T0.AddSeconds(3)));
            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(42, true, T0.AddSeconds(6)));
            Assert.AreEqual(T0.AddSeconds(3), tracker.HungSinceUtc);
            Assert.AreEqual(TiaHangTracker.Transition.HangEnded, tracker.Observe(42, false, T0.AddSeconds(12)));
            Assert.IsNull(tracker.HungSinceUtc);
            Assert.AreEqual(TimeSpan.FromSeconds(9), tracker.LastHangDuration);
            Assert.AreEqual(1, tracker.HangCount);
        }

        [TestMethod]
        public void UnknownStateOrProcessChangeEndsHang()
        {
            var tracker = new TiaHangTracker(TimeSpan.Zero);
            tracker.Observe(42, true, T0);
            Assert.AreEqual(TiaHangTracker.Transition.HangEnded, tracker.Observe(42, null, T0.AddSeconds(3)));

            tracker.Observe(42, true, T0.AddSeconds(6));
            Assert.AreEqual(TiaHangTracker.Transition.HangEnded, tracker.Observe(7, true, T0.AddSeconds(9)));
            Assert.AreEqual(7, tracker.ProcessId);
            Assert.AreEqual(TiaHangTracker.Transition.HangStarted, tracker.Observe(7, true, T0.AddSeconds(12)));
            Assert.AreEqual(3, tracker.HangCount);
        }

        [TestMethod]
        public void NoProcessIsNeverHung()
        {
            var tracker = new TiaHangTracker(TimeSpan.Zero);
            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(null, null, T0));
            Assert.AreEqual(TiaHangTracker.Transition.HangStarted, tracker.Observe(5, true, T0.AddSeconds(3)));
            Assert.AreEqual(TiaHangTracker.Transition.HangEnded, tracker.Observe(null, null, T0.AddSeconds(6)));
            Assert.IsNull(tracker.ProcessId);
        }

        [TestMethod]
        public void HangCountsOnlyAfterTheMinimumDuration()
        {
            // Default 60 s: a busy window during a compile is no hang.
            var tracker = new TiaHangTracker();
            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(42, true, T0));
            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(42, true, T0.AddSeconds(30)));
            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(42, false, T0.AddSeconds(33)), "short hang ignored");
            Assert.AreEqual(0, tracker.HangCount);

            Assert.AreEqual(TiaHangTracker.Transition.None, tracker.Observe(42, true, T0.AddSeconds(40)));
            Assert.AreEqual(TiaHangTracker.Transition.HangStarted, tracker.Observe(42, true, T0.AddSeconds(100)));
            Assert.AreEqual(T0.AddSeconds(40), tracker.HungSinceUtc, "the hang dates from the first hung probe");
            Assert.AreEqual(TiaHangTracker.Transition.HangEnded, tracker.Observe(42, false, T0.AddSeconds(103)));
            Assert.AreEqual(1, tracker.HangCount);
        }

        [TestMethod]
        public void WatchdogStatusReportsTheCurrentProcessBeforeTheNextProbe()
        {
            // TiaInstance(info) right after start showed the previous process.
            int? pid = 42;
            using (var watchdog = new TiaHangWatchdog(() => pid, null, null))
            {
                Assert.AreEqual(42, ReadProcessId(watchdog.GetStatus()));
                pid = 7;
                Assert.AreEqual(7, ReadProcessId(watchdog.GetStatus()));
            }
        }

        private static int? ReadProcessId(object status)
        {
            return (int?)status.GetType().GetProperty("processId").GetValue(status);
        }
    }
}
