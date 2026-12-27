// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;
using StationPart = TiaMcpXE.Bridge.TiaOpennessPlcSoftwareOperations.StationPart;

namespace TiaMcpXE.Tests
{
    /// <summary>Download answers for R/H systems, PC stations and web applications, and the certificate service arguments.</summary>
    [TestClass]
    public sealed class StationPartTests
    {
        private enum StopHSystemSelections
        {
            NoAction,
            StopHSystem
        }

        private enum StopHSystemOrModuleSelections
        {
            NoAction,
            StopHSystem,
            StopModule
        }

        private enum SwitchToPrimarySelections
        {
            NoAction,
            SwitchToPrimaryCpu,
            StartModule
        }

        private enum SwapSelections
        {
            NoAction,
            SwitchToPrimaryCpu
        }

        private enum WaitSelections
        {
            NoAction,
            Wait
        }

        private sealed class StopHSystem
        {
            public StopHSystemSelections CurrentSelection { get; set; }
        }

        private sealed class StopHSystemOrModule
        {
            public StopHSystemOrModuleSelections CurrentSelection { get; set; }
        }

        private sealed class StartBackupModules
        {
            public SwitchToPrimarySelections CurrentSelection { get; set; }
        }

        private sealed class SwitchBackupToPrimary
        {
            public SwapSelections CurrentSelection { get; set; }
        }

        private sealed class WaitOnReboot
        {
            public WaitSelections CurrentSelection { get; set; }
        }

        private sealed class DownloadWebApplication
        {
            public string Name { get; set; }

            public bool Checked { get; set; }
        }

        [TestMethod]
        public void StationPartIsParsedWithoutCase()
        {
            Assert.AreEqual(StationPart.Primary, TiaOpennessPlcSoftwareOperations.ParseStationPart(null));
            Assert.AreEqual(StationPart.Primary, TiaOpennessPlcSoftwareOperations.ParseStationPart(" Primary "));
            Assert.AreEqual(StationPart.Backup, TiaOpennessPlcSoftwareOperations.ParseStationPart("BACKUP"));
            Assert.AreEqual(StationPart.PcStation, TiaOpennessPlcSoftwareOperations.ParseStationPart("pcStation"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.ParseStationPart("both"));
        }

        [TestMethod]
        public void RedundantSystemIsStoppedAndStartedButItsRolesStay()
        {
            Assert.AreEqual("StopHSystem", TiaOpennessDownloadSupport.Handle(new StopHSystem(), false).Value);
            Assert.AreEqual("StopModule", TiaOpennessDownloadSupport.Handle(new StopHSystemOrModule(), false).Value);
            Assert.AreEqual("StartModule", TiaOpennessDownloadSupport.Handle(new StartBackupModules(), true).Value);
            Assert.AreEqual("NoAction", TiaOpennessDownloadSupport.Handle(new SwitchBackupToPrimary(), true).Value);

            var noStart = TiaOpennessDownloadSupport.PlcDownloadSelections(false, null);
            Assert.AreEqual("NoAction", TiaOpennessDownloadSupport.Handle(new StartBackupModules(), true, selections: noStart).Value);
        }

        [TestMethod]
        public void RebootOfAPcStationIsAwaitedUnlessSwitchedOff()
        {
            Assert.AreEqual("Wait", TiaOpennessDownloadSupport.Handle(new WaitOnReboot(), true).Value);
            var noWait = TiaOpennessDownloadSupport.PlcDownloadSelections(null, null, false);
            Assert.AreEqual("NoAction", TiaOpennessDownloadSupport.Handle(new WaitOnReboot(), true, selections: noWait).Value);
            Assert.IsNull(TiaOpennessDownloadSupport.PlcDownloadSelections(null, null));
        }

        [TestMethod]
        public void SkippedWebApplicationsAreNotDownloaded()
        {
            var skipped = new DownloadWebApplication { Name = "Line1", Checked = true };
            var entry = TiaOpennessDownloadSupport.Handle(skipped, false, skippedWebApplications: new[] { "line1" });
            Assert.IsFalse(skipped.Checked);
            Assert.AreEqual(TiaOpennessDownloadSupport.SkippedWebApplication, entry.Action);
            Assert.AreEqual("Line1", entry.Name);

            var other = new DownloadWebApplication { Name = "Line2" };
            Assert.AreEqual("checked", TiaOpennessDownloadSupport.Handle(other, false, skippedWebApplications: new[] { "line1" }).Action);
            Assert.IsTrue(other.Checked);
        }

        [TestMethod]
        public void CertificateServiceArgumentsAreChecked()
        {
            TiaOpennessDeviceOperations.CheckCertificateServiceArguments(0, new string('x', 64));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessDeviceOperations.CheckCertificateServiceArguments(-1, "a"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessDeviceOperations.CheckCertificateServiceArguments(1, new string('x', 65)));
        }
    }
}
