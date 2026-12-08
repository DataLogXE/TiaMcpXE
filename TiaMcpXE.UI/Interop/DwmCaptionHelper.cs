// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Runtime.InteropServices;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;

namespace TiaMcpXE.UI.Interop
{
    /// <summary>
    /// Windows 10+: immersive dark caption chrome.
    /// Windows 11 (build ≥ 22000): custom caption, title text, and outer border RGB via DWM.
    /// </summary>
    internal static class DwmCaptionHelper
    {
        private const uint DwmWaUseImmersiveDarkMode = 20;
        private const uint DwmWaBorderColor = 34;
        private const uint DwmWaCaptionColor = 35;
        private const uint DwmWaTextColor = 36;

        [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, uint dwAttribute, ref int pvAttribute, uint cbAttribute);

        [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, uint dwAttribute, ref uint pvAttribute, uint cbAttribute);

        /// <summary>
        /// Win32 COLORREF (low byte R, …, high-of-RGB blue B → 0x00BBGGRR).
        /// </summary>
        private static uint ToColorRef(MediaColor c)
        {
            uint r = c.R;
            uint g = c.G;
            uint b = c.B;
            return r | (g << 8) | (b << 16);
        }

        internal static void ApplyToHwnd(IntPtr hwnd, MediaColor captionBg, MediaColor captionText, MediaColor borderHint, bool dark = true)
        {
            if (hwnd == IntPtr.Zero || captionBg.A == 0)
            {
                return;
            }

            int darkMode = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmWaUseImmersiveDarkMode, ref darkMode, sizeof(int));

            if (captionText.A == 0)
            {
                captionText = dark ? MediaColor.FromRgb(255, 255, 255) : MediaColor.FromRgb(0, 0, 0);
            }

            if (Environment.OSVersion.Version.Build < 22000)
            {
                return;
            }

            uint caption = ToColorRef(captionBg);
            uint text = ToColorRef(captionText);
            uint edge = borderHint.A != 0 ? ToColorRef(borderHint) : caption;

            uint sz = sizeof(uint);
            _ = DwmSetWindowAttribute(hwnd, DwmWaCaptionColor, ref caption, sz);
            _ = DwmSetWindowAttribute(hwnd, DwmWaTextColor, ref text, sz);
            _ = DwmSetWindowAttribute(hwnd, DwmWaBorderColor, ref edge, sz);
        }
    }
}
