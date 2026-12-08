// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// WinCC Unified download: target address guard, download options, the automatic answers to download
    /// configurations, the delegate bridge, and the registry contract of TiaHmiUnified(download, software).
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedDownloadTests
    {
        public delegate void StubConfigurationDelegate(StubConfigurationBase configuration);

        [Flags]
        public enum StubOptions
        {
            None = 0,
            Hardware = 1,
            Software = 2,
            SoftwareOnlyChanges = 4
        }

        public enum StubStopSelections
        {
            NoAction,
            StopAll
        }

        public enum StubStartSelections
        {
            NoAction,
            StartModule
        }

        public enum StubOddSelections
        {
            Alpha,
            Beta
        }

        public class StubConfigurationBase
        {
            public string Message { get; set; } = "message";
        }

        public sealed class StubCheck : StubConfigurationBase
        {
            public bool Checked { get; set; }
        }

        public sealed class StubStop : StubConfigurationBase
        {
            public StubStopSelections CurrentSelection { get; set; }
        }

        public sealed class StubStart : StubConfigurationBase
        {
            public StubStartSelections CurrentSelection { get; set; }
        }

        public sealed class StubOdd : StubConfigurationBase
        {
            public StubOddSelections CurrentSelection { get; set; } = StubOddSelections.Beta;
        }

        public sealed class StubPassword : StubConfigurationBase
        {
            public void SetPassword(System.Security.SecureString password)
            {
            }
        }

        [TestMethod]
        public void OnlyLoopbackTargetsCountAsLocalSimulation()
        {
            Assert.IsTrue(TiaOpennessDownloadSupport.IsLoopbackTarget("127.0.0.1"));
            Assert.IsTrue(TiaOpennessDownloadSupport.IsLoopbackTarget(" 127.10.0.5 "));
            Assert.IsTrue(TiaOpennessDownloadSupport.IsLoopbackTarget("localhost"));
            Assert.IsTrue(TiaOpennessDownloadSupport.IsLoopbackTarget("::1"));
            Assert.IsFalse(TiaOpennessDownloadSupport.IsLoopbackTarget("192.0.2.2"));
            Assert.IsFalse(TiaOpennessDownloadSupport.IsLoopbackTarget(""));
            Assert.IsFalse(TiaOpennessDownloadSupport.IsLoopbackTarget("hmi-panel"));
        }

        [TestMethod]
        public void DownloadOptionsParseFlagNames()
        {
            Assert.AreEqual(StubOptions.Software, TiaOpennessDownloadSupport.ParseDownloadOptions(typeof(StubOptions), null));
            Assert.AreEqual(StubOptions.Hardware | StubOptions.Software, TiaOpennessDownloadSupport.ParseDownloadOptions(typeof(StubOptions), "hardware, Software"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessDownloadSupport.ParseDownloadOptions(typeof(StubOptions), "Firmware"));
        }

        [TestMethod]
        public void ConfigurationsAreAnsweredByPhasePolicy()
        {
            var check = new StubCheck();
            var entry = TiaOpennessDownloadSupport.Handle(check, false);
            Assert.IsTrue(check.Checked);
            Assert.AreEqual("checked", entry.Action);

            var stop = new StubStop();
            Assert.AreEqual("StopAll", TiaOpennessDownloadSupport.Handle(stop, false).Value);
            Assert.AreEqual(StubStopSelections.StopAll, stop.CurrentSelection);

            var start = new StubStart();
            Assert.AreEqual("StartModule", TiaOpennessDownloadSupport.Handle(start, true).Value);
            Assert.AreEqual(StubStartSelections.StartModule, start.CurrentSelection);

            var odd = new StubOdd();
            var kept = TiaOpennessDownloadSupport.Handle(odd, false);
            Assert.AreEqual("kept", kept.Action);
            Assert.AreEqual(StubOddSelections.Beta, odd.CurrentSelection);
            CollectionAssert.AreEqual(new[] { "Alpha", "Beta" }, kept.Options);

            Assert.AreEqual("passwordRequired", TiaOpennessDownloadSupport.Handle(new StubPassword(), false).Action);
            Assert.AreEqual("info", TiaOpennessDownloadSupport.Handle(new StubConfigurationBase(), true).Action);
        }

        [TestMethod]
        public void DelegateBridgeForwardsAndLogs()
        {
            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>();
            var callback = (StubConfigurationDelegate)TiaOpennessDownloadSupport.CreateDelegate(typeof(StubConfigurationDelegate), true, log);
            var start = new StubStart();
            callback(start);

            Assert.AreEqual(StubStartSelections.StartModule, start.CurrentSelection);
            Assert.AreEqual(1, log.Count);
            Assert.AreEqual("post", log[0].Phase);
            Assert.AreEqual("StubStart", log[0].Type);
        }

        [TestMethod]
        public void PcInterfaceDefaultsOnlyToALoopbackAdapter()
        {
            var interfaces = new List<object>
            {
                new NamedStub("PCIe 2.5GbE Ethernet Controller"),
                new NamedStub("Siemens PLCSIM Virtual Ethernet Adapter")
            };

            Assert.IsNull(TiaOpennessHmiUnifiedOperations.SelectPcInterface(interfaces, null), "No adapter may be picked by default.");
            interfaces.Add(new NamedStub("Microsoft KM-TEST Loopback Adapter"));
            Assert.AreSame(interfaces[2], TiaOpennessHmiUnifiedOperations.SelectPcInterface(interfaces, null));
            Assert.AreSame(interfaces[0], TiaOpennessHmiUnifiedOperations.SelectPcInterface(interfaces, "pcie 2.5gbe ethernet controller"));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.SelectPcInterface(interfaces, "Missing"));
        }

        [TestMethod]
        public void DownloadIsRegisteredAsDestructiveWithTargetAddress()
        {
            var download = McpToolRegistry.Tools.Single(t => t.Name == "TiaHmiUnified").Operations
                .Single(o => o.ObjectKind == "software" && o.Operation == "download");
            Assert.IsTrue(download.Destructive);
            CollectionAssert.Contains(download.Required.ToList(), "targetAddress");
            StringAssert.Contains(download.Description, "127.0.0.1");
            Assert.IsFalse(
                download.Parameters.Any(p => p.Name.IndexOf("network", StringComparison.OrdinalIgnoreCase) >= 0),
                "There must be no opt-in for network download targets.");
        }

        [TestMethod]
        public void NetworkTargetsAreRefusedBeforeAnyTiaAccess()
        {
            foreach (var address in new[] { "198.51.100.240", "198.51.100.241", "203.0.113.1", "plc.local" })
            {
                var ex = Assert.ThrowsException<ArgumentException>(() => TiaOpennessHmiUnifiedOperations.DownloadSoftware(
                    null, null, null, "MCP_Test_HMI", null, null, null, address, null, "false"));
                StringAssert.Contains(ex.Message, "always refused");
            }
        }

        public sealed class NamedStub
        {
            public NamedStub(string name)
            {
                Name = name;
            }

            public string Name { get; }
        }
    }
}
