// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>The object kind table of the server window: same kinds as the OfflineReader, every prefix hits the registry.</summary>
    [TestClass]
    public sealed class TiaObjectKindCatalogTests
    {
        [TestMethod]
        public void KindsAreUniqueAndEveryOpennessPrefixNamesExistingOperations()
        {
            var kinds = TiaObjectKindCatalog.Kinds;
            Assert.AreEqual(kinds.Count, kinds.Select(k => k.Name).Distinct().Count(), "Kind names are unique.");
            var methods = McpToolRegistry.Tools.SelectMany(t => t.Operations)
                .Where(o => McpToolRegistry.EngineOf(o) == McpOperationEngine.Openness)
                .Select(o => o.BridgeMethod)
                .ToList();
            foreach (var kind in kinds)
            {
                foreach (var prefix in kind.OpennessPrefixes)
                {
                    Assert.IsTrue(methods.Any(m => m.StartsWith(prefix, StringComparison.Ordinal)), kind.Name + ": no Openness operation starts with " + prefix);
                }
            }

            CollectionAssert.AreEquivalent(new[] { "style", "recipe", "faceplate" }, kinds.Where(k => k.OnlyOffline).Select(k => k.Name).ToArray());
            CollectionAssert.AreEquivalent(new[] { "plcAlarmClass", "plcTextList", "supervision" }, kinds.Where(k => k.BulkOnly).Select(k => k.Name).ToArray());
        }

        [TestMethod]
        public void KindsMatchTheOfflineReaderCatalog()
        {
            var source = FindRepoFile(Path.Combine("TiaMcpXE.OfflineReader", "ObjectCatalog.cs"));
            if (source == null)
            {
                Assert.Inconclusive("ObjectCatalog.cs not found next to the test assembly.");
            }

            var readerKinds = Regex.Matches(File.ReadAllText(source), @"new\(""(\w+)"", ""\w+"", ""[^""]*"", """)
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .ToArray();
            CollectionAssert.AreEqual(readerKinds, TiaObjectKindCatalog.Kinds.Select(k => k.Name).ToArray(), "Same kinds in the same order as TiaProjectFile.");

            // The reader names no Openness equivalent exactly for the kinds Openness cannot read object by object.
            var readerNone = Regex.Matches(File.ReadAllText(source), @"new\(""(\w+)"", ""\w+"", ""none""")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .ToArray();
            CollectionAssert.AreEquivalent(readerNone, TiaObjectKindCatalog.Kinds.Where(k => k.OnlyOffline || k.BulkOnly).Select(k => k.Name).ToArray());
        }

        [TestMethod]
        public void ActionsFollowTheOperation()
        {
            McpToolOperation Op(string tool, string operation, string objectKind = null) =>
                McpToolRegistry.Tools.Single(t => t.Name == tool).Operations.First(o => o.Operation == operation && (objectKind == null || o.ObjectKind == objectKind));

            Assert.AreEqual(ObjectKindAction.Read, TiaObjectKindCatalog.ActionOf(Op("TiaPlcSoftware", "list", "block")));
            Assert.AreEqual(ObjectKindAction.Read, TiaObjectKindCatalog.ActionOf(Op("TiaHmiUnified", "exportXml", "screen")));
            Assert.AreEqual(ObjectKindAction.Create, TiaObjectKindCatalog.ActionOf(Op("TiaPlcSoftware", "tagCreate", "tagTable")));
            Assert.AreEqual(ObjectKindAction.Create, TiaObjectKindCatalog.ActionOf(Op("TiaPlcSoftware", "import", "block")));
            Assert.AreEqual(ObjectKindAction.Delete, TiaObjectKindCatalog.ActionOf(Op("TiaUmacUser", "userRemove")));
            Assert.AreEqual(ObjectKindAction.Change, TiaObjectKindCatalog.ActionOf(Op("TiaNetworkSubnet", "setName")));

            var plcTag = TiaObjectKindCatalog.Kinds.Single(k => k.Name == "plcTag").OpennessOperations(McpToolRegistry.Tools);
            CollectionAssert.AreEquivalent(new[] { "tagCreate", "tagSet", "tagDelete" }, plcTag.Select(o => o.Operation).ToArray());
            Assert.IsFalse(TiaObjectKindCatalog.Kinds.Single(k => k.Name == "block").OpennessOperations(McpToolRegistry.Tools)
                .Any(o => o.Operation.StartsWith("unit", StringComparison.Ordinal)), "Software unit operations belong to softwareUnit.");
        }

        private static string FindRepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }

            return null;
        }
    }
}
