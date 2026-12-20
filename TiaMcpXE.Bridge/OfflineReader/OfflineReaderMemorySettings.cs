// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace TiaMcpXE.Bridge
{
    /// <summary>The memory limit of one offline reader process and where it comes from.</summary>
    public sealed class OfflineReaderMemoryLimit
    {
        public const string SourceEnvironment = "environment";
        public const string SourceDefault = "default";

        public OfflineReaderMemoryLimit(int megabytes, string source, string warning = null)
        {
            Megabytes = megabytes;
            Source = source;
            Warning = warning;
        }

        public int Megabytes { get; }

        public long Bytes => Megabytes * 1024L * 1024L;

        /// <summary><see cref="SourceEnvironment"/> or <see cref="SourceDefault"/>.</summary>
        public string Source { get; }

        /// <summary>Why the value of the variable was ignored; null when it was not.</summary>
        public string Warning { get; }
    }

    /// <summary>
    /// Memory limit of the offline reader (TiaProjectFile, TiaPlcOnline): the environment variable <see cref="Variable"/>
    /// (MB) of the server process, else <see cref="DefaultMegabytes"/>: three quarters of the installed memory, at least
    /// 4 GB and at most 16 GB. Large projects need 2 to 4 GB at the peak, so the earlier fixed 4 GB was too tight; the
    /// limit guards the PC against a runaway read, it is no budget.
    /// </summary>
    public static class OfflineReaderMemorySettings
    {
        public const string Variable = "TIAMCPXE_OFFLINE_READER_MEMORY_MB";

        /// <summary>Smallest limit the variable accepts.</summary>
        public const int MinimumMegabytes = 1024;

        /// <summary>Largest limit the variable accepts.</summary>
        public const int MaximumMegabytes = 256 * 1024;

        public const int DefaultFloorMegabytes = 4096;
        public const int DefaultCeilingMegabytes = 16384;

        private static readonly Lazy<long> Installed = new Lazy<long>(ReadInstalledMemory);

        /// <summary>Installed physical memory in bytes; 0 when Windows does not report it.</summary>
        public static long InstalledMemoryBytes => Installed.Value;

        public static int InstalledMemoryMegabytes => (int)Math.Min(int.MaxValue, InstalledMemoryBytes / (1024 * 1024));

        /// <summary>The automatic limit for this PC.</summary>
        public static int DefaultMegabytes => DefaultFor(InstalledMemoryBytes);

        /// <summary>Three quarters of <paramref name="installedBytes"/> in steps of 512 MB, within 4 to 16 GB; 4 GB when unknown.</summary>
        public static int DefaultFor(long installedBytes)
        {
            if (installedBytes <= 0)
            {
                return DefaultFloorMegabytes;
            }

            var share = installedBytes / 4 * 3 / (1024 * 1024);
            share -= share % 512;
            return (int)Math.Max(DefaultFloorMegabytes, Math.Min(DefaultCeilingMegabytes, share));
        }

        /// <summary>The limit that applies now: variable, else default.</summary>
        public static OfflineReaderMemoryLimit Resolve()
        {
            return Resolve(Environment.GetEnvironmentVariable(Variable));
        }

        internal static OfflineReaderMemoryLimit Resolve(string variableValue)
        {
            string warning = null;
            if (!string.IsNullOrWhiteSpace(variableValue))
            {
                if (TryParse(variableValue, out var fromVariable, out var reason))
                {
                    return new OfflineReaderMemoryLimit(fromVariable, OfflineReaderMemoryLimit.SourceEnvironment);
                }

                warning = Variable + "=" + variableValue.Trim() + " was ignored: " + reason;
            }

            return new OfflineReaderMemoryLimit(DefaultMegabytes, OfflineReaderMemoryLimit.SourceDefault, warning);
        }

        internal static bool TryParse(string text, out int megabytes, out string reason)
        {
            megabytes = 0;
            if (!int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                reason = "not a whole number of MB.";
                return false;
            }

            if (value < MinimumMegabytes || value > MaximumMegabytes)
            {
                reason = "outside " + MinimumMegabytes + " to " + MaximumMegabytes + " MB.";
                return false;
            }

            megabytes = value;
            reason = null;
            return true;
        }

        private static long ReadInstalledMemory()
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            return GlobalMemoryStatusEx(ref status) ? (long)Math.Min(long.MaxValue, status.ullTotalPhys) : 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
    }
}
