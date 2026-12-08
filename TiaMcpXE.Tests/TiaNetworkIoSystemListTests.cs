// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaNetworkIoSystemListTests
    {
        [TestMethod]
        public void IoSystemListItem_HasNoOpennessReferenceProperty()
        {
            Assert.IsNull(typeof(TiaOpennessNetworkOperations.IoSystemListItem).GetProperty("io"));
        }

        [TestMethod]
        public void DefaultIoSystemName_FollowsInterfaceType()
        {
            // An IO system created on a PROFIBUS interface was named PROFINET IO-System.
            Assert.AreEqual("DP master system", TiaOpennessNetworkOperations.DefaultIoSystemNameFor("Profibus"));
            Assert.AreEqual("PROFINET IO-System", TiaOpennessNetworkOperations.DefaultIoSystemNameFor("Ethernet"));
            Assert.AreEqual("PROFINET IO-System", TiaOpennessNetworkOperations.DefaultIoSystemNameFor(null));
        }

        [TestMethod]
        public void ToListItem_ProjectsExpectedFields()
        {
            var row = CreateIoSystemRow(
                index: 1,
                name: "PROFINET IO-System",
                type: "Siemens.Engineering.HW.IoSystem",
                source: "IoController.IoSystem",
                io: new object());

            var toListItem = typeof(TiaOpennessNetworkOperations).GetMethod(
                "ToListItem",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(toListItem);
            var item = (TiaOpennessNetworkOperations.IoSystemListItem)toListItem.Invoke(null, new[] { row });

            Assert.AreEqual(1, item.index);
            Assert.AreEqual("PROFINET IO-System", item.name);
            Assert.AreEqual("Siemens.Engineering.HW.IoSystem", item.type);
            Assert.AreEqual("IoController.IoSystem", item.source);
        }

        [TestMethod]
        public void IoSystemListResponse_MaterializedOffThreadSerializationSucceeds()
        {
            using (var sta = new TiaOpennessStaThread())
            {
                var materialized = sta.RunAsync(
                    () =>
                    {
                        var row = CreateIoSystemRow(
                            index: 0,
                            name: "PROFINET IO-System",
                            type: "Siemens.Engineering.HW.IoSystem",
                            source: "IoController.IoSystem",
                            io: new ThreadAffinedOpennessStub());

                        var toListItem = typeof(TiaOpennessNetworkOperations).GetMethod(
                            "ToListItem",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        var item = toListItem.Invoke(null, new[] { row });

                        return TiaBridgeResultMaterializer.Materialize(
                            new
                            {
                                deviceKey = "MXXXYYY-XPL-PLC",
                                deviceItemPath = "MXXXYYY-XPL-PLC/PN-X1",
                                nodeIndex = 0,
                                count = 1,
                                items = new[] { item },
                                summary = "IO systems: 1"
                            });
                    }).GetAwaiter().GetResult();

                var json = Task.Run(() => JsonSerializer.Serialize(materialized)).GetAwaiter().GetResult();
                StringAssert.Contains(json, "PROFINET IO-System");
                StringAssert.DoesNotMatch(json, new System.Text.RegularExpressions.Regex("\"io\""));
            }
        }

        private sealed class ThreadAffinedOpennessStub
        {
            private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;

            public string Name =>
                _threadId == Thread.CurrentThread.ManagedThreadId
                    ? "PROFINET IO-System"
                    : throw new InvalidOperationException("Cross-thread operation is not valid in Openness within STA.");
        }

        private static object CreateIoSystemRow(int index, string name, string type, string source, object io)
        {
            var rowType = typeof(TiaOpennessNetworkOperations).GetNestedType(
                "IoSystemRow",
                BindingFlags.NonPublic);
            Assert.IsNotNull(rowType);

            var row = Activator.CreateInstance(rowType);
            rowType.GetProperty("index").SetValue(row, index);
            rowType.GetProperty("name").SetValue(row, name);
            rowType.GetProperty("type").SetValue(row, type);
            rowType.GetProperty("source").SetValue(row, source);
            rowType.GetProperty("io").SetValue(row, io);
            return row;
        }
    }
}
