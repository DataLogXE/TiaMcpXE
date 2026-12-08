// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TargetForSoftwareTests
    {
        public enum TargetForSoftwareSelections
        {
            CPU,
            PlcSimulationAdvanced
        }

        public sealed class TargetForSoftware
        {
            public TargetForSoftwareSelections CurrentSelection { get; set; }
        }

        [TestMethod]
        public void PlcSimInterfaceSelectsPlcSimulationAdvanced()
        {
            var configuration = new TargetForSoftware();
            var entry = TiaOpennessDownloadSupport.Handle(configuration, false, null, TiaOpennessPlcSoftwareOperations.IsPlcSimInterface("PLCSIM"));
            Assert.AreEqual(TargetForSoftwareSelections.PlcSimulationAdvanced, configuration.CurrentSelection);
            Assert.AreEqual("PlcSimulationAdvanced", entry.Value);

            configuration.CurrentSelection = TargetForSoftwareSelections.PlcSimulationAdvanced;
            TiaOpennessDownloadSupport.Handle(configuration, false, null, TiaOpennessPlcSoftwareOperations.IsPlcSimInterface("PCIe Ethernet Controller"));
            Assert.AreEqual(TargetForSoftwareSelections.CPU, configuration.CurrentSelection);
        }
    }
}
