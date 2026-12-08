// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaAutoAttachPolicyTests
    {
        private const string Ui = "WithUserInterface";
        private const string Headless = "WithoutUserInterface";

        [TestMethod]
        public void SingleProcessIsAttached()
        {
            var decision = TiaAutoAttachPolicy.Decide(new List<(int, string)> { (4711, Headless) }, enabled: true, suppressed: false);
            Assert.IsTrue(decision.Attach);
            Assert.AreEqual(4711, decision.ProcessId);
        }

        [TestMethod]
        public void NoProcessNeverStartsTia()
        {
            var decision = TiaAutoAttachPolicy.Decide(new List<(int, string)>(), enabled: true, suppressed: false);
            Assert.IsFalse(decision.Attach);
            StringAssert.Contains(decision.Reason, "TiaInstance(start)");
        }

        [TestMethod]
        public void UserInterfaceProcessIsPreferredWhenUnique()
        {
            var decision = TiaAutoAttachPolicy.Decide(new List<(int, string)> { (1, Headless), (2, Ui) }, enabled: true, suppressed: false);
            Assert.IsTrue(decision.Attach);
            Assert.AreEqual(2, decision.ProcessId);
        }

        [TestMethod]
        public void AmbiguousProcessesAreNotAttached()
        {
            var decision = TiaAutoAttachPolicy.Decide(new List<(int, string)> { (1, Ui), (2, Ui) }, enabled: true, suppressed: false);
            Assert.IsFalse(decision.Attach);
            StringAssert.Contains(decision.Reason, "1 WithUserInterface");
            StringAssert.Contains(decision.Reason, "TiaInstance(attach)");
        }

        [TestMethod]
        public void DisabledSuppressedAndCooldownBlockAttach()
        {
            var one = new List<(int, string)> { (7, Ui) };
            Assert.IsFalse(TiaAutoAttachPolicy.Decide(one, enabled: false, suppressed: false).Attach);
            Assert.IsFalse(TiaAutoAttachPolicy.Decide(one, enabled: true, suppressed: true).Attach);
            Assert.IsFalse(TiaAutoAttachPolicy.Decide(one, enabled: true, suppressed: false, cooldownProcessId: 7).Attach);
            Assert.IsTrue(TiaAutoAttachPolicy.Decide(one, enabled: true, suppressed: false, cooldownProcessId: 8).Attach);
        }

        [TestMethod]
        public void AnInstanceOfAnotherClientIsNotTakenSilently()
        {
            // An unbound script client was bound to the instance of another session.
            var used = new Dictionary<int, string> { [12860] = "claude-code (18fedee5)" };
            var decision = TiaAutoAttachPolicy.Decide(new List<(int, string)> { (12860, Ui) }, enabled: true, suppressed: false, usedByOtherClients: used);
            Assert.IsFalse(decision.Attach);
            StringAssert.Contains(decision.Reason, "12860: claude-code (18fedee5)");
            StringAssert.Contains(decision.Reason, "TiaInstance(acquire)");
        }

        [TestMethod]
        public void TheFreeInstanceIsTakenWhenAnotherOneIsInUse()
        {
            var used = new Dictionary<int, string> { [1] = "other" };
            var decision = TiaAutoAttachPolicy.Decide(new List<(int, string)> { (1, Ui), (2, Ui) }, enabled: true, suppressed: false, usedByOtherClients: used);
            Assert.IsTrue(decision.Attach);
            Assert.AreEqual(2, decision.ProcessId);
        }
    }
}
