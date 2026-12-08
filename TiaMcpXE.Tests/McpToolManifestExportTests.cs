// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Exports the MCP tool registry to JSON for integration test scripts and runbooks.</summary>
    [TestClass]
    public sealed class McpToolManifestExportTests
    {
        [TestMethod]
        public void ExportManifestToFile()
        {
            var outputPath = Environment.GetEnvironmentVariable("MCP_MANIFEST_PATH");
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                Assert.Inconclusive("Set MCP_MANIFEST_PATH to the target JSON file path.");
            }

            var manifest = new
            {
                exportedAtUtc = DateTime.UtcNow.ToString("o"),
                toolCount = McpToolRegistry.Tools.Count,
                operationCount = McpToolRegistry.Tools.Sum(t => t.Operations.Length),
                tools = McpToolRegistry.Tools.Select(t => new
                {
                    name = t.Name,
                    requiresAttachedSession = t.RequiresAttachedSession,
                    hasObjectKind = t.HasObjectKind,
                    operations = t.Operations.Select(o => new
                    {
                        operation = o.Operation,
                        objectKind = o.ObjectKind,
                        bridgeMethod = o.BridgeMethod,
                        destructive = o.Destructive,
                        readOnly = o.ReadOnly,
                        dispatcherNative = o.IsDispatcherNative,
                        summary = o.Summary,
                        required = o.Required,
                        parameters = o.Parameters.Select(p => new { name = p.Name, description = p.Description }).ToArray()
                    }).ToArray()
                }).ToArray()
            };

            var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(outputPath, json);
            Assert.IsTrue(File.Exists(outputPath));
        }
    }
}
