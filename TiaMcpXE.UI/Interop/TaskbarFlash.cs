// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TiaMcpXE.UI.Interop
{
    /// <summary>Flashes the taskbar entry of a window until it comes to the foreground; does not take the focus.</summary>
    internal static class TaskbarFlash
    {
        private const uint FlashTray = 0x00000002;
        private const uint FlashTimerNoForeground = 0x0000000C;

        public static void Flash(Window window)
        {
            if (window == null || window.IsActive)
            {
                return;
            }

            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var info = new FlashInfo
            {
                Size = (uint)Marshal.SizeOf(typeof(FlashInfo)),
                Window = handle,
                Flags = FlashTray | FlashTimerNoForeground,
                Count = uint.MaxValue,
                Timeout = 0
            };
            FlashWindowEx(ref info);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FlashInfo
        {
            public uint Size;
            public IntPtr Window;
            public uint Flags;
            public uint Count;
            public uint Timeout;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlashWindowEx(ref FlashInfo info);
    }
}
