// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Usage analysis for TiaDeviceItem(addressSpaceList). Like the planner the analyzer is free of Openness
    /// types, so these cases run without TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class TiaIoAddressSpaceAnalyzerTests
    {
        private static IoAddressSpaceEntry Entry(string ioType, int start, int lengthBytes, string owner = "Station/Module")
        {
            return new IoAddressSpaceEntry(ioType, start, lengthBytes, owner);
        }

        [TestMethod]
        public void EmptyInputYieldsZeroedDirections()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new List<IoAddressSpaceEntry>());

            Assert.AreEqual(0, analysis.Input.RowCount);
            Assert.AreEqual(0, analysis.Input.UsedBytes);
            Assert.IsNull(analysis.Input.FirstAddress);
            Assert.IsNull(analysis.Input.LastAddress);
            Assert.AreEqual(0, analysis.Input.NextFreeAddress);
            Assert.AreEqual(0, analysis.Output.RowCount);
            Assert.AreEqual(0, analysis.Output.NextFreeAddress);
        }

        [TestMethod]
        public void DirectionsAreAnalyzedIndependently()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new[]
            {
                Entry("Input", 1200, 8),
                Entry("Input", 1208, 12),
                Entry("Output", 100, 4)
            });

            Assert.AreEqual(2, analysis.Input.RowCount);
            Assert.AreEqual(20, analysis.Input.UsedBytes);
            Assert.AreEqual(1200, analysis.Input.FirstAddress);
            Assert.AreEqual(1219, analysis.Input.LastAddress);
            Assert.AreEqual(1220, analysis.Input.NextFreeAddress);

            Assert.AreEqual(1, analysis.Output.RowCount);
            Assert.AreEqual(4, analysis.Output.UsedBytes);
            Assert.AreEqual(104, analysis.Output.NextFreeAddress);
        }

        [TestMethod]
        public void GapsBetweenBlocksAreReported()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new[]
            {
                Entry("Input", 0, 4),
                Entry("Input", 10, 2),
                Entry("Input", 12, 2)
            });

            Assert.AreEqual(1, analysis.Input.Gaps.Count);
            Assert.AreEqual(4, analysis.Input.Gaps[0].From);
            Assert.AreEqual(9, analysis.Input.Gaps[0].To);
            Assert.AreEqual(6, analysis.Input.Gaps[0].SizeBytes);
            Assert.AreEqual(8, analysis.Input.UsedBytes);
            Assert.AreEqual(14, analysis.Input.NextFreeAddress);
        }

        [TestMethod]
        public void AdjacentBlocksProduceNoGap()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new[]
            {
                Entry("Output", 500, 8),
                Entry("Output", 508, 8)
            });

            Assert.AreEqual(0, analysis.Output.Gaps.Count);
            Assert.AreEqual(16, analysis.Output.UsedBytes);
            Assert.AreEqual(516, analysis.Output.NextFreeAddress);
        }

        [TestMethod]
        public void OverlapIsReportedWithBothOwners()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new[]
            {
                Entry("Input", 100, 8, "A/DI"),
                Entry("Input", 104, 8, "B/DI")
            });

            Assert.AreEqual(1, analysis.Input.Overlaps.Count);
            var overlap = analysis.Input.Overlaps[0];
            Assert.AreEqual("A/DI", overlap.FirstOwner);
            Assert.AreEqual("B/DI", overlap.SecondOwner);
            Assert.AreEqual(104, overlap.From);
            Assert.AreEqual(107, overlap.To);
            Assert.AreEqual(4, overlap.SizeBytes);

            // Overlapping bytes are counted once, so usedBytes stays the size of the union.
            Assert.AreEqual(12, analysis.Input.UsedBytes);
            Assert.AreEqual(112, analysis.Input.NextFreeAddress);
        }

        [TestMethod]
        public void OverlapWithEnclosingBlockIsFoundDespiteLaterNeighbour()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new[]
            {
                Entry("Input", 0, 100, "Wide"),
                Entry("Input", 10, 2, "Small"),
                Entry("Input", 50, 10, "Late")
            });

            var owners = analysis.Input.Overlaps.Select(o => o.FirstOwner + "-" + o.SecondOwner).ToList();
            Assert.AreEqual(2, owners.Count);
            CollectionAssert.Contains(owners, "Wide-Small");
            CollectionAssert.Contains(owners, "Wide-Late");
            Assert.AreEqual(100, analysis.Input.UsedBytes);
        }

        [TestMethod]
        public void DiagnosisAndEmptyRowsAreIgnored()
        {
            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(new[]
            {
                Entry("Diagnosis", -1, 0),
                Entry("Input", -1, 4),
                Entry("Input", 20, 0),
                Entry("Input", 20, 4)
            });

            Assert.AreEqual(1, analysis.Input.RowCount);
            Assert.AreEqual(4, analysis.Input.UsedBytes);
            Assert.AreEqual(24, analysis.Input.NextFreeAddress);
        }

        [TestMethod]
        public void DriveLayoutYieldsNextFreeAddressBehindLastDrive()
        {
            var entries = new List<IoAddressSpaceEntry>();
            for (var i = 0; i < 20; i++)
            {
                var basis = 1200 + (i * 20);
                entries.Add(Entry("Input", basis, 8, "Drive_" + i + "/PCV4"));
                entries.Add(Entry("Input", basis + 8, 12, "Drive_" + i + "/PCD6"));
                entries.Add(Entry("Output", basis, 8, "Drive_" + i + "/PCV4"));
                entries.Add(Entry("Output", basis + 8, 12, "Drive_" + i + "/PCD6"));
            }

            var analysis = TiaIoAddressSpaceAnalyzer.Analyze(entries);

            Assert.AreEqual(40, analysis.Input.RowCount);
            Assert.AreEqual(400, analysis.Input.UsedBytes);
            Assert.AreEqual(1200, analysis.Input.FirstAddress);
            Assert.AreEqual(1599, analysis.Input.LastAddress);
            Assert.AreEqual(1600, analysis.Input.NextFreeAddress);
            Assert.AreEqual(0, analysis.Input.Gaps.Count);
            Assert.AreEqual(0, analysis.Input.Overlaps.Count);
            Assert.AreEqual(1600, analysis.Output.NextFreeAddress);
        }
    }
}
