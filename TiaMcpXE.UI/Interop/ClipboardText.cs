// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace TiaMcpXE.UI.Interop
{
    /// <summary>
    /// Puts plain text on the clipboard with the Win32 clipboard API (OpenClipboard / SetClipboardData CF_UNICODETEXT).
    /// WPF's <see cref="Clipboard"/> goes through OleSetClipboard + OleFlushClipboard, which throws
    /// CLIPBRD_E_CANT_OPEN whenever a clipboard listener (clipboard history, remote desktop, clipboard managers)
    /// opens the clipboard in between; here a busy clipboard is only waited for, without exceptions or dialogs.
    /// </summary>
    internal static class ClipboardText
    {
        private const uint CfUnicodeText = 13;
        private const uint GmemMoveable = 0x0002;

        /// <summary>Total time to wait for another process to close the clipboard.</summary>
        private static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(2);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        /// <summary>
        /// Copies <paramref name="text"/>; returns false only when the clipboard stayed busy for <see cref="BusyTimeout"/>
        /// or Windows refused the data. Waiting does not block the UI thread.
        /// </summary>
        public static async Task<bool> TrySetTextAsync(string text, Window owner)
        {
            var hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
            var deadline = DateTime.UtcNow + BusyTimeout;
            var delayMs = 10;
            while (true)
            {
                if (OpenClipboard(hwnd))
                {
                    try
                    {
                        return EmptyClipboard() && SetUnicodeText(text ?? string.Empty);
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }

                if (DateTime.UtcNow >= deadline)
                {
                    System.Diagnostics.Trace.TraceWarning(
                        "Clipboard stayed busy: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                    return false;
                }

                await Task.Delay(delayMs);
                delayMs = Math.Min(delayMs * 2, 100);
            }
        }

        /// <summary>Allocates the CF_UNICODETEXT block; ownership passes to the clipboard on success.</summary>
        private static bool SetUnicodeText(string text)
        {
            var bytes = (text.Length + 1) * 2;
            var hMem = GlobalAlloc(GmemMoveable, (UIntPtr)bytes);
            if (hMem == IntPtr.Zero)
            {
                return false;
            }

            var target = GlobalLock(hMem);
            if (target == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return false;
            }

            try
            {
                Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
                Marshal.WriteInt16(target, text.Length * 2, 0);
            }
            finally
            {
                GlobalUnlock(hMem);
            }

            if (SetClipboardData(CfUnicodeText, hMem) == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return false;
            }

            return true;
        }
    }
}
