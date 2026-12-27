// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Coverage matrix of the Openness V21 manual against the registry. The data file
    /// <c>Data/OpennessV21Coverage.tsv</c> assigns every functional section of the manual an operation, an internal use,
    /// a documented limit or an open gap. The test keeps the file consistent with the registry and stops the coverage
    /// from falling; raise <see cref="MinimumCoveragePercent"/> when gaps are closed.
    /// </summary>
    [TestClass]
    public sealed class OpennessCoverageMatrixTests
    {
        /// <summary>
        /// Coverage: 497 of 525 counted sections (484 op, 13 internal). Documented limits (24) and gaps (4) are not
        /// offered, so both count as not covered; concept sections are not counted.
        /// </summary>
        private const double MinimumCoveragePercent = 94.6;

        /// <summary>Number of sections in the snapshot of the V21 table of contents .</summary>
        private const int SectionCount = 557;

        private static readonly string[] Statuses = { "op", "internal", "concept", "limit", "gap" };

        private static readonly Regex OperationReference = new Regex(@"^(?<tool>Tia\w+)\((?<op>\w+)\)$", RegexOptions.Compiled);

        [TestMethod]
        public void Matrix_ListsEverySectionOfTheSnapshotWithAKnownStatus()
        {
            var rows = ReadRows();

            Assert.AreEqual(SectionCount, rows.Count, "Rows must match the V21 table of contents snapshot; update SectionCount with a new snapshot.");
            var unknown = rows.Where(r => !Statuses.Contains(r.Status)).Select(r => r.Section + ": " + r.Status).ToArray();
            Assert.AreEqual(0, unknown.Length, "Unknown status: " + string.Join("; ", unknown));
            var withoutReference = rows.Where(r => string.IsNullOrWhiteSpace(r.Reference)).Select(r => r.Section).ToArray();
            Assert.AreEqual(0, withoutReference.Length, "Every row needs a reference: " + string.Join("; ", withoutReference));
        }

        [TestMethod]
        public void Matrix_ReferencesOnlyOperationsOfTheRegistry()
        {
            var missing = new List<string>();
            foreach (var row in ReadRows().Where(r => r.Status == "op"))
            {
                foreach (var reference in row.Reference.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var match = OperationReference.Match(reference.Trim());
                    if (!match.Success)
                    {
                        missing.Add(row.Section + ": malformed '" + reference + "'");
                        continue;
                    }

                    var tool = McpToolRegistry.Tools.FirstOrDefault(t => t.Name == match.Groups["tool"].Value);
                    if (tool == null || tool.Operations.All(o => o.Operation != match.Groups["op"].Value))
                    {
                        missing.Add(row.Section + ": " + reference);
                    }
                }
            }

            Assert.AreEqual(0, missing.Count, "Operations not in the registry: " + string.Join("; ", missing));
        }

        [TestMethod]
        public void Matrix_CoverageDoesNotFall()
        {
            var rows = ReadRows();
            var counted = rows.Where(r => r.Status != "concept").ToList();
            var covered = counted.Count(r => r.Status == "op" || r.Status == "internal");
            var coverage = Math.Round(100.0 * covered / counted.Count, 1);

            Console.WriteLine("Openness V21 coverage: " + coverage + " % (" + covered + " of " + counted.Count + " sections; "
                + string.Join(", ", Statuses.Select(s => s + " " + rows.Count(r => r.Status == s))) + ")");
            foreach (var area in counted.Where(r => r.Status == "limit" || r.Status == "gap").GroupBy(r => r.Area))
            {
                Console.WriteLine("  not covered in " + area.Key + ": " + area.Count());
            }

            Assert.IsTrue(coverage >= MinimumCoveragePercent,
                "Coverage fell to " + coverage + " % (minimum " + MinimumCoveragePercent + " %).");
            var operations = rows.Count(r => r.Status == "op");
            Assert.IsTrue(operations >= MinimumOperationSections,
                "Sections covered by operations fell to " + operations + " (minimum " + MinimumOperationSections + ").");
        }

        /// <summary>Sections covered by operations (status op); raised to 417 with TiaMultiuser.</summary>
        private const int MinimumOperationSections = 417;

        private static List<Row> ReadRows()
        {
            var path = Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Tests", "Data", "OpennessV21Coverage.tsv");
            return File.ReadAllLines(path)
                .Where(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith("#", StringComparison.Ordinal))
                .Select(line => line.Split('\t'))
                .Select(cells => new Row
                {
                    Area = cells[0],
                    Section = cells.Length > 1 ? cells[1] : string.Empty,
                    Status = cells.Length > 2 ? cells[2] : string.Empty,
                    Reference = cells.Length > 3 ? cells[3] : string.Empty
                })
                .ToList();
        }

        private sealed class Row
        {
            public string Area { get; set; }

            public string Section { get; set; }

            public string Status { get; set; }

            public string Reference { get; set; }
        }
    }
}
