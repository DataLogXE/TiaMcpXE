// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaIdleDetachPolicyTests
    {
        private static readonly DateTime Now = new DateTime(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);

        [TestMethod]
        public void ParseDelayDefaultsToTenSeconds()
        {
            Assert.AreEqual(TimeSpan.FromMinutes(10), TiaIdleDetachPolicy.ParseDelay(null));
            Assert.AreEqual(TimeSpan.FromMinutes(10), TiaIdleDetachPolicy.ParseDelay("  "));
            Assert.AreEqual(TimeSpan.FromMinutes(10), TiaIdleDetachPolicy.ParseDelay("abc"));
        }

        [TestMethod]
        public void ParseDelayZeroOrOffDisables()
        {
            Assert.IsNull(TiaIdleDetachPolicy.ParseDelay("0"));
            Assert.IsNull(TiaIdleDetachPolicy.ParseDelay("-5"));
            Assert.IsNull(TiaIdleDetachPolicy.ParseDelay("off"));
            Assert.IsNull(TiaIdleDetachPolicy.ParseDelay("FALSE"));
        }

        [TestMethod]
        public void ParseDelayAcceptsSecondsAndClampsToOneSecond()
        {
            Assert.AreEqual(TimeSpan.FromSeconds(45), TiaIdleDetachPolicy.ParseDelay("45"));
            Assert.AreEqual(TimeSpan.FromSeconds(2.5), TiaIdleDetachPolicy.ParseDelay("2.5"));
            Assert.AreEqual(TimeSpan.FromSeconds(1), TiaIdleDetachPolicy.ParseDelay("0.2"));
        }

        [TestMethod]
        public void DueOnlyForIdleForeignSessionAfterDelay()
        {
            var delay = TimeSpan.FromSeconds(10);
            var old = Now.AddSeconds(-11);
            Assert.IsTrue(TiaIdleDetachPolicy.IsDue(delay, sessionAttached: true, ownedByBridge: false, staIdle: true, old, Now));
            Assert.IsFalse(TiaIdleDetachPolicy.IsDue(delay, sessionAttached: true, ownedByBridge: false, staIdle: true, Now.AddSeconds(-9), Now));
            Assert.IsFalse(TiaIdleDetachPolicy.IsDue(delay, sessionAttached: false, ownedByBridge: false, staIdle: true, old, Now));
            Assert.IsFalse(TiaIdleDetachPolicy.IsDue(delay, sessionAttached: true, ownedByBridge: true, staIdle: true, old, Now));
            Assert.IsFalse(TiaIdleDetachPolicy.IsDue(delay, sessionAttached: true, ownedByBridge: false, staIdle: false, old, Now));
            Assert.IsFalse(TiaIdleDetachPolicy.IsDue(null, sessionAttached: true, ownedByBridge: false, staIdle: true, old, Now));
        }
    }
}
