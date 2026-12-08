// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Backstop of the no-orphan rule: finds <c>TiaMcpXE.Worker.exe</c> processes whose orchestrator
    /// (<c>--parent-pid</c>) no longer runs and ends them. Workers watch their orchestrator themselves; this only catches
    /// what that watch could not, e.g. an orchestrator id reused by another process before the worker opened its handle.
    /// Never touches a worker whose orchestrator is alive, so a second UI (installed and development build) is safe.
    /// </summary>
    public static class WorkerProcessSweeper
    {
        public const string WorkerProcessName = "TiaMcpXE.Worker";

        private static readonly Regex ParentPid = new Regex(
            Regex.Escape(WorkerConnection.ParentPidSwitch) + @"\s+(?<pid>\d+)",
            RegexOptions.CultureInvariant);

        /// <summary>One running worker as seen from outside.</summary>
        public sealed class WorkerProcessInfo
        {
            public int ProcessId { get; set; }

            public DateTime StartTime { get; set; }

            public int? ParentProcessId { get; set; }
        }

        /// <summary>Ends orphaned workers; returns the process ids that were ended.</summary>
        public static IReadOnlyList<int> KillOrphans(Action<string> log)
        {
            var killed = new List<int>();
            foreach (var worker in ReadWorkers(log))
            {
                if (!IsOrphan(worker, IsRunningSince))
                {
                    continue;
                }

                try
                {
                    using (var process = Process.GetProcessById(worker.ProcessId))
                    {
                        process.Kill();
                    }

                    killed.Add(worker.ProcessId);
                    log?.Invoke("Ended orphaned worker " + worker.ProcessId + " (orchestrator " + (worker.ParentProcessId?.ToString(CultureInfo.InvariantCulture) ?? "unknown") + " is gone).");
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                    log?.Invoke("Could not end orphaned worker " + worker.ProcessId + ": " + ex.Message);
                }
            }

            return killed;
        }

        /// <summary>
        /// A worker is orphaned when its orchestrator id is missing, not running, or belongs to a process started after the
        /// worker (the id was reused).
        /// </summary>
        internal static bool IsOrphan(WorkerProcessInfo worker, Func<int, DateTime?> orchestratorStartTime)
        {
            if (worker.ParentProcessId == null)
            {
                return true;
            }

            var started = orchestratorStartTime(worker.ParentProcessId.Value);
            return started == null || started.Value > worker.StartTime;
        }

        internal static int? ParseParentPid(string commandLine)
        {
            var match = ParentPid.Match(commandLine ?? string.Empty);
            return match.Success && int.TryParse(match.Groups["pid"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                ? pid
                : (int?)null;
        }

        private static IEnumerable<WorkerProcessInfo> ReadWorkers(Action<string> log)
        {
            var result = new List<WorkerProcessInfo>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                           "SELECT ProcessId, CommandLine, CreationDate FROM Win32_Process WHERE Name = '" + WorkerProcessName + ".exe'"))
                using (var items = searcher.Get())
                {
                    foreach (ManagementObject item in items)
                    {
                        using (item)
                        {
                            result.Add(new WorkerProcessInfo
                            {
                                ProcessId = Convert.ToInt32(item["ProcessId"], CultureInfo.InvariantCulture),
                                StartTime = ManagementDateTimeConverter.ToDateTime((string)item["CreationDate"]),
                                ParentProcessId = ParseParentPid(item["CommandLine"] as string)
                            });
                        }
                    }
                }
            }
            catch (ManagementException ex)
            {
                log?.Invoke("Listing worker processes failed: " + ex.Message);
            }

            return result;
        }

        private static DateTime? IsRunningSince(int processId)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    return process.HasExited ? (DateTime?)null : process.StartTime;
                }
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Running but not readable (other user, elevated): not ours to judge, treat as alive.
                return DateTime.MinValue;
            }
        }
    }
}
