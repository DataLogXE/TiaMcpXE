// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>One occupied address block, decoupled from Openness so the analyzer stays unit testable.</summary>
    public sealed class IoAddressSpaceEntry
    {
        public IoAddressSpaceEntry(string ioType, int startAddress, int lengthBytes, string owner = null)
        {
            IoType = ioType ?? string.Empty;
            StartAddress = startAddress;
            LengthBytes = lengthBytes;
            Owner = owner ?? string.Empty;
        }

        public string IoType { get; }

        public int StartAddress { get; }

        public int LengthBytes { get; }

        /// <summary>Human readable owner used in overlap messages, typically station plus module path.</summary>
        public string Owner { get; }

        /// <summary>Last occupied byte; only meaningful for assignable entries.</summary>
        public int EndAddress => StartAddress + LengthBytes - 1;

        /// <summary>Diagnosis rows report StartAddress -1 and occupy no address space.</summary>
        public bool IsAssignable =>
            TiaIoAddressPlanner.IsAssignableIoType(IoType) && StartAddress >= 0 && LengthBytes > 0;
    }

    /// <summary>An unused byte range between two occupied blocks of one direction.</summary>
    public sealed class IoAddressSpaceGap
    {
        public IoAddressSpaceGap(int from, int to)
        {
            From = from;
            To = to;
        }

        public int From { get; }

        public int To { get; }

        public int SizeBytes => To - From + 1;
    }

    /// <summary>Two blocks of one direction claiming the same bytes; a consistent project has none.</summary>
    public sealed class IoAddressSpaceOverlap
    {
        public IoAddressSpaceOverlap(string firstOwner, string secondOwner, int from, int to)
        {
            FirstOwner = firstOwner ?? string.Empty;
            SecondOwner = secondOwner ?? string.Empty;
            From = from;
            To = to;
        }

        public string FirstOwner { get; }

        public string SecondOwner { get; }

        public int From { get; }

        public int To { get; }

        public int SizeBytes => To - From + 1;
    }

    /// <summary>Usage of one direction (input or output) of a CPU address space.</summary>
    public sealed class IoAddressSpaceDirection
    {
        public IoAddressSpaceDirection(
            string ioType,
            int rowCount,
            int usedBytes,
            int? firstAddress,
            int? lastAddress,
            int nextFreeAddress,
            List<IoAddressSpaceGap> gaps,
            List<IoAddressSpaceOverlap> overlaps)
        {
            IoType = ioType ?? string.Empty;
            RowCount = rowCount;
            UsedBytes = usedBytes;
            FirstAddress = firstAddress;
            LastAddress = lastAddress;
            NextFreeAddress = nextFreeAddress;
            Gaps = gaps ?? new List<IoAddressSpaceGap>();
            Overlaps = overlaps ?? new List<IoAddressSpaceOverlap>();
        }

        public string IoType { get; }

        public int RowCount { get; }

        /// <summary>Distinct occupied bytes; overlapping blocks are counted once.</summary>
        public int UsedBytes { get; }

        public int? FirstAddress { get; }

        public int? LastAddress { get; }

        /// <summary>First byte behind the last occupied block, so a caller can append without a collision.</summary>
        public int NextFreeAddress { get; }

        public List<IoAddressSpaceGap> Gaps { get; }

        public List<IoAddressSpaceOverlap> Overlaps { get; }
    }

    /// <summary>Both directions of one CPU address space.</summary>
    public sealed class IoAddressSpaceAnalysis
    {
        public IoAddressSpaceAnalysis(IoAddressSpaceDirection input, IoAddressSpaceDirection output)
        {
            Input = input;
            Output = output;
        }

        public IoAddressSpaceDirection Input { get; }

        public IoAddressSpaceDirection Output { get; }
    }

    /// <summary>
    /// Computes usage, gaps, overlaps and the next free address of a CPU peripheral address space.
    /// Pure logic without Openness types, mirroring <see cref="TiaIoAddressPlanner"/>, so it stays unit testable.
    /// </summary>
    public static class TiaIoAddressSpaceAnalyzer
    {
        public static IoAddressSpaceAnalysis Analyze(IEnumerable<IoAddressSpaceEntry> entries)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var input = new List<IoAddressSpaceEntry>();
            var output = new List<IoAddressSpaceEntry>();

            foreach (var entry in entries)
            {
                if (entry == null || !entry.IsAssignable)
                {
                    continue;
                }

                if (string.Equals(entry.IoType, TiaIoAddressPlanner.IoTypeInput, StringComparison.OrdinalIgnoreCase))
                {
                    input.Add(entry);
                }
                else
                {
                    output.Add(entry);
                }
            }

            return new IoAddressSpaceAnalysis(
                AnalyzeDirection(TiaIoAddressPlanner.IoTypeInput, input),
                AnalyzeDirection(TiaIoAddressPlanner.IoTypeOutput, output));
        }

        private static IoAddressSpaceDirection AnalyzeDirection(string ioType, List<IoAddressSpaceEntry> entries)
        {
            if (entries.Count == 0)
            {
                return new IoAddressSpaceDirection(ioType, 0, 0, null, null, 0, null, null);
            }

            entries.Sort(CompareEntries);

            var gaps = new List<IoAddressSpaceGap>();
            var overlaps = new List<IoAddressSpaceOverlap>();
            var usedBytes = 0;

            var blockStart = entries[0].StartAddress;
            var blockEnd = entries[0].EndAddress;
            var firstAddress = blockStart;

            for (var i = 1; i < entries.Count; i++)
            {
                var current = entries[i];

                // blockEnd is the farthest byte any earlier entry reaches, so it rules out overlaps cheaply.
                if (current.StartAddress <= blockEnd)
                {
                    for (var j = i - 1; j >= 0; j--)
                    {
                        var previous = entries[j];
                        if (previous.EndAddress < current.StartAddress)
                        {
                            continue;
                        }

                        overlaps.Add(new IoAddressSpaceOverlap(
                            previous.Owner,
                            current.Owner,
                            current.StartAddress,
                            Math.Min(previous.EndAddress, current.EndAddress)));
                    }
                }

                if (current.StartAddress > blockEnd + 1)
                {
                    usedBytes += blockEnd - blockStart + 1;
                    gaps.Add(new IoAddressSpaceGap(blockEnd + 1, current.StartAddress - 1));
                    blockStart = current.StartAddress;
                    blockEnd = current.EndAddress;
                    continue;
                }

                if (current.EndAddress > blockEnd)
                {
                    blockEnd = current.EndAddress;
                }
            }

            usedBytes += blockEnd - blockStart + 1;

            return new IoAddressSpaceDirection(
                ioType,
                entries.Count,
                usedBytes,
                firstAddress,
                blockEnd,
                blockEnd + 1,
                gaps,
                overlaps);
        }

        private static int CompareEntries(IoAddressSpaceEntry a, IoAddressSpaceEntry b)
        {
            var c = a.StartAddress.CompareTo(b.StartAddress);
            if (c != 0)
            {
                return c;
            }

            c = a.EndAddress.CompareTo(b.EndAddress);
            return c != 0 ? c : string.CompareOrdinal(a.Owner, b.Owner);
        }
    }
}
