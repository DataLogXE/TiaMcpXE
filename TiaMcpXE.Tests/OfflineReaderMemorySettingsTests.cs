// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Memory limit of the offline reader: default from the installed memory, environment variable.</summary>
    [TestClass]
    public sealed class OfflineReaderMemorySettingsTests
    {
        [DataRow(0L, 4096)]
        [DataRow(4L * 1024 * 1024 * 1024, 4096)]
        [DataRow(7999L * 1024 * 1024, 5632)]
        [DataRow(8L * 1024 * 1024 * 1024, 6144)]
        [DataRow(16L * 1024 * 1024 * 1024, 12288)]
        [DataRow(15L * 1024 * 1024 * 1024 + 700L * 1024 * 1024, 11776)]
        [DataRow(32L * 1024 * 1024 * 1024, 16384)]
        [DataRow(128L * 1024 * 1024 * 1024, 16384)]
        [TestMethod]
        public void DefaultIsThreeQuartersOfTheInstalledMemoryWithin4To16Gb(long installedBytes, int expectedMb)
        {
            Assert.AreEqual(expectedMb, OfflineReaderMemorySettings.DefaultFor(installedBytes));
        }

        [TestMethod]
        public void WithoutVariableTheDefaultApplies()
        {
            var limit = OfflineReaderMemorySettings.Resolve(null);
            Assert.AreEqual(OfflineReaderMemoryLimit.SourceDefault, limit.Source);
            Assert.AreEqual(OfflineReaderMemorySettings.DefaultMegabytes, limit.Megabytes);
            Assert.IsNull(limit.Warning);
            Assert.IsTrue(OfflineReaderMemorySettings.InstalledMemoryBytes > 0, "GlobalMemoryStatusEx reports the installed memory.");
        }

        [TestMethod]
        public void VariableSetsTheLimit()
        {
            var limit = OfflineReaderMemorySettings.Resolve(" 12288 ");
            Assert.AreEqual(OfflineReaderMemoryLimit.SourceEnvironment, limit.Source);
            Assert.AreEqual(12288L * 1024 * 1024, limit.Bytes);
            Assert.IsNull(limit.Warning);
        }

        [DataRow("abc")]
        [DataRow("8 GB")]
        [DataRow("512")]
        [DataRow("999999999")]
        [TestMethod]
        public void InvalidVariableFallsBackToTheDefaultWithWarning(string value)
        {
            var limit = OfflineReaderMemorySettings.Resolve(value);
            Assert.AreEqual(OfflineReaderMemoryLimit.SourceDefault, limit.Source);
            Assert.AreEqual(OfflineReaderMemorySettings.DefaultMegabytes, limit.Megabytes);
            StringAssert.Contains(limit.Warning, OfflineReaderMemorySettings.Variable);
        }

        [TestMethod]
        public void ExplicitLimitOfTheClientWins()
        {
            using (var client = new OfflineReaderClient("missing.exe"))
            {
                Assert.AreEqual(OfflineReaderMemorySettings.Resolve().Bytes, client.MemoryLimitBytes);
                client.MemoryLimitBytes = 300L * 1024 * 1024;
                Assert.AreEqual(300L * 1024 * 1024, client.MemoryLimitBytes);
            }
        }

        [TestMethod]
        public void OutOfMemoryFromTheReaderCarriesPeakAndLimit()
        {
            var options = new OfflineReaderRunOptions { MemoryLimitBytes = 4096L * 1024 * 1024, MemoryLimitSource = OfflineReaderMemoryLimit.SourceEnvironment };
            var run = new OfflineReaderRunResult { PeakMemoryBytes = 3900L * 1024 * 1024 };
            using (var document = JsonDocument.Parse("{\"code\":\"OUT_OF_MEMORY\",\"message\":\"Insufficient memory.\",\"exception\":\"OutOfMemoryException\"}"))
            {
                var ex = OfflineReaderClient.ReaderError(document.RootElement, "structure", "60", run, options);
                Assert.AreEqual(McpErrorCodes.OfflineReaderMemoryLimit, ex.Code);
                StringAssert.Contains(ex.Message, "peak 3900 MB");
                StringAssert.Contains(ex.Hint, OfflineReaderMemorySettings.Variable);
                using (var details = JsonDocument.Parse(JsonSerializer.Serialize(ex.Details)))
                {
                    Assert.AreEqual(3900, details.RootElement.GetProperty("peakMemoryMb").GetInt64());
                    Assert.AreEqual(4096, details.RootElement.GetProperty("memoryLimitMb").GetInt64());
                    Assert.AreEqual("environment", details.RootElement.GetProperty("memoryLimitSource").GetString());
                    Assert.AreEqual("OUT_OF_MEMORY", details.RootElement.GetProperty("readerCode").GetString());
                }
            }
        }
    }
}
