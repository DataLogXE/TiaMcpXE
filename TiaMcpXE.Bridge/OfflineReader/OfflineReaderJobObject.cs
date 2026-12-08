// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// A Windows Job Object for one OfflineReader process. JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE makes Windows end the
    /// process when the last handle of the job closes: on <see cref="Dispose"/> and also when this host process ends in
    /// any way (exit, crash, kill), because Windows then closes its handles. The job also limits the memory of the
    /// process and suppresses the Windows error dialog for a fault in it.
    /// </summary>
    internal sealed class OfflineReaderJobObject : IDisposable
    {
        private const int JobObjectExtendedLimitInformation = 9;
        private const uint LimitJobMemory = 0x00000200;
        private const uint LimitDieOnUnhandledException = 0x00000400;
        private const uint LimitKillOnJobClose = 0x00002000;

        private readonly SafeJobHandle _handle;

        private OfflineReaderJobObject(SafeJobHandle handle)
        {
            _handle = handle;
        }

        /// <summary>Creates the job; <paramref name="memoryLimitBytes"/> 0 sets no memory limit.</summary>
        public static OfflineReaderJobObject Create(long memoryLimitBytes)
        {
            var handle = CreateJobObject(IntPtr.Zero, null);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error, "CreateJobObject failed.");
            }

            var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            limits.BasicLimitInformation.LimitFlags = LimitKillOnJobClose | LimitDieOnUnhandledException;
            if (memoryLimitBytes > 0)
            {
                limits.BasicLimitInformation.LimitFlags |= LimitJobMemory;
                limits.JobMemoryLimit = new UIntPtr((ulong)memoryLimitBytes);
            }

            var size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(limits, buffer, false);
                if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, buffer, (uint)size))
                {
                    var error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    throw new Win32Exception(error, "SetInformationJobObject failed.");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return new OfflineReaderJobObject(handle);
        }

        /// <summary>Puts the process into the job; from then on it ends with the job.</summary>
        public void Assign(IntPtr processHandle)
        {
            if (!AssignProcessToJobObject(_handle, processHandle))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "AssignProcessToJobObject failed.");
            }
        }

        /// <summary>Ends every process of the job at once. Returns false when the job is already closed or Windows refuses.</summary>
        public bool Terminate(uint exitCode)
        {
            return !_handle.IsClosed && !_handle.IsInvalid && TerminateJobObject(_handle, exitCode);
        }

        /// <summary>Highest memory use of the job so far in bytes; 0 when Windows does not report it.</summary>
        public long PeakMemoryBytes
        {
            get
            {
                if (_handle.IsClosed || _handle.IsInvalid)
                {
                    return 0;
                }

                var size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    if (!QueryInformationJobObject(_handle, JobObjectExtendedLimitInformation, buffer, (uint)size, IntPtr.Zero))
                    {
                        return 0;
                    }

                    var limits = (JOBOBJECT_EXTENDED_LIMIT_INFORMATION)Marshal.PtrToStructure(buffer, typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                    return (long)limits.PeakJobMemoryUsed.ToUInt64();
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        public void Dispose()
        {
            _handle.Dispose();
        }

        private sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private SafeJobHandle()
                : base(true)
            {
            }

            protected override bool ReleaseHandle()
            {
                return CloseHandle(handle);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeJobHandle CreateJobObject(IntPtr jobAttributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(SafeJobHandle job, int infoClass, IntPtr info, uint infoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryInformationJobObject(SafeJobHandle job, int infoClass, IntPtr info, uint infoLength, IntPtr returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(SafeJobHandle job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObject(SafeJobHandle job, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
