// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>The version capability table: consistent with the registry and with what it reports.</summary>
    [TestClass]
    public sealed class TiaVersionCapabilitiesTests
    {
        [TestMethod]
        public void EveryFeatureNamesExistingOperationsAndAMeasuredVersion()
        {
            var methods = new HashSet<string>(McpToolRegistry.Tools.SelectMany(t => t.Operations).Select(o => o.BridgeMethod), StringComparer.Ordinal);
            Assert.AreEqual(TiaVersionCapabilities.Features.Count, TiaVersionCapabilities.Features.Select(f => f.Id).Distinct().Count(), "Feature ids are unique.");
            foreach (var feature in TiaVersionCapabilities.Features)
            {
                Assert.IsTrue(feature.Methods.Count > 0, feature.Id);
                foreach (var method in feature.Methods)
                {
                    Assert.IsTrue(methods.Contains(method), feature.Id + " names " + method + ", which no operation uses.");
                }

                Assert.IsTrue(feature.Since >= 20 && feature.Since <= 21, feature.Id + ": every supported version from V19 on was measured.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(feature.Description), feature.Id);
                Assert.IsTrue(feature.TypeName != null || feature.MemberName == null, feature.Id + ": a member needs its type.");
            }
        }

        [TestMethod]
        public void ProbesFollowTypesMembersAndVersionRules()
        {
            var block = TiaVersionCapabilities.Features.Single(f => f.Id == "blockTitleComment");
            var fields = TiaVersionCapabilities.Features.Single(f => f.Id == "alarmTextParameterFields");
            var snapshots = TiaVersionCapabilities.Features.Single(f => f.Id == "dataBlockSnapshots");

            Assert.IsFalse(TiaVersionCapabilities.IsAvailable(snapshots, _ => null, 21), "A missing type makes the feature unavailable.");
            Assert.IsTrue(TiaVersionCapabilities.IsAvailable(snapshots, _ => typeof(object), 19), "A present type is enough without a member.");
            Assert.IsFalse(TiaVersionCapabilities.IsAvailable(block, _ => typeof(object), 21), "The type alone is not enough when a member is needed.");
            Assert.IsTrue(TiaVersionCapabilities.IsAvailable(block, _ => typeof(TypeWithTitle), 19));
            Assert.IsFalse(TiaVersionCapabilities.IsAvailable(fields, _ => typeof(object), 19), "A version rule depends on the version only.");
            Assert.IsTrue(TiaVersionCapabilities.IsAvailable(fields, _ => null, 20));
        }

        [TestMethod]
        public void ReportListsEveryToolAndOnlyTheMissingPartsAsUnavailable()
        {
            var report = JsonSerializer.SerializeToElement(TiaVersionCapabilities.Describe("V19", new[] { "simaticSdDocuments", "blockTitleComment" }));

            Assert.AreEqual("V19", report.GetProperty("version").GetString());
            var tools = report.GetProperty("tools").EnumerateArray().ToList();
            Assert.AreEqual(McpToolRegistry.Tools.Count, tools.Count, "Every tool is listed.");
            var plc = tools.Single(t => t.GetProperty("tool").GetString() == "TiaPlcSoftware");
            Assert.AreEqual("partial", plc.GetProperty("level").GetString());
            var unavailable = plc.GetProperty("unavailable").EnumerateArray().ToList();
            Assert.IsTrue(unavailable.Any(u => u.GetProperty("operation").GetString() == "documentWrite" && u.GetProperty("needs").GetString() == "V20 or newer"));
            Assert.IsTrue(unavailable.Any(u => u.GetProperty("operation").GetString() == "setText"
                                               && u.GetProperty("objectKind").GetString() == "block"
                                               && u.GetProperty("scope").GetString().Contains("tag comments work")));
            Assert.IsFalse(unavailable.Any(u => u.GetProperty("operation").GetString() == "setText" && u.GetProperty("objectKind").GetString() == "tagTable"),
                "Only the block variant of setText needs V21.");
            Assert.AreEqual("full", tools.Single(t => t.GetProperty("tool").GetString() == "TiaProject").GetProperty("level").GetString());
            Assert.AreEqual(JsonValueKind.Null, tools.Single(t => t.GetProperty("tool").GetString() == "TiaProject").GetProperty("unavailable").ValueKind);
            var features = report.GetProperty("features").EnumerateArray().ToList();
            Assert.AreEqual(TiaVersionCapabilities.Features.Count, features.Count);
            Assert.IsFalse(features.Single(f => f.GetProperty("id").GetString() == "simaticSdDocuments").GetProperty("available").GetBoolean());
            Assert.IsTrue(features.Single(f => f.GetProperty("id").GetString() == "dataBlockSnapshots").GetProperty("available").GetBoolean());

            var full = JsonSerializer.SerializeToElement(TiaVersionCapabilities.Describe("V21", Array.Empty<string>()));
            Assert.IsTrue(full.GetProperty("tools").EnumerateArray().All(t => t.GetProperty("level").GetString() == "full"));
            StringAssert.StartsWith(full.GetProperty("summary").GetString(), "Every tool and operation");
        }

        [TestMethod]
        public void HelpNamesTheVersionOfVersionDependentOperations()
        {
            StringAssert.Contains(TiaVersionCapabilities.DescribeAvailability("tia.project.plc.feature.snapshot.create"), "Needs TIA Portal V21 or newer");
            StringAssert.Contains(TiaVersionCapabilities.DescribeAvailability("tia.project.plc.block.protection"), "write protection only");
            Assert.IsNull(TiaVersionCapabilities.DescribeAvailability("tia.project.list"));

            Assert.IsTrue(McpToolRegistry.TryBuildHelp("TiaPlcSoftware", new Dictionary<string, string>
            {
                ["operation"] = "help",
                ["topic"] = "documentWrite",
                ["objectKind"] = "block"
            }, out var help));
            StringAssert.Contains(JsonSerializer.Serialize(help), "V20 or newer");
        }

        [TestMethod]
        public void ReferenceCoversV19ToV21FromTheMeasuredVersions()
        {
            CollectionAssert.AreEqual(new[] { 19, 20, 21 }, TiaVersionCapabilities.MeasuredMajorVersions.ToArray());
            Assert.AreEqual(0, TiaVersionCapabilities.ReferenceMissing(21).Count, "V21 has every feature.");
            CollectionAssert.Contains(TiaVersionCapabilities.ReferenceMissing(20).ToList(), "dataBlockSnapshots");
            CollectionAssert.DoesNotContain(TiaVersionCapabilities.ReferenceMissing(20).ToList(), "simaticSdDocuments");
            CollectionAssert.Contains(TiaVersionCapabilities.ReferenceMissing(19).ToList(), "simaticSdDocuments");
            Assert.IsNull(TiaVersionCapabilities.ReferenceMissing(18), "Versions that were not measured have no reference.");

            var reference = new TiaVersionCapabilityColumn("V20", TiaVersionCapabilities.ReferenceMissing(20), null, probed: false, installed: false);
            Assert.IsFalse(reference.Probed);
            Assert.IsFalse(reference.Installed);
            Assert.IsTrue(new TiaVersionCapabilityColumn("V21", Array.Empty<string>(), null).Probed);
            Assert.IsFalse(new TiaVersionCapabilityColumn("V22", null, "no worker").Probed);
        }

        [TestMethod]
        public void EveryOperationNamesItsEngine()
        {
            var operations = McpToolRegistry.Tools.SelectMany(t => t.Operations.Select(o => (Tool: t.Name, Op: o))).ToList();
            Assert.IsTrue(operations.Where(o => o.Tool == "TiaProjectFile" || o.Tool == "TiaPlcOnline" || o.Tool == "TiaStep7Project").All(o => McpToolRegistry.EngineOf(o.Op) == McpOperationEngine.OpenPEData));
            Assert.IsTrue(operations.Where(o => o.Tool != "TiaProjectFile" && o.Tool != "TiaPlcOnline" && o.Tool != "TiaStep7Project").All(o => McpToolRegistry.EngineOf(o.Op) != McpOperationEngine.OpenPEData));
            Assert.IsTrue(operations.Where(o => o.Tool == "TiaPlcSoftware").All(o => McpToolRegistry.EngineOf(o.Op) == McpOperationEngine.Openness));
            Assert.IsTrue(operations.Where(o => o.Tool == "TiaJob" || o.Tool == "TiaPlcSim").All(o => McpToolRegistry.EngineOf(o.Op) == McpOperationEngine.Server));
            Assert.AreEqual(
                McpOperationEngine.Server,
                McpToolRegistry.EngineOf(operations.Single(o => o.Tool == "TiaInstance" && o.Op.Operation == "versions").Op),
                "TiaInstance(versions) makes no Openness call.");
            var featureMethods = TiaVersionCapabilities.Features.SelectMany(f => f.Methods);
            Assert.IsTrue(operations.Where(o => featureMethods.Contains(o.Op.BridgeMethod)).All(o => McpToolRegistry.EngineOf(o.Op) == McpOperationEngine.Openness),
                "Only Openness operations depend on the TIA Portal version.");
        }

        private sealed class TypeWithTitle
        {
            public string Title { get; set; }
        }
    }
}
