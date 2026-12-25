// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Liveness and executable path of processes that may run with higher rights than this one (TIA Portal started
    /// elevated, or with UAC off). <see cref="Process.HasExited"/> opens the process with PROCESS_QUERY_INFORMATION, which Windows refuses
    /// there ("Access is denied"); waiting needs only SYNCHRONIZE, which it grants.
    /// </summary>
    internal static class ProcessLiveness
    {
        /// <summary>True when the process has ended. A process that cannot be opened at all exists and counts as running.</summary>
        public static bool HasExited(Process process)
        {
            try
            {
                return process.WaitForExit(0);
            }
            catch (Win32Exception)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        /// <summary>Path of the executable, also of a process with higher rights; null when it cannot be read.</summary>
        public static string ExecutablePath(int processId)
        {
            var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var path = new StringBuilder(32768);
                var length = path.Capacity;
                return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString(0, length) : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private const uint ProcessQueryLimitedInformation = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>True when a process with this id runs.</summary>
        public static bool IsRunning(int processId)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    return !HasExited(process);
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
