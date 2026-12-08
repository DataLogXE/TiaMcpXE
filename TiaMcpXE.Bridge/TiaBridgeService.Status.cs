// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Compact TIA status for the UI header and TiaInstance(info): connection, open projects, busy operation, last call.
    /// Built from bridge state only (no Openness call), so it can be read from any thread at any time.
    /// </summary>
    public sealed class TiaStatusSnapshot
    {
        /// <summary>notAttached, idle, busy, released (idle detach, re-attaches on the next call) or notResponding.</summary>
        public string State { get; set; }

        public string[] Projects { get; set; } = Array.Empty<string>();

        public string[] ProjectPaths { get; set; } = Array.Empty<string>();

        public string BusyOperation { get; set; }

        public long? BusyElapsedMs { get; set; }

        public int? ProcessId { get; set; }

        public string Mode { get; set; }

        public DateTime? NotRespondingSinceUtc { get; set; }

        public string LastCall { get; set; }

        public long? LastCallMs { get; set; }

        public DateTime? LastCallEndedUtc { get; set; }

        public bool? LastCallOk { get; set; }

        /// <summary>One line, e.g. "PumpLevel1515F · busy: tia.project.compile · 12 s".</summary>
        public string Summary { get; set; }
    }

    public sealed partial class TiaBridgeService
    {
        private string[] _statusProjects = Array.Empty<string>();
        private string[] _statusProjectPaths = Array.Empty<string>();
        private string _statusLastCall;
        private long? _statusLastCallMs;
        private DateTime? _statusLastCallEndedUtc;
        private bool? _statusLastCallOk;

        /// <summary>Current TIA status without touching Openness (cached project names, STA and watchdog state).</summary>
        public TiaStatusSnapshot GetTiaStatus()
        {
            var snapshot = new TiaStatusSnapshot
            {
                ProcessId = AttachedProcessId,
                Mode = PortalMode,
                NotRespondingSinceUtc = _hangWatchdog?.HungSinceUtc
            };
            lock (_sync)
            {
                snapshot.Projects = _statusProjects;
                snapshot.ProjectPaths = _statusProjectPaths;
                snapshot.LastCall = McpToolRegistry.DisplayName(_statusLastCall);
                snapshot.LastCallMs = _statusLastCallMs;
                snapshot.LastCallEndedUtc = _statusLastCallEndedUtc;
                snapshot.LastCallOk = _statusLastCallOk;
                if (_idleDetached != null && snapshot.ProcessId == null)
                {
                    snapshot.ProcessId = _idleDetached.ProcessId;
                }
            }

            var busy = !_sta.IsIdle && !_sta.IsCurrentThread;
            var started = _sta.CurrentWorkStartedUtc;
            if (busy)
            {
                snapshot.BusyOperation = McpToolRegistry.DisplayName(_sta.CurrentWorkName);
                snapshot.BusyElapsedMs = started.HasValue ? (long)(DateTime.UtcNow - started.Value).TotalMilliseconds : (long?)null;
            }

            bool released;
            lock (_sync)
            {
                released = _idleDetached != null;
            }

            snapshot.State = snapshot.NotRespondingSinceUtc.HasValue
                ? "notResponding"
                : busy
                    ? "busy"
                    : IsPortalConnected
                        ? "idle"
                        : released ? "released" : "notAttached";
            snapshot.Summary = BuildStatusSummary(snapshot);
            return snapshot;
        }

        /// <summary>camelCase JSON shape of the snapshot for TiaInstance(info).</summary>
        internal static object TiaStatusJson(TiaStatusSnapshot s)
        {
            return new
            {
                state = s.State,
                summary = s.Summary,
                projects = s.Projects,
                projectPaths = s.ProjectPaths,
                busyOperation = s.BusyOperation,
                busyElapsedMs = s.BusyElapsedMs,
                processId = s.ProcessId,
                mode = s.Mode,
                notRespondingSince = s.NotRespondingSinceUtc?.ToString("o"),
                lastCall = s.LastCall,
                lastCallMs = s.LastCallMs,
                lastCallEnded = s.LastCallEndedUtc?.ToString("o"),
                lastCallOk = s.LastCallOk
            };
        }

        internal static string BuildStatusSummary(TiaStatusSnapshot s)
        {
            if (s.State == "notAttached")
            {
                return "not attached";
            }

            var projects = s.Projects == null || s.Projects.Length == 0
                ? "no project"
                : s.Projects.Length == 1 ? s.Projects[0] : s.Projects.Length + " projects";
            switch (s.State)
            {
                case "notResponding":
                    return "not responding" + Seconds(s.NotRespondingSinceUtc.HasValue
                        ? (long)(DateTime.UtcNow - s.NotRespondingSinceUtc.Value).TotalMilliseconds
                        : (long?)null);
                case "busy":
                    return projects + " · busy: " + (s.BusyOperation ?? "call") + Seconds(s.BusyElapsedMs);
                case "released":
                    return projects + " · released";
                default:
                    return projects + " · idle";
            }
        }

        private static string Seconds(long? ms)
        {
            return ms.HasValue ? " · " + (ms.Value / 1000) + " s" : string.Empty;
        }

        /// <summary>STA: records the finished call and refreshes the open project cache after project or instance calls.</summary>
        private void RecordStatusAfterCall(string normalizedMethod, long elapsedMs, bool ok)
        {
            lock (_sync)
            {
                _statusLastCall = normalizedMethod;
                _statusLastCallMs = elapsedMs;
                _statusLastCallEndedUtc = DateTime.UtcNow;
                _statusLastCallOk = ok;
            }

            if (normalizedMethod.StartsWith("tia.project.", StringComparison.Ordinal) && !normalizedMethod.StartsWith("tia.project.plc", StringComparison.Ordinal)
                || normalizedMethod.StartsWith("tia.instance.", StringComparison.Ordinal)
                || _statusProjects.Length == 0)
            {
                RefreshStatusProjects();
            }
        }

        /// <summary>STA only: reads the names and paths of the open projects (TiaPortal.Projects).</summary>
        private void RefreshStatusProjects()
        {
            var names = new List<string>();
            var paths = new List<string>();
            if (IsPortalConnected && _opennessAssembly != null && _tiaPortalInstance != null && _tiaPortalType != null)
            {
                try
                {
                    var result = TiaOpennessProjectOperations.ListOpenProjects(_opennessAssembly, _tiaPortalInstance, _tiaPortalType);
                    if (result.GetType().GetProperty("items")?.GetValue(result) is IEnumerable items)
                    {
                        foreach (var item in items)
                        {
                            names.Add(item.GetType().GetProperty("name")?.GetValue(item) as string ?? string.Empty);
                            paths.Add(item.GetType().GetProperty("path")?.GetValue(item) as string ?? string.Empty);
                        }
                    }
                }
                catch (Exception ex)
                {
                    WriteLog("TIA status: open projects not readable (" + ex.Message + ").");
                    return;
                }
            }

            lock (_sync)
            {
                _statusProjects = names.ToArray();
                _statusProjectPaths = paths.ToArray();
            }
        }
    }
}
