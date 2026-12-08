// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// TIA instances of all versions from the process list. The raw entries mirror real installations:
    /// main processes with the version in the file version, background helpers with <c>-Name=</c>.
    /// </summary>
    [TestClass]
    public sealed class TiaProcessDiscoveryTests
    {
        private const string V19Exe = @"C:\Program Files\Siemens\Automation\Portal V19\bin\Siemens.Automation.Portal.exe";
        private const string V21Exe = @"C:\Program Files\Siemens\Automation\Portal V21\bin\Siemens.Automation.Portal.exe";

        [DataTestMethod]
        [DataRow("1900.5.101.1", 19)]
        [DataRow("2000.7.201.2", 20)]
        [DataRow("2100.0.121.1", 21)]
        public void MajorVersionComesFromTheFileVersion(string fileVersion, int major)
        {
            Assert.AreEqual(major, TiaProcessDiscovery.MajorFromFileVersion(fileVersion));
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("21.0.0.0")]
        [DataRow("9900.0.0.0")]
        public void UnknownFileVersionHasNoMajor(string fileVersion)
        {
            Assert.IsNull(TiaProcessDiscovery.MajorFromFileVersion(fileVersion));
        }

        [TestMethod]
        public void BackgroundProcessesAreNotInstances()
        {
            var raw = new List<TiaProcessDiscovery.RawProcess>
            {
                new TiaProcessDiscovery.RawProcess { ProcessId = 10148, ParentProcessId = 3220, CommandLine = "\"" + V21Exe + "\"", ExecutablePath = V21Exe },
                new TiaProcessDiscovery.RawProcess
                {
                    ProcessId = 13724,
                    ParentProcessId = 10148,
                    CommandLine = "\"" + V21Exe + "\" -Name=SearchReplaceBackgroundProcess -processId=10148",
                    ExecutablePath = V21Exe
                },
                new TiaProcessDiscovery.RawProcess { ProcessId = 2092, ParentProcessId = 1908, CommandLine = "\"" + V19Exe + "\"", ExecutablePath = V19Exe },
                new TiaProcessDiscovery.RawProcess
                {
                    ProcessId = 6572,
                    ParentProcessId = 4,
                    CommandLine = "\"" + V19Exe + "\" -Name=SomeService -processId=2092",
                    ExecutablePath = V19Exe
                }
            };

            var instances = TiaProcessDiscovery.Filter(raw, path => path == V19Exe ? 19 : 21);

            CollectionAssert.AreEqual(new[] { 2092, 10148 }, instances.Select(i => i.ProcessId).ToArray());
            Assert.AreEqual("V19", instances[0].VersionLabel);
            Assert.AreEqual("V21", instances[1].VersionLabel);
        }

        [TestMethod]
        public void LiveListReturnsOnlyMainProcessesWithVersion()
        {
            foreach (var instance in TiaProcessDiscovery.List())
            {
                Assert.IsTrue(instance.MajorVersion.HasValue, "Process " + instance.ProcessId + " has a TIA file version.");
            }
        }
    }
}
