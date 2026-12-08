// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>How <see cref="TiaIoAddressPlanner"/> distributes input and output ranges over stations.</summary>
    public enum IoAddressPacking
    {
        /// <summary>Input and output each run on their own gap-free counter.</summary>
        Continuous,

        /// <summary>Input and output of one station share a base address; the block size is the larger direction.</summary>
        PerStationAligned
    }

    /// <summary>One assignable I/O address row, decoupled from Openness so the planner stays unit testable.</summary>
    public sealed class IoAddressPlanRow
    {
        public IoAddressPlanRow(
            string stationKey,
            string modulePath,
            string ioType,
            int currentStartAddress,
            int lengthBits,
            int[] slotPath = null,
            object tag = null,
            bool sharesStartAddress = false)
        {
            SharesStartAddress = sharesStartAddress;
            StationKey = stationKey ?? string.Empty;
            ModulePath = modulePath ?? string.Empty;
            IoType = ioType ?? string.Empty;
            CurrentStartAddress = currentStartAddress;
            LengthBits = lengthBits;
            SlotKey = BuildSlotKey(slotPath);
            Tag = tag;
        }

        /// <summary>
        /// Position numbers from the rack module down to the address carrier, zero padded for ordinal compare.
        /// A submodule reports PositionNumber 1 regardless of its slot, so only the whole chain identifies the slot.
        /// </summary>
        private static string BuildSlotKey(int[] slotPath)
        {
            if (slotPath == null || slotPath.Length == 0)
            {
                return string.Empty;
            }

            var parts = new string[slotPath.Length];
            for (var i = 0; i < slotPath.Length; i++)
            {
                parts[i] = slotPath[i].ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            }

            return string.Join("/", parts);
        }

        public string StationKey { get; }

        public string ModulePath { get; }

        /// <summary>Input or Output; other values are rejected by the planner.</summary>
        public string IoType { get; }

        public int CurrentStartAddress { get; }

        public int LengthBits { get; }

        /// <summary>Slot chain of the module, see BuildSlotKey; empty when unknown.</summary>
        public string SlotKey { get; }

        /// <summary>
        /// F-module: TIA keeps input and output on one start address and moves both when one is set (live V21), so the
        /// planner places them as a unit.
        /// </summary>
        public bool SharesStartAddress { get; }

        /// <summary>Opaque payload the caller uses to map a step back to its Openness Address object.</summary>
        public object Tag { get; }

        /// <summary>Byte length, rounded up so bit-oriented modules (DI 8x) occupy a full byte.</summary>
        public int LengthBytes => (LengthBits + 7) / 8;
    }

    /// <summary>An address range that is occupied by modules outside the current assignment.</summary>
    public sealed class IoAddressReservation
    {
        public IoAddressReservation(string owner, string ioType, int startAddress, int lengthBytes)
        {
            Owner = owner ?? string.Empty;
            IoType = ioType ?? string.Empty;
            StartAddress = startAddress;
            LengthBytes = lengthBytes;
        }

        public string Owner { get; }

        public string IoType { get; }

        public int StartAddress { get; }

        public int LengthBytes { get; }
    }

    /// <summary>A single StartAddress change; the planner emits these in a collision-free write order.</summary>
    public sealed class IoAddressPlanStep
    {
        public IoAddressPlanStep(IoAddressPlanRow row, int toAddress, bool followsCoupledRow = false)
        {
            Row = row;
            ToAddress = toAddress;
            FollowsCoupledRow = followsCoupledRow;
        }

        /// <summary>
        /// True for the output row of a module whose input and output share one start address (F-modules): TIA moves it
        /// together with the input row, so it is verified but never written on its own.
        /// </summary>
        public bool FollowsCoupledRow { get; }

        public IoAddressPlanRow Row { get; }

        public int ToAddress { get; }

        public int FromAddress => Row.CurrentStartAddress;

        public bool IsChange => ToAddress != Row.CurrentStartAddress;
    }

    /// <summary>Outcome of <see cref="TiaIoAddressPlanner.Plan"/>.</summary>
    public sealed class IoAddressPlanResult
    {
        public IoAddressPlanResult(
            List<IoAddressPlanStep> steps,
            List<string> conflicts,
            int nextInputAddress,
            int nextOutputAddress)
        {
            Steps = steps ?? new List<IoAddressPlanStep>();
            Conflicts = conflicts ?? new List<string>();
            NextInputAddress = nextInputAddress;
            NextOutputAddress = nextOutputAddress;
        }

        /// <summary>All rows in planned order, including unchanged ones.</summary>
        public List<IoAddressPlanStep> Steps { get; }

        /// <summary>Human readable overlap descriptions; a non-empty list means the plan must not be written.</summary>
        public List<string> Conflicts { get; }

        public int NextInputAddress { get; }

        public int NextOutputAddress { get; }

        public bool HasConflicts => Conflicts.Count > 0;
    }

    /// <summary>
    /// Computes consecutive I/O start addresses for stations and returns them in an order that never
    /// produces a temporary overlap while writing.
    /// </summary>
    public static class TiaIoAddressPlanner
    {
        public const string IoTypeInput = "Input";
        public const string IoTypeOutput = "Output";

        /// <summary>Parses the packing argument; there is deliberately no default because the two strategies differ visibly.</summary>
        public static bool TryParsePacking(string raw, out IoAddressPacking packing, out string error)
        {
            packing = IoAddressPacking.Continuous;
            error = null;
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                error = "packing is required: continuous (separate gap-free input and output counters) "
                    + "or perStationAligned (input and output share one base address per station).";
                return false;
            }

            if (string.Equals(value, "continuous", StringComparison.OrdinalIgnoreCase))
            {
                packing = IoAddressPacking.Continuous;
                return true;
            }

            if (string.Equals(value, "perStationAligned", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "per_station_aligned", StringComparison.OrdinalIgnoreCase))
            {
                packing = IoAddressPacking.PerStationAligned;
                return true;
            }

            error = "packing must be continuous or perStationAligned, got: " + value;
            return false;
        }

        public static bool IsAssignableIoType(string ioType)
        {
            return string.Equals(ioType, IoTypeInput, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ioType, IoTypeOutput, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Builds the assignment plan. Station order follows the current lowest start address so an existing
        /// physical sequence (rack slots, PROFINET station order) is preserved.
        /// </summary>
        public static IoAddressPlanResult Plan(
            IEnumerable<IoAddressPlanRow> rows,
            int inputStartAddress,
            int outputStartAddress,
            IoAddressPacking packing,
            IEnumerable<IoAddressReservation> foreignReservations = null,
            bool alignWords = false)
        {
            if (rows == null)
            {
                throw new ArgumentNullException(nameof(rows));
            }

            if (inputStartAddress < 0 || outputStartAddress < 0)
            {
                throw new ArgumentException("Start addresses must not be negative.");
            }

            var stations = GroupByStation(rows);
            var steps = new List<IoAddressPlanStep>();
            var inputCursor = inputStartAddress;
            var outputCursor = outputStartAddress;

            foreach (var station in stations)
            {
                if (packing == IoAddressPacking.PerStationAligned)
                {
                    // Both directions restart on the same base, the block spans the larger one.
                    var stationBase = Math.Max(inputCursor, outputCursor);
                    inputCursor = stationBase;
                    outputCursor = stationBase;
                }

                AppendStation(steps, station.Rows, ref inputCursor, ref outputCursor, alignWords);
                if (packing == IoAddressPacking.PerStationAligned)
                {
                    var next = Math.Max(inputCursor, outputCursor);
                    inputCursor = next;
                    outputCursor = next;
                }
            }

            var conflicts = FindConflicts(steps, foreignReservations);
            return new IoAddressPlanResult(OrderForSafeWrite(steps), conflicts, inputCursor, outputCursor);
        }

        /// <summary>
        /// Assigns the rows of one station in slot order. A module whose input and output rows currently share one start
        /// address and are flagged SharesStartAddress (F-modules: TIA moves both together, live V21) is placed as a unit on max(input, output cursor).
        /// </summary>
        private static void AppendStation(
            List<IoAddressPlanStep> steps,
            List<IoAddressPlanRow> stationRows,
            ref int inputCursor,
            ref int outputCursor,
            bool alignWords)
        {
            var coupled = FindCoupledPairs(stationRows);
            var placed = new HashSet<IoAddressPlanRow>();
            foreach (var row in stationRows)
            {
                if (placed.Contains(row))
                {
                    continue;
                }

                if (coupled.TryGetValue(row, out var partner))
                {
                    var input = string.Equals(row.IoType, IoTypeInput, StringComparison.OrdinalIgnoreCase) ? row : partner;
                    var output = ReferenceEquals(input, row) ? partner : row;
                    // F-modules are byte structured (PROFIsafe frames) and stay tightly packed, also with alignWords.
                    var start = Math.Max(inputCursor, outputCursor);

                    steps.Add(new IoAddressPlanStep(input, start));
                    steps.Add(new IoAddressPlanStep(output, start, followsCoupledRow: true));
                    placed.Add(input);
                    placed.Add(output);
                    inputCursor = start + input.LengthBytes;
                    outputCursor = start + output.LengthBytes;
                    continue;
                }

                var isInput = string.Equals(row.IoType, IoTypeInput, StringComparison.OrdinalIgnoreCase);
                var cursor = isInput ? inputCursor : outputCursor;

                // Word-structured data (analog channels: an even number of bytes) starts on an even byte, e.g. %IW28 instead of
                // %IW27; byte-structured modules such as F-modules (5 or 7 bytes) stay tightly packed.
                if (alignWords && row.LengthBytes >= 2 && row.LengthBytes % 2 == 0 && cursor % 2 != 0)
                {
                    cursor++;
                }

                steps.Add(new IoAddressPlanStep(row, cursor));
                placed.Add(row);
                if (isInput)
                {
                    inputCursor = cursor + row.LengthBytes;
                }
                else
                {
                    outputCursor = cursor + row.LengthBytes;
                }
            }
        }

        /// <summary>Input and output rows of the same F-module (path and slot) that start on the same address, both ways.</summary>
        private static Dictionary<IoAddressPlanRow, IoAddressPlanRow> FindCoupledPairs(List<IoAddressPlanRow> stationRows)
        {
            var pairs = new Dictionary<IoAddressPlanRow, IoAddressPlanRow>();
            foreach (var input in stationRows)
            {
                if (!string.Equals(input.IoType, IoTypeInput, StringComparison.OrdinalIgnoreCase) || pairs.ContainsKey(input))
                {
                    continue;
                }

                foreach (var output in stationRows)
                {
                    if (string.Equals(output.IoType, IoTypeOutput, StringComparison.OrdinalIgnoreCase)
                        && input.SharesStartAddress && output.SharesStartAddress
                        && !pairs.ContainsKey(output)
                        && string.Equals(output.ModulePath, input.ModulePath, StringComparison.Ordinal)
                        && string.Equals(output.SlotKey, input.SlotKey, StringComparison.Ordinal)
                        && output.CurrentStartAddress == input.CurrentStartAddress)
                    {
                        pairs[input] = output;
                        pairs[output] = input;
                        break;
                    }
                }
            }

            return pairs;
        }

        private sealed class StationGroup
        {
            public string Key;
            public int MinCurrentStart;
            public List<IoAddressPlanRow> Rows;
        }

        private static List<StationGroup> GroupByStation(IEnumerable<IoAddressPlanRow> rows)
        {
            var byStation = new Dictionary<string, StationGroup>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (row == null)
                {
                    continue;
                }

                if (!IsAssignableIoType(row.IoType))
                {
                    throw new ArgumentException(
                        "Only Input and Output rows can be assigned, got IoType=" + row.IoType
                        + " on " + row.StationKey + "/" + row.ModulePath + ".");
                }

                if (!byStation.TryGetValue(row.StationKey, out var group))
                {
                    group = new StationGroup
                    {
                        Key = row.StationKey,
                        MinCurrentStart = int.MaxValue,
                        Rows = new List<IoAddressPlanRow>()
                    };
                    byStation[row.StationKey] = group;
                }

                group.Rows.Add(row);
                if (row.CurrentStartAddress >= 0 && row.CurrentStartAddress < group.MinCurrentStart)
                {
                    group.MinCurrentStart = row.CurrentStartAddress;
                }
            }

            var stations = new List<StationGroup>(byStation.Values);
            stations.Sort((a, b) =>
            {
                var c = a.MinCurrentStart.CompareTo(b.MinCurrentStart);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });

            foreach (var station in stations)
            {
                station.Rows.Sort(CompareRowsWithinStation);
            }

            return stations;
        }

        private static int CompareRowsWithinStation(IoAddressPlanRow a, IoAddressPlanRow b)
        {
            var c = a.CurrentStartAddress.CompareTo(b.CurrentStartAddress);
            if (c != 0)
            {
                return c;
            }

            c = string.CompareOrdinal(a.SlotKey, b.SlotKey);
            return c != 0 ? c : string.CompareOrdinal(a.ModulePath, b.ModulePath);
        }

        private static List<string> FindConflicts(
            List<IoAddressPlanStep> steps,
            IEnumerable<IoAddressReservation> foreignReservations)
        {
            var conflicts = new List<string>();

            for (var i = 0; i < steps.Count; i++)
            {
                for (var j = i + 1; j < steps.Count; j++)
                {
                    var a = steps[i];
                    var b = steps[j];
                    if (!string.Equals(a.Row.IoType, b.Row.IoType, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Overlaps(a.ToAddress, a.Row.LengthBytes, b.ToAddress, b.Row.LengthBytes))
                    {
                        conflicts.Add(
                            "Planned " + a.Row.IoType + " ranges overlap: "
                            + Describe(a) + " and " + Describe(b) + ".");
                    }
                }
            }

            if (foreignReservations == null)
            {
                return conflicts;
            }

            foreach (var reservation in foreignReservations)
            {
                if (reservation == null || reservation.LengthBytes <= 0)
                {
                    continue;
                }

                foreach (var step in steps)
                {
                    if (!string.Equals(step.Row.IoType, reservation.IoType, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Overlaps(step.ToAddress, step.Row.LengthBytes, reservation.StartAddress, reservation.LengthBytes))
                    {
                        conflicts.Add(
                            "Planned " + Describe(step) + " collides with " + reservation.Owner
                            + " (" + reservation.IoType + " " + reservation.StartAddress + ".."
                            + (reservation.StartAddress + reservation.LengthBytes - 1) + ").");
                    }
                }
            }

            return conflicts;
        }

        private static string Describe(IoAddressPlanStep step)
        {
            var end = step.ToAddress + step.Row.LengthBytes - 1;
            return step.Row.StationKey + "/" + step.Row.ModulePath + " " + step.ToAddress + ".." + end;
        }

        private static bool Overlaps(int startA, int lengthA, int startB, int lengthB)
        {
            if (lengthA <= 0 || lengthB <= 0)
            {
                return false;
            }

            return startA < startB + lengthB && startB < startA + lengthA;
        }

        /// <summary>
        /// Orders the writes so no intermediate state overlaps: rows moving down are written from the lowest
        /// target upwards, rows moving up from the highest target downwards. Unchanged rows keep plan order.
        /// </summary>
        private static List<IoAddressPlanStep> OrderForSafeWrite(List<IoAddressPlanStep> steps)
        {
            var movingDown = new List<IoAddressPlanStep>();
            var movingUp = new List<IoAddressPlanStep>();
            var unchanged = new List<IoAddressPlanStep>();

            foreach (var step in steps)
            {
                if (!step.IsChange)
                {
                    unchanged.Add(step);
                }
                else if (step.ToAddress < step.FromAddress)
                {
                    movingDown.Add(step);
                }
                else
                {
                    movingUp.Add(step);
                }
            }

            movingDown.Sort((a, b) => a.ToAddress.CompareTo(b.ToAddress));
            movingUp.Sort((a, b) => b.ToAddress.CompareTo(a.ToAddress));

            var ordered = new List<IoAddressPlanStep>(steps.Count);
            ordered.AddRange(movingDown);
            ordered.AddRange(movingUp);
            ordered.AddRange(unchanged);
            return ordered;
        }
    }
}
