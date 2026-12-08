// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Memory totals per block type, reasons for missing memory lengths, cross-reference partners.</summary>
    [TestClass]
    public sealed class PlcProgramInformationTests
    {
        [TestMethod]
        public void DataBlockVariantsCountAsDb()
        {
            Assert.AreEqual("DB", TiaOpennessPlcSoftwareOperations.BlockTypeCategory("GlobalDB"));
            Assert.AreEqual("DB", TiaOpennessPlcSoftwareOperations.BlockTypeCategory("InstanceDB"));
            Assert.AreEqual("DB", TiaOpennessPlcSoftwareOperations.BlockTypeCategory("ArrayDB"));
            Assert.AreEqual("FB", TiaOpennessPlcSoftwareOperations.BlockTypeCategory("FB"));
            Assert.AreEqual("OB", TiaOpennessPlcSoftwareOperations.BlockTypeCategory("OB"));
        }

        [TestMethod]
        public void MissingMemoryLengthNamesTheReason()
        {
            Assert.AreEqual(
                McpErrorCodes.KnowHowProtected,
                TiaOpennessPlcSoftwareOperations.MemoryUnavailableReason(new FakeBlock { IsKnowHowProtected = true, IsConsistent = false }));
            Assert.AreEqual(
                McpErrorCodes.NotConsistent,
                TiaOpennessPlcSoftwareOperations.MemoryUnavailableReason(new FakeBlock { IsKnowHowProtected = false, IsConsistent = false }));
            Assert.AreEqual(
                "NOT_AVAILABLE",
                TiaOpennessPlcSoftwareOperations.MemoryUnavailableReason(new FakeBlock { IsKnowHowProtected = false, IsConsistent = true }));
        }

        [TestMethod]
        public void PartnersAreGroupedByReferenceType()
        {
            var source = new Dictionary<string, object>
            {
                ["name"] = "FB_Pump",
                ["references"] = new List<object>
                {
                    Reference("Main", "UsedBy", "UsedBy"),
                    Reference("FC_Scale", "Uses"),
                    Reference("PumpDb", "UsedBy", "TypeInstance"),
                    Reference(null, "UsedBy")
                }
            };
            var usedBy = new SortedSet<string>();
            var uses = new SortedSet<string>();

            TiaOpennessPlcSoftwareOperations.CollectPartnerNames(source, usedBy, uses);

            CollectionAssert.AreEqual(new[] { "Main", "PumpDb" }, new List<string>(usedBy));
            CollectionAssert.AreEqual(new[] { "FC_Scale" }, new List<string>(uses));
        }

        private static Dictionary<string, object> Reference(string name, params string[] referenceTypes)
        {
            var locations = new List<object>();
            foreach (var type in referenceTypes)
            {
                locations.Add(new Dictionary<string, object> { ["referenceType"] = type });
            }

            return new Dictionary<string, object> { ["name"] = name, ["locations"] = locations };
        }

        public sealed class FakeBlock
        {
            public bool IsKnowHowProtected { get; set; }

            public bool IsConsistent { get; set; }
        }
    }
}
