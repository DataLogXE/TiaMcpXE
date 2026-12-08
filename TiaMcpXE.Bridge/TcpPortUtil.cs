// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Resolves the owning process for a local TCP v4 port using GetExtendedTcpTable.
    /// </summary>
    public static class TcpPortUtil
    {
        private const int AfInet = 2; // AF_INET
        private const int TcpTableOwnerPidAll = 5; // TCP_TABLE_OWNER_PID_ALL
        private const int ErrorInsufficientBuffer = 122;
        private const int MibTcpStateListen = 2; // LISTEN
        private const int MaxRowsToScan = 10000;

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(
            IntPtr pTcpTable,
            ref int dwSize,
            bool bOrder,
            int ulAf,
            int tableClass,
            int reserved);

        [StructLayout(LayoutKind.Sequential)]
        private struct MibTcpRowOwnerPid
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public int owningProcessId;
        }

        private static readonly int RowSize = Marshal.SizeOf(typeof(MibTcpRowOwnerPid));

        /// <summary>Network-order port DWORD (MIB_TCPROW_OWNER_PID.dwLocalPort) to local port value.</summary>
        internal static ushort NtohPortMib(uint dw)
        {
            return (ushort)((dw & 0xFF) << 8 | (dw >> 8) & 0xFF);
        }

        /// <summary>dwLocalPort is typically network byte order; some stacks expose host order in the low 16 bits.</summary>
        private static bool PortEqualsMibLocalPort(ushort targetPort, uint localPortDword)
        {
            if (NtohPortMib(localPortDword) == targetPort)
            {
                return true;
            }

            if ((localPortDword & 0xFFFFu) == (uint)targetPort)
            {
                return true;
            }

            // High 16 bits only (defensive; rare)
            if (((localPortDword >> 16) & 0xFFFFu) == (uint)targetPort)
            {
                return true;
            }

            return false;
        }

        public static string FormatAddressInUseError(int port, string channelLabel, Exception original)
        {
            if (original == null)
            {
                throw new ArgumentNullException(nameof(original));
            }

            if (TryGetListenerOwner(port, out var pid, out var processName, out var exePath, out var hint))
            {
                var p = string.IsNullOrEmpty(processName) ? "?" : processName;
                return channelLabel
                    + " port "
                    + port
                    + " is already in use. Owner PID: "
                    + pid
                    + " ("
                    + p
                    + ")"
                    + (string.IsNullOrEmpty(exePath) ? string.Empty : " — " + exePath)
                    + ". Stopping the other process is usually the correct fix, for example: taskkill /PID "
                    + pid
                    + " /F"
                    + (string.IsNullOrEmpty(hint) ? string.Empty : "  (" + hint + ")")
                    + "  Original: "
                    + original.Message;
            }

            return channelLabel
                + " port "
                + port
                + " could not be bound. If another program still holds the port, use:  netstat -ano | findstr :"
                + port
                + "  and then:  taskkill /PID <pid> /F.  Original: "
                + original.Message;
        }

        /// <summary>
        /// Tries to find a LISTENing IPv4 socket for <paramref name="port"/> and returns the owning process.
        /// </summary>
        public static bool TryGetListenerOwner(
            int port,
            out int pid,
            out string processName,
            out string processExePath,
            out string additionalHint)
        {
            processName = null;
            processExePath = null;
            additionalHint = null;
            pid = 0;

            if (port is < 1 or > 65535)
            {
                return false;
            }

            if (!TryFindListenRow((ushort)port, out var foundPid))
            {
                return false;
            }

            pid = foundPid;

            try
            {
                var proc = Process.GetProcessById(pid);
                processName = proc.ProcessName;
                try
                {
                    var path = proc.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path))
                    {
                        processExePath = path;
                    }
                }
                catch
                {
                    // e.g. access denied: ignore path
                }
            }
            catch
            {
                additionalHint = "Table listed PID " + pid + " but the process is no longer running (you may be able to retry the server start).";
            }

            return true;
        }

        private static bool TryFindListenRow(ushort targetPort, out int listenPid)
        {
            listenPid = 0;

            if (!TryGetTcpTableBuffer(out var buffer, out var length))
            {
                return false;
            }

            try
            {
                if (length < 4)
                {
                    return false;
                }

                var num = (int)Marshal.ReadInt32(buffer);
                if (num is < 0 or > MaxRowsToScan)
                {
                    return false;
                }

                for (var i = 0; i < num; i++)
                {
                    var o = 4L + (long)(i * RowSize);
                    if (4 + (i + 1) * (long)RowSize > (long)length)
                    {
                        break;
                    }

                    var row = (MibTcpRowOwnerPid)Marshal.PtrToStructure(
                        IntPtr.Add(buffer, checked((int)o)),
                        typeof(MibTcpRowOwnerPid));
                    if (!PortEqualsMibLocalPort(targetPort, row.localPort))
                    {
                        continue;
                    }

                    if ((int)row.state == MibTcpStateListen && row.owningProcessId > 0)
                    {
                        listenPid = row.owningProcessId;
                        return true;
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return false;
        }

        private static bool TryGetTcpTableBuffer(out IntPtr buffer, out int length)
        {
            buffer = IntPtr.Zero;
            length = 0;
            int size = 0;
            _ = GetExtendedTcpTable(IntPtr.Zero, ref size, true, AfInet, TcpTableOwnerPidAll, 0);
            for (var attempt = 0; attempt < 4; attempt++)
            {
                if (size <= 0)
                {
                    size = 32 * 1024;
                }

                buffer = Marshal.AllocHGlobal(size);
                int len = size;
                var r = GetExtendedTcpTable(buffer, ref len, true, AfInet, TcpTableOwnerPidAll, 0);
                if (r == 0u)
                {
                    length = len;
                    return true;
                }

                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
                if (r == (uint)ErrorInsufficientBuffer)
                {
                    if (len > 0)
                    {
                        size = len;
                    }
                    else
                    {
                        size = size * 2;
                    }

                    continue;
                }

                return false;
            }

            return false;
        }
    }
}
