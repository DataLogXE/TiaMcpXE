// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Argument <c>unit</c>: block, type and tag table operations on the content of a software unit.</summary>
    [TestClass]
    public sealed class SoftwareUnitScopeTests
    {
        [TestMethod]
        public void UnitScope_CoversObjectOperationsButNotTheWholePlc()
        {
            foreach (var method in new[] { "tia.project.plc.block.list", "tia.project.plc.type.import", "tia.project.plc.tag_table.tag.create", "tia.project.plc.feature.supervision.export" })
            {
                Assert.IsTrue(TiaOpennessPlcSoftwareOperations.SupportsUnitScope(method), method);
            }

            foreach (var method in new[] { "tia.project.plc.block.unit.delete", "tia.project.plc.block.compare", "tia.project.plc.watch_table.list", "tia.project.plc.feature.alarm_text.export", "tia.project.save", null })
            {
                Assert.IsFalse(TiaOpennessPlcSoftwareOperations.SupportsUnitScope(method), method ?? "null");
            }
        }

        [TestMethod]
        public void Registry_OffersUnitOncePerOperation()
        {
            var tool = McpToolRegistry.Tools.Single(t => t.Name == "TiaPlcSoftware");
            foreach (var op in tool.Operations)
            {
                var count = op.Parameters.Count(p => p.Name == "unit");
                Assert.IsTrue(count <= 1, op.Operation + "/" + op.ObjectKind + " declares unit " + count + " times");
                if (TiaOpennessPlcSoftwareOperations.SupportsUnitScope(op.BridgeMethod))
                {
                    Assert.AreEqual(1, count, op.Operation + "/" + op.ObjectKind);
                }
            }
        }
    }
}
