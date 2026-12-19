// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Dialogs of TIA Portal that stop a Multiuser server call until the user answers them: the confirmation of the project
    /// server's certificate ("Confirm certificate") and the login to the project server. TIA Portal shows them even for an
    /// instance without user interface, and the Openness call waits without timeout (live V19: a server project list waited
    /// for the certificate dialog). The orchestrator reports such a window in <c>blockedBy</c> of waiting jobs, like the
    /// Openness access dialog.
    /// </summary>
    public static class MultiuserServerDialogs
    {
        private static readonly string[] TitleKeywords =
        {
            "certificate", "zertifikat", "project server", "projektserver", "projekt-server", "server login", "log on to"
        };

        /// <summary>True for a window title of a certificate or project server login dialog (English and German TIA Portal).</summary>
        internal static bool IsServerDialogTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return false;
            }

            var lower = title.ToLowerInvariant();
            return TitleKeywords.Any(k => lower.IndexOf(k, StringComparison.Ordinal) >= 0);
        }

        /// <summary>Guidance for a visible certificate or login dialog of a TIA Portal process, or null.</summary>
        public static string PendingGuidance()
        {
            try
            {
                var dialogs = FindDialogs();
                if (dialogs.Count == 0)
                {
                    return null;
                }

                var first = dialogs[0];
                return "TIA Portal process " + first.ProcessId + " shows the dialog \"" + first.Title + "\" and waits for the user. "
                    + "A Multiuser call waits until it is answered: ask the user to check the certificate (it must be the project "
                    + "server's own certificate) and confirm it, or to log in to the project server. This is needed once per TIA "
                    + "Portal version; do it in the TIA Portal user interface of that version. Do not repeat or queue more calls "
                    + "until it is answered.";
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Trace.TraceWarning("Multiuser dialog scan failed: " + ex.Message);
                return null;
            }
        }

        private sealed class Dialog
        {
            public int ProcessId;
            public string Title;
        }

        private static List<Dialog> FindDialogs()
        {
            var portalIds = new HashSet<int>(Process.GetProcessesByName("Siemens.Automation.Portal").Select(p =>
            {
                using (p)
                {
                    return p.Id;
                }
            }));
            var found = new List<Dialog>();
            if (portalIds.Count == 0)
            {
                return found;
            }

            EnumWindows((handle, _) =>
            {
                if (!IsWindowVisible(handle))
                {
                    return true;
                }

                GetWindowThreadProcessId(handle, out var pid);
                if (!portalIds.Contains((int)pid))
                {
                    return true;
                }

                var text = new StringBuilder(256);
                GetWindowText(handle, text, text.Capacity);
                if (IsServerDialogTitle(text.ToString()))
                {
                    found.Add(new Dialog { ProcessId = (int)pid, Title = text.ToString() });
                }

                return true;
            }, IntPtr.Zero);
            return found;
        }

        private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);
    }
}
