// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class ProjectAndDeviceDefaultTests
    {
        [TestMethod]
        public void EmptyProjectKeyUsesTheOnlyOpenProjectAndRecordsDefault()
        {
            var portal = new FakePortal(new FakeProject("SampleProject", @"C:\p\SampleProject.ap21"));
            var call = new McpBridgeCall("TiaDevice", "list", null, "tia.project.device.list", null);
            using (TiaMcpCallContext.Enter(call, CancellationToken.None))
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, typeof(FakePortal), null, out var index);
                Assert.AreEqual("SampleProject", ((FakeProject)project).Name);
                Assert.AreEqual(0, index);
            }

            Assert.AreEqual("SampleProject", call.Defaults["path"]);
        }

        [TestMethod]
        public void EmptyProjectKeyWithoutOrWithSeveralProjectsFails()
        {
            var none = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectOperations.ResolveOpenProject(new FakePortal(), typeof(FakePortal), "", out _));
            Assert.AreEqual(McpErrorCodes.NoOpenProject, none.Code);

            var two = new FakePortal(new FakeProject("A", @"C:\a\A.ap21"), new FakeProject("B", @"C:\b\B.ap21"));
            var ambiguous = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectOperations.ResolveOpenProject(two, typeof(FakePortal), null, out _));
            Assert.AreEqual(McpErrorCodes.AmbiguousProject, ambiguous.Code);
            StringAssert.Contains(ambiguous.Message, "0: A");
        }

        [TestMethod]
        public void UnknownKeyWithSeveralProjectsIsNotFound()
        {
            var two = new FakePortal(new FakeProject("A", @"C:\a\A.ap21"), new FakeProject("B", @"C:\b\B.ap21"));
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectOperations.ResolveOpenProject(two, typeof(FakePortal), "C", out _));
            Assert.AreEqual(McpErrorCodes.NotFound, ex.Code);
            Assert.AreEqual("B", ((FakeProject)TiaOpennessProjectOperations.ResolveOpenProject(two, typeof(FakePortal), "1", out _)).Name);

            var one = new FakePortal(new FakeProject("A", @"C:\a\A.ap21"));
            var strict = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectOperations.ResolveOpenProject(one, typeof(FakePortal), "Other", out _));
            Assert.AreEqual(McpErrorCodes.NotFound, strict.Code, "A non-matching key must not fall back to the only open project.");
        }

        [TestMethod]
        public void CloseNeverDefaultsTheProject()
        {
            var portal = new FakePortal(new FakeProject("A", @"C:\a\A.ap21"));
            Assert.ThrowsException<System.ArgumentException>(
                () => TiaOpennessProjectOperations.CloseProject(portal, typeof(FakePortal), null));
        }

        [TestMethod]
        public void CloseRefusesUnsavedChangesUntilSaveOrDiscardIsChosen()
        {
            var project = new FakeProject("A", @"C:\a\A.ap21") { IsModified = true };
            var portal = new FakePortal(project);
            var refused = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectOperations.CloseProject(portal, typeof(FakePortal), "A"));
            Assert.AreEqual(McpErrorCodes.ProjectUnsaved, refused.Code);
            Assert.IsFalse(project.Closed);

            TiaOpennessProjectOperations.CloseProject(portal, typeof(FakePortal), "A", save: true);
            Assert.IsTrue(project.Closed);
            Assert.IsFalse(project.IsModified, "save true saves before closing");

            var other = new FakeProject("B", @"C:\b\B.ap21") { IsModified = true };
            TiaOpennessProjectOperations.CloseProject(new FakePortal(other), typeof(FakePortal), "B", discardChanges: true);
            Assert.IsTrue(other.Closed);
            Assert.IsTrue(other.IsModified, "discardChanges closes without saving");
        }

        [TestMethod]
        public void PlcSelectorDefaultsToTheOnlyPlc()
        {
            var one = new[] { Plc("ET 200SP-Station_1", "PLC_1", "PLC_1") };
            Assert.AreEqual(0, PlcSoftwareCandidateSelector.Select(one, null, out var matchedBy));
            Assert.AreEqual("default", matchedBy);

            var none = Assert.ThrowsException<TiaMcpException>(() => PlcSoftwareCandidateSelector.Select(new PlcSoftwareCandidateInfo[0], null, out _));
            Assert.AreEqual(McpErrorCodes.NoPlcSoftware, none.Code);
        }

        [TestMethod]
        public void PlcSelectorMatchesStationPlcAndCpuNames()
        {
            var list = new[]
            {
                Plc("S1", "PLC_1", "CPU_A", "Line1/S1"),
                Plc("S2", "PLC_2", "CPU_B")
            };
            Assert.AreEqual(0, PlcSoftwareCandidateSelector.Select(list, "line1/s1", out var by1));
            Assert.AreEqual("device", by1);
            Assert.AreEqual(1, PlcSoftwareCandidateSelector.Select(list, "PLC_2", out var by2));
            Assert.AreEqual("plc", by2);
            Assert.AreEqual(0, PlcSoftwareCandidateSelector.Select(list, "cpu_a", out var by3));
            Assert.AreEqual("cpu", by3);

            var ambiguous = Assert.ThrowsException<TiaMcpException>(() => PlcSoftwareCandidateSelector.Select(list, null, out _));
            Assert.AreEqual(McpErrorCodes.AmbiguousDevice, ambiguous.Code);
            StringAssert.Contains(ambiguous.Message, "station Line1/S1 (PLC software PLC_1, CPU CPU_A)");

            var missing = Assert.ThrowsException<TiaMcpException>(() => PlcSoftwareCandidateSelector.Select(list, "X", out _));
            Assert.AreEqual(McpErrorCodes.NotFound, missing.Code);
        }

        [TestMethod]
        public void PlcSelectorRejectsKeyNamingStationOfOnePlcAndPlcOfAnother()
        {
            // Station S2's CPU (and so its PLC software) was renamed to "S1", the station name of the other PLC.
            var list = new[] { Plc("S1", "PLC_1", "PLC_1"), Plc("S2", "S1", "S1") };
            var ex = Assert.ThrowsException<TiaMcpException>(() => PlcSoftwareCandidateSelector.Select(list, "S1", out _));
            Assert.AreEqual(McpErrorCodes.AmbiguousDevice, ex.Code);

            var fast = Assert.ThrowsException<TiaMcpException>(
                () => PlcSoftwareCandidateSelector.EnsureStationKeyUnambiguous(list, "S1", "S1"));
            Assert.AreEqual(McpErrorCodes.AmbiguousDevice, fast.Code);
            StringAssert.Contains(fast.Message, "station 'S2'");

            Assert.AreEqual(1, PlcSoftwareCandidateSelector.Select(list, "S1", out var byPlc, plcNamesOnly: true));
            Assert.AreEqual("plc", byPlc);

            Assert.AreEqual(PlcSoftwareCandidateSelector.ScopeStation, PlcSoftwareCandidateSelector.SplitScope(" Station: S1 ", out var stationKey));
            Assert.AreEqual("S1", stationKey);
            Assert.AreEqual(PlcSoftwareCandidateSelector.ScopePlc, PlcSoftwareCandidateSelector.SplitScope("plc:S1", out var plcKey));
            Assert.AreEqual("S1", plcKey);
            Assert.IsNull(PlcSoftwareCandidateSelector.SplitScope("S7-1500/ET200MP station_1", out var plainKey));
            Assert.AreEqual("S7-1500/ET200MP station_1", plainKey);

            PlcSoftwareCandidateSelector.EnsureStationKeyUnambiguous(list, "S2", "S2");
            PlcSoftwareCandidateSelector.EnsureStationKeyUnambiguous(new[] { Plc("PLC_Pump", "PLC_Pump", "PLC_Pump") }, "PLC_Pump", "PLC_Pump");
        }

        [TestMethod]
        public void PlcSelectorDescribesNonStationMatches()
        {
            var plc = Plc("PLC_Pump", "XXX", "XXX");
            StringAssert.Contains(PlcSoftwareCandidateSelector.DescribeMatch(plc, "XXX", "plc"), "station 'PLC_Pump'");
            Assert.IsNull(PlcSoftwareCandidateSelector.DescribeMatch(plc, "PLC_Pump", "device"));
            Assert.IsNull(PlcSoftwareCandidateSelector.DescribeMatch(plc, null, "default"));
        }

        private static PlcSoftwareCandidateInfo Plc(string device, string plc, string cpu, string path = null)
        {
            return new PlcSoftwareCandidateInfo { DeviceName = device, DevicePath = path ?? device, PlcName = plc, CpuName = cpu };
        }

        public sealed class FakePortal
        {
            public FakePortal(params FakeProject[] projects)
            {
                Projects = projects.ToList();
            }

            public List<FakeProject> Projects { get; }
        }

        public sealed class FakeProject
        {
            public FakeProject(string name, string path)
            {
                Name = name;
                Path = new FileInfo(path);
            }

            public string Name { get; }

            public FileInfo Path { get; }

            public bool IsModified { get; set; }

            public bool Closed { get; private set; }

            public void Save()
            {
                IsModified = false;
            }

            public void Close()
            {
                Closed = true;
            }
        }
    }
}
