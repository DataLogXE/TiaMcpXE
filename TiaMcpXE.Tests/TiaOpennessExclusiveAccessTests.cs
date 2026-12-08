// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaOpennessExclusiveAccessTests
    {
        [TestMethod]
        public void TransactionIsCommittedAndAllHandlesDisposed()
        {
            var portal = new FakePortal();
            var result = TiaOpennessExclusiveAccess.RunInProjectTransaction(portal, new FakeProject(), "edit", () => "done");

            Assert.AreEqual("done", result);
            CollectionAssert.AreEqual(
                new[] { "access:edit", "transaction:edit", "commit", "dispose transaction", "dispose access" },
                portal.Events);
        }

        [TestMethod]
        public void FailedWorkRollsBackWithoutCommit()
        {
            var portal = new FakePortal();
            Assert.ThrowsException<InvalidOperationException>(() =>
                TiaOpennessExclusiveAccess.RunInProjectTransaction(portal, new FakeProject(), "edit", () => throw new InvalidOperationException()));

            CollectionAssert.AreEqual(
                new[] { "access:edit", "transaction:edit", "dispose transaction", "dispose access" },
                portal.Events);
        }

        [TestMethod]
        public void CanCommitFalseReportsRollbackWithoutCommit()
        {
            var portal = new FakePortal { CanCommit = false };
            var error = Assert.ThrowsException<TiaMcpException>(() =>
                TiaOpennessExclusiveAccess.RunInProjectTransaction(portal, new FakeProject(), "edit", () => "partial 3/1"));

            Assert.AreEqual(McpErrorCodes.OpennessError, error.Code);
            StringAssert.Contains(error.Message, "rolled back");
            StringAssert.Contains(error.Message, "CanCommit");
            Assert.IsNotNull(error.Details);
            CollectionAssert.AreEqual(
                new[] { "access:edit", "transaction:edit", "dispose transaction", "dispose access" },
                portal.Events);
        }

        [TestMethod]
        public void RefusedCommitReportsRollback()
        {
            var portal = new FakePortal { CommitThrows = true };
            var error = Assert.ThrowsException<TiaMcpException>(() =>
                TiaOpennessExclusiveAccess.RunInProjectTransaction(portal, new FakeProject(), "edit", () => "done"));

            Assert.AreEqual(McpErrorCodes.OpennessError, error.Code);
            StringAssert.Contains(error.Message, "refused the commit");
            StringAssert.Contains(error.Message, "commit not allowed");
            CollectionAssert.AreEqual(
                new[] { "access:edit", "transaction:edit", "dispose transaction", "dispose access" },
                portal.Events);
            Assert.IsFalse(TiaOpennessExclusiveAccess.IsTransactionActive);
        }

        [TestMethod]
        public void NestedCallsReuseActiveAccessAndTransaction()
        {
            var portal = new FakePortal();
            TiaOpennessExclusiveAccess.Run(portal, "outer", _ =>
                TiaOpennessExclusiveAccess.RunInProjectTransaction(portal, new FakeProject(), "inner", () =>
                    TiaOpennessExclusiveAccess.RunInProjectTransaction(portal, new FakeProject(), "nested", () => null)));

            CollectionAssert.AreEqual(
                new[] { "access:outer", "transaction:inner", "commit", "dispose transaction", "dispose access" },
                portal.Events);
        }

        [TestMethod]
        public void WorkRunsPlainWithoutExclusiveAccessApi()
        {
            var result = TiaOpennessExclusiveAccess.RunInProjectTransaction(new object(), new FakeProject(), "edit", () => 7);
            Assert.AreEqual(7, result);
        }

        public interface IFakeTransactionSupport
        {
        }

        public sealed class FakeProject : IFakeTransactionSupport
        {
        }

        public sealed class FakePortal
        {
            public List<string> Events { get; } = new List<string>();

            public bool CanCommit { get; set; } = true;

            public bool CommitThrows { get; set; }

            public FakeExclusiveAccess ExclusiveAccess(string text)
            {
                Events.Add("access:" + text);
                return new FakeExclusiveAccess(this);
            }
        }

        public sealed class FakeExclusiveAccess : IDisposable
        {
            private readonly FakePortal _portal;
            private readonly List<string> _events;

            public FakeExclusiveAccess(FakePortal portal)
            {
                _portal = portal;
                _events = portal.Events;
            }

            public FakeTransaction Transaction(IFakeTransactionSupport target, string undoDescription)
            {
                _events.Add("transaction:" + undoDescription);
                return new FakeTransaction(_events) { CanCommit = _portal.CanCommit, CommitThrows = _portal.CommitThrows };
            }

            public void Dispose()
            {
                _events.Add("dispose access");
            }
        }

        public sealed class FakeTransaction : IDisposable
        {
            private readonly List<string> _events;

            public FakeTransaction(List<string> events)
            {
                _events = events;
            }

            public bool CanCommit { get; set; } = true;

            public bool CommitThrows { get; set; }

            public void CommitOnDispose()
            {
                if (CommitThrows)
                {
                    throw new InvalidOperationException("commit not allowed");
                }

                _events.Add("commit");
            }

            public void Dispose()
            {
                _events.Add("dispose transaction");
            }
        }
    }
}
