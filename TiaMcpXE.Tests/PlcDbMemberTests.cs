// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Member paths and memberSet values of TiaPlcSoftware(memberGet/memberSet) without TIA Portal.</summary>
    [TestClass]
    public sealed class PlcDbMemberTests
    {
        [TestMethod]
        public void MemberPathsSplitOnDotsOutsideBracketsAndQuotes()
        {
            CollectionAssert.AreEqual(
                new[] { "Recipe", "data[0]", "speed" },
                TiaOpennessPlcSoftwareOperations.SplitMemberPath("Recipe.data[0].speed"));
            CollectionAssert.AreEqual(
                new[] { "Matrix[1,2]", "x" },
                TiaOpennessPlcSoftwareOperations.SplitMemberPath("Matrix[1,2].x"));
            CollectionAssert.AreEqual(
                new[] { "a.b", "c" },
                TiaOpennessPlcSoftwareOperations.SplitMemberPath("\"a.b\".c"));
        }

        [TestMethod]
        public void CanonicalPathsFoldTiaArrayElementNamesAndQuotes()
        {
            // TIA V21 names array elements of recipe.data as recipe.data.data[0] in the flat member list.
            Assert.AreEqual("recipe.data[0].temp", TiaOpennessPlcSoftwareOperations.CanonicalMemberPath("recipe.data.data[0].temp"));
            Assert.AreEqual("recipe.data[0].temp", TiaOpennessPlcSoftwareOperations.CanonicalMemberPath("recipe.data[0].temp"));
            Assert.AreEqual("name", TiaOpennessPlcSoftwareOperations.CanonicalMemberPath("\"name\""));
            Assert.AreEqual("speed", TiaOpennessPlcSoftwareOperations.CanonicalMemberPath("speed"));
        }

        [TestMethod]
        public void CrossReferenceLocationsAreCountedByReferenceType()
        {
            var source = new System.Collections.Generic.Dictionary<string, object>
            {
                ["references"] = new System.Collections.Generic.List<object>
                {
                    new System.Collections.Generic.Dictionary<string, object>
                    {
                        ["locations"] = new System.Collections.Generic.List<object>
                        {
                            new System.Collections.Generic.Dictionary<string, object> { ["referenceType"] = "UsedBy" },
                            new System.Collections.Generic.Dictionary<string, object> { ["referenceType"] = "Uses" },
                            new System.Collections.Generic.Dictionary<string, object> { ["referenceType"] = "UsedBy" }
                        }
                    }
                }
            };

            var usedBy = 0;
            var uses = 0;
            TiaOpennessPlcSoftwareOperations.CountLocations(source, ref usedBy, ref uses);
            Assert.AreEqual(2, usedBy);
            Assert.AreEqual(1, uses);
        }

        [TestMethod]
        public void BareValueWritesStartValueAndObjectListsAttributes()
        {
            var bare = TiaOpennessPlcSoftwareOperations.MemberAttributeValues(JsonNode.Parse("12.5"));
            Assert.AreEqual("StartValue", bare.Single().Key);
            Assert.AreEqual("12.5", bare.Single().Value);

            var quoted = TiaOpennessPlcSoftwareOperations.MemberAttributeValues(JsonNode.Parse("\"'Water'\""));
            Assert.AreEqual("'Water'", quoted.Single().Value);

            var attributes = TiaOpennessPlcSoftwareOperations.MemberAttributeValues(JsonNode.Parse("{\"StartValue\":\"2\",\"Retain\":true}"));
            Assert.AreEqual(2, attributes.Count);
            Assert.AreEqual("Retain", attributes[1].Key);
            Assert.AreEqual("true", attributes[1].Value);
        }
    }
}
