// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Ends a TIA Portal process the server started and that has no project open any more: waits for it to end after the
    /// Openness release, then closes its main window (measured: ends a TIA without project cleanly), and ends it and
    /// its background processes (<c>-processId=</c> children with the same executable) only as a last resort, so no TIA
    /// process is left behind.
    /// </summary>
    public static class TiaProcessCloser
    {
        /// <summary>Returns true when the process is gone afterwards.</summary>
        public static bool Close(int processId, TimeSpan releaseWait, TimeSpan closeWait, Action<string> log)
        {
            using (var process = TryOpen(processId))
            {
                if (process == null || process.WaitForExit((int)releaseWait.TotalMilliseconds))
                {
                    return true;
                }

                try
                {
                    if (process.CloseMainWindow() && process.WaitForExit((int)closeWait.TotalMilliseconds))
                    {
                        log?.Invoke("Closed TIA Portal process " + processId + " through its main window.");
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    return true;
                }

                var children = ChildProcessIds(processId);
                log?.Invoke("TIA Portal process " + processId + " did not close; ending it and " + children.Count + " background process(es).");
                Kill(process);
                foreach (var child in children)
                {
                    using (var childProcess = TryOpen(child))
                    {
                        if (childProcess != null)
                        {
                            Kill(childProcess);
                        }
                    }
                }

                return ProcessLiveness.HasExited(process);
            }
        }

        private static Process TryOpen(int processId)
        {
            try
            {
                var process = Process.GetProcessById(processId);
                if (!ProcessLiveness.HasExited(process))
                {
                    return process;
                }

                process.Dispose();
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Trace.WriteLine("TiaMcpXE: could not end process " + process.Id + ": " + ex.Message);
            }
        }

        private static List<int> ChildProcessIds(int parentProcessId)
        {
            var result = new List<int>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                           "SELECT ProcessId FROM Win32_Process WHERE ParentProcessId = " + parentProcessId.ToString(CultureInfo.InvariantCulture)
                           + " AND Name = 'Siemens.Automation.Portal.exe'"))
                using (var items = searcher.Get())
                {
                    foreach (ManagementObject item in items)
                    {
                        using (item)
                        {
                            result.Add(Convert.ToInt32(item["ProcessId"], CultureInfo.InvariantCulture));
                        }
                    }
                }
            }
            catch (ManagementException ex)
            {
                Trace.WriteLine("TiaMcpXE: listing TIA background processes failed: " + ex.Message);
            }

            return result;
        }
    }
}
