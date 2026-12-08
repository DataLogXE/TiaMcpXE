// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Optional robustness check against real SimaticML exports (not committed): set TIA_MCP_SIMATICML_CORPUS to a
    /// directory of exported *.xml files. Every file must parse, project, and serialize without exceptions.
    /// </summary>
    [TestClass]
    public sealed class SimaticMlCorpusTests
    {
        [TestMethod]
        public void CorpusFilesParseProjectAndIndex()
        {
            var directory = Environment.GetEnvironmentVariable("TIA_MCP_SIMATICML_CORPUS");
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                Assert.Inconclusive("Set TIA_MCP_SIMATICML_CORPUS to a directory with SimaticML exports.");
            }

            var files = Directory.GetFiles(directory, "*.xml");
            var term = Environment.GetEnvironmentVariable("TIA_MCP_SIMATICML_SEARCH");
            term = string.IsNullOrWhiteSpace(term) ? "recipe" : term;
            var hits = 0;
            var objects = 0;
            foreach (var file in files)
            {
                var doc = SimaticMlDocumentReader.ReadFile(file);
                foreach (var detail in new[] { SimaticMlProjection.DetailSummary, SimaticMlProjection.DetailFull })
                {
                    var json = JsonSerializer.Serialize(SimaticMlProjection.Project(doc, new SimaticMlProjection.Options { Detail = detail }));
                    Assert.IsTrue(json.Length > 2, file);
                }

                var matches = SimaticMlTextIndex.Enumerate(doc)
                    .Where(o => o.Scope != "startValue" && o.Text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();
                hits += matches.Count;
                objects += matches.Count > 0 ? 1 : 0;
                if (matches.Count > 0)
                {
                    Console.WriteLine(Path.GetFileNameWithoutExtension(file) + ": " + matches.Count + " "
                        + string.Join(" | ", matches.Select(m => m.Scope + "@" + m.Location)));
                }
            }

            Console.WriteLine("files=" + files.Length + " searchHits=" + hits + " objects=" + objects);
            var dump = Environment.GetEnvironmentVariable("TIA_MCP_SIMATICML_DUMP");
            if (!string.IsNullOrWhiteSpace(dump))
            {
                var doc = SimaticMlDocumentReader.ReadFile(Path.Combine(directory, dump + ".xml"));
                Console.WriteLine(JsonSerializer.Serialize(
                    SimaticMlProjection.Project(doc, new SimaticMlProjection.Options()),
                    new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
            var expected = Environment.GetEnvironmentVariable("TIA_MCP_SIMATICML_CORPUS_EXPECT");
            if (!string.IsNullOrWhiteSpace(expected))
            {
                Assert.AreEqual(expected, hits + "/" + objects);
            }
        }
    }
}
