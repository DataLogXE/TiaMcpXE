// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaOpennessAccessDialogPauseTests
    {
        [TestMethod]
        public void PausesNestAndDisposeIsIdempotent()
        {
            Assert.IsFalse(TiaOpennessAccessDialogHandler.IsAutoDismissPaused);

            var outer = TiaOpennessAccessDialogHandler.PauseAutoDismissForProcess(100);
            var inner = TiaOpennessAccessDialogHandler.PauseAutoDismissForProcess(100);
            Assert.IsTrue(TiaOpennessAccessDialogHandler.IsAutoDismissPaused);

            inner.Dispose();
            inner.Dispose();
            Assert.IsTrue(TiaOpennessAccessDialogHandler.IsAutoDismissPaused, "The outer pause still holds the watcher back.");
            Assert.IsTrue(TiaOpennessAccessDialogHandler.IsPausedForOwner(100, true));

            outer.Dispose();
            Assert.IsFalse(TiaOpennessAccessDialogHandler.IsAutoDismissPaused);
            Assert.IsFalse(TiaOpennessAccessDialogHandler.IsPausedForOwner(100, true));
        }

        [TestMethod]
        public void ProcessPauseLeavesOtherTiaPortalProcessesToTheWatcher()
        {
            using (TiaOpennessAccessDialogHandler.PauseAutoDismissForProcess(100))
            {
                Assert.IsTrue(TiaOpennessAccessDialogHandler.IsPausedForOwner(100, true));
                Assert.IsFalse(TiaOpennessAccessDialogHandler.IsPausedForOwner(200, true), "A parallel acquire on another TIA Portal must not wait.");
                Assert.IsTrue(TiaOpennessAccessDialogHandler.IsPausedForOwner(300, false), "A dialog of an unknown owner is held back.");
                Assert.IsTrue(TiaOpennessAccessDialogHandler.IsPausedForOwner(null, false));
            }
        }

        [TestMethod]
        public void NewProcessPauseHoldsBackOnlyProcessesStartedAfterIt()
        {
            using (TiaOpennessAccessDialogHandler.PauseAutoDismissForNewProcesses(new[] { 100, 200 }))
            {
                Assert.IsFalse(TiaOpennessAccessDialogHandler.IsPausedForOwner(100, true));
                Assert.IsFalse(TiaOpennessAccessDialogHandler.IsPausedForOwner(200, true));
                Assert.IsTrue(TiaOpennessAccessDialogHandler.IsPausedForOwner(300, true));
            }
        }
    }
}
