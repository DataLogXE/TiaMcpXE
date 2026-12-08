// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaInstanceStateStoreTests
    {
        private static readonly DateTime Started = new DateTime(2026, 10, 24, 13, 58, 0, DateTimeKind.Utc);

        [TestMethod]
        public void EveryHttpPortHasItsOwnStateFile()
        {
            // A test UI on another port restored the bindings of the main UI from the shared file.
            Assert.AreEqual(TiaInstanceStateStore.FileName, TiaInstanceStateStore.FileNameFor(null));
            Assert.AreEqual(TiaInstanceStateStore.FileName, TiaInstanceStateStore.FileNameFor(TiaMcpDefaults.HttpMcpPort));
            Assert.AreEqual("instances-47164.json", TiaInstanceStateStore.FileNameFor(47164));
        }

        [TestMethod]
        public void RecordsOfRunningProcessesSurviveAServerRestart()
        {
            // Label, ownership, binding and lease were lost when the server restarted.
            var path = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"), TiaInstanceStateStore.FileName);
            try
            {
                TiaInstanceStateStore.Save(path, new List<TiaInstanceRecord>
                {
                    new TiaInstanceRecord
                    {
                        ProcessId = 18204,
                        ProcessStartUtc = TiaInstanceStateStore.FormatTime(Started),
                        Label = "openpedata-h2",
                        StartedByServer = true,
                        Clients = new List<string> { "OpenPEData-TiaClient" },
                        LeaseHolder = "OpenPEData-TiaClient",
                        LeaseExpiresUtc = TiaInstanceStateStore.FormatTime(Started.AddHours(2)),
                        LeaseTtlSeconds = 7200
                    },
                    new TiaInstanceRecord { ProcessId = 8072, ProcessStartUtc = TiaInstanceStateStore.FormatTime(Started), Label = "gone" }
                });

                var loaded = TiaInstanceStateStore.Load(path, pid => pid == 18204 ? Started : (DateTime?)null);

                Assert.AreEqual(1, loaded.Count);
                Assert.AreEqual("openpedata-h2", loaded[0].Label);
                Assert.IsTrue(loaded[0].StartedByServer);
                CollectionAssert.AreEqual(new[] { "OpenPEData-TiaClient" }, loaded[0].Clients);
                Assert.AreEqual(7200, loaded[0].LeaseTtlSeconds);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), recursive: true);
            }
        }

        [TestMethod]
        public void ReusedProcessIdIsNotTakenOver()
        {
            var path = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"), TiaInstanceStateStore.FileName);
            try
            {
                TiaInstanceStateStore.Save(path, new List<TiaInstanceRecord>
                {
                    new TiaInstanceRecord { ProcessId = 4711, ProcessStartUtc = TiaInstanceStateStore.FormatTime(Started), StartedByServer = true }
                });

                Assert.AreEqual(0, TiaInstanceStateStore.Load(path, _ => Started.AddMinutes(5)).Count);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), recursive: true);
            }
        }

        [TestMethod]
        public void RecordsOfEndedProcessesAreReported()
        {
            // A restarted server must say which of its earlier instances ended meanwhile.
            var path = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"), TiaInstanceStateStore.FileName);
            try
            {
                TiaInstanceStateStore.Save(path, new List<TiaInstanceRecord>
                {
                    new TiaInstanceRecord { ProcessId = 5000, ProcessStartUtc = TiaInstanceStateStore.FormatTime(Started), Label = "openpedata-z13", StartedByServer = true },
                    new TiaInstanceRecord { ProcessId = 4748, ProcessStartUtc = TiaInstanceStateStore.FormatTime(Started), StartedByServer = true }
                });

                var loaded = TiaInstanceStateStore.Load(path, pid => pid == 4748 ? Started : (DateTime?)null, out var ended);

                Assert.AreEqual(1, loaded.Count);
                Assert.AreEqual(4748, loaded[0].ProcessId);
                Assert.AreEqual(1, ended.Count);
                Assert.AreEqual("openpedata-z13", ended[0].Label);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), recursive: true);
            }
        }

        [TestMethod]
        public void MissingOrBrokenFileYieldsNoRecords()
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"));
            var path = Path.Combine(directory, TiaInstanceStateStore.FileName);
            try
            {
                Assert.AreEqual(0, TiaInstanceStateStore.Load(path, _ => Started).Count);
                Directory.CreateDirectory(directory);
                File.WriteAllText(path, "{ not json");
                Assert.AreEqual(0, TiaInstanceStateStore.Load(path, _ => Started).Count);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
