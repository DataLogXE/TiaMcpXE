// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Structural invariants of <see cref="McpToolRegistry"/> (editorial standard, QA section).</summary>
    [TestClass]
    public sealed class McpToolRegistryStructureTests
    {
        [TestMethod]
        public void ToolNamesAreUnique()
        {
            var duplicates = McpToolRegistry.Tools
                .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToArray();
            Assert.AreEqual(0, duplicates.Length, "Duplicate tool names: " + string.Join(", ", duplicates));
        }

        [TestMethod]
        public void OperationsAreUniquePerTool()
        {
            foreach (var tool in McpToolRegistry.Tools)
            {
                var duplicates = tool.Operations
                    .GroupBy(o => o.Operation + "|" + (o.ObjectKind ?? string.Empty), StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToArray();
                Assert.AreEqual(
                    0,
                    duplicates.Length,
                    tool.Name + ": duplicate operation/objectKind combinations: " + string.Join(", ", duplicates));
            }
        }

        [TestMethod]
        public void EveryBridgeMethodIsMappedAtMostOnce()
        {
            var duplicates = AllOperations()
                .GroupBy(x => x.Operation.BridgeMethod, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToArray();
            Assert.AreEqual(0, duplicates.Length, "Bridge methods mapped more than once: " + string.Join(", ", duplicates));
        }

        [TestMethod]
        public void FullDescriptionEndsWithBridgeSuffix()
        {
            foreach (var (tool, op) in AllOperations())
            {
                StringAssert.EndsWith(
                    op.FullDescription,
                    "Bridge: " + op.BridgeMethod,
                    tool.Name + "(" + op.Operation + "): description must end with the Bridge suffix.");
            }
        }

        [TestMethod]
        public void DescriptionBodyDoesNotContainGeneratedFragments()
        {
            foreach (var (tool, op) in AllOperations())
            {
                var context = tool.Name + "(" + op.Operation + ")";
                Assert.IsFalse(op.Description.Contains("Bridge:"), context + ": Bridge suffix is generated; do not write it manually.");
                Assert.IsFalse(op.Description.Contains("Prerequisite:"), context + ": session prefix is generated per tool.");
                Assert.IsFalse(op.Description.Contains("Destructive operation"), context + ": destructive note is generated from the flag.");
            }
        }

        [TestMethod]
        public void RequiredKeysExistInParameters()
        {
            foreach (var (tool, op) in AllOperations())
            {
                var parameterNames = new HashSet<string>(op.Parameters.Select(p => p.Name), StringComparer.Ordinal);
                var missing = op.Required.Where(r => !parameterNames.Contains(r)).ToArray();
                Assert.AreEqual(
                    0,
                    missing.Length,
                    tool.Name + "(" + op.Operation + "): required keys missing in parameters: " + string.Join(", ", missing));
            }
        }

        [TestMethod]
        public void ParameterNamesAreUniquePerOperation()
        {
            foreach (var (tool, op) in AllOperations())
            {
                var duplicates = op.Parameters
                    .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToArray();
                Assert.AreEqual(
                    0,
                    duplicates.Length,
                    tool.Name + "(" + op.Operation + "): duplicate parameter names: " + string.Join(", ", duplicates));
            }
        }

        [TestMethod]
        public void DescriptionLengthIsWithinEditorialBounds()
        {
            foreach (var (tool, op) in AllOperations())
            {
                var length = op.Description.Trim().Length;
                Assert.IsTrue(
                    length >= 20 && length <= 900,
                    tool.Name + "(" + op.Operation + "): description body length " + length
                    + " outside 20..900; move background knowledge to an MCP resource.");
            }
        }

        [TestMethod]
        public void SummariesAreShortPhrases()
        {
            foreach (var (tool, op) in AllOperations())
            {
                var words = op.Summary.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                Assert.IsTrue(
                    words >= 1 && words <= 6,
                    tool.Name + "(" + op.Operation + "): summary must be 1-6 words, got '" + op.Summary + "'.");
            }
        }

        [TestMethod]
        public void OperationNamesAreCamelCase()
        {
            foreach (var (tool, op) in AllOperations())
            {
                StringAssert.Matches(
                    op.Operation,
                    new System.Text.RegularExpressions.Regex("^[a-z][A-Za-z0-9]*$"),
                    tool.Name + ": operation '" + op.Operation + "' must be camelCase.");
            }
        }

        [TestMethod]
        public void ObjectKindIsUsedConsistentlyPerTool()
        {
            foreach (var tool in McpToolRegistry.Tools)
            {
                var kinds = tool.Operations.Select(o => o.ObjectKind).Distinct().ToArray();
                var mixed = kinds.Contains(null) && kinds.Length > 1;
                Assert.IsFalse(mixed, tool.Name + ": operations mix objectKind with plain operations.");
            }
        }

        [TestMethod]
        public void ToolListBuildsWithoutErrors()
        {
            var list = McpToolRegistry.BuildToolList();
            Assert.AreEqual(McpToolRegistry.Tools.Count, list.Length);
        }

        [TestMethod]
        public void ToolListDescriptionsUseOperationCountNotOperationSummaries()
        {
            var entry = McpToolRegistry.BuildToolList()[0];
            var description = (string)entry.GetType().GetProperty("description").GetValue(entry, null);
            StringAssert.Contains(description, "operations (see the operation argument");
            StringAssert.Contains(description, "operation help with topic=<operation>");
            Assert.IsFalse(description.Contains("Operations: ping ("), "Tool description must not enumerate operation summaries.");
        }

        [TestMethod]
        public void HelpIsNotARegisteredOperation()
        {
            foreach (var (tool, op) in AllOperations())
            {
                Assert.IsFalse(
                    string.Equals(op.Operation, McpToolRegistry.HelpOperation, StringComparison.OrdinalIgnoreCase),
                    tool.Name + ": 'help' is built in and must not be registered as an operation.");
                Assert.IsFalse(
                    op.Parameters.Any(p => string.Equals(p.Name, McpToolRegistry.HelpTopicKey, StringComparison.OrdinalIgnoreCase)),
                    tool.Name + "(" + op.Operation + "): parameter name 'topic' is reserved for help.");
            }
        }

        [TestMethod]
        public void DestructiveOperationsAreNeverReadOnly()
        {
            foreach (var (tool, op) in AllOperations().Where(x => x.Operation.Destructive))
            {
                Assert.IsFalse(op.ReadOnly, tool.Name + "(" + op.Operation + ") is destructive and must not be read-only.");
            }
        }

        [TestMethod]
        public void ReadOnlyClassificationMatchesExpectedSamples()
        {
            Assert.IsTrue(McpToolRegistry.IsReadOnlyOperationName("list"));
            Assert.IsTrue(McpToolRegistry.IsReadOnlyOperationName("plugLocationsList"));
            Assert.IsTrue(McpToolRegistry.IsReadOnlyOperationName("catalogSearch"));
            Assert.IsTrue(McpToolRegistry.IsReadOnlyOperationName("interfacesDiscover"));
            Assert.IsTrue(McpToolRegistry.IsReadOnlyOperationName("safetyPasswordIsSet"));
            Assert.IsFalse(McpToolRegistry.IsReadOnlyOperationName("open"));
            Assert.IsFalse(McpToolRegistry.IsReadOnlyOperationName("export"));
            Assert.IsFalse(McpToolRegistry.IsReadOnlyOperationName("exportXml"));
            Assert.IsFalse(McpToolRegistry.IsReadOnlyOperationName("setDetails"));
            Assert.IsFalse(McpToolRegistry.IsReadOnlyOperationName("anonymousActivate"));
        }

        [TestMethod]
        public void ReadOnlyOverrideTakesPrecedenceOverOperationName()
        {
            var exportOp = new McpToolOperation("export", null, "x.export", "export file", "Export something to a file.", null, null, destructive: false, readOnly: true);
            Assert.IsTrue(exportOp.ReadOnly);

            var listOp = new McpToolOperation("list", null, "x.list", "list items", "List items with side effects.", null, null, destructive: false, readOnly: false);
            Assert.IsFalse(listOp.ReadOnly);

            var defaultOp = new McpToolOperation("list", null, "x.list", "list items", "List items.", null, null, destructive: false);
            Assert.IsTrue(defaultOp.ReadOnly);
        }

        [TestMethod]
        public void DestructiveReadOnlyConflictThrows()
        {
            Assert.ThrowsException<ArgumentException>(
                () => new McpToolOperation("delete", null, "x.delete", "delete item", "Delete an item.", null, null, destructive: true, readOnly: true));
        }

        [TestMethod]
        public void PlcExportIsReadOnlyAndImportIsDestructive()
        {
            var plc = McpToolRegistry.Tools.Single(t => t.Name == "TiaPlcSoftware");
            foreach (var op in plc.Operations.Where(o => o.Operation == "export"))
            {
                Assert.IsTrue(op.ReadOnly, "TiaPlcSoftware(export, " + op.ObjectKind + ") writes files only and must be read-only.");
            }

            foreach (var op in plc.Operations.Where(o => o.Operation == "import"))
            {
                Assert.IsTrue(op.Destructive, "TiaPlcSoftware(import, " + op.ObjectKind + ") replaces objects (Override) and must be destructive.");
            }
        }

        [TestMethod]
        public void ResolveRoutesOperationToBridgeMethod()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = "attach",
                ["processId"] = "1234"
            };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaInstance", args, out var method, out _));
            Assert.AreEqual("tia.instance.attach", method);
            Assert.IsFalse(args.ContainsKey("operation"), "operation discriminator must be removed before bridge invoke");
        }

        [TestMethod]
        public void ResolveRequiresObjectKindForPlcSoftware()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "list" };
            Assert.IsFalse(McpToolRegistry.TryResolveBridgeMethod("TiaPlcSoftware", args, out _, out var error));
            StringAssert.Contains(error, "objectKind");

            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = "list",
                ["objectKind"] = "tagTable"
            };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaPlcSoftware", args, out var method, out _));
            Assert.AreEqual("tia.project.plc.tag_table.list", method);
            Assert.IsFalse(args.ContainsKey("objectKind"));
        }

        [TestMethod]
        public void ResolveRequiresObjectKindForHmiUnified()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "list" };
            Assert.IsFalse(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out _, out var error));
            StringAssert.Contains(error, "objectKind");

            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = "itemCreate",
                ["objectKind"] = "screen"
            };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out var method, out _));
            Assert.AreEqual("tia.project.hmi_unified.screen.item.create", method);
            Assert.IsFalse(args.ContainsKey("objectKind"));

            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = "exportXml",
                ["objectKind"] = "tagTable"
            };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out method, out _));
            Assert.AreEqual("tia.project.hmi_unified.tag_table.export_xml", method);

            // crossReferenceList exists only for objectKind connection, and is still not resolvable without it.
            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "crossReferenceList" };
            Assert.IsFalse(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out _, out error));
            StringAssert.Contains(error, "objectKind");

            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = "crossReferenceList",
                ["objectKind"] = "connection"
            };
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod("TiaHmiUnified", args, out method, out _));
            Assert.AreEqual("tia.project.hmi_unified.connection.cross_reference_list", method);
        }

        [TestMethod]
        public void ResolveReportsUnknownToolAndOperation()
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "list" };
            Assert.IsFalse(McpToolRegistry.TryResolveBridgeMethod("NoSuchTool", args, out _, out var error));
            StringAssert.Contains(error, "Unknown tool");

            args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = "noSuchOp" };
            Assert.IsFalse(McpToolRegistry.TryResolveBridgeMethod("TiaProject", args, out _, out error));
            StringAssert.Contains(error, "Valid operations");
        }

        private static IEnumerable<(McpToolDefinition Tool, McpToolOperation Operation)> AllOperations()
        {
            return McpToolRegistry.Tools.SelectMany(t => t.Operations.Select(o => (t, o)));
        }
    }
}
