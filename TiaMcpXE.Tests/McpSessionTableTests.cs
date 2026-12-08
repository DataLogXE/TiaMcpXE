// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Rows of the session table in the server window.</summary>
    [TestClass]
    public sealed class McpSessionTableTests
    {
        [TestMethod]
        public void OneRowPerClientWithCallQueueAndLease()
        {
            var now = new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc);
            var busy = new TiaInstanceStatus(
                67980,
                "attach",
                new TiaStatusSnapshot { State = "busy", Projects = new[] { "McpBacklog" }, BusyOperation = "TiaProject(compile)", BusyElapsedMs = 12500 },
                new[] { "claude-code", "cursor" })
            {
                LeaseHolder = "claude-code",
                LeaseExpiresUtc = now.AddMinutes(9.5),
                QueueDepth = 2
            };
            var free = new TiaInstanceStatus(76648, "acquire", new TiaStatusSnapshot { State = "idle" }, new string[0]);

            var rows = McpSessionTable.Build(new[] { busy, free }, now);

            Assert.AreEqual(4, rows.Count);
            Assert.AreEqual("SemiBold", rows[0].Weight);
            Assert.AreEqual("cursor", rows[2].Client);
            Assert.AreEqual("67980", rows[2].Pid);
            Assert.AreEqual("TiaProject(compile) (12 s)", rows[1].Call);
            Assert.AreEqual("2", rows[1].Queue);
            Assert.AreEqual("claude-code (9 min)", rows[1].Lease);
            Assert.AreEqual("(no client)", rows[3].Client);
            Assert.AreEqual("-", rows[3].Project);
            Assert.AreEqual("-", rows[3].Lease);
        }

        [TestMethod]
        public void RowsShowVersionWorkerAndTheStateFactsForADecision()
        {
            var orphaned = new TiaInstanceStatus(4711, "acquire", new TiaStatusSnapshot { State = "idle" }, new string[0])
            {
                Version = "V20",
                Mode = "WithoutUserInterface",
                OwnedByServer = true,
                OrphanedFrom = "claude-code",
                Worker = "PID 9000"
            };
            var plain = new TiaInstanceStatus(4712, "attach", new TiaStatusSnapshot { State = "idle" }, new[] { "cursor" })
            {
                Version = "V21",
                Mode = "WithUserInterface"
            };

            var rows = McpSessionTable.Build(new[] { orphaned, plain }, DateTime.UtcNow);

            Assert.AreEqual("Version", rows[0].Version);
            Assert.AreEqual("Worker", rows[0].Worker);
            Assert.IsNull(rows[0].ProcessId, "The header row offers no actions.");
            Assert.AreEqual("V20", rows[1].Version);
            Assert.AreEqual("PID 9000", rows[1].Worker);
            Assert.AreEqual(4711, rows[1].ProcessId);
            Assert.AreEqual("idle · no UI · started by server · orphaned (unsaved, left by claude-code)", rows[1].State);
            Assert.AreEqual("V21", rows[2].Version);
            Assert.AreEqual("-", rows[2].Worker);
            Assert.AreEqual("idle", rows[2].State);
        }
    }
}
