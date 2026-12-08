// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Address assignment rules for TiaDeviceItem(addressAssignRange). The planner is deliberately free of
    /// Openness types so these cases run without TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class TiaIoAddressPlannerTests
    {
        private const int Byte = 8;

        /// <summary>Drive layout with telegram PPO2: PCV4 with 8 byte and PCD6 with 12 byte, both directions.</summary>
        private static IEnumerable<IoAddressPlanRow> DriveRows(string station, int currentBase)
        {
            yield return new IoAddressPlanRow(station, "PPO2/PCV4", "Input", currentBase, 8 * Byte, new[] { 1, 1 });
            yield return new IoAddressPlanRow(station, "PPO2/PCV4", "Output", currentBase, 8 * Byte, new[] { 1, 1 });
            yield return new IoAddressPlanRow(station, "PPO2/PCD6", "Input", currentBase + 8, 12 * Byte, new[] { 1, 2 });
            yield return new IoAddressPlanRow(station, "PPO2/PCD6", "Output", currentBase + 8, 12 * Byte, new[] { 1, 2 });
        }

        private static IoAddressPlanStep Find(IoAddressPlanResult result, string station, string module, string ioType)
        {
            var step = result.Steps.FirstOrDefault(s =>
                s.Row.StationKey == station && s.Row.ModulePath == module && s.Row.IoType == ioType);
            Assert.IsNotNull(step, "No step for " + station + "/" + module + " " + ioType);
            return step;
        }

        [TestMethod]
        public void AlignWordsStartsAnalogModulesOnAnEvenByte()
        {
            // ET 200SP as in the pump project: digital modules (1 byte), an F-DI (7 bytes, byte-structured) and a
            // 4-channel analog input (8 bytes) that lands on an odd byte without alignment.
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("ET200SP", "DI_1", "Input", 0, 1 * Byte, new[] { 1 }),
                new IoAddressPlanRow("ET200SP", "F-DI_1", "Input", 1, 7 * Byte, new[] { 2 }),
                new IoAddressPlanRow("ET200SP", "DI_2", "Input", 8, 1 * Byte, new[] { 3 }),
                new IoAddressPlanRow("ET200SP", "AI_Level", "Input", 9, 8 * Byte, new[] { 4 })
            };

            var plain = TiaIoAddressPlanner.Plan(rows, 24, 24, IoAddressPacking.Continuous);
            var aligned = TiaIoAddressPlanner.Plan(rows, 24, 24, IoAddressPacking.Continuous, alignWords: true);

            Assert.AreEqual(33, Find(plain, "ET200SP", "AI_Level", "Input").ToAddress);
            Assert.AreEqual(34, Find(aligned, "ET200SP", "AI_Level", "Input").ToAddress);
            Assert.AreEqual(25, Find(aligned, "ET200SP", "F-DI_1", "Input").ToAddress);
            Assert.AreEqual(42, aligned.NextInputAddress);
        }

        [TestMethod]
        public void ContinuousGivesInputAndOutputSeparateGapFreeCounters()
        {
            var rows = DriveRows("Drive_1", 1620).Concat(DriveRows("Drive_2", 1640)).ToList();

            var result = TiaIoAddressPlanner.Plan(rows, 1200, 1200, IoAddressPacking.Continuous);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            Assert.AreEqual(1200, Find(result, "Drive_1", "PPO2/PCV4", "Input").ToAddress);
            Assert.AreEqual(1208, Find(result, "Drive_1", "PPO2/PCD6", "Input").ToAddress);
            Assert.AreEqual(1220, Find(result, "Drive_2", "PPO2/PCV4", "Input").ToAddress);
            Assert.AreEqual(1228, Find(result, "Drive_2", "PPO2/PCD6", "Input").ToAddress);

            // Outputs use their own counter and therefore start at the same address as the inputs.
            Assert.AreEqual(1200, Find(result, "Drive_1", "PPO2/PCV4", "Output").ToAddress);
            Assert.AreEqual(1228, Find(result, "Drive_2", "PPO2/PCD6", "Output").ToAddress);

            Assert.AreEqual(1240, result.NextInputAddress);
            Assert.AreEqual(1240, result.NextOutputAddress);
        }

        [TestMethod]
        public void ContinuousHonoursSeparateInputAndOutputStartAddresses()
        {
            var rows = DriveRows("Drive_1", 1620).ToList();

            var result = TiaIoAddressPlanner.Plan(rows, 100, 500, IoAddressPacking.Continuous);

            Assert.AreEqual(100, Find(result, "Drive_1", "PPO2/PCV4", "Input").ToAddress);
            Assert.AreEqual(108, Find(result, "Drive_1", "PPO2/PCD6", "Input").ToAddress);
            Assert.AreEqual(500, Find(result, "Drive_1", "PPO2/PCV4", "Output").ToAddress);
            Assert.AreEqual(508, Find(result, "Drive_1", "PPO2/PCD6", "Output").ToAddress);
        }

        [TestMethod]
        public void ContinuousPacksMixedRackWithoutGaps()
        {
            // ET200SP style rack: DI 1 byte, DQ 1 byte, AI 8 byte, AQ 4 byte.
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("ET200SP_1", "DI_8x24VDC", "Input", 10, 8, new[] { 2, 1 }),
                new IoAddressPlanRow("ET200SP_1", "DQ_8x24VDC", "Output", 10, 8, new[] { 3, 1 }),
                new IoAddressPlanRow("ET200SP_1", "AI_4xU", "Input", 20, 8 * Byte, new[] { 4, 1 }),
                new IoAddressPlanRow("ET200SP_1", "AQ_2xU", "Output", 20, 4 * Byte, new[] { 5, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 0, 0, IoAddressPacking.Continuous);

            Assert.AreEqual(0, Find(result, "ET200SP_1", "DI_8x24VDC", "Input").ToAddress);
            Assert.AreEqual(1, Find(result, "ET200SP_1", "AI_4xU", "Input").ToAddress);
            Assert.AreEqual(0, Find(result, "ET200SP_1", "DQ_8x24VDC", "Output").ToAddress);
            Assert.AreEqual(1, Find(result, "ET200SP_1", "AQ_2xU", "Output").ToAddress);
            Assert.AreEqual(9, result.NextInputAddress);
            Assert.AreEqual(5, result.NextOutputAddress);
        }

        [TestMethod]
        public void PerStationAlignedSharesOneBasePerStationAndUsesLargerDirection()
        {
            var rows = new List<IoAddressPlanRow>
            {
                // Station A: 4 byte input, 12 byte output -> block size 12.
                new IoAddressPlanRow("A", "AI", "Input", 100, 4 * Byte, new[] { 1, 1 }),
                new IoAddressPlanRow("A", "AQ", "Output", 100, 12 * Byte, new[] { 2, 1 }),
                new IoAddressPlanRow("B", "AI", "Input", 200, 6 * Byte, new[] { 1, 1 }),
                new IoAddressPlanRow("B", "AQ", "Output", 200, 2 * Byte, new[] { 2, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 1000, 1000, IoAddressPacking.PerStationAligned);

            Assert.AreEqual(1000, Find(result, "A", "AI", "Input").ToAddress);
            Assert.AreEqual(1000, Find(result, "A", "AQ", "Output").ToAddress);
            Assert.AreEqual(1012, Find(result, "B", "AI", "Input").ToAddress);
            Assert.AreEqual(1012, Find(result, "B", "AQ", "Output").ToAddress);
            Assert.AreEqual(1018, result.NextInputAddress);
        }

        [TestMethod]
        public void BitLengthsRoundUpToFullBytes()
        {
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("S", "DI_4x", "Input", 0, 4, new[] { 1, 1 }),
                new IoAddressPlanRow("S", "DI_8x", "Input", 1, 8, new[] { 2, 1 }),
                new IoAddressPlanRow("S", "DI_16x", "Input", 2, 16, new[] { 3, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 50, 50, IoAddressPacking.Continuous);

            Assert.AreEqual(50, Find(result, "S", "DI_4x", "Input").ToAddress);
            Assert.AreEqual(51, Find(result, "S", "DI_8x", "Input").ToAddress);
            Assert.AreEqual(52, Find(result, "S", "DI_16x", "Input").ToAddress);
            Assert.AreEqual(54, result.NextInputAddress);
        }

        [TestMethod]
        public void StationOrderFollowsCurrentAddressesNotInputOrder()
        {
            var rows = DriveRows("Zeta", 1700)
                .Concat(DriveRows("Alpha", 1900))
                .Concat(DriveRows("Mid", 1500))
                .ToList();

            var result = TiaIoAddressPlanner.Plan(rows, 0, 0, IoAddressPacking.Continuous);

            Assert.AreEqual(0, Find(result, "Mid", "PPO2/PCV4", "Input").ToAddress);
            Assert.AreEqual(20, Find(result, "Zeta", "PPO2/PCV4", "Input").ToAddress);
            Assert.AreEqual(40, Find(result, "Alpha", "PPO2/PCV4", "Input").ToAddress);
        }

        [TestMethod]
        public void ModuleOrderFallsBackToSlotChainWhenAddressesTie()
        {
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("S", "SlotTen", "Input", 0, Byte, new[] { 10, 1 }),
                new IoAddressPlanRow("S", "SlotThree", "Input", 0, Byte, new[] { 3, 1 }),
                new IoAddressPlanRow("S", "SlotOne", "Input", 0, Byte, new[] { 1, 1 }),
                new IoAddressPlanRow("S", "SlotTwo", "Input", 0, Byte, new[] { 2, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 700, 700, IoAddressPacking.Continuous);

            Assert.AreEqual(700, Find(result, "S", "SlotOne", "Input").ToAddress);
            Assert.AreEqual(701, Find(result, "S", "SlotTwo", "Input").ToAddress);
            Assert.AreEqual(702, Find(result, "S", "SlotThree", "Input").ToAddress);
            Assert.AreEqual(703, Find(result, "S", "SlotTen", "Input").ToAddress);
        }

        [TestMethod]
        public void ForeignReservationOverlapIsReported()
        {
            var rows = DriveRows("Drive_1", 1620).ToList();
            var reservations = new[]
            {
                new IoAddressReservation("OtherStation/DI", "Input", 1205, 4)
            };

            var result = TiaIoAddressPlanner.Plan(rows, 1200, 1200, IoAddressPacking.Continuous, reservations);

            Assert.IsTrue(result.HasConflicts);
            StringAssert.Contains(string.Join(" | ", result.Conflicts), "OtherStation/DI");
        }

        [TestMethod]
        public void ForeignReservationOfOtherDirectionDoesNotConflict()
        {
            var rows = DriveRows("Drive_1", 1620).ToList();
            var reservations = new[]
            {
                new IoAddressReservation("OtherStation/DQ", "Output", 5000, 4),
                new IoAddressReservation("OtherStation/DI", "Input", 1220, 4)
            };

            var result = TiaIoAddressPlanner.Plan(rows, 1200, 1200, IoAddressPacking.Continuous, reservations);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
        }

        [TestMethod]
        public void RowsMovingDownAreWrittenFromTheLowestTargetUpwards()
        {
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("S", "M1", "Input", 100, 100 * Byte, new[] { 1, 1 }),
                new IoAddressPlanRow("S", "M2", "Input", 200, 100 * Byte, new[] { 2, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 0, 0, IoAddressPacking.Continuous);

            var changes = result.Steps.Where(s => s.IsChange).ToList();
            Assert.AreEqual(2, changes.Count);
            Assert.AreEqual("M1", changes[0].Row.ModulePath, "Lower target must be written first when moving down.");
            Assert.AreEqual("M2", changes[1].Row.ModulePath);
        }

        [TestMethod]
        public void RowsMovingUpAreWrittenFromTheHighestTargetDownwards()
        {
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("S", "M1", "Input", 0, 100 * Byte, new[] { 1, 1 }),
                new IoAddressPlanRow("S", "M2", "Input", 100, 100 * Byte, new[] { 2, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 500, 500, IoAddressPacking.Continuous);

            var changes = result.Steps.Where(s => s.IsChange).ToList();
            Assert.AreEqual(2, changes.Count);
            Assert.AreEqual("M2", changes[0].Row.ModulePath, "Higher target must be written first when moving up.");
            Assert.AreEqual("M1", changes[1].Row.ModulePath);
        }

        [TestMethod]
        public void RowsAlreadyOnTargetAreNotMarkedAsChange()
        {
            var rows = DriveRows("Drive_1", 1200).ToList();

            var result = TiaIoAddressPlanner.Plan(rows, 1200, 1200, IoAddressPacking.Continuous);

            Assert.AreEqual(4, result.Steps.Count);
            Assert.AreEqual(0, result.Steps.Count(s => s.IsChange));
        }

        [TestMethod]
        public void PlannedRangesNeverOverlapEachOther()
        {
            var rows = Enumerable.Range(0, 20)
                .SelectMany(i => DriveRows("Drive_" + i.ToString("D2"), 1620 + (i * 20)))
                .ToList();

            var result = TiaIoAddressPlanner.Plan(rows, 1200, 1200, IoAddressPacking.Continuous);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            Assert.AreEqual(80, result.Steps.Count);
            Assert.AreEqual(1600, result.NextInputAddress);
        }

        [TestMethod]
        public void TryParsePackingRequiresAnExplicitValue()
        {
            Assert.IsFalse(TiaIoAddressPlanner.TryParsePacking(null, out _, out var error));
            StringAssert.Contains(error, "packing is required");

            Assert.IsFalse(TiaIoAddressPlanner.TryParsePacking("   ", out _, out _));
            Assert.IsFalse(TiaIoAddressPlanner.TryParsePacking("compact", out _, out var unknown));
            StringAssert.Contains(unknown, "continuous");
        }

        [TestMethod]
        public void TryParsePackingAcceptsBothStrategiesCaseInsensitively()
        {
            Assert.IsTrue(TiaIoAddressPlanner.TryParsePacking("CONTINUOUS", out var a, out _));
            Assert.AreEqual(IoAddressPacking.Continuous, a);

            Assert.IsTrue(TiaIoAddressPlanner.TryParsePacking("perStationAligned", out var b, out _));
            Assert.AreEqual(IoAddressPacking.PerStationAligned, b);

            Assert.IsTrue(TiaIoAddressPlanner.TryParsePacking("per_station_aligned", out var c, out _));
            Assert.AreEqual(IoAddressPacking.PerStationAligned, c);
        }

        [TestMethod]
        [ExpectedException(typeof(System.ArgumentException))]
        public void DiagnosisRowsAreRejectedByThePlanner()
        {
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("S", "Interface", "Diagnosis", -1, 0, new[] { 0 })
            };

            TiaIoAddressPlanner.Plan(rows, 0, 0, IoAddressPacking.Continuous);
        }

        [TestMethod]
        [ExpectedException(typeof(System.ArgumentException))]
        public void NegativeStartAddressIsRejected()
        {
            TiaIoAddressPlanner.Plan(DriveRows("S", 0).ToList(), -1, 0, IoAddressPacking.Continuous);
        }

        [TestMethod]
        public void ContinuousPlacesFModulesAsUnitOnOneStartAddress()
        {
            // Live V21 (pump test run): F-modules keep input and output on one start address; setting the input moves both.
            var rows = new List<IoAddressPlanRow>
            {
                new IoAddressPlanRow("ET", "DI_1/DI_1", "Input", 0, 1 * Byte, new[] { 1, 1 }),
                new IoAddressPlanRow("ET", "DI_2/DI_2", "Input", 1, 1 * Byte, new[] { 2, 1 }),
                new IoAddressPlanRow("ET", "DQ_1/DQ_1", "Output", 0, 1 * Byte, new[] { 3, 1 }),
                new IoAddressPlanRow("ET", "F-DI_1/F-DI_1", "Input", 2, 7 * Byte, new[] { 5, 1 }, sharesStartAddress: true),
                new IoAddressPlanRow("ET", "F-DI_1/F-DI_1", "Output", 2, 5 * Byte, new[] { 5, 1 }, sharesStartAddress: true),
                new IoAddressPlanRow("ET", "F-DQ_1/F-DQ_1", "Input", 9, 6 * Byte, new[] { 7, 1 }, sharesStartAddress: true),
                new IoAddressPlanRow("ET", "F-DQ_1/F-DQ_1", "Output", 9, 6 * Byte, new[] { 7, 1 }, sharesStartAddress: true),
                new IoAddressPlanRow("ET", "AI_1/AI_1", "Input", 30, 8 * Byte, new[] { 10, 1 })
            };

            var result = TiaIoAddressPlanner.Plan(rows, 0, 0, IoAddressPacking.Continuous, alignWords: true);

            Assert.IsFalse(result.HasConflicts, string.Join(" | ", result.Conflicts));
            var fdiIn = Find(result, "ET", "F-DI_1/F-DI_1", "Input");
            var fdiOut = Find(result, "ET", "F-DI_1/F-DI_1", "Output");
            Assert.AreEqual(fdiIn.ToAddress, fdiOut.ToAddress, "F-DI input and output share one start.");
            Assert.AreEqual(2, fdiIn.ToAddress, "max(input cursor 2, output cursor 1)");
            Assert.IsTrue(fdiOut.FollowsCoupledRow);
            Assert.IsFalse(fdiIn.FollowsCoupledRow);
            Assert.AreEqual(9, Find(result, "ET", "F-DQ_1/F-DQ_1", "Input").ToAddress, "after F-DI input 2..8");
            Assert.AreEqual(9, Find(result, "ET", "F-DQ_1/F-DQ_1", "Output").ToAddress);
            Assert.AreEqual(16, Find(result, "ET", "AI_1/AI_1", "Input").ToAddress, "word aligned after F-DQ input 9..14");
        }

        [TestMethod]
        public void GsdModulesWithEqualStartsStayIndependent()
        {
            var result = TiaIoAddressPlanner.Plan(DriveRows("Drive_1", 1620).ToList(), 100, 500, IoAddressPacking.Continuous);
            Assert.IsFalse(result.Steps.Any(s => s.FollowsCoupledRow), "Only F-modules are coupled.");
        }
    }
}
