// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Which Simulation Runtime API TiaPlcSim loads (S7-PLCSIM V21 or S7-PLCSIM Advanced).</summary>
    [TestClass]
    public sealed class PlcSimProductTests
    {
        private string _root;

        [TestInitialize]
        public void Create()
        {
            _root = Path.Combine(Path.GetTempPath(), "PlcSimProductTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TestCleanup]
        public void Delete()
        {
            Directory.Delete(_root, true);
        }

        private string V21Folder()
        {
            var folder = Path.Combine(_root, "PLCSIM_V21");
            var api = Path.Combine(folder, PlcSimRuntime.ApiRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(api));
            File.WriteAllText(api, string.Empty);
            return folder;
        }

        private PlcSimRuntime.ApiCandidate Advanced(string version)
        {
            var path = Path.Combine(_root, "API", version, PlcSimRuntime.ApiFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, string.Empty);
            return new PlcSimRuntime.ApiCandidate("S7-PLCSIM Advanced V" + version, Version.Parse(version), path);
        }

        [TestMethod]
        public void S7PlcSimV21WinsATie()
        {
            var choice = PlcSimRuntime.SelectApi(V21Folder(), new[] { Advanced("8.0"), Advanced("7.0") });
            Assert.AreEqual("S7-PLCSIM V21", choice.Product);
        }

        [TestMethod]
        public void ThePreferenceVariablePicksTheProduct()
        {
            var v21 = V21Folder();
            Assert.AreEqual("S7-PLCSIM Advanced V7.0", PlcSimRuntime.SelectApi(v21, new[] { Advanced("7.0") }, " Advanced ").Product);
            Assert.AreEqual("S7-PLCSIM V21", PlcSimRuntime.SelectApi(v21, new[] { Advanced("9.0") }, "v21").Product);
            Assert.AreEqual("S7-PLCSIM Advanced V9.0", PlcSimRuntime.SelectApi(null, new[] { Advanced("9.0") }, "v21").Product, "a missing product falls back");
        }

        [TestMethod]
        public void TheHighestApiWins()
        {
            Assert.AreEqual("S7-PLCSIM Advanced V9.0", PlcSimRuntime.SelectApi(V21Folder(), new[] { Advanced("9.0") }).Product);
            Assert.AreEqual(new Version(7, 0), PlcSimRuntime.SelectApi(null, new[] { Advanced("6.0"), Advanced("7.0") }).Version);
        }

        [TestMethod]
        public void AdvancedAloneIsEnoughButNotBeforeV6()
        {
            Assert.AreEqual(new Version(6, 0), PlcSimRuntime.SelectApi(null, new[] { Advanced("6.0"), Advanced("5.0") }).Version);
            var ex = Assert.ThrowsException<TiaMcpException>(() => PlcSimRuntime.SelectApi(null, new[] { Advanced("5.0"), Advanced("4.1") }));
            Assert.AreEqual(McpErrorCodes.OperationNotSupported, ex.Code);
            StringAssert.Contains(ex.Message, "Neither S7-PLCSIM V21 nor S7-PLCSIM Advanced V6.0");
        }

        [TestMethod]
        public void BrokenV21InstallationIsNamedWhenNothingElseIsThere()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(() => PlcSimRuntime.SelectApi(Path.Combine(_root, "Missing"), Array.Empty<PlcSimRuntime.ApiCandidate>()));
            StringAssert.Contains(ex.Message, "API of S7-PLCSIM V21 is missing");
            Assert.AreEqual("S7-PLCSIM V21", PlcSimRuntime.SelectApi(V21Folder(), null).Product);
        }

        private struct SyncResult
        {
            public DayOfWeek ErrorCode;
            public DateTime SystemTime;
            public uint SyncPointCount;
        }

        [TestMethod]
        public void DisplayKeysHaveShortNames()
        {
            Assert.AreEqual("SRFK_OK", PlcSimRuntime.DisplayKeyName(" Enter "));
            Assert.AreEqual("SRFK_LONGESC", PlcSimRuntime.DisplayKeyName("longEsc"));
            Assert.AreEqual("SRFK_UP", PlcSimRuntime.DisplayKeyName("SRFK_UP"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, Assert.ThrowsException<TiaMcpException>(() => PlcSimRuntime.DisplayKeyName("home")).Code);
        }

        [TestMethod]
        public void CycleModesHaveShortNames()
        {
            Assert.AreEqual("Default", PlcSimRuntime.OperatingModeName(" free "));
            Assert.AreEqual("SingleStep_C", PlcSimRuntime.OperatingModeName("singleStep"));
            Assert.AreEqual("TimespanSynchronized_C", PlcSimRuntime.OperatingModeName("TimeSpan"));
            Assert.AreEqual("SingleStep_CPT", PlcSimRuntime.OperatingModeName("SingleStep_CPT"));
        }

        [TestMethod]
        public void SyncPointFieldsBecomeCamelCaseValues()
        {
            var fields = PlcSimRuntime.Fields(new SyncResult { ErrorCode = DayOfWeek.Monday, SystemTime = new DateTime(2026, 12, 24), SyncPointCount = 7 });
            Assert.AreEqual("Monday", fields["errorCode"]);
            Assert.AreEqual(7u, fields["syncPointCount"]);
            StringAssert.StartsWith((string)fields["systemTime"], "12/24/2026");
            Assert.AreEqual(0, PlcSimRuntime.Fields(null).Count);
        }

        [TestMethod]
        public void InstalledAdvancedApisAreFoundOnThisPc()
        {
            if (PlcSimRuntime.AdvancedVersion() == null)
            {
                Assert.Inconclusive("S7-PLCSIM Advanced is not installed.");
            }

            var apis = PlcSimRuntime.FindAdvancedApis();
            Assert.IsTrue(apis.Count > 0);
            StringAssert.StartsWith(apis[0].Product, "S7-PLCSIM Advanced V");
        }
    }
}
