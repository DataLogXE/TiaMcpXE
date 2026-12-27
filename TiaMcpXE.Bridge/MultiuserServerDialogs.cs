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
    /// Dialogs that stop a Multiuser server call until the user answers them: the confirmation of the project server's
    /// certificate ("Confirm certificate", a Windows Security dialog of CredentialUIBroker.exe, seen live in V19 for an
    /// instance without user interface) and the login to the project server. The Openness call waits without timeout; the
    /// orchestrator reports such a window in <c>blockedBy</c> of waiting jobs, like the Openness access dialog. The license
    /// dialog ("Automation License Management - ...") stops every call that needs a missing license in the same way.
    /// </summary>
    public static class MultiuserServerDialogs
    {
        private static readonly string[] TitleKeywords =
        {
            "certificate", "zertifikat", "project server", "projektserver", "projekt-server", "server login", "log on to"
        };

        internal const string LicenseDialogTitle = "Automation License Management";

        /// <summary>True for a window title of a certificate or project server login dialog of TIA Portal (English, German).</summary>
        internal static bool IsServerDialogTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return false;
            }

            var lower = title.ToLowerInvariant();
            return TitleKeywords.Any(k => lower.IndexOf(k, StringComparison.Ordinal) >= 0);
        }

        /// <summary>True for the dialog about a missing license; the product name follows the fixed part of the title.</summary>
        internal static bool IsLicenseDialogTitle(string title)
        {
            return title != null && title.IndexOf(LicenseDialogTitle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Title of the Windows credential and certificate dialog (English and German Windows).</summary>
        internal static bool IsWindowsSecurityTitle(string title)
        {
            return string.Equals(title, "Windows Security", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(title, "Windows-Sicherheit", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Guidance for a visible certificate, login or license dialog, or null. With <paramref name="processId"/> a dialog of
        /// another TIA Portal process is ignored, because it does not block a call to this one.
        /// </summary>
        public static string PendingGuidance(int? processId = null)
        {
            try
            {
                var dialogs = FindDialogs().Where(d => Blocks(d.FromWindows, d.ProcessId, processId)).ToList();
                if (dialogs.Count == 0)
                {
                    return null;
                }

                var first = dialogs[0];
                if (IsLicenseDialogTitle(first.Title))
                {
                    return LicenseGuidance(first.ProcessId, first.Title);
                }

                return (first.FromWindows
                        ? "Windows shows the dialog \"" + first.Title + "\" (certificate confirmation of the project server)"
                        : "TIA Portal process " + first.ProcessId + " shows the dialog \"" + first.Title + "\"")
                    + " and waits for the user. A Multiuser call waits until it is answered: ask the user to check the certificate "
                    + "(it must be the project server's own certificate) and confirm it, or to log in to the project server; "
                    + "afterwards the waiting call continues. Do not repeat or queue more calls until it is answered.";
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Trace.TraceWarning("Multiuser dialog scan failed: " + ex.Message);
                return null;
            }
        }

        internal static bool Blocks(bool fromWindows, int dialogProcessId, int? callProcessId)
        {
            return fromWindows || callProcessId == null || dialogProcessId == callProcessId.Value;
        }

        internal static string LicenseGuidance(int processId, string title)
        {
            return "TIA Portal process " + processId + " shows the dialog \"" + title + "\" because a license is missing, and "
                + "waits for the user. Ask the user to answer it: Skip continues without the license (the call then fails with the "
                + "missing license), Activate uses up a trial license that exists only once per PC. Do not decide this for the user, "
                + "and do not repeat or queue more calls until it is answered.";
        }

        private sealed class Dialog
        {
            public int ProcessId;
            public string Title;
            public bool FromWindows;
        }

        private static HashSet<int> ProcessIds(string name)
        {
            return new HashSet<int>(Process.GetProcessesByName(name).Select(p =>
            {
                using (p)
                {
                    return p.Id;
                }
            }));
        }

        private static List<Dialog> FindDialogs()
        {
            var portalIds = ProcessIds("Siemens.Automation.Portal");
            var brokerIds = ProcessIds("CredentialUIBroker");
            var found = new List<Dialog>();
            if (portalIds.Count == 0)
            {
                // Without a TIA Portal process no Multiuser call can wait.
                return found;
            }

            EnumWindows((handle, _) =>
            {
                if (!IsWindowVisible(handle))
                {
                    return true;
                }

                GetWindowThreadProcessId(handle, out var pid);
                var isPortal = portalIds.Contains((int)pid);
                if (!isPortal && !brokerIds.Contains((int)pid))
                {
                    return true;
                }

                var text = new StringBuilder(256);
                GetWindowText(handle, text, text.Capacity);
                var title = text.ToString();
                if (isPortal ? IsServerDialogTitle(title) || IsLicenseDialogTitle(title) : IsWindowsSecurityTitle(title))
                {
                    found.Add(new Dialog { ProcessId = (int)pid, Title = title, FromWindows = !isPortal });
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
