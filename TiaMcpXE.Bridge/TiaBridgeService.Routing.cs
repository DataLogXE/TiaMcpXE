// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One running TIA Portal process as seen through Openness <c>TiaPortal.GetProcesses</c> without attaching:
    /// <c>TiaPortalProcess.Id</c>, <c>Mode</c>, <c>ProjectPath</c> and the process ids of <c>AttachedSessions</c>.
    /// </summary>
    public sealed class TiaProcessSnapshot
    {
        public int ProcessId { get; set; }

        public string Mode { get; set; }

        /// <summary>Path of the project open in the process, or null when none is open.</summary>
        public string ProjectPath { get; set; }

        /// <summary>Process ids of the Openness clients attached to the TIA process (this server included).</summary>
        public IReadOnlyList<int> AttachedClientProcessIds { get; set; } = Array.Empty<int>();

        /// <summary>TIA version label (e.g. <c>V21</c>) from the executable; set by the router.</summary>
        public string Version { get; set; }
    }

    /// <summary>
    /// Hooks used by <see cref="TiaSessionRouter"/>, which runs one <see cref="TiaBridgeService"/> per TIA Portal process:
    /// pinning a session to its process, sharing the Openness access dialog watcher, a per-session model cache scope,
    /// and STA-side snapshots for routing decisions. A standalone bridge (tests, legacy hosts) never sets them.
    /// </summary>
    public sealed partial class TiaBridgeService : ITiaSession
    {
        // ---- ITiaSession (in-process session of the router) ----

        int? ITiaSession.PinnedProcessId => PinnedProcessId;

        int ITiaSession.StaQueueDepth => StaQueueDepth;

        string ITiaSession.StaCurrentWorkName => StaCurrentWorkName;

        string ITiaSession.TiaVersion => TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel;

        Task ITiaSession.PinAsync(int? processId)
        {
            PinnedProcessId = processId;
            return Task.CompletedTask;
        }

        Task<int?> ITiaSession.ReadOpenProjectCountAsync(CancellationToken cancellationToken)
        {
            return ReadOpenProjectCountAsync(cancellationToken);
        }

        private IDisposable _sharedDialogWatcher;
        private string _cacheScope;
        private int? _pinnedProcessId;

        /// <summary>
        /// TIA Portal process this session belongs to (set by the router). A pinned session attaches and re-attaches only to
        /// this process; auto-attach to other processes is off.
        /// </summary>
        internal int? PinnedProcessId
        {
            get
            {
                lock (_sync)
                {
                    return _pinnedProcessId;
                }
            }

            set
            {
                lock (_sync)
                {
                    _pinnedProcessId = value;
                }
            }
        }

        /// <summary>Openness access dialog watcher of this bridge (the router shares the one of its control bridge).</summary>
        internal IDisposable OpennessDialogWatcher => _opennessDialogWatcher;

        /// <summary>Uses <paramref name="watcher"/> instead of starting an own watcher; call before <see cref="ConnectAsync"/>.</summary>
        internal void UseSharedDialogWatcher(IDisposable watcher)
        {
            _sharedDialogWatcher = watcher;
        }

        /// <summary>Partitions the SimaticML model cache for this session (see <see cref="SimaticMlModelCache.CurrentScope"/>).</summary>
        internal Task AssignCacheScopeAsync(string scope)
        {
            _cacheScope = scope;
            return _sta.RunAsync(() => SimaticMlModelCache.CurrentScope = scope);
        }

        /// <summary>True when no Openness work runs or waits on this session's STA thread.</summary>
        internal bool IsStaIdle => _sta.IsIdle;

        internal int StaQueueDepth => _sta.PendingCount;

        internal string StaCurrentWorkName => _sta.CurrentWorkName;

        internal DateTime? StaCurrentWorkStartedUtc => _sta.CurrentWorkStartedUtc;

        /// <summary>Open project count from the last live status read (no Openness call); null when unknown.</summary>
        internal int? CachedOpenProjectCount
        {
            get
            {
                lock (_sync)
                {
                    return _cachedOpenProjectCount;
                }
            }
        }

        /// <summary>Running TIA Portal processes with project and attached clients, read on the STA thread without attaching.</summary>
        internal Task<List<TiaProcessSnapshot>> ListProcessSnapshotsAsync(CancellationToken cancellationToken = default)
        {
            return _sta.RunAsync(
                () =>
                {
                    EnsureBridgeReady();
                    return ReadProcessSnapshots();
                },
                cancellationToken,
                null,
                "router.processes");
        }

        /// <summary>Live open project count of the attached session (STA); null when not attached or unreadable.</summary>
        internal Task<int?> ReadOpenProjectCountAsync(CancellationToken cancellationToken = default)
        {
            return _sta.RunAsync(
                () =>
                {
                    var count = TryGetOpenProjectCount();
                    lock (_sync)
                    {
                        _cachedOpenProjectCount = count;
                    }

                    return count;
                },
                cancellationToken,
                null,
                "router.projectCount");
        }

        private List<TiaProcessSnapshot> ReadProcessSnapshots()
        {
            var getProcesses = _tiaPortalType.GetMethod("GetProcesses", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (getProcesses == null)
            {
                throw new InvalidOperationException("TiaPortal.GetProcesses() is not available in loaded Openness assembly.");
            }

            var result = new List<TiaProcessSnapshot>();
            if (!(getProcesses.Invoke(null, null) is System.Collections.IEnumerable processCollection))
            {
                return result;
            }

            foreach (var process in processCollection)
            {
                if (process == null)
                {
                    continue;
                }

                var processType = process.GetType();
                var id = GetIntProperty(processType, process, "Id");
                if (!id.HasValue)
                {
                    continue;
                }

                result.Add(new TiaProcessSnapshot
                {
                    ProcessId = id.Value,
                    Mode = GetStringProperty(processType, process, "Mode"),
                    ProjectPath = ReadProjectPath(processType, process),
                    AttachedClientProcessIds = ReadAttachedClientProcessIds(processType, process)
                });
            }

            return result;
        }

        /// <summary><c>TiaPortalProcess.ProjectPath</c> (FileInfo, null when no project is open).</summary>
        private static string ReadProjectPath(Type processType, object process)
        {
            var property = processType.GetProperty("ProjectPath", BindingFlags.Public | BindingFlags.Instance);
            if (property == null)
            {
                return null;
            }

            try
            {
                return (property.GetValue(process, null) as FileInfo)?.FullName;
            }
            catch (TargetInvocationException ex)
            {
                // The process may be starting up or closing; treat the project as unknown rather than failing the list.
                Debug.WriteLine("TiaPortalProcess.ProjectPath failed: " + TiaOpennessExceptionClassifier.Unwrap(ex).Message);
                return null;
            }
        }

        /// <summary><c>TiaPortalSession.ProcessId</c> of every entry in <c>TiaPortalProcess.AttachedSessions</c>.</summary>
        private static IReadOnlyList<int> ReadAttachedClientProcessIds(Type processType, object process)
        {
            var property = processType.GetProperty("AttachedSessions", BindingFlags.Public | BindingFlags.Instance);
            if (property == null)
            {
                return Array.Empty<int>();
            }

            System.Collections.IEnumerable sessions;
            try
            {
                sessions = property.GetValue(process, null) as System.Collections.IEnumerable;
            }
            catch (TargetInvocationException ex)
            {
                Debug.WriteLine("TiaPortalProcess.AttachedSessions failed: " + TiaOpennessExceptionClassifier.Unwrap(ex).Message);
                return Array.Empty<int>();
            }

            if (sessions == null)
            {
                return Array.Empty<int>();
            }

            var ids = new List<int>();
            foreach (var session in sessions)
            {
                var id = session == null ? null : GetIntProperty(session.GetType(), session, "ProcessId");
                if (id.HasValue)
                {
                    ids.Add(id.Value);
                }
            }

            return ids;
        }

        /// <summary>
        /// Attaches a pinned session to its process (STA only): after a session loss or the first call of a session the
        /// router created without attaching. Throws <c>SessionLost</c> when the process no longer runs.
        /// </summary>
        private void EnsurePinnedProcessAttached(bool lost)
        {
            var processId = PinnedProcessId.GetValueOrDefault();
            List<(int ProcessId, string Mode)> processes;
            try
            {
                processes = ListTiaProcesses();
            }
            catch (Exception ex)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotConnected,
                    "Listing TIA Portal processes failed: " + TiaOpennessExceptionClassifier.Unwrap(ex).Message);
            }

            if (!processes.Any(p => p.ProcessId == processId))
            {
                throw new TiaMcpException(
                    McpErrorCodes.SessionLost,
                    "TIA Portal process " + processId + " of this session is no longer running.",
                    "Call TiaInstance(list), then TiaInstance(attach) or TiaInstance(acquire) for another instance.");
            }

            NotifyOpennessDialogActivityStart();
            try
            {
                AttachToProcess(processId, 5000);
                TrackAttachedProcess("router");
            }
            finally
            {
                NotifyOpennessDialogActivityEnd();
            }

            if (lost)
            {
                TiaMcpCallContext.AddNotice("The previous connection to TIA Portal process " + processId + " was lost; re-attached.");
            }
        }
    }
}
