// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Multi-client, multi-instance front of the TIA bridge. Runs one <see cref="TiaBridgeService"/> per attached TIA
    /// Portal process (each with its own Openness STA thread, so calls on different instances run in parallel) and keeps a
    /// binding per MCP client (<see cref="McpClientContext"/>): attach, start, use and acquire bind only the calling client,
    /// disconnect releases only its binding, and terminate refuses while other clients still use the instance. Calls name
    /// an instance explicitly with the <c>instance</c> argument, otherwise they go to the client's bound instance, otherwise
    /// the call fails with NO_INSTANCE_BOUND (never bind silently; the error lists how to bind).
    /// A control bridge without TIA session loads Openness, lists processes and answers instance-free methods.
    /// </summary>
    public sealed partial class TiaSessionRouter : ITiaMcpBridge, IDisposable
    {
        /// <summary>Per-call argument naming the TIA Portal process id a call goes to (removed before the session runs it).</summary>
        public const string InstanceKey = "instance";

        /// <summary>Default lifetime of a write lease; every call of the holder on the instance renews it.</summary>
        public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromMinutes(10);

        private static readonly TimeSpan AutoAttachCooldown = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan MaxLeaseTtl = TimeSpan.FromHours(4);
        private static readonly TimeSpan ForceUnlockIdle = TimeSpan.FromMinutes(5);

        private static readonly Lazy<Dictionary<string, bool>> LazyReadOnlyByMethod = new Lazy<Dictionary<string, bool>>(() =>
        {
            var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var op in McpToolRegistry.Tools.SelectMany(t => t.Operations))
            {
                // A bridge method shared by several operations counts as read-only only when all of them are.
                map[op.BridgeMethod] = map.TryGetValue(op.BridgeMethod, out var known) ? known && op.ReadOnly : op.ReadOnly;
            }

            return map;
        });

        private readonly object _gate = new object();
        private readonly TiaBridgeService _control = new TiaBridgeService();
        private readonly PlcSimRuntime _plcSim = new PlcSimRuntime();
        private readonly Dictionary<int, SessionEntry> _sessions = new Dictionary<int, SessionEntry>();
        private readonly Dictionary<string, ClientState> _clients = new Dictionary<string, ClientState>(StringComparer.Ordinal);
        private readonly HashSet<int> _reservedForAcquire = new HashSet<int>();
        /// <summary>Processes the server started without holding their session: after a failed start or a server restart.</summary>
        private readonly HashSet<int> _startedByFailedStart = new HashSet<int>();

        /// <summary>
        /// Labels of TIA Portal processes: set by attach, acquire, start or use; any client can name
        /// the process by its label instead of the process id, e.g. to bind again after its MCP connection was rebuilt.
        /// </summary>
        private readonly Dictionary<int, string> _labels = new Dictionary<int, string>();
        private readonly int _serverProcessId = Process.GetCurrentProcess().Id;
        private string _dllPath;
        private TiaConnectOptions _connectOptions;
        private string _diagnosticsLogDirectory;
        private int _temporaryKey;
        private int _missingWorkerLogged;
        private readonly SemaphoreSlim _discoveryGate = new SemaphoreSlim(1, 1);
        private readonly Dictionary<int, WorkerTiaSession> _discoveryWorkers = new Dictionary<int, WorkerTiaSession>();
        private readonly Dictionary<int, IReadOnlyList<string>> _missingFeatures = new Dictionary<int, IReadOnlyList<string>>();
        private bool _disposed;

        /// <summary>
        /// Bindings of a server run before a restart, by client name: the client that comes back with the same name is bound to
        /// its instance again and gets its lease back.
        /// </summary>
        private readonly List<(string ClientName, int ProcessId, TiaInstanceRecord Record)> _restoredBindings =
            new List<(string ClientName, int ProcessId, TiaInstanceRecord Record)>();

        private readonly string _statePath;

        /// <summary>
        /// Checks the TIA processes of the sessions between calls, so an instance that ends while no call runs is logged
        /// when it ends, not on the next call.
        /// </summary>
        private static readonly TimeSpan ProcessWatchInterval = TimeSpan.FromSeconds(5);
        private System.Threading.Timer _processWatch;

        public TiaSessionRouter()
            : this(TiaMcpUserData.FilePath(TiaInstanceStateStore.FileName))
        {
        }

        /// <summary>Router of the server on <paramref name="httpPort"/> (null: default port), with its own state file.</summary>
        public TiaSessionRouter(int? httpPort)
            : this(TiaMcpUserData.FilePath(TiaInstanceStateStore.FileNameFor(httpPort)))
        {
        }

        internal TiaSessionRouter(string statePath)
        {
            _statePath = statePath;
            _control.LogReceived += (_, message) => RaiseLog(message);
            _control.ConnectionStateChanged += (_, state) => ConnectionStateChanged?.Invoke(this, state);
            RestorePersistedState();
            _processWatch = new System.Threading.Timer(OnProcessWatchTick, null, ProcessWatchInterval, ProcessWatchInterval);

            // Backstop of the no-orphan rule: workers of a previous run whose orchestrator is gone.
            Task.Run(() => WorkerProcessSweeper.KillOrphans(Log));
        }

        private void OnProcessWatchTick(object state)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                PruneDeadSessions();
            }
            catch (Exception ex)
            {
                Log("TIA process watch failed: " + ex.Message);
            }
        }

        /// <summary>Takes over labels, ownership, bindings and leases of TIA processes a previous server run recorded.</summary>
        private void RestorePersistedState()
        {
            if (string.IsNullOrEmpty(_statePath))
            {
                return;
            }

            var records = TiaInstanceStateStore.Load(_statePath, TiaInstanceStateStore.ProcessStartTime, out var ended);
            foreach (var record in ended)
            {
                Log("TIA Portal process " + record.ProcessId + " of the previous server run" + DescribeRecord(record)
                    + " is no longer running; it ended while no server was running (or with the previous server).");
            }

            lock (_gate)
            {
                foreach (var record in records)
                {
                    if (!string.IsNullOrWhiteSpace(record.Label))
                    {
                        _labels[record.ProcessId] = record.Label;
                    }

                    if (record.StartedByServer)
                    {
                        _startedByFailedStart.Add(record.ProcessId);
                    }

                    foreach (var client in record.Clients.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal))
                    {
                        _restoredBindings.Add((client, record.ProcessId, record));
                    }

                    foreach (var clientId in (record.ClientIds ?? new List<string>()).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal))
                    {
                        _restoredBindings.Add((ClientIdKey(clientId), record.ProcessId, record));
                    }
                }
            }

            if (records.Count > 0)
            {
                Log("Restored the state of TIA Portal process " + string.Join(", ", records.Select(r => r.ProcessId))
                    + " from the previous server run.");
            }
        }

        private const string ClientIdPrefix = "#";

        private static string ClientIdKey(string clientId)
        {
            return ClientIdPrefix + clientId;
        }

        private static string DescribeRecord(TiaInstanceRecord record)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(record.Label))
            {
                parts.Add("label " + record.Label);
            }

            if (record.StartedByServer)
            {
                parts.Add("started by the server");
            }

            if (record.Clients.Count > 0)
            {
                parts.Add("bound to " + string.Join(", ", record.Clients));
            }

            return parts.Count == 0 ? string.Empty : " (" + string.Join("; ", parts) + ")";
        }

        /// <summary>Writes labels, ownership, explicit bindings and leases of the running TIA processes.</summary>
        private void PersistState()
        {
            if (string.IsNullOrEmpty(_statePath))
            {
                return;
            }

            var records = new List<TiaInstanceRecord>();
            lock (_gate)
            {
                var ids = new HashSet<int>(_sessions.Keys.Where(k => k > 0));
                ids.UnionWith(_labels.Keys);
                ids.UnionWith(_startedByFailedStart);
                ids.UnionWith(_restoredBindings.Select(b => b.ProcessId));
                var now = DateTime.UtcNow;
                foreach (var id in ids.OrderBy(i => i))
                {
                    _sessions.TryGetValue(id, out var entry);
                    var record = new TiaInstanceRecord
                    {
                        ProcessId = id,
                        Label = _labels.TryGetValue(id, out var label) ? label : null,
                        StartedByServer = _startedByFailedStart.Contains(id) || (entry?.Bridge != null && entry.Bridge.IsPortalOwnedByBridge)
                    };
                    if (entry != null)
                    {
                        var explicitClients = entry.Clients
                            .Select(c => _clients.TryGetValue(c, out var client) && client.ExplicitlyBound ? client : null)
                            .Where(c => c != null)
                            .ToList();
                        record.Clients.AddRange(explicitClients.Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)));
                        record.ClientIds.AddRange(explicitClients.Select(c => c.Id));
                        if (entry.Lease != null && entry.Lease.ExpiresUtc > now && _clients.TryGetValue(entry.Lease.ClientId, out var holder))
                        {
                            record.LeaseHolder = holder.Name;
                            record.LeaseHolderId = holder.Id;
                            record.LeaseExpiresUtc = TiaInstanceStateStore.FormatTime(entry.Lease.ExpiresUtc);
                            record.LeaseTtlSeconds = (int)entry.Lease.Ttl.TotalSeconds;
                        }
                    }

                    // A binding restored from the previous run that its client did not take up yet stays recorded.
                    foreach (var pendingKey in _restoredBindings.Where(b => b.ProcessId == id).Select(b => b.ClientName))
                    {
                        if (pendingKey.StartsWith(ClientIdPrefix, StringComparison.Ordinal))
                        {
                            record.ClientIds.Add(pendingKey.Substring(ClientIdPrefix.Length));
                        }
                        else
                        {
                            record.Clients.Add(pendingKey);
                        }
                    }

                    if (record.LeaseHolder == null && record.LeaseHolderId == null)
                    {
                        var pending = _restoredBindings.FirstOrDefault(b => b.ProcessId == id && b.Record.LeaseHolder != null).Record;
                        if (pending != null)
                        {
                            record.LeaseHolder = pending.LeaseHolder;
                            record.LeaseHolderId = pending.LeaseHolderId;
                            record.LeaseExpiresUtc = pending.LeaseExpiresUtc;
                            record.LeaseTtlSeconds = pending.LeaseTtlSeconds;
                        }
                    }

                    record.Clients = record.Clients.Distinct(StringComparer.Ordinal).ToList();
                    record.ClientIds = record.ClientIds.Distinct(StringComparer.Ordinal).ToList();
                    if (record.Label == null && !record.StartedByServer && record.Clients.Count == 0)
                    {
                        continue;
                    }

                    records.Add(record);
                }
            }

            foreach (var record in records)
            {
                record.ProcessStartUtc = TiaInstanceStateStore.FormatTime(TiaInstanceStateStore.ProcessStartTime(record.ProcessId));
            }

            TiaInstanceStateStore.Save(_statePath, records.Where(r => r.ProcessStartUtc != null).ToList());
        }

        /// <summary>Bindings from before a server restart that match <paramref name="state"/>; call inside <c>_gate</c>.</summary>
        private List<(string ClientName, int ProcessId, TiaInstanceRecord Record)> FindRestoredBindings(ClientState state)
        {
            // The session id is exact; the name only helps a client that initialized again under a new id.
            var matches = _restoredBindings.Where(b => b.ClientName == ClientIdKey(state.Id)).ToList();
            if (matches.Count == 0 && !string.IsNullOrWhiteSpace(state.Name))
            {
                matches = _restoredBindings.Where(b => string.Equals(b.ClientName, state.Name, StringComparison.Ordinal)).ToList();
            }

            return matches;
        }

        /// <summary>
        /// Binds a client that comes back after a server restart to the instance its name was bound to, with its lease, when
        /// exactly one recorded binding has that name and the process still runs.
        /// </summary>
        private async Task<SessionEntry> TryRestoreBindingAsync(ClientState state, ITiaCallObserver observer)
        {
            (string ClientName, int ProcessId, TiaInstanceRecord Record) restored;
            lock (_gate)
            {
                var matches = FindRestoredBindings(state);
                if (matches.Count != 1)
                {
                    return null;
                }

                restored = matches[0];
                var record = restored.Record;
                // A record of one client lists it by name and by id; whichever matched, both entries are taken up.
                var single = record.Clients.Count <= 1 && (record.ClientIds?.Count ?? 0) <= 1;
                _restoredBindings.RemoveAll(b => ReferenceEquals(b.Record, record)
                    && (single || b.ClientName == ClientIdKey(state.Id) || (state.Name != null && b.ClientName == state.Name)));
            }

            if (!IsProcessAlive(restored.ProcessId))
            {
                PersistState();
                return null;
            }

            var entry = await GetOrAttachAsync(restored.ProcessId, "restore", observer).ConfigureAwait(false);
            Bind(state, entry);
            var leaseNote = string.Empty;
            if ((restored.Record.LeaseHolderId == state.Id || (restored.Record.LeaseHolderId == null && restored.Record.LeaseHolder == state.Name))
                && DateTime.TryParse(restored.Record.LeaseExpiresUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expires)
                && expires.ToUniversalTime() > DateTime.UtcNow)
            {
                lock (_gate)
                {
                    if (entry.Lease == null || entry.Lease.ExpiresUtc <= DateTime.UtcNow)
                    {
                        entry.Lease = new WriteLease
                        {
                            ClientId = state.Id,
                            ClientName = DisplayName(state),
                            Ttl = TimeSpan.FromSeconds(restored.Record.LeaseTtlSeconds ?? (int)DefaultLeaseTtl.TotalSeconds),
                            ExpiresUtc = expires.ToUniversalTime()
                        };
                        leaseNote = " and its write lease";
                    }
                }
            }

            PersistState();
            AddNotice(observer, "The MCP server was restarted; bound this client again to TIA Portal process " + restored.ProcessId
                + (restored.Record.Label != null ? " ('" + restored.Record.Label + "')" : string.Empty) + leaseNote + ".");
            return entry;
        }

        private EventHandler<string> _logReceived;

        /// <summary>Messages logged before the first subscriber (state restore in the constructor), replayed to it.</summary>
        private List<string> _logBacklog = new List<string>();

        public event EventHandler<string> LogReceived
        {
            add
            {
                List<string> backlog;
                lock (_gate)
                {
                    _logReceived += value;
                    backlog = _logBacklog;
                    _logBacklog = null;
                }

                if (backlog != null)
                {
                    foreach (var message in backlog)
                    {
                        value?.Invoke(this, message);
                    }
                }
            }

            remove
            {
                lock (_gate)
                {
                    _logReceived -= value;
                }
            }
        }

        public event EventHandler<TiaConnectionState> ConnectionStateChanged;

        /// <summary>Directory of the MCP diagnostic log (reported by status/info of every session).</summary>
        public string DiagnosticsLogDirectory
        {
            get => _diagnosticsLogDirectory;
            set
            {
                _diagnosticsLogDirectory = value;
                _control.DiagnosticsLogDirectory = value;
                foreach (var entry in SnapshotSessions())
                {
                    if (entry.Bridge != null)
                    {
                        entry.Bridge.DiagnosticsLogDirectory = value;
                    }
                }
            }
        }

        public TiaConnectionState ConnectionState => _control.ConnectionState;

        public string ActiveDllPath => _control.ActiveDllPath;

        public bool IsBridgeReady => _control.IsBridgeReady;

        /// <summary>True when at least one TIA session is attached.</summary>
        public bool IsPortalConnected => SnapshotSessions().Any(s => s.Bridge != null && s.Bridge.IsPortalConnected);

        /// <summary>Process of the default client's binding, else of the only session; null otherwise.</summary>
        public int? AttachedProcessId => DefaultSession()?.Bridge?.AttachedProcessId;

        public bool IsPortalOwnedByBridge => DefaultSession()?.Bridge?.IsPortalOwnedByBridge ?? false;

        public string PortalMode => DefaultSession()?.Bridge?.PortalMode;

        /// <summary>Number of TIA sessions (attached, idle-detached or starting).</summary>
        public int SessionCount
        {
            get
            {
                lock (_gate)
                {
                    return _sessions.Count;
                }
            }
        }

        /// <summary>Loads Openness on the control bridge; sessions created later load the same assembly.</summary>
        public Task ConnectAsync(string opennessDllPath, TiaConnectOptions options = null)
        {
            _dllPath = opennessDllPath;
            _connectOptions = options ?? TiaConnectOptions.FromEnvironmentOrDefault();
            return _control.ConnectAsync(opennessDllPath, _connectOptions);
        }

        /// <summary>Releases every TIA session (bridge-started instances close with it) and unloads Openness.</summary>
        public async Task DisconnectAsync()
        {
            await DisposeSessionsAsync().ConfigureAwait(false);
            await _control.DisconnectAsync().ConfigureAwait(false);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _processWatch?.Dispose();
            _processWatch = null;
            try
            {
                DisposeSessionsAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Log("Releasing TIA sessions on shutdown failed: " + ex.Message);
            }

            DisposeDiscoveryWorkers();

            // Ends every OfflineReader process that still runs; none may stay after the server.
            _projectFile.Dispose();
            _control.Dispose();
        }

        private void DisposeDiscoveryWorkers()
        {
            List<WorkerTiaSession> workers;
            _discoveryGate.Wait();
            try
            {
                workers = _discoveryWorkers.Values.ToList();
                _discoveryWorkers.Clear();
            }
            finally
            {
                _discoveryGate.Release();
            }

            foreach (var worker in workers)
            {
                try
                {
                    worker.Dispose();
                }
                catch (Exception ex)
                {
                    Log("Ending a discovery worker failed: " + ex.Message);
                }
            }
        }

        /// <summary>True while the client is bound to a TIA instance or holds a write lease.</summary>
        public bool IsClientInUse(McpClientContext client)
        {
            if (client == null)
            {
                return false;
            }

            lock (_gate)
            {
                return (_clients.TryGetValue(client.Id, out var state) && state.Bound.HasValue)
                    || _sessions.Values.Any(s => s.Lease != null && s.Lease.ClientId == client.Id);
            }
        }

        /// <summary>Forgets a client that disconnected or expired: releases its binding and its leases.</summary>
        public void ReleaseClient(McpClientContext client)
        {
            if (client == null)
            {
                return;
            }

            SessionEntry released = null;
            SessionEntry orphanCandidate = null;
            lock (_gate)
            {
                if (!_clients.TryGetValue(client.Id, out var state))
                {
                    return;
                }

                _clients.Remove(client.Id);
                foreach (var entry in _sessions.Values)
                {
                    entry.Clients.Remove(client.Id);
                    if (entry.Lease != null && entry.Lease.ClientId == client.Id)
                    {
                        entry.Lease = null;
                    }
                }

                if (state.Bound.HasValue && _sessions.TryGetValue(state.Bound.Value, out var bound))
                {
                    if (ShouldReleaseLocked(bound))
                    {
                        _sessions.Remove(bound.Key);
                        released = bound;
                    }
                    else if (bound.Clients.Count == 0 && bound.Key > 0)
                    {
                        // An instance the server started and nobody uses any more.
                        orphanCandidate = bound;
                    }
                }
            }

            Log("MCP client " + client.DisplayName + " ended; its TIA binding was released.");
            if (released != null)
            {
                _ = Task.Run(() => DisposeEntry(released, "its last client ended"));
            }

            if (orphanCandidate != null)
            {
                _ = Task.Run(() => HandleAbandonedInstanceAsync(orphanCandidate, client.DisplayName));
            }
        }

        /// <summary>
        /// The last client of an instance vanished without release (MCP session ended or expired). An instance the
        /// server started is never saved or closed here (an instance stays open unless a client
        /// closes it by command); with unsaved changes (or unknown) it is marked orphaned, so another client can take it over
        /// (attach) and decide with release(save).
        /// </summary>
        private async Task HandleAbandonedInstanceAsync(SessionEntry entry, string previousClient)
        {
            try
            {
                await entry.Ready.Task.ConfigureAwait(false);
                if (entry.Bridge == null || !(entry.Bridge.IsPortalOwnedByBridge || WasStartedByServer(entry.Key)))
                {
                    return;
                }

                var list = (JsonElement)Materialize(
                    await entry.Bridge.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, null).ConfigureAwait(false));
                var projects = list.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
                    ? items.EnumerateArray()
                        .Select(i => new
                        {
                            Path = i.TryGetProperty("path", out var p) ? p.GetString() : null,
                            // Unknown counts as unsaved.
                            Unsaved = !(i.TryGetProperty("unsavedChanges", out var u) && u.ValueKind == JsonValueKind.False)
                        })
                        .Where(p => p.Path != null)
                        .ToList()
                    : null;
                if (projects == null || projects.Any(p => p.Unsaved))
                {
                    lock (_gate)
                    {
                        if (entry.Clients.Count == 0)
                        {
                            entry.OrphanedFrom = previousClient;
                            entry.OrphanedSinceUtc = DateTime.UtcNow;
                        }
                    }

                    Log("TIA Portal process " + entry.Key + " is orphaned: " + previousClient + " ended without release and "
                        + (projects == null ? "the projects could not be read" : string.Join(", ", projects.Where(p => p.Unsaved).Select(p => p.Path)) + " has unsaved changes")
                        + ". It stays open; another client can take it over with TiaInstance(attach) and decide with TiaInstance(release, save).");
                    return;
                }

                Log("TIA Portal process " + entry.Key + " stays open after " + previousClient + " ended without release (no unsaved changes); "
                    + "TiaInstance(acquire) can reuse it when no project is open.");
            }
            catch (Exception ex) when (ex is TiaMcpException || ex is InvalidOperationException || ex is OperationCanceledException)
            {
                Log("Handling the instance " + entry.Key + " left by " + previousClient + " failed: " + ex.Message);
            }
        }

        /// <summary>TIA status of the default client's instance, or a combined status when several instances run.</summary>
        public TiaStatusSnapshot GetTiaStatus()
        {
            var sessions = SnapshotSessions().Where(s => s.Bridge != null).ToList();
            if (sessions.Count == 0)
            {
                return _control.GetTiaStatus();
            }

            if (sessions.Count == 1)
            {
                return sessions[0].Bridge.GetTiaStatus();
            }

            var statuses = sessions.Select(s => s.Bridge.GetTiaStatus()).ToList();
            var busy = statuses.FirstOrDefault(s => s.State == "busy");
            var hung = statuses.FirstOrDefault(s => s.State == "notResponding");
            var lead = hung ?? busy ?? statuses[0];
            var combined = new TiaStatusSnapshot
            {
                State = lead.State,
                Projects = statuses.SelectMany(s => s.Projects ?? Array.Empty<string>()).ToArray(),
                ProjectPaths = statuses.SelectMany(s => s.ProjectPaths ?? Array.Empty<string>()).ToArray(),
                BusyOperation = busy?.BusyOperation,
                BusyElapsedMs = busy?.BusyElapsedMs,
                NotRespondingSinceUtc = hung?.NotRespondingSinceUtc,
                LastCall = statuses.OrderByDescending(s => s.LastCallEndedUtc ?? DateTime.MinValue).First().LastCall,
                LastCallMs = statuses.OrderByDescending(s => s.LastCallEndedUtc ?? DateTime.MinValue).First().LastCallMs,
                LastCallEndedUtc = statuses.Max(s => s.LastCallEndedUtc),
                LastCallOk = statuses.OrderByDescending(s => s.LastCallEndedUtc ?? DateTime.MinValue).First().LastCallOk
            };
            combined.Summary = statuses.Count + " TIA instances (PID " + string.Join(", ", statuses.Select(s => s.ProcessId)) + "): "
                + TiaBridgeService.BuildStatusSummary(lead);
            return combined;
        }

        /// <summary>
        /// Status of every TIA session with its bound clients, ordered by process id (sessions still starting have no
        /// process id yet and state <c>starting</c>). Never touches Openness.
        /// </summary>
        public IReadOnlyList<TiaInstanceStatus> GetInstanceStatuses()
        {
            var result = new List<TiaInstanceStatus>();
            foreach (var entry in SnapshotSessions())
            {
                string[] clients;
                string leaseHolder = null;
                DateTime? leaseExpiresUtc = null;
                string orphanedFrom;
                lock (_gate)
                {
                    clients = entry.Clients.Select(ClientDisplayNameLocked).ToArray();
                    orphanedFrom = entry.OrphanedFrom;
                    if (entry.Lease != null && entry.Lease.ExpiresUtc > DateTime.UtcNow)
                    {
                        leaseHolder = entry.Lease.ClientName ?? entry.Lease.ClientId;
                        leaseExpiresUtc = entry.Lease.ExpiresUtc;
                    }
                }

                var status = entry.Bridge != null && entry.Key > 0
                    ? entry.Bridge.GetTiaStatus()
                    : new TiaStatusSnapshot { State = "starting" };
                result.Add(new TiaInstanceStatus(entry.Key > 0 ? entry.Key : (int?)null, entry.Origin, status, clients)
                {
                    LeaseHolder = leaseHolder,
                    LeaseExpiresUtc = leaseExpiresUtc,
                    QueueDepth = entry.Bridge?.StaQueueDepth ?? 0,
                    Version = entry.Bridge?.TiaVersion,
                    Mode = entry.Bridge?.PortalMode,
                    OwnedByServer = entry.Key > 0 && ((entry.Bridge?.IsPortalOwnedByBridge ?? false) || WasStartedByServer(entry.Key)),
                    OrphanedFrom = orphanedFrom,
                    Worker = entry.Bridge is WorkerTiaSession worker
                        ? "worker " + worker.WorkerProcessId + (worker.IsWorkerAlive ? (worker.IsResponsive ? string.Empty : " (not answering)") : " (ended)")
                        : entry.Bridge != null ? "in UI process" : "-"
                });
            }

            return result.OrderBy(s => s.ProcessId ?? int.MaxValue).ToList();
        }

        /// <summary>
        /// UI action of the Online access dialog: reads the project server connections of every TIA Portal version, so the
        /// user does not have to type them. Only reads; never ticks a server. First from the settings file of each version
        /// (<see cref="ProjectServerSettingsFile"/>: no TIA Portal needed, also versions that do not run); a running instance
        /// of a version whose file could not be read is asked through Openness (TiaPortal.ProjectServers). Without
        /// <paramref name="attach"/> only instances that already have a session are asked (no Openness access dialog);
        /// with it, the others are attached first, as a call of a client would.
        /// </summary>
        public async Task<ProjectServerScanResult> ScanProjectServersAsync(bool attach, CancellationToken cancellationToken = default)
        {
            var result = new ProjectServerScanResult();
            var files = await Task.Run(() => ProjectServerSettingsFile.ReadAll(), cancellationToken).ConfigureAwait(false);
            result.Servers.AddRange(files.Servers);
            result.ReadVersions.AddRange(files.ReadVersions);
            result.Errors.AddRange(files.Errors);
            var readFromFile = new HashSet<string>(files.ReadVersions, StringComparer.OrdinalIgnoreCase);

            // Openness only for running versions without a readable settings file: listing the processes in detail can
            // start a discovery worker per version, which is not needed when every file was read.
            try
            {
                if (TiaProcessDiscovery.List().All(p => p.VersionLabel != null && readFromFile.Contains(p.VersionLabel)))
                {
                    return result;
                }
            }
            catch (System.Management.ManagementException ex)
            {
                Log("Listing TIA Portal processes for the project server list failed: " + ex.Message);
            }

            PruneDeadSessions();
            List<TiaProcessSnapshot> processes;
            try
            {
                processes = await ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
            {
                result.Errors.Add("Running TIA Portal instances: " + ex.Message);
                return result;
            }

            var opennessVersions = new HashSet<string>(
                TiaOpennessInstallPaths.GetInstalledInstallations().Select(i => i.VersionLabel),
                StringComparer.OrdinalIgnoreCase);
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SessionEntry entry;
                lock (_gate)
                {
                    _sessions.TryGetValue(process.ProcessId, out entry);
                }

                var version = process.Version ?? "TIA Portal";
                if (readFromFile.Contains(version))
                {
                    continue;
                }

                try
                {
                    if (entry == null || entry.Ready.Task.Status != TaskStatus.RanToCompletion || entry.Bridge == null || !entry.Bridge.IsPortalConnected)
                    {
                        if (!opennessVersions.Contains(version))
                        {
                            // Load could never read it: say so instead of offering the button.
                            result.Errors.Add(version + " (process " + process.ProcessId.ToString(CultureInfo.InvariantCulture)
                                + "): TIA Portal " + version + " with Openness is not installed.");
                            continue;
                        }

                        if (!attach)
                        {
                            result.NotAttached++;
                            continue;
                        }

                        entry = await GetOrAttachAsync(process.ProcessId, "project server list", null).ConfigureAwait(false);
                    }

                    var list = await entry.Bridge.ExecuteMcpInstanceMethodAsync(
                        TiaOpennessMultiuserOperations.MethodPrefix + "server.list",
                        new Dictionary<string, string>(),
                        cancellationToken,
                        null).ConfigureAwait(false);
                    result.Servers.AddRange(ProjectServerDiscovery.ParseServerList(list, version));
                    if (!result.ReadVersions.Contains(version, StringComparer.OrdinalIgnoreCase))
                    {
                        result.ReadVersions.Add(version);
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
                {
                    result.Errors.Add(version + " (process " + process.ProcessId.ToString(CultureInfo.InvariantCulture) + "): " + ex.Message);
                }
            }

            return result;
        }

        /// <summary>
        /// UI action "Restart worker": ends the session of <paramref name="processId"/> (TIA Portal stays open)
        /// and keeps its clients bound, so their next call attaches again through a new worker. Refused while a call
        /// runs or waits on the instance, because ending a worker in the middle of an Openness call can leave the project
        /// inconsistent. Write leases of the instance end.
        /// </summary>
        public string RestartWorker(int processId)
        {
            SessionEntry entry;
            lock (_gate)
            {
                if (!_sessions.TryGetValue(processId, out entry))
                {
                    return "No session for TIA Portal process " + processId + ".";
                }

                var bridge = entry.Bridge;
                if (string.Equals(bridge?.PortalMode, "WithoutUserInterface", StringComparison.OrdinalIgnoreCase))
                {
                    // A TIA Portal without user interface ends with the program that started it.
                    return "TIA Portal process " + processId + " runs without user interface and would end with its worker; "
                           + "the worker is not restarted.";
                }

                var responsive = !(bridge is WorkerTiaSession w) || w.IsResponsive;
                if (bridge != null && responsive && (bridge.StaQueueDepth > 0 || !string.IsNullOrEmpty(bridge.StaCurrentWorkName)))
                {
                    return "TIA Portal process " + processId + " is running a call (" + bridge.StaCurrentWorkName
                           + "); restart the worker when it is idle.";
                }

                _sessions.Remove(processId);
                entry.Lease = null;
            }

            PersistState();
            Log("Worker of TIA Portal process " + processId + " restarted by the user; bound clients attach again on their next call.");
            _ = Task.Run(() => DisposeEntry(entry, "worker restart requested in the UI"));
            return "Restarting the worker of TIA Portal process " + processId + "; TIA Portal stays open.";
        }

        /// <summary>
        /// UI action "Release clients": ends the binding of every client to <paramref name="processId"/>; the clients get a
        /// notice on their next call. TIA Portal and the session stay as they are.
        /// </summary>
        public string ReleaseInstanceClients(int processId)
        {
            List<string> released;
            lock (_gate)
            {
                if (!_sessions.TryGetValue(processId, out var entry))
                {
                    return "No session for TIA Portal process " + processId + ".";
                }

                released = entry.Clients.ToList();
                foreach (var clientId in released)
                {
                    if (_clients.TryGetValue(clientId, out var client) && client.Bound == processId)
                    {
                        client.Bound = null;
                        client.PendingNotice = "The user released this client's binding to TIA Portal process " + processId
                            + " in the server window. Bind again with TiaInstance(acquire) or TiaInstance(attach).";
                    }
                }

                entry.Clients.Clear();
                entry.Lease = null;
            }

            PersistState();
            Log("The user released " + released.Count + " client binding(s) of TIA Portal process " + processId + ".");
            return released.Count + " client binding(s) of TIA Portal process " + processId + " released.";
        }

        /// <summary>
        /// Runs the Openness access test on the session of <paramref name="processId"/> when one exists, otherwise on a new
        /// session; a TIA instance started by the test stays connected as a free instance.
        /// </summary>
        public async Task<TiaOpennessAccessTestResult> TestOpennessAccessAsync(
            int? processId,
            IProgress<TiaOpennessAccessTestStage> progress = null,
            CancellationToken cancellationToken = default)
        {
            SessionEntry existing = null;
            if (processId.HasValue)
            {
                lock (_gate)
                {
                    _sessions.TryGetValue(processId.Value, out existing);
                }
            }

            if (existing != null)
            {
                await existing.Ready.Task.ConfigureAwait(false);
                return await TestAccessOnSessionAsync(existing.Bridge, processId, progress, cancellationToken).ConfigureAwait(false);
            }

            var bridge = await CreateBridgeAsync(null).ConfigureAwait(false);
            TiaOpennessAccessTestResult result;
            try
            {
                result = await TestAccessOnSessionAsync(bridge, processId, progress, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await Task.Run(() => bridge.Dispose()).ConfigureAwait(false);
                throw;
            }

            var pid = bridge.AttachedProcessId;
            if (bridge.IsPortalConnected && pid.HasValue)
            {
                await bridge.PinAsync(pid).ConfigureAwait(false);
                if (TryAdoptBridge(pid.Value, bridge, "accessTest"))
                {
                    return result;
                }
            }

            await Task.Run(() => bridge.Dispose()).ConfigureAwait(false);
            return result;
        }

        /// <summary>
        /// The access test runs where the session attaches: in the worker (so "Yes to all" covers TiaMcpXE.Worker.exe) or in
        /// this process.
        /// </summary>
        private async Task<TiaOpennessAccessTestResult> TestAccessOnSessionAsync(
            ITiaSession session,
            int? processId,
            IProgress<TiaOpennessAccessTestStage> progress,
            CancellationToken cancellationToken)
        {
            switch (session)
            {
                case WorkerTiaSession worker:
                    var running = (await ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false)).Select(p => p.ProcessId).ToList();
                    return await worker.TestOpennessAccessAsync(processId, progress, running, cancellationToken).ConfigureAwait(false);
                case TiaBridgeService inProcess:
                    return await inProcess.TestOpennessAccessAsync(processId, progress, cancellationToken).ConfigureAwait(false);
                default:
                    throw new InvalidOperationException("Unknown session type " + session?.GetType().Name + ".");
            }
        }

        public Task<object> ExecuteMcpInstanceMethodAsync(string method, IDictionary<string, string> arguments = null)
        {
            return ExecuteMcpInstanceMethodAsync(method, arguments, CancellationToken.None, null);
        }

        public Task<object> ExecuteMcpInstanceMethodAsync(string method, IDictionary<string, string> arguments, CancellationToken cancellationToken)
        {
            return ExecuteMcpInstanceMethodAsync(method, arguments, cancellationToken, null);
        }

        public async Task<object> ExecuteMcpInstanceMethodAsync(
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken,
            ITiaCallObserver observer)
        {
            var normalized = (method ?? string.Empty).Trim().ToLowerInvariant();
            var client = (observer as ITiaClientCall)?.Client ?? new McpClientContext(McpClientContext.DefaultId);
            var callArgs = new Dictionary<string, string>(arguments ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            callArgs.TryGetValue(InstanceKey, out var instanceArg);
            callArgs.Remove(InstanceKey);
            var args = new StringLookupArgs(callArgs);
            var state = GetClientState(client);

            switch (normalized)
            {
                case "server.ping":
                case "tia.version.info":
                    return await _control.ExecuteMcpInstanceMethodAsync(normalized, callArgs, cancellationToken, observer).ConfigureAwait(false);
                case "server.transcript.export":
                    return ExportTranscript(client, state, args, instanceArg);
                case "server.call.stats":
                    return CallStatistics(client, args, instanceArg);
                case "server.diagnostics.package":
                    return CreateDiagnosticsPackage(args.AsInt("minutes") ?? McpDiagnosticsPackage.DefaultMinutes);
                case "server.status":
                    return WithRouting(
                        await _control.ExecuteMcpInstanceMethodAsync(normalized, callArgs, cancellationToken, observer).ConfigureAwait(false),
                        state);
                case "tia.project.compatibility":
                    return await CompatibilityAsync(callArgs, instanceArg, state, observer, cancellationToken).ConfigureAwait(false);
                default:
                    if (normalized.StartsWith("plcsim.", StringComparison.Ordinal))
                    {
                        // S7-PLCSIM V21 runs outside TIA Portal: the host answers it without a TIA session (TiaPlcSim).
                        observer?.OnStarted();
                        try
                        {
                            return Materialize(await Task.Run(() => _plcSim.Execute(normalized, args), cancellationToken).ConfigureAwait(false));
                        }
                        finally
                        {
                            observer?.OnCompleted();
                        }
                    }

                    if (normalized.StartsWith(TiaProjectFileOperations.MethodPrefix, StringComparison.Ordinal))
                    {
                        // TiaProjectFile reads the files in an OfflineReader process of the host, without a TIA session.
                        return await ExecuteProjectFileAsync(normalized, args, state, observer, cancellationToken).ConfigureAwait(false);
                    }

                    if (normalized.StartsWith(TiaStep7ProjectOperations.MethodPrefix, StringComparison.Ordinal))
                    {
                        // TiaStep7Project reads the files in an OfflineReader process of the host, without a TIA session.
                        return await ExecuteStep7ProjectAsync(normalized, args, observer, cancellationToken).ConfigureAwait(false);
                    }

                    if (normalized.StartsWith(TiaPlcOnlineOperations.MethodPrefix, StringComparison.Ordinal))
                    {
                        // TiaPlcOnline connects to the CPU in an OfflineReader process of the host, without a TIA session.
                        return await ExecutePlcOnlineAsync(normalized, args, observer, cancellationToken).ConfigureAwait(false);
                    }

                    if (!normalized.StartsWith("tia.instance.", StringComparison.Ordinal))
                    {
                        return await RouteAsync(normalized, callArgs, instanceArg, state, observer, cancellationToken).ConfigureAwait(false);
                    }

                    // The router runs instance operations itself (several steps on different STA threads): report the call
                    // as running from the start, so TiaJob shows running instead of queued while TIA starts or attaches.
                    observer?.OnStarted();
                    try
                    {
                        return await ExecuteInstanceOperationAsync(normalized, args, state, observer, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        AttributeToBinding(observer, state);
                        observer?.OnCompleted();
                    }
            }
        }

        private async Task<object> ExecuteInstanceOperationAsync(
            string method,
            StringLookupArgs args,
            ClientState state,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            switch (method)
            {
                case "tia.instance.list":
                    return await ListInstancesAsync(state, cancellationToken).ConfigureAwait(false);
                case "tia.instance.info":
                    return await InfoAsync(state, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.attach":
                    return await AttachAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.start":
                    return await StartAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.use":
                    return await UseAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.acquire":
                    return await AcquireAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.disconnect":
                    return await DisconnectClientAsync(state).ConfigureAwait(false);
                case "tia.instance.terminate":
                    return await TerminateAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.lock":
                    return await LockAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                case "tia.instance.unlock":
                    return Unlock(state, args);
                case "tia.instance.versions":
                    return Versions();
                case "tia.instance.capabilities":
                    return await CapabilitiesAsync(state, args, cancellationToken).ConfigureAwait(false);
                case "tia.instance.release":
                    return await ReleaseAsync(state, args, observer, cancellationToken).ConfigureAwait(false);
                default:
                    throw new InvalidOperationException("Unknown method: " + method);
            }
        }

        /// <summary>
        /// Files an instance operation (attach, acquire, start, use, ...) under the instance the client is bound to
        /// afterwards, so the activity log shows it in that instance's tab.
        /// </summary>
        private void AttributeToBinding(ITiaCallObserver observer, ClientState state)
        {
            if (!(observer is ITiaClientCall clientCall) || clientCall.TargetProcessId.HasValue)
            {
                return;
            }

            int? bound;
            lock (_gate)
            {
                bound = state.Bound;
            }

            if (bound.HasValue && bound.Value > 0)
            {
                clientCall.TargetProcessId = bound.Value;
            }
        }

        // ---- routing ----

        private async Task<object> RouteAsync(
            string method,
            Dictionary<string, string> args,
            string instanceArg,
            ClientState state,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            DeliverPendingNotice(state, observer);
            var entry = await ResolveSessionAsync(state, instanceArg, observer, cancellationToken).ConfigureAwait(false);
            if (observer is ITiaClientCall clientCall && entry.Key > 0)
            {
                clientCall.TargetProcessId = entry.Key;
            }

            CheckLease(entry, state, method);
            try
            {
                return await entry.Bridge.ExecuteMcpInstanceMethodAsync(method, args, cancellationToken, observer).ConfigureAwait(false);
            }
            catch (TiaMcpException ex) when (ex.Code == McpErrorCodes.SessionLost && !IsProcessAlive(entry.Key))
            {
                ForgetDeadSession(entry, "TIA Portal process " + entry.Key + " exited.");
                throw;
            }
        }

        /// <summary>Session for a call: explicit instance, the client's binding, or an automatic binding.</summary>
        private async Task<SessionEntry> ResolveSessionAsync(
            ClientState state,
            string instanceArg,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            PruneDeadSessions();
            if (!string.IsNullOrWhiteSpace(instanceArg))
            {
                var processId = ResolveProcessId(instanceArg, InstanceKey);
                return await GetOrAttachAsync(processId, "instance", observer).ConfigureAwait(false);
            }

            SessionEntry bound = null;
            int? released = null;
            lock (_gate)
            {
                if (state.Bound.HasValue && !_sessions.TryGetValue(state.Bound.Value, out bound))
                {
                    released = state.Bound;
                    state.Bound = null;
                }
            }

            if (bound != null)
            {
                await bound.Ready.Task.ConfigureAwait(false);
                return bound;
            }

            // The session was released (idle detach) while the process lives on: bind the client to the same process again
            // instead of auto-attach, which fails as soon as several TIA processes run.
            if (released.HasValue && released.Value > 0 && IsProcessAlive(released.Value))
            {
                var again = await GetOrAttachAsync(released.Value, "rebind", observer).ConfigureAwait(false);
                Bind(state, again, state.ExplicitlyBound);
                AddNotice(observer, "Bound this client again to TIA Portal process " + released.Value + " (its session had been released).");
                return again;
            }

            if (!state.AutoAttachSuppressed && !state.LostProcessId.HasValue && !state.Bound.HasValue)
            {
                var restored = await TryRestoreBindingAsync(state, observer).ConfigureAwait(false);
                if (restored != null)
                {
                    return restored;
                }
            }

            return await AutoBindAsync(state, observer, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// A client is never bound silently. A session tool without a binding fails with
        /// NO_INSTANCE_BOUND; the error lists every way to bind (acquire with its arguments, attach, start), the installed
        /// versions with the preferred one (always the highest) and the running instances, so the model knows what to call.
        /// </summary>
        private async Task<SessionEntry> AutoBindAsync(ClientState state, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            int? lost;
            lock (_gate)
            {
                lost = state.LostProcessId;
            }

            var guidance = await BuildBindingGuidanceAsync(state, cancellationToken).ConfigureAwait(false);
            if (lost.HasValue)
            {
                // A client that chose its instance must not continue on another one after that instance ended.
                throw new TiaMcpException(
                    McpErrorCodes.SessionLost,
                    "The TIA Portal process " + lost.Value + " this client was bound to has ended; it is not replaced by another "
                    + "instance automatically.",
                    guidance.Hint,
                    details: guidance.Details);
            }

            throw new TiaMcpException(
                McpErrorCodes.NoInstanceBound,
                "This client is not bound to a TIA Portal instance; the server never binds silently. Bind it first.",
                guidance.Hint,
                details: guidance.Details);
        }

        /// <summary>Highest installed TIA version with Openness (the preferred version for acquire).</summary>
        private static string PreferredVersionLabel()
        {
            return TiaOpennessInstallPaths.GetInstalledInstallations().FirstOrDefault()?.VersionLabel;
        }

        /// <summary>
        /// Hint and details for NO_INSTANCE_BOUND and VERSION_REQUIRED: the acquire call with its arguments, the other ways
        /// to bind, the installed versions with the preferred (highest) one, and the running instances.
        /// </summary>
        private async Task<(string Hint, object Details)> BuildBindingGuidanceAsync(ClientState state, CancellationToken cancellationToken)
        {
            var preferred = PreferredVersionLabel() ?? "V21";
            var installed = TiaOpennessInstallPaths.GetInstalledInstallations().Select(i => i.VersionLabel).ToArray();
            List<TiaProcessSnapshot> processes;
            try
            {
                processes = await ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (TiaMcpException ex)
            {
                Log("Listing TIA Portal processes for the binding guidance failed: " + ex.Message);
                processes = new List<TiaProcessSnapshot>();
            }

            var running = new List<object>();
            foreach (var process in processes)
            {
                SessionEntry entry;
                bool reserved;
                string[] boundClients;
                lock (_gate)
                {
                    _sessions.TryGetValue(process.ProcessId, out entry);
                    reserved = _reservedForAcquire.Contains(process.ProcessId);
                    boundClients = entry == null ? Array.Empty<string>() : entry.Clients.Select(ClientDisplayNameLocked).ToArray();
                }

                running.Add(new
                {
                    processId = process.ProcessId,
                    version = process.Version,
                    label = LabelOf(process.ProcessId),
                    projectPath = process.ProjectPath,
                    free = IsFree(process, entry, reserved),
                    boundClients
                });
            }

            var hint = "Call TiaInstance(acquire) with version (preferred " + preferred + ", the highest installed), e.g. "
                       + "{\"operation\":\"acquire\",\"version\":\"" + preferred + "\"}; or TiaInstance(attach) with processId of a "
                       + "listed process, or TiaInstance(start) with version for a new instance. To only read a project file (its saved state), "
                       + "TiaProjectFile needs no instance.";
            var details = new
            {
                preferredVersion = preferred,
                installedVersions = installed,
                acquire = new
                {
                    tool = "TiaInstance",
                    operation = "acquire",
                    required = new[] { "version" },
                    arguments = new
                    {
                        version = "TIA Portal version, e.g. " + preferred + "; one of: " + string.Join(", ", installed),
                        withUserInterface = "optional: true (default) for an instance with UI, false for headless",
                        label = "optional name for the instance, usable instead of the process id"
                    },
                    example = new { operation = "acquire", version = preferred },
                    effect = "Binds a free instance of that version (no project, no other client) or starts a new one."
                },
                alternatives = new[]
                {
                    "TiaInstance(attach, processId) binds a specific running process (see runningInstances), shared with its other clients.",
                    "TiaInstance(start, version) always starts a new instance.",
                    "TiaInstance(use, processId) binds a process this server already holds."
                },
                runningInstances = running
            };
            return (hint, details);
        }

        /// <summary>The session of <paramref name="processId"/>; creates and attaches it once when none exists yet.</summary>
        private async Task<SessionEntry> GetOrAttachAsync(int processId, string origin, ITiaCallObserver observer)
        {
            SessionEntry entry;
            bool create;
            lock (_gate)
            {
                ThrowIfDisposed();
                create = !_sessions.TryGetValue(processId, out entry);
                if (create)
                {
                    entry = new SessionEntry(processId, origin);
                    _sessions[processId] = entry;
                }
            }

            if (!create)
            {
                await entry.Ready.Task.ConfigureAwait(false);
                return entry;
            }

            ITiaSession bridge = null;
            try
            {
                bridge = await CreateBridgeAsync(processId, VersionOfProcess(processId)).ConfigureAwait(false);
                entry.Bridge = bridge;

                // Not tied to the caller's token: other clients may wait for the same attach (Openness access dialog).
                await bridge.ExecuteMcpInstanceMethodAsync(
                    "tia.instance.attach",
                    new Dictionary<string, string> { ["processId"] = processId.ToString(CultureInfo.InvariantCulture) },
                    CancellationToken.None,
                    new NoticeForwarder(observer)).ConfigureAwait(false);
                entry.Ready.TrySetResult(true);
                Log("Session for TIA Portal process " + processId + " attached (" + origin + ").");
                return entry;
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (_sessions.TryGetValue(processId, out var registered) && ReferenceEquals(registered, entry))
                    {
                        _sessions.Remove(processId);
                    }
                }

                entry.Ready.TrySetException(ex);
                if (bridge != null)
                {
                    await Task.Run(() => bridge.Dispose()).ConfigureAwait(false);
                }

                throw;
            }
        }

        /// <summary>
        /// New session for one TIA Portal process: in its own worker process by default (plan phase 3), in this process when
        /// <see cref="InProcessSessionsEnvironmentVariable"/> is set or the worker executable is missing.
        /// </summary>
        private async Task<ITiaSession> CreateBridgeAsync(int? pinnedProcessId, int? majorVersion = null)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(_dllPath) || !_control.IsBridgeReady)
            {
                throw new TiaMcpException(McpErrorCodes.NotConnected, "Openness is not loaded (bridgeReady false).",
                    "Fix the Siemens.Engineering DLL in TiaMcpXE.UI, then retry.");
            }

            var dllPath = OpennessDllForVersion(majorVersion);
            var workerExe = WorkerExecutablePath();
            if (workerExe == null)
            {
                if (!string.Equals(dllPath, _dllPath, StringComparison.OrdinalIgnoreCase))
                {
                    throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                        "TIA Portal V" + majorVersion + " needs its own worker process, but sessions run in this process.",
                        "Unset " + InProcessSessionsEnvironmentVariable + " and make sure TiaMcpXE.Worker.exe is next to TiaMcpXE.UI.exe.");
                }

                return await CreateInProcessBridgeAsync(pinnedProcessId).ConfigureAwait(false);
            }

            int running;
            lock (_gate)
            {
                running = _sessions.Values.Count(s => s.Bridge is WorkerTiaSession w && w.IsWorkerAlive);
            }

            if (MaxWorkers > 0 && running >= MaxWorkers)
            {
                // A worker takes about 70 MB besides its TIA Portal; the limit keeps a slow machine usable.
                throw new TiaMcpException(
                    McpErrorCodes.Busy,
                    "The server already runs " + running + " TIA sessions in worker processes; the limit is " + MaxWorkers
                    + " (TIA_MCP_MAX_WORKERS). No session was created.",
                    "Use an instance that already has a session (TiaInstance(list), attach), or end one with TiaInstance(release), "
                    + "TiaInstance(disconnect) or TiaInstance(terminate).");
            }

            var scope = "s" + Interlocked.Increment(ref _temporaryKey).ToString(CultureInfo.InvariantCulture);
            var worker = await WorkerTiaSession.StartAsync(workerExe, dllPath, pinnedProcessId, scope, CancellationToken.None).ConfigureAwait(false);
            worker.DiagnosticsLogDirectory = _diagnosticsLogDirectory;
            worker.LogReceived += (_, message) => RaiseLog(PrefixLog(worker, message));
            worker.WorkerLost += (_, reason) =>
            {
                Log("Worker " + worker.WorkerProcessId + " ended: " + reason);
                PruneDeadSessions();
            };
            Log("Started worker " + worker.WorkerProcessId + " (Openness " + worker.TiaVersion + ")"
                + (pinnedProcessId.HasValue ? " for TIA Portal process " + pinnedProcessId.Value : string.Empty) + ".");
            return worker;
        }

        /// <summary>
        /// Openness entry assembly for <paramref name="majorVersion"/>; null means the version the UI loaded. A version that
        /// is not installed fails with <c>VERSION_NOT_INSTALLED</c> and lists the installed ones.
        /// </summary>
        private string OpennessDllForVersion(int? majorVersion)
        {
            var loaded = TiaOpennessInstallPaths.LoadedInstallation;
            if (!majorVersion.HasValue || (loaded != null && loaded.MajorVersion == majorVersion.Value))
            {
                return _dllPath;
            }

            if (TiaOpennessInstallPaths.TryGetInstallation(majorVersion.Value, out var installation))
            {
                return installation.EntryAssemblyPath;
            }

            throw new TiaMcpException(
                McpErrorCodes.VersionNotInstalled,
                "TIA Portal V" + majorVersion.Value + " with Openness is not installed.",
                "Installed: " + InstalledVersionsText() + ". TiaInstance(versions) lists them.");
        }

        private static string InstalledVersionsText()
        {
            var labels = TiaOpennessInstallPaths.GetInstalledInstallations().Select(i => i.VersionLabel).ToList();
            return labels.Count == 0 ? "none" : string.Join(", ", labels);
        }

        /// <summary>
        /// TIA Portal processes of all versions: the process list finds them and their version without Openness;
        /// Openness details (mode, project, attached clients) come from the control bridge for the loaded version and from
        /// a discovery worker per other installed version, which never attaches. Processes of a version without Openness
        /// are listed without details.
        /// </summary>
        private async Task<List<TiaProcessSnapshot>> ListProcessSnapshotsAsync(CancellationToken cancellationToken)
        {
            var loaded = TiaOpennessInstallPaths.LoadedInstallation;
            var result = await _control.ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
            foreach (var snapshot in result)
            {
                snapshot.Version = loaded?.VersionLabel;
            }

            IReadOnlyList<TiaProcessDiscovery.TiaProcessInfo> discovered;
            try
            {
                discovered = TiaProcessDiscovery.List();
            }
            catch (System.Management.ManagementException ex)
            {
                Log("Listing TIA Portal processes of other versions failed: " + ex.Message);
                return result;
            }

            var known = new HashSet<int>(result.Select(s => s.ProcessId));
            foreach (var group in discovered
                         .Where(p => !known.Contains(p.ProcessId) && p.MajorVersion.HasValue && p.MajorVersion != loaded?.MajorVersion)
                         .GroupBy(p => p.MajorVersion.Value))
            {
                List<TiaProcessSnapshot> details = null;
                try
                {
                    var worker = await GetDiscoveryWorkerAsync(group.Key).ConfigureAwait(false);
                    details = worker == null ? null : await worker.ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (TiaMcpException ex)
                {
                    Log("Openness details of the V" + group.Key + " processes are not available: " + ex.Message);
                }

                foreach (var process in group)
                {
                    var snapshot = details?.FirstOrDefault(d => d.ProcessId == process.ProcessId)
                                   ?? new TiaProcessSnapshot { ProcessId = process.ProcessId };
                    snapshot.Version = process.VersionLabel;
                    result.Add(snapshot);
                }
            }

            return result.OrderBy(s => s.ProcessId).ToList();
        }

        /// <summary>
        /// Long-lived worker of <paramref name="majorVersion"/> without a TIA session, for process lists; null when that
        /// version has no Openness or workers are off.
        /// </summary>
        private async Task<WorkerTiaSession> GetDiscoveryWorkerAsync(int majorVersion)
        {
            if (!TiaOpennessInstallPaths.TryGetInstallation(majorVersion, out var installation))
            {
                return null;
            }

            var exe = WorkerExecutablePath();
            if (exe == null)
            {
                return null;
            }

            await _discoveryGate.WaitAsync().ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                if (_discoveryWorkers.TryGetValue(majorVersion, out var existing) && existing.IsWorkerAlive)
                {
                    return existing;
                }

                existing?.Dispose();
                var worker = await WorkerTiaSession.StartAsync(exe, installation.EntryAssemblyPath, null, null, CancellationToken.None).ConfigureAwait(false);
                worker.LogReceived += (_, message) => RaiseLog("[" + installation.VersionLabel + " discovery] " + message);
                _discoveryWorkers[majorVersion] = worker;
                Log("Started discovery worker " + worker.WorkerProcessId + " for TIA Portal " + installation.VersionLabel + ".");
                return worker;
            }
            finally
            {
                _discoveryGate.Release();
            }
        }

        /// <summary>Major version of a running TIA Portal process from its executable (no Openness); null when unknown.</summary>
        private static int? VersionOfProcess(int processId)
        {
            try
            {
                return TiaProcessDiscovery.List().FirstOrDefault(p => p.ProcessId == processId)?.MajorVersion;
            }
            catch (System.Management.ManagementException)
            {
                return null;
            }
        }

        /// <summary>Environment variable that keeps TIA sessions in the UI process (fallback during the worker rollout).</summary>
        public const string InProcessSessionsEnvironmentVariable = "TIA_MCP_IN_PROCESS_SESSIONS";

        /// <summary>Tests: worker executable outside the bridge folder (the test output does not contain it).</summary>
        internal string WorkerExecutableOverride { get; set; }

        /// <summary>Worker executable next to the bridge assembly, or null for in-process sessions.</summary>
        private string WorkerExecutablePath()
        {
            var setting = Environment.GetEnvironmentVariable(InProcessSessionsEnvironmentVariable);
            if (string.Equals(setting, "1", StringComparison.OrdinalIgnoreCase) || string.Equals(setting, "true", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var path = WorkerExecutableOverride ?? System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(typeof(TiaSessionRouter).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory,
                WorkerProcessSweeper.WorkerProcessName + ".exe");
            if (System.IO.File.Exists(path))
            {
                return path;
            }

            if (Interlocked.Exchange(ref _missingWorkerLogged, 1) == 0)
            {
                Log("Worker executable not found (" + path + "); TIA sessions run in this process.");
            }

            return null;
        }

        private async Task<TiaBridgeService> CreateInProcessBridgeAsync(int? pinnedProcessId)
        {
            var bridge = new TiaBridgeService { DiagnosticsLogDirectory = _diagnosticsLogDirectory };
            try
            {
                bridge.PinnedProcessId = pinnedProcessId;
                bridge.UseSharedDialogWatcher(_control.OpennessDialogWatcher);
                bridge.LogReceived += (_, message) => RaiseLog(PrefixLog(bridge, message));
                await bridge.AssignCacheScopeAsync("s" + Interlocked.Increment(ref _temporaryKey).ToString(CultureInfo.InvariantCulture))
                    .ConfigureAwait(false);
                await bridge.ConnectAsync(_dllPath, _connectOptions).ConfigureAwait(false);
                return bridge;
            }
            catch
            {
                await Task.Run(() => bridge.Dispose()).ConfigureAwait(false);
                throw;
            }
        }

        // ---- TiaInstance operations ----

        private async Task<object> ListInstancesAsync(ClientState state, CancellationToken cancellationToken)
        {
            PruneDeadSessions();
            var processes = await ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
            var items = new List<object>();
            foreach (var process in processes)
            {
                SessionEntry entry;
                string[] boundClients;
                bool mine;
                bool reserved;
                lock (_gate)
                {
                    _sessions.TryGetValue(process.ProcessId, out entry);
                    boundClients = entry == null ? Array.Empty<string>() : entry.Clients.Select(ClientDisplayNameLocked).ToArray();
                    mine = state.Bound == process.ProcessId;
                    reserved = _reservedForAcquire.Contains(process.ProcessId);
                }

                var foreignClients = process.AttachedClientProcessIds.Count(id => id != _serverProcessId);
                var bridge = entry != null && entry.Ready.Task.Status == TaskStatus.RanToCompletion ? entry.Bridge : null;
                items.Add(new
                {
                    processId = process.ProcessId,
                    label = LabelOf(process.ProcessId),
                    version = process.Version,
                    mode = process.Mode,
                    projectPath = process.ProjectPath,
                    attachedByServer = bridge != null && bridge.IsPortalConnected,
                    ownedByServer = (bridge != null && bridge.IsPortalOwnedByBridge) || WasStartedByServer(process.ProcessId),
                    boundClients,
                    isMine = mine,
                    free = IsFree(process, entry, reserved),
                    otherOpennessClients = foreignClients,
                    queueDepth = bridge?.StaQueueDepth,
                    currentOperation = bridge == null ? null : McpToolRegistry.DisplayName(bridge.StaCurrentWorkName),
                    // Health per instance: idle, busy, notResponding, released, or notAttached.
                    status = entry?.Bridge != null ? entry.Bridge.GetTiaStatus().State : "notAttached",
                    // ready, notAnswering (frozen or stuck in native Openness code), ended, inProcess; null without session.
                    workerState = entry?.Bridge is WorkerTiaSession w
                        ? (!w.IsWorkerAlive ? "ended" : w.IsResponsive ? "ready" : "notAnswering")
                        : entry?.Bridge != null ? "inProcess" : null,
                    lease = DescribeLease(entry),
                    orphaned = DescribeOrphan(entry),
                    suggestedAction = DescribeSuggestedAction(
                        process.ProcessId, mine, IsFree(process, entry, reserved), boundClients.Length > 0)
                });
            }

            int? restoredProcessId = null;
            lock (_gate)
            {
                // The binding this client had before a server restart; its next session call takes it up again.
                var restored = !state.Bound.HasValue && !state.AutoAttachSuppressed && !state.LostProcessId.HasValue
                    ? FindRestoredBindings(state)
                    : null;
                if (restored != null && restored.Count == 1 && processes.Any(p => p.ProcessId == restored[0].ProcessId))
                {
                    restoredProcessId = restored[0].ProcessId;
                }
            }

            return Materialize(new
            {
                items,
                count = items.Count,
                startedByServer = StartedInstanceIds(new HashSet<int>(processes.Select(p => p.ProcessId))).Count,
                maxInstances = MaxStartedInstances == 0 ? (int?)null : MaxStartedInstances,
                boundProcessId = state.Bound,
                restoredBindingProcessId = restoredProcessId,
                sessionGuidance = state.Bound.HasValue
                    ? "This client is bound to TIA Portal process " + state.Bound.Value + "."
                    : restoredProcessId.HasValue
                        ? "This client was bound to TIA Portal process " + restoredProcessId.Value + " before the server restarted; "
                            + "its next session call binds it there again. TiaInstance(acquire) or TiaInstance(attach) binds another one."
                    : processes.Count == 0
                        ? "No TIA Portal process runs. TiaInstance(acquire) or TiaInstance(start) starts one (UI by default)."
                        : "This client is not bound yet. TiaInstance(acquire) takes a free instance (no project, no other client) "
                            + "or starts one; TiaInstance(attach) with processId binds a specific one."
            });
        }

        /// <summary>
        /// Next call for one row of TiaInstance(list), written as a concrete call (live test pump: a model
        /// passed processId to acquire after reading "acquire or attach with this processId").
        /// </summary>
        internal static string DescribeSuggestedAction(int processId, bool mine, bool free, bool usedByOthers)
        {
            var attach = "TiaInstance(attach) with processId=" + processId.ToString(CultureInfo.InvariantCulture);
            if (mine)
            {
                return "bound to this client";
            }

            if (free)
            {
                return "free: " + attach + " binds this process; TiaInstance(acquire) (no processId) takes any free instance";
            }

            return usedByOthers
                ? "used by other clients: " + attach + " only to share it, else TiaInstance(acquire) (no processId) for an own instance"
                : attach + " to use it";
        }

        private async Task<object> InfoAsync(ClientState state, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            DeliverPendingNotice(state, observer);
            PruneDeadSessions();
            SessionEntry bound = null;
            lock (_gate)
            {
                if (state.Bound.HasValue && !_sessions.TryGetValue(state.Bound.Value, out bound))
                {
                    state.Bound = null;
                }
            }

            if (bound != null && bound.Ready.Task.Status == TaskStatus.RanToCompletion)
            {
                var info = await bound.Bridge.ExecuteMcpInstanceMethodAsync("tia.instance.info", null, cancellationToken, observer)
                    .ConfigureAwait(false);
                var overrides = new Dictionary<string, object>();
                if (TiaOpennessInstallPaths.TryParseMajorVersion(bound.Bridge.TiaVersion, out var major, out _))
                {
                    try
                    {
                        overrides["capabilities"] = CompactCapabilities(
                            bound.Bridge.TiaVersion, await MissingFeaturesAsync(major, cancellationToken).ConfigureAwait(false));
                    }
                    catch (TiaMcpException ex)
                    {
                        overrides["capabilities"] = new { error = ex.Message };
                    }
                }

                return WithRouting(info, state, overrides);
            }

            var controlInfo = await _control.ExecuteMcpInstanceMethodAsync("tia.instance.info", null, cancellationToken, observer)
                .ConfigureAwait(false);
            return WithRouting(controlInfo, state, new Dictionary<string, object>
            {
                ["sessionConnected"] = false,
                ["sessionGuidance"] = "This client is not bound to a TIA Portal instance; the server never binds silently. Bind it "
                    + "with TiaInstance(acquire) and version, or TiaInstance(list) and TiaInstance(attach)."
            });
        }

        private async Task<object> AttachAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            var label = ReadLabel(args);
            var processId = ResolveProcessId(args.Get("processId", null) ?? (label != null && FindLabel(label).HasValue ? label : null), "processId");
            CheckLabelFree(label, processId);
            var entry = await GetOrAttachAsync(processId, "attach", observer).ConfigureAwait(false);
            Bind(state, entry);
            ApplyLabel(label, processId, observer);
            return await InfoAsync(state, observer, cancellationToken).ConfigureAwait(false);
        }

        private async Task<object> StartAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            var label = ReadLabel(args);
            CheckLabelFree(label, null);
            var entry = await StartSessionAsync(!string.Equals(args.Get("withUserInterface", "true").Trim(), "false", StringComparison.OrdinalIgnoreCase), observer, "start", await RequireVersionAsync(state, args, "start", cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            Bind(state, entry);
            ApplyLabel(label, entry.Key, observer);
            return await InfoAsync(state, observer, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Starts a new TIA Portal process (owned by the server) in its own session.</summary>
        private async Task<SessionEntry> StartSessionAsync(bool withUserInterface, ITiaCallObserver observer, string origin, int? majorVersion = null)
        {
            var temporaryKey = -Interlocked.Increment(ref _temporaryKey);
            var entry = new SessionEntry(temporaryKey, origin);
            lock (_gate)
            {
                ThrowIfDisposed();
                _sessions[temporaryKey] = entry;
            }

            ITiaSession bridge = null;
            HashSet<int> runningBefore = null;
            try
            {
                runningBefore = new HashSet<int>(
                    (await ListProcessSnapshotsAsync(CancellationToken.None).ConfigureAwait(false)).Select(p => p.ProcessId));
                var started = StartedInstanceIds(runningBefore);
                if (MaxStartedInstances > 0 && started.Count >= MaxStartedInstances)
                {
                    // A visible limit for TIA processes started by the server (TIA_MCP_MAX_INSTANCES).
                    throw new TiaMcpException(
                        McpErrorCodes.Busy,
                        "The server already runs " + started.Count + " TIA Portal instances it started (" + string.Join(", ", started)
                        + "); the limit is " + MaxStartedInstances + " (TIA_MCP_MAX_INSTANCES). No new instance was started.",
                        "Reuse a free instance with TiaInstance(acquire) or TiaInstance(attach), or end one with TiaInstance(terminate).");
                }
                bridge = await CreateBridgeAsync(null, majorVersion).ConfigureAwait(false);
                entry.Bridge = bridge;
                var startArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["withUserInterface"] = withUserInterface ? "true" : "false"
                };

                await bridge.ExecuteMcpInstanceMethodAsync("tia.instance.start", startArgs, CancellationToken.None, new NoticeForwarder(observer))
                    .ConfigureAwait(false);
                var processId = bridge.AttachedProcessId;
                lock (_gate)
                {
                    if (processId.HasValue && !_sessions.ContainsKey(processId.Value))
                    {
                        _sessions.Remove(temporaryKey);
                        entry.Key = processId.Value;
                        _sessions[processId.Value] = entry;
                    }
                }

                await bridge.PinAsync(processId).ConfigureAwait(false);
                entry.Ready.TrySetResult(true);
                Log("Started TIA Portal process " + (processId?.ToString(CultureInfo.InvariantCulture) ?? "?") + " in its own session (" + origin + ").");
                return entry;
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _sessions.Remove(temporaryKey);
                }

                entry.Ready.TrySetException(ex);
                if (bridge != null)
                {
                    await Task.Run(() => bridge.Dispose()).ConfigureAwait(false);
                }

                await RememberProcessesStartedByFailedStartAsync(runningBefore, observer).ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// A start that failed after launching TIA (e.g. the Openness access dialog timed out) leaves the process running.
        /// It is remembered as started by the server, so list reports it as ownedByServer and terminate ends it without
        /// force.
        /// </summary>
        private async Task RememberProcessesStartedByFailedStartAsync(HashSet<int> runningBefore, ITiaCallObserver observer)
        {
            if (runningBefore == null)
            {
                return;
            }

            List<int> started;
            try
            {
                started = (await ListProcessSnapshotsAsync(CancellationToken.None).ConfigureAwait(false))
                    .Select(p => p.ProcessId)
                    .Where(id => !runningBefore.Contains(id))
                    .ToList();
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                Log("Could not list TIA Portal processes after a failed start: " + ex.Message);
                return;
            }

            if (started.Count == 0)
            {
                return;
            }

            lock (_gate)
            {
                foreach (var id in started)
                {
                    _startedByFailedStart.Add(id);
                }
            }

            PersistState();

            AddNotice(observer, "TIA Portal process " + string.Join(", ", started) + " was started for this call and keeps running; "
                + "TiaInstance(attach) binds it, TiaInstance(terminate) with its processId ends it.");
        }

        /// <summary>Limit for TIA processes the server starts itself; TIA_MCP_MAX_INSTANCES, default 4, 0 = no limit.</summary>
        internal static int MaxStartedInstances
        {
            get
            {
                var raw = Environment.GetEnvironmentVariable("TIA_MCP_MAX_INSTANCES");
                return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : 4;
            }
        }

        /// <summary>
        /// Limit for TIA sessions in worker processes; TIA_MCP_MAX_WORKERS, default 6, 0 = no limit. The discovery
        /// workers (one per installed version that the UI does not load) do not count.
        /// </summary>
        internal static int MaxWorkers
        {
            get
            {
                var raw = Environment.GetEnvironmentVariable("TIA_MCP_MAX_WORKERS");
                return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : 6;
            }
        }

        /// <summary>Running processes the server started (owned sessions or remembered from a failed start).</summary>
        private List<int> StartedInstanceIds(HashSet<int> running)
        {
            lock (_gate)
            {
                return _sessions.Values
                    .Where(s => s.Key > 0 && s.Bridge != null && s.Bridge.IsPortalOwnedByBridge)
                    .Select(s => s.Key)
                    .Concat(_startedByFailedStart)
                    .Where(running.Contains)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToList();
            }
        }

        private bool WasStartedByServer(int processId)
        {
            lock (_gate)
            {
                return _startedByFailedStart.Contains(processId);
            }
        }

        private async Task<object> UseAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            var label = ReadLabel(args);
            var processId = ResolveProcessId(args.Get("processId", null) ?? (label != null && FindLabel(label).HasValue ? label : null), "processId");
            CheckLabelFree(label, processId);
            SessionEntry entry;
            lock (_gate)
            {
                _sessions.TryGetValue(processId, out entry);
            }

            if (entry == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "TIA Portal process " + processId + " has no session in this server.",
                    "Use TiaInstance(attach) with processId " + processId + " to attach it (may show the Openness access dialog).");
            }

            await entry.Ready.Task.ConfigureAwait(false);
            Bind(state, entry);
            ApplyLabel(label, processId, observer);
            return await InfoAsync(state, observer, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Binds the client to a free TIA instance of the requested mode (no open project, no client of this server, no other
        /// Openness client) or starts a new one. The candidate is reserved first, so two clients never get the same instance.
        /// </summary>
        private async Task<object> AcquireAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            var withUi = !string.Equals(args.Get("withUserInterface", "true").Trim(), "false", StringComparison.OrdinalIgnoreCase);
            var mode = withUi ? TiaAutoAttachPolicy.UserInterfaceMode : "WithoutUserInterface";
            var label = ReadLabel(args);
            CheckLabelFree(label, null);
            int? majorVersion = await RequireVersionAsync(state, args, "acquire", cancellationToken).ConfigureAwait(false);
            var versionLabel = "V" + majorVersion.Value.ToString(CultureInfo.InvariantCulture);
            PruneDeadSessions();

            int? currentBinding;
            lock (_gate)
            {
                currentBinding = state.Bound;
            }

            var processes = await ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
            int? candidate = null;
            lock (_gate)
            {
                var free = processes
                    .Where(p => string.Equals(p.Mode, mode, StringComparison.OrdinalIgnoreCase))
                    .Where(p => versionLabel == null || string.Equals(p.Version, versionLabel, StringComparison.OrdinalIgnoreCase))
                    .Where(p => p.ProcessId != currentBinding)
                    .Select(p => new
                    {
                        Process = p,
                        Entry = _sessions.TryGetValue(p.ProcessId, out var e) ? e : null
                    })
                    .Where(x => IsFree(x.Process, x.Entry, _reservedForAcquire.Contains(x.Process.ProcessId)))
                    // An instance this server already holds needs no new attach (and no access dialog).
                    .OrderByDescending(x => x.Entry != null)
                    .FirstOrDefault();
                if (free != null)
                {
                    candidate = free.Process.ProcessId;
                    _reservedForAcquire.Add(candidate.Value);
                }
            }

            SessionEntry entry;
            if (candidate.HasValue)
            {
                try
                {
                    entry = await GetOrAttachAsync(candidate.Value, "acquire", observer).ConfigureAwait(false);
                    if (entry.Bridge != null && (await entry.Bridge.ReadOpenProjectCountAsync().ConfigureAwait(false) ?? 0) > 0)
                    {
                        AddNotice(observer, "TIA Portal process " + candidate.Value + " has a project open; it is used anyway because "
                            + "the project was opened after the free check.");
                    }

                    Bind(state, entry);
                }
                finally
                {
                    lock (_gate)
                    {
                        _reservedForAcquire.Remove(candidate.Value);
                    }
                }

                AddNotice(observer, "Acquired free TIA Portal process " + candidate.Value + " (" + versionLabel + ", " + mode + ").");
            }
            else
            {
                entry = await StartSessionAsync(withUi, observer, "acquire", majorVersion)
                    .ConfigureAwait(false);
                Bind(state, entry);
                AddNotice(observer, "No free TIA Portal " + versionLabel + " instance (" + mode + "); started a new one.");
            }

            ApplyLabel(label, entry.Key, observer);
            return await InfoAsync(state, observer, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Ends this client's work on its instance. An instance the server started and nobody else uses is
        /// closed: its projects are saved (<c>save: true</c>) or discarded (<c>save: false</c>), and unsaved changes without
        /// a decision are refused with PROJECT_UNSAVED, nothing released. A shared or foreign instance stays open; only the
        /// binding ends (as <c>disconnect</c>).
        /// </summary>
        private async Task<object> ReleaseAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            int? processId;
            SessionEntry entry = null;
            bool othersBound;
            lock (_gate)
            {
                processId = state.Bound;
                if (processId.HasValue)
                {
                    _sessions.TryGetValue(processId.Value, out entry);
                }

                othersBound = entry != null && entry.Clients.Any(c => c != state.Id);
            }

            if (!processId.HasValue)
            {
                return Materialize(new { released = false, note = "This client is not bound to a TIA Portal instance." });
            }

            var owned = (entry?.Bridge != null && entry.Bridge.IsPortalOwnedByBridge) || WasStartedByServer(processId.Value);
            bool? save = string.IsNullOrWhiteSpace(args.Get("save", null)) ? (bool?)null : args.AsBool("save");
            if (!owned || othersBound)
            {
                await DisconnectClientAsync(state).ConfigureAwait(false);
                return Materialize(new
                {
                    released = true,
                    processId,
                    closed = false,
                    note = othersBound
                        ? "Other clients still use TIA Portal process " + processId + "; it stays open for them."
                        : "TIA Portal process " + processId + " was not started by the server and stays open."
                });
            }

            var closedProjects = new List<object>();
            if (entry != null)
            {
                await entry.Ready.Task.ConfigureAwait(false);
                var list = (JsonElement)Materialize(
                    await entry.Bridge.ExecuteMcpInstanceMethodAsync("tia.project.list", null, cancellationToken, observer).ConfigureAwait(false));
                var projects = list.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
                    ? items.EnumerateArray()
                        .Select(i => new
                        {
                            Path = i.TryGetProperty("path", out var p) ? p.GetString() : null,
                            // Unknown counts as unsaved.
                            Unsaved = !(i.TryGetProperty("unsavedChanges", out var u) && u.ValueKind == JsonValueKind.False)
                        })
                        .Where(p => p.Path != null)
                        .ToList()
                    : null;
                var unsaved = projects?.Where(p => p.Unsaved).Select(p => p.Path).ToList() ?? new List<string>();
                if (unsaved.Count > 0 && save == null)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.ProjectUnsaved,
                        "TIA Portal process " + processId + " has unsaved changes in " + string.Join(", ", unsaved) + "; nothing was released.",
                        "Pass save: true to save and close, or save: false to discard the changes.",
                        details: new { unsavedProjects = unsaved });
                }

                foreach (var project in projects ?? Enumerable.Empty<object>().Select(_ => new { Path = (string)null, Unsaved = false }).ToList())
                {
                    var closeArgs = new Dictionary<string, string> { ["path"] = project.Path };
                    closeArgs[save == true ? "save" : "discardChanges"] = "true";
                    await entry.Bridge.ExecuteMcpInstanceMethodAsync("tia.project.close", closeArgs, cancellationToken, observer).ConfigureAwait(false);
                    closedProjects.Add(new { path = project.Path, saved = save == true && project.Unsaved, discarded = save != true && project.Unsaved });
                }
            }

            var terminated = await TerminateAsync(state, new StringLookupArgs(new Dictionary<string, string>
            {
                ["processId"] = processId.Value.ToString(CultureInfo.InvariantCulture)
            }), observer, cancellationToken).ConfigureAwait(false);
            return Materialize(new
            {
                released = true,
                processId,
                closed = true,
                projects = closedProjects,
                terminate = terminated
            });
        }

        private async Task<object> DisconnectClientAsync(ClientState state)
        {
            SessionEntry entry = null;
            SessionEntry released = null;
            int remaining = 0;
            lock (_gate)
            {
                state.AutoAttachSuppressed = true;
                state.LostProcessId = null;
                if (state.Bound.HasValue && _sessions.TryGetValue(state.Bound.Value, out entry))
                {
                    entry.Clients.Remove(state.Id);
                    if (entry.Lease != null && entry.Lease.ClientId == state.Id)
                    {
                        entry.Lease = null;
                    }

                    remaining = entry.Clients.Count;
                    if (ShouldReleaseLocked(entry))
                    {
                        _sessions.Remove(entry.Key);
                        released = entry;
                    }
                }

                state.Bound = null;
            }

            if (released != null)
            {
                await Task.Run(() => DisposeEntry(released, "its last client disconnected")).ConfigureAwait(false);
            }

            PersistState();
            return Materialize(new
            {
                disconnected = true,
                processId = entry?.Key > 0 ? entry.Key : (int?)null,
                sessionReleased = released != null,
                otherClients = remaining,
                note = entry == null
                    ? "This client was not bound to a TIA Portal instance."
                    : released != null
                        ? "No other client used the instance; the server detached from it (the TIA process keeps running)."
                        : remaining > 0
                            ? "Other clients still use the instance; it stays attached for them."
                            : "The instance was started by the server and stays running as a free instance for TiaInstance(acquire)."
            });
        }

        private async Task<object> TerminateAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            var force = args.AsBool("force");
            int processId;
            var raw = args.Get("processId", null);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                processId = ResolveProcessId(raw, "processId");
            }
            else
            {
                lock (_gate)
                {
                    if (!state.Bound.HasValue)
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "This client is not bound to a TIA Portal instance; pass processId.",
                            "TiaInstance(list) shows the running processes.");
                    }

                    processId = state.Bound.Value;
                }
            }

            SessionEntry entry;
            string[] others;
            lock (_gate)
            {
                _sessions.TryGetValue(processId, out entry);
                others = entry == null
                    ? Array.Empty<string>()
                    : entry.Clients
                        .Where(c => c != state.Id && !IsOwnIdleSessionLocked(c, state, DateTime.UtcNow))
                        .Select(ClientDisplayNameLocked)
                        .ToArray();
            }

            if (others.Length > 0 && !force)
            {
                throw new TiaMcpException(
                    McpErrorCodes.SessionInUse,
                    "Terminate refused: other clients still use TIA Portal process " + processId + " (" + string.Join(", ", others) + ").",
                    "Use TiaInstance(disconnect) to release only this client's binding, or pass force: true to end the process for everyone.");
            }

            if (!force && entry != null)
            {
                // A user may have opened an own project in an instance the server started: terminate without
                // force never drops unsaved changes. A TIA Portal that does not answer in time is ended without the check.
                var unsaved = await TryReadUnsavedProjectsAsync(entry, observer, cancellationToken).ConfigureAwait(false);
                if (unsaved != null && unsaved.Count > 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.ProjectUnsaved,
                        "Terminate refused: TIA Portal process " + processId + " has unsaved changes in " + string.Join(", ", unsaved)
                        + "; nothing was ended.",
                        "Save with TiaProject(save), or finish with TiaInstance(release) and save: true or false; force: true ends the "
                        + "process and drops the changes.",
                        details: new { unsavedProjects = unsaved });
                }
            }

            var terminateArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["processId"] = processId.ToString(CultureInfo.InvariantCulture)
            };
            if (force || (others.Length == 0 && WasStartedByServer(processId)))
            {
                // A process the server started counts as its own even when the start failed and it was attached later.
                terminateArgs["force"] = "true";
            }

            object result;
            if (entry != null)
            {
                await entry.Ready.Task.ConfigureAwait(false);
                result = await entry.Bridge.ExecuteMcpInstanceMethodAsync("tia.instance.terminate", terminateArgs, cancellationToken, observer)
                    .ConfigureAwait(false);
                ForgetDeadSession(entry, "TIA Portal process " + processId + " was terminated by " + DisplayName(state) + ".");
            }
            else
            {
                result = await _control.ExecuteMcpInstanceMethodAsync("tia.instance.terminate", terminateArgs, cancellationToken, observer).ConfigureAwait(false);
            }

            lock (_gate)
            {
                if (state.Bound == processId)
                {
                    state.Bound = null;
                    if (state.ExplicitlyBound)
                    {
                        state.LostProcessId = processId;
                    }
                }
            }

            return result;
        }

        // ---- write leases ----

        private async Task<object> LockAsync(ClientState state, StringLookupArgs args, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            var ttl = DefaultLeaseTtl;
            var ttlRaw = args.Get("ttlSeconds", null);
            if (!string.IsNullOrWhiteSpace(ttlRaw))
            {
                if (!int.TryParse(ttlRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
                {
                    throw new ArgumentException("ttlSeconds must be a positive integer.");
                }

                ttl = TimeSpan.FromSeconds(Math.Min(seconds, MaxLeaseTtl.TotalSeconds));
            }

            var processRaw = args.Get("processId", null);
            var entry = await ResolveSessionAsync(state, processRaw, observer, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                var lease = entry.Lease;
                if (lease != null && lease.ClientId != state.Id && lease.ExpiresUtc > DateTime.UtcNow)
                {
                    throw LeaseHeldException(entry, lease);
                }

                entry.Lease = new WriteLease
                {
                    ClientId = state.Id,
                    ClientName = DisplayName(state),
                    Ttl = ttl,
                    ExpiresUtc = DateTime.UtcNow + ttl
                };
            }

            PersistState();
            Log(DisplayName(state) + " holds the write lease of TIA Portal process " + entry.Key + ".");
            return Materialize(new
            {
                locked = true,
                processId = entry.Key > 0 ? entry.Key : (int?)null,
                lease = DescribeLease(entry),
                note = "Changes of other clients on this instance are refused until TiaInstance(unlock), expiry, or this client "
                    + "ends. Every call of this client on the instance renews the lease."
            });
        }

        private object Unlock(ClientState state, StringLookupArgs args)
        {
            var released = new List<int>();
            var takenOver = new List<object>();
            int? onlyProcess = null;
            var raw = args.Get("processId", null);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                onlyProcess = ResolveProcessId(raw, "processId");
            }

            var force = string.Equals(args.Get("force", null)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            lock (_gate)
            {
                foreach (var entry in _sessions.Values)
                {
                    if ((onlyProcess == null || entry.Key == onlyProcess) && entry.Lease != null && entry.Lease.ClientId == state.Id)
                    {
                        entry.Lease = null;
                        released.Add(entry.Key);
                    }
                }

                if (force)
                {
                    if (onlyProcess == null)
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "force needs processId: only the lease of one instance can be taken from another client.",
                            "TiaInstance(list) shows each instance's lease holder.");
                    }

                    // A client that reconnected gets a new id and cannot renew its old lease; force
                    // releases a lease whose holder has been idle for a while, never one in active use.
                    if (_sessions.TryGetValue(onlyProcess.Value, out var target) && target.Lease != null && target.Lease.ClientId != state.Id)
                    {
                        var lease = target.Lease;
                        var idle = _clients.TryGetValue(lease.ClientId, out var holder) ? DateTime.UtcNow - holder.LastCallUtc : TimeSpan.MaxValue;
                        if (idle < ForceUnlockIdle)
                        {
                            throw new TiaMcpException(
                                McpErrorCodes.LeaseHeld,
                                lease.ClientName + " made a call " + (int)idle.TotalSeconds + " s ago and still holds the write lease of TIA Portal process "
                                + target.Key + "; force releases only leases idle for " + (int)ForceUnlockIdle.TotalMinutes + " minutes or more.",
                                "Ask the holder to call TiaInstance(unlock), or wait until " + lease.ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) + ".");
                        }

                        target.Lease = null;
                        released.Add(target.Key);
                        takenOver.Add(new { processId = target.Key, previousHolder = lease.ClientName, holderIdleSeconds = idle == TimeSpan.MaxValue ? (int?)null : (int)idle.TotalSeconds });
                        Log(DisplayName(state) + " released the write lease of " + lease.ClientName + " on TIA Portal process " + target.Key + " (force).");
                    }
                }
            }

            PersistState();
            return Materialize(new { unlocked = released.Count > 0, processIds = released, releasedFromOtherClients = takenOver.Count > 0 ? takenOver : null });
        }

        /// <summary>Refuses changes of other clients while a lease is held; renews the holder's lease.</summary>
        private void CheckLease(SessionEntry entry, ClientState state, string method)
        {
            lock (_gate)
            {
                var lease = entry.Lease;
                if (lease == null)
                {
                    return;
                }

                var now = DateTime.UtcNow;
                if (lease.ExpiresUtc <= now)
                {
                    entry.Lease = null;
                    return;
                }

                if (lease.ClientId == state.Id)
                {
                    lease.ExpiresUtc = now + lease.Ttl;
                    return;
                }

                if (!IsReadOnlyMethod(method))
                {
                    throw LeaseHeldException(entry, lease);
                }
            }
        }

        private static TiaMcpException LeaseHeldException(SessionEntry entry, WriteLease lease)
        {
            return new TiaMcpException(
                McpErrorCodes.LeaseHeld,
                lease.ClientName + " holds the write lease of TIA Portal process " + entry.Key + " until "
                + lease.ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) + "; the change was refused and nothing was changed.",
                "Read operations stay allowed. Wait for the lease to end, coordinate with the other client, or use another "
                + "instance (TiaInstance(acquire)).");
        }

        private static bool IsReadOnlyMethod(string method)
        {
            return LazyReadOnlyByMethod.Value.TryGetValue(method, out var readOnly) && readOnly;
        }

        /// <summary>Orphaned instance: previous client and since when; null otherwise.</summary>
        private object DescribeOrphan(SessionEntry entry)
        {
            lock (_gate)
            {
                return entry?.OrphanedFrom == null
                    ? null
                    : new
                    {
                        previousClient = entry.OrphanedFrom,
                        since = entry.OrphanedSinceUtc?.ToString("o", CultureInfo.InvariantCulture),
                        takeOver = "TiaInstance(attach) with processId " + entry.Key + ", then TiaInstance(release) with save true or false."
                    };
            }
        }

        private object DescribeLease(SessionEntry entry)
        {
            lock (_gate)
            {
                var lease = entry?.Lease;
                if (lease == null || lease.ExpiresUtc <= DateTime.UtcNow)
                {
                    return null;
                }

                return new
                {
                    holder = lease.ClientName,
                    expiresAt = lease.ExpiresUtc.ToString("o", CultureInfo.InvariantCulture)
                };
            }
        }

        // ---- bindings and lifecycle ----

        private ClientState GetClientState(McpClientContext client)
        {
            lock (_gate)
            {
                if (!_clients.TryGetValue(client.Id, out var state))
                {
                    state = new ClientState { Id = client.Id };
                    _clients[client.Id] = state;
                }

                state.Name = client.Name ?? state.Name;
                state.LastCallUtc = DateTime.UtcNow;
                return state;
            }
        }

        private void Bind(ClientState state, SessionEntry entry, bool explicitBinding = true)
        {
            lock (_gate)
            {
                if (state.Bound.HasValue && state.Bound != entry.Key && _sessions.TryGetValue(state.Bound.Value, out var previous))
                {
                    // The previous instance stays attached (idle detach releases foreign ones after inactivity).
                    previous.Clients.Remove(state.Id);
                }

                state.Bound = entry.Key;
                state.ExplicitlyBound = explicitBinding;
                entry.OrphanedFrom = null;
                entry.OrphanedSinceUtc = null;
                state.LostProcessId = null;
                state.AutoAttachSuppressed = false;
                entry.Clients.Add(state.Id);
            }

            PersistState();
            Log(DisplayName(state) + " is bound to TIA Portal process " + entry.Key + ".");
        }

        /// <summary>A session is released when no client is bound and the server did not start its TIA process.</summary>
        private static bool ShouldReleaseLocked(SessionEntry entry)
        {
            return entry.Clients.Count == 0
                && entry.Ready.Task.Status == TaskStatus.RanToCompletion
                && entry.Bridge != null
                && !entry.Bridge.IsPortalOwnedByBridge;
        }

        private bool IsFree(TiaProcessSnapshot process, SessionEntry entry, bool reserved)
        {
            if (reserved || !string.IsNullOrEmpty(process.ProjectPath))
            {
                return false;
            }

            if (entry != null && entry.Clients.Count > 0)
            {
                return false;
            }

            // A labelled instance, or one whose client may come back after a server restart, belongs to someone even while
            // no client is bound: acquire took the idle instance openpedata-z15 and overwrote its label.
            // Such an instance is reached by its label with TiaInstance(attach) or use.
            lock (_gate)
            {
                if (_labels.ContainsKey(process.ProcessId) || _restoredBindings.Any(b => b.ProcessId == process.ProcessId))
                {
                    return false;
                }
            }

            return process.AttachedClientProcessIds.All(id => id == _serverProcessId);
        }

        /// <summary>Drops sessions whose TIA process exited and tells their clients once on the next call.</summary>
        private void PruneDeadSessions()
        {
            foreach (var entry in SnapshotSessions())
            {
                if (entry.Key <= 0 || entry.Ready.Task.Status != TaskStatus.RanToCompletion)
                {
                    continue;
                }

                if (!IsProcessAlive(entry.Key))
                {
                    ForgetDeadSession(entry, "TIA Portal process " + entry.Key + " exited.");
                }
                else if (entry.Bridge is WorkerTiaSession worker && !worker.IsWorkerAlive)
                {
                    // TIA Portal survives its worker when it has a user interface; a TIA instance the
                    // server started stays the server's, so list reports it as ownedByServer and terminate needs no force.
                    if (worker.IsPortalOwnedByBridge)
                    {
                        lock (_gate)
                        {
                            _startedByFailedStart.Add(entry.Key);
                        }
                    }

                    ForgetDeadSession(entry, "The worker serving TIA Portal process " + entry.Key + " ended; TIA Portal is still running"
                        + (worker.IsPortalOwnedByBridge ? " with any unsaved changes." : "."));
                }
            }
        }

        private void ForgetDeadSession(SessionEntry entry, string reason)
        {
            lock (_gate)
            {
                if (!_sessions.TryGetValue(entry.Key, out var registered) || !ReferenceEquals(registered, entry))
                {
                    return;
                }

                _sessions.Remove(entry.Key);
                foreach (var clientId in entry.Clients)
                {
                    if (_clients.TryGetValue(clientId, out var client) && client.Bound == entry.Key)
                    {
                        client.Bound = null;
                        if (client.ExplicitlyBound)
                        {
                            client.LostProcessId = entry.Key;
                            client.PendingNotice = reason + " This client is no longer bound and is not moved to another instance "
                                + "automatically; use TiaInstance(acquire), TiaInstance(start) or TiaInstance(attach).";
                        }
                        else
                        {
                            client.PendingNotice = reason + " This client is no longer bound; the next call binds it again (or use TiaInstance(acquire)).";
                        }
                    }
                }

                entry.Clients.Clear();
                _labels.Remove(entry.Key);
                _startedByFailedStart.Remove(entry.Key);
                _restoredBindings.RemoveAll(b => b.ProcessId == entry.Key);
            }

            PersistState();
            Log("Session removed: " + reason);
            _ = Task.Run(() => DisposeEntry(entry, reason));
        }

        private void DisposeEntry(SessionEntry entry, string reason)
        {
            try
            {
                entry.Bridge?.Dispose();
                Log("Released the session of TIA Portal process " + entry.Key + " (" + reason + ").");
            }
            catch (Exception ex)
            {
                Log("Releasing the session of TIA Portal process " + entry.Key + " failed: " + ex.Message);
            }
        }

        private async Task DisposeSessionsAsync()
        {
            List<SessionEntry> sessions;
            lock (_gate)
            {
                sessions = _sessions.Values.ToList();
                _sessions.Clear();
                foreach (var client in _clients.Values)
                {
                    client.Bound = null;
                }
            }

            foreach (var session in sessions.Where(s => s.Key > 0))
            {
                // A worker leaves its TIA Portal open; the in-process fallback disposes the TiaPortal object it started.
                var ends = string.Equals(session.Bridge?.PortalMode, "WithoutUserInterface", StringComparison.OrdinalIgnoreCase)
                           || (!(session.Bridge is WorkerTiaSession) && session.Bridge != null && session.Bridge.IsPortalOwnedByBridge);
                Log("Server shutdown: releasing the session of TIA Portal process " + session.Key
                    + (ends
                        ? " (this TIA Portal ends with its session)."
                        : " (TIA Portal keeps running)."));
            }

            await Task.WhenAll(sessions.Select(s => Task.Run(() => DisposeEntry(s, "server shutdown")))).ConfigureAwait(false);
        }

        /// <summary>
        /// Registers a session that already holds a TIA connection (access test started TIA) as a free session; the caller
        /// pinned it to <paramref name="processId"/>.
        /// </summary>
        private bool TryAdoptBridge(int processId, ITiaSession bridge, string origin)
        {
            lock (_gate)
            {
                if (_disposed || _sessions.ContainsKey(processId))
                {
                    return false;
                }

                var entry = new SessionEntry(processId, origin) { Bridge = bridge };
                entry.Ready.TrySetResult(true);
                _sessions[processId] = entry;
                return true;
            }
        }

        private SessionEntry DefaultSession()
        {
            lock (_gate)
            {
                if (_clients.TryGetValue(McpClientContext.DefaultId, out var state)
                    && state.Bound.HasValue
                    && _sessions.TryGetValue(state.Bound.Value, out var bound))
                {
                    return bound;
                }

                return _sessions.Count == 1 ? _sessions.Values.First() : null;
            }
        }

        private List<SessionEntry> SnapshotSessions()
        {
            lock (_gate)
            {
                return _sessions.Values.ToList();
            }
        }

        // ---- result shaping ----

        /// <summary>Adds the <c>routing</c> block (this client, its binding, all sessions and clients) to an info/status result.</summary>
        private object WithRouting(object result, ClientState state, IDictionary<string, object> overrides = null)
        {
            var payload = new Dictionary<string, object>(StringComparer.Ordinal);
            if (result is JsonElement element && element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    payload[property.Name] = property.Value.Clone();
                }
            }

            if (overrides != null)
            {
                foreach (var pair in overrides)
                {
                    payload[pair.Key] = pair.Value;
                }
            }

            payload["routing"] = BuildRoutingBlock(state);
            payload["offlineReader"] = _projectFile.Reader.Describe();
            return Materialize(payload);
        }

        private object BuildRoutingBlock(ClientState state)
        {
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                return new
                {
                    client = new
                    {
                        id = state.Id,
                        name = state.Name,
                        boundProcessId = state.Bound,
                        autoAttachSuppressed = state.AutoAttachSuppressed,
                        endedProcessId = state.LostProcessId
                    },
                    sessions = _sessions.Values.Select(s => new
                    {
                        processId = s.Key > 0 ? s.Key : (int?)null,
                        state = s.Ready.Task.Status == TaskStatus.RanToCompletion
                            ? (s.Bridge != null && s.Bridge.IsPortalConnected ? "attached" : "released")
                            : s.Ready.Task.IsFaulted ? "failed" : "attaching",
                        origin = s.Origin,
                        ownedByServer = (s.Bridge != null && s.Bridge.IsPortalOwnedByBridge) || (s.Key > 0 && _startedByFailedStart.Contains(s.Key)),
                        clients = s.Clients.Select(ClientDisplayNameLocked).ToArray(),
                        queueDepth = s.Bridge?.StaQueueDepth,
                        currentOperation = s.Bridge == null ? null : McpToolRegistry.DisplayName(s.Bridge.StaCurrentWorkName),
                        lease = s.Lease != null && s.Lease.ExpiresUtc > now
                            ? new { holder = s.Lease.ClientName, expiresAt = s.Lease.ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) }
                            : null
                    }).ToArray(),
                    clientCount = _clients.Count
                };
            }
        }

        private static object Materialize(object value)
        {
            var json = JsonSerializer.Serialize(value);
            using (var document = JsonDocument.Parse(json))
            {
                return document.RootElement.Clone();
            }
        }

        // ---- helpers ----

        /// <summary>Process id from an argument that holds a process id or a label set with TiaInstance.</summary>
        private int ResolveProcessId(string raw, string argumentName)
        {
            if (!string.IsNullOrWhiteSpace(raw) && !int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                var labeled = FindLabel(raw);
                if (labeled.HasValue)
                {
                    return labeled.Value;
                }

                string known;
                lock (_gate)
                {
                    known = _labels.Count == 0 ? "none" : string.Join(", ", _labels.Select(l => l.Value + " (" + l.Key + ")"));
                }

                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "No TIA Portal process has the label '" + raw.Trim() + "' (args." + argumentName + "). Known labels: " + known + ".",
                    "Pass a process id from TiaInstance(list), or set a label with TiaInstance(attach|acquire|start|use, label).");
            }

            return ParseProcessId(raw, argumentName);
        }

        /// <summary>
        /// Acquire and start need a concrete TIA version; without it they fail with VERSION_REQUIRED and the same
        /// guidance as NO_INSTANCE_BOUND (preferred version = highest installed).
        /// </summary>
        private async Task<int> RequireVersionAsync(ClientState state, StringLookupArgs args, string operation, CancellationToken cancellationToken)
        {
            var major = ReadVersion(args);
            if (major.HasValue)
            {
                return major.Value;
            }

            var guidance = await BuildBindingGuidanceAsync(state, cancellationToken).ConfigureAwait(false);
            throw new TiaMcpException(
                McpErrorCodes.VersionRequired,
                "TiaInstance(" + operation + ") needs version (the TIA Portal version, e.g. " + (PreferredVersionLabel() ?? "V21") + ").",
                guidance.Hint,
                details: guidance.Details);
        }

        /// <summary>
        /// TiaServer(transcriptExport): every recorded call of one MCP client on one TIA instance in one JSON file
        /// (for optimizing LLM work). Defaults: the calling client and its bound instance.
        /// </summary>
        private object ExportTranscript(McpClientContext client, ClientState state, StringLookupArgs args, string instanceArg)
        {
            var clientFilter = args.Get("client", null);
            if (string.IsNullOrWhiteSpace(clientFilter) || string.Equals(clientFilter.Trim(), "self", StringComparison.OrdinalIgnoreCase))
            {
                clientFilter = client.DisplayName;
            }
            else if (string.Equals(clientFilter.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                clientFilter = null;
            }

            int? instance;
            var rawInstance = args.Get("processId", null) ?? instanceArg;
            if (string.Equals(rawInstance?.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                instance = null;
            }
            else if (!string.IsNullOrWhiteSpace(rawInstance))
            {
                instance = ResolveProcessId(rawInstance, "processId");
            }
            else
            {
                lock (_gate)
                {
                    instance = state.Bound;
                }
            }

            var export = McpTranscriptLog.Export(clientFilter, instance, args.AsInt("days") ?? 7);
            return Materialize(new
            {
                path = export.Path,
                callCount = export.CallCount,
                sourceFiles = export.SourceFiles,
                client = clientFilter ?? "all",
                processId = instance,
                note = export.CallCount == 0
                    ? "No recorded calls match; transcripts start with the first call after the server was updated (logs\\transcripts)."
                    : "Read the file for arguments, results, errors and timings of every call, oldest first."
            });
        }

        /// <summary>
        /// TiaServer(callStats): error rate, correction rate, INTERNAL_ERROR and timings per operation class of the recorded
        /// calls (target criteria 4, 6 and 9). Defaults: the calling client on all instances.
        /// </summary>
        private object CallStatistics(McpClientContext client, StringLookupArgs args, string instanceArg)
        {
            var clientFilter = args.Get("client", null);
            if (string.IsNullOrWhiteSpace(clientFilter) || string.Equals(clientFilter.Trim(), "self", StringComparison.OrdinalIgnoreCase))
            {
                clientFilter = client.DisplayName;
            }
            else if (string.Equals(clientFilter.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                clientFilter = null;
            }

            var rawInstance = args.Get("processId", null) ?? instanceArg;
            int? instance = string.IsNullOrWhiteSpace(rawInstance) || string.Equals(rawInstance.Trim(), "all", StringComparison.OrdinalIgnoreCase)
                ? (int?)null
                : ResolveProcessId(rawInstance, "processId");
            var days = args.AsInt("days") ?? 7;
            var calls = McpTranscriptLog.LoadCalls(clientFilter, instance, days, null, out var sourceFiles);
            var stats = McpCallStatistics.Compute(calls);
            stats["client"] = clientFilter ?? "all";
            stats["processId"] = instance;
            stats["days"] = days;
            stats["sourceFiles"] = sourceFiles;
            return Materialize(stats);
        }

        /// <summary>
        /// TiaServer(diagnosticsPackage) and the UI button: logs, worker logs and transcripts of the last
        /// <paramref name="minutes"/> in one ZIP, with the instance table in the manifest.
        /// </summary>
        public object CreateDiagnosticsPackage(int minutes, string targetFile = null)
        {
            if (minutes < 1 || minutes > McpDiagnosticsPackage.MaxMinutes)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "minutes must be between 1 and " + McpDiagnosticsPackage.MaxMinutes.ToString(CultureInfo.InvariantCulture) + ".",
                    "Pass minutes, e.g. 60 for the last hour.");
            }

            var instances = GetInstanceStatuses().Select(s => new
            {
                processId = s.ProcessId,
                version = s.Version,
                mode = s.Mode,
                worker = s.Worker,
                state = s.Status?.State,
                projects = s.Status?.Projects,
                clients = s.Clients,
                ownedByServer = s.OwnedByServer,
                orphanedFrom = s.OrphanedFrom
            }).ToList();
            var package = McpDiagnosticsPackage.Create(minutes, targetFile: targetFile, state: new
            {
                instances,
                tiaVersions = Versions()
            });
            Log("Diagnostics package written: " + package.Path + " (" + package.Files.Count + " files, last " + minutes + " min).");
            return Materialize(new
            {
                path = package.Path,
                bytes = package.Bytes,
                windowStart = package.WindowStart.ToString("o", CultureInfo.InvariantCulture),
                files = package.Files.Select(f => new { name = f.Name, lines = f.Lines, cutToWindow = f.CutToWindow }),
                skipped = package.Skipped,
                note = "Send this file with the bug report. It contains the UI log, the worker logs and the call transcripts "
                       + "(secrets redacted) of the window, and manifest.json with versions and instances."
            });
        }

        /// <summary>The <c>version</c> argument (<c>V20</c>, <c>20</c>); null when absent. Must be installed.</summary>
        private static int? ReadVersion(StringLookupArgs args)
        {
            var raw = args.Get("version", null);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (!TiaOpennessInstallPaths.TryParseMajorVersion(raw, out var major, out var problem))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "version '" + raw + "' is not a TIA Portal version (e.g. V21).",
                    "Pass a version from TiaInstance(versions), e.g. V21.");
            }

            if (!TiaOpennessInstallPaths.TryGetInstallation(major, out _))
            {
                throw new TiaMcpException(McpErrorCodes.VersionNotInstalled,
                    "TIA Portal V" + major + " with Openness is not installed.",
                    "Installed: " + InstalledVersionsText() + ". TiaInstance(versions) lists them.");
            }

            return major;
        }

        /// <summary>
        /// Installed TIA Portal versions with Openness, the version this server loads itself, and the running instances
        /// per version (<c>versions</c>).
        /// </summary>
        private object Versions()
        {
            var loaded = TiaOpennessInstallPaths.LoadedInstallation;
            IReadOnlyList<TiaProcessDiscovery.TiaProcessInfo> running;
            try
            {
                running = TiaProcessDiscovery.List();
            }
            catch (System.Management.ManagementException ex)
            {
                Log("Listing TIA Portal processes failed: " + ex.Message);
                running = Array.Empty<TiaProcessDiscovery.TiaProcessInfo>();
            }

            var items = TiaOpennessInstallPaths.GetInstalledInstallations().Select(i => new
            {
                version = i.VersionLabel,
                installRoot = i.InstallRoot,
                opennessDirectory = i.OpennessDirectory,
                layout = i.IsNet48Layout ? "net48" : "legacy",
                isDefault = loaded != null && loaded.MajorVersion == i.MajorVersion,
                runningProcessIds = running.Where(r => r.MajorVersion == i.MajorVersion).Select(r => r.ProcessId).ToArray(),
                // Measured per version (TiaVersionCapabilities.Since); TiaInstance(capabilities) checks the Openness itself.
                capabilities = TiaVersionCapabilities.Features.All(f => f.Since <= i.MajorVersion)
                    ? "Every tool and operation."
                    : "Every tool and operation except: "
                      + string.Join("; ", TiaVersionCapabilities.Features.Where(f => f.Since > i.MajorVersion)
                          .Select(f => f.Description.TrimEnd('.') + " (" + f.SinceLabel + "+)")) + "."
            }).ToList();
            return Materialize(new
            {
                count = items.Count,
                defaultVersion = loaded?.VersionLabel,
                preferredVersion = PreferredVersionLabel(),
                items,
                guidance = (items.Count > 1
                    ? "Several TIA Portal versions are installed. TiaInstance(acquire) and TiaInstance(start) need version; when "
                      + "unsure use preferredVersion (the highest). Projects move only upwards (export from the older version, "
                      + "import into the newer one). "
                    : "One TIA Portal version is installed; TiaInstance(acquire) and TiaInstance(start) still need version. ")
                    + "TiaInstance(capabilities) with version lists per tool what the version can do."
            });
        }

        /// <summary>
        /// TiaInstance(capabilities): what this server can do with one TIA Portal version, measured against that version's
        /// Openness. Version: the argument, else the bound instance's, else the preferred (highest installed) one.
        /// </summary>
        private async Task<object> CapabilitiesAsync(ClientState state, StringLookupArgs args, CancellationToken cancellationToken)
        {
            var major = ReadVersion(args);
            if (!major.HasValue)
            {
                SessionEntry bound = null;
                lock (_gate)
                {
                    if (state.Bound.HasValue)
                    {
                        _sessions.TryGetValue(state.Bound.Value, out bound);
                    }
                }

                if (bound?.Bridge != null && TiaOpennessInstallPaths.TryParseMajorVersion(bound.Bridge.TiaVersion, out var boundMajor, out _))
                {
                    major = boundMajor;
                }
                else if (TiaOpennessInstallPaths.TryParseMajorVersion(PreferredVersionLabel(), out var preferred, out _))
                {
                    major = preferred;
                }
                else
                {
                    throw new TiaMcpException(McpErrorCodes.VersionNotInstalled, "No TIA Portal version with Openness is installed.");
                }
            }

            var label = "V" + major.Value.ToString(CultureInfo.InvariantCulture);
            return Materialize(TiaVersionCapabilities.Describe(label, await MissingFeaturesAsync(major.Value, cancellationToken).ConfigureAwait(false)));
        }

        private const int CompatibilityDefaultMaxTypes = 40;

        /// <summary>
        /// TiaProject(compatibility): could the open project be built in another TIA Portal version? Combines the
        /// hardware inventory of the project (from its own instance), the server operations the target version lacks, and,
        /// when an instance of the target version is attached, whether its hardware catalog knows every module type.
        /// </summary>
        private async Task<object> CompatibilityAsync(
            Dictionary<string, string> callArgs,
            string instanceArg,
            ClientState state,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            callArgs.TryGetValue("targetVersion", out var targetRaw);
            if (!TiaOpennessInstallPaths.TryParseMajorVersion(targetRaw, out var target, out _))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "targetVersion '" + targetRaw + "' is not a TIA Portal version (e.g. V20).",
                    "Pass a version from TiaInstance(versions), e.g. V20.");
            }

            var maxTypes = CompatibilityDefaultMaxTypes;
            if (callArgs.TryGetValue("maxTypes", out var maxRaw) && !string.IsNullOrWhiteSpace(maxRaw)
                && (!int.TryParse(maxRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out maxTypes) || maxTypes < 0))
            {
                throw new ArgumentException("maxTypes must be 0 or a positive integer.");
            }

            var inventoryArgs = new Dictionary<string, string>(callArgs, StringComparer.OrdinalIgnoreCase);
            inventoryArgs.Remove("targetVersion");
            inventoryArgs.Remove("maxTypes");
            var source = await ResolveSessionAsync(state, instanceArg, observer, cancellationToken).ConfigureAwait(false);
            var inventory = (JsonElement)Materialize(
                await RouteAsync("tia.project.compatibility", inventoryArgs, instanceArg, state, observer, cancellationToken).ConfigureAwait(false));
            var targetLabel = "V" + target.ToString(CultureInfo.InvariantCulture);
            var sourceLabel = source.Bridge?.TiaVersion;
            TiaOpennessInstallPaths.TryParseMajorVersion(sourceLabel, out var sourceMajor, out _);

            // Operations of this server the target version lacks (and the project's own version offers).
            object unavailableOperations = null;
            string capabilityNote = null;
            try
            {
                var missingTarget = await MissingFeaturesAsync(target, cancellationToken).ConfigureAwait(false);
                var missingSource = sourceMajor > 0
                    ? await MissingFeaturesAsync(sourceMajor, cancellationToken).ConfigureAwait(false)
                    : (IReadOnlyList<string>)Array.Empty<string>();
                unavailableOperations = TiaVersionCapabilities.Features
                    .Where(f => missingTarget.Contains(f.Id) && !missingSource.Contains(f.Id))
                    .Select(f => new
                    {
                        feature = f.Id,
                        description = f.Description,
                        needs = f.SinceLabel + " or newer",
                        scope = f.Scope ?? "whole operation",
                        operations = f.Methods.Select(McpToolRegistry.DisplayName).Distinct().ToArray()
                    })
                    .ToArray();
            }
            catch (TiaMcpException ex)
            {
                capabilityNote = ex.Message;
            }

            // Catalog of the target version: any attached instance of that version answers (no project needed there).
            SessionEntry catalogSession;
            lock (_gate)
            {
                catalogSession = _sessions.Values.FirstOrDefault(s => s.Bridge != null && s.Ready.Task.Status == TaskStatus.RanToCompletion
                    && TiaOpennessInstallPaths.TryParseMajorVersion(s.Bridge.TiaVersion, out var major, out _) && major == target);
            }

            var wanted = inventory.TryGetProperty("stations", out var stations) && stations.ValueKind == JsonValueKind.Array
                ? stations.EnumerateArray()
                    .SelectMany(s => s.TryGetProperty("types", out var t) && t.ValueKind == JsonValueKind.Array ? t.EnumerateArray() : Enumerable.Empty<JsonElement>())
                    .Select(t => t.TryGetProperty("typeIdentifier", out var id) ? id.GetString() : null)
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new List<string>();

            var catalog = new List<object>();
            var notChecked = 0;
            if (catalogSession != null)
            {
                foreach (var typeIdentifier in wanted)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (catalog.Count >= maxTypes)
                    {
                        notChecked++;
                        continue;
                    }

                    try
                    {
                        var found = (JsonElement)Materialize(await catalogSession.Bridge.ExecuteMcpInstanceMethodAsync(
                            "tia.project.hardware_type.search",
                            new Dictionary<string, string> { ["query"] = typeIdentifier, ["maxResults"] = "50" },
                            cancellationToken,
                            null).ConfigureAwait(false));
                        var candidates = found.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
                            ? items.EnumerateArray()
                                .Select(i => i.TryGetProperty("typeIdentifier", out var id) ? id.GetString() : null)
                                .Where(id => !string.IsNullOrEmpty(id))
                                .ToList()
                            : new List<string>();
                        catalog.Add(DescribeCatalogMatch(typeIdentifier, candidates));
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is TiaMcpException mcp && mcp.Code == McpErrorCodes.SessionLost))
                    {
                        catalog.Add(new { typeIdentifier, known = (bool?)null, alternatives = (string[])null, error = ex.Message });
                    }
                }
            }

            return Materialize(new
            {
                project = inventory.TryGetProperty("project", out var projectName) ? projectName.GetString() : null,
                projectVersion = sourceLabel,
                targetVersion = targetLabel,
                projectFile = target < sourceMajor
                    ? "TIA Portal cannot open a " + sourceLabel + " project in " + targetLabel + " (no downgrade): build the project again in "
                        + targetLabel + " with the same tool calls."
                    : target > sourceMajor
                        ? "TIA Portal " + targetLabel + " opens the project with TiaProject(open) and upgrade true."
                        : "Same version.",
                stations = inventory.TryGetProperty("stations", out var stationList) ? stationList : default(JsonElement?),
                unavailableOperations,
                capabilityNote,
                hardwareCatalog = new
                {
                    @checked = catalogSession != null,
                    instance = catalogSession?.Key,
                    typeCount = wanted.Count,
                    notChecked = notChecked == 0 ? (int?)null : notChecked,
                    types = catalogSession != null ? catalog : null,
                    hint = catalogSession != null
                        ? null
                        : "No TIA Portal " + targetLabel + " instance is attached, so its hardware catalog was not asked. Start one with "
                            + "TiaInstance(start) and version " + targetLabel + " (no project needed), then repeat the call with the "
                            + "instance argument set to the process id of the project's instance."
                },
                manual = new[]
                {
                    "WinCC Unified secure transfer password of a panel: no Openness API (checked for V21), the user enters it in TIA Portal.",
                    "Assignment of the main safety block after it was written: the user reassigns it in Safety Administration."
                }
            });
        }

        /// <summary>
        /// known true when the catalog lists exactly this type; otherwise the entries with the same order number (other
        /// firmware) as alternatives. Spaces and case are ignored.
        /// </summary>
        internal static object DescribeCatalogMatch(string typeIdentifier, IReadOnlyCollection<string> catalogTypes)
        {
            string Compact(string s) => (s ?? string.Empty).Replace(" ", string.Empty).ToUpperInvariant();
            var wanted = Compact(typeIdentifier);
            var known = catalogTypes.Any(c => Compact(c) == wanted);
            var order = Compact(HardwareTypeIdentifier.StripVersionSegment(typeIdentifier));
            var alternatives = known
                ? null
                : catalogTypes.Where(c => Compact(HardwareTypeIdentifier.StripVersionSegment(c)) == order).Take(10).ToArray();
            return new
            {
                typeIdentifier,
                known = (bool?)known,
                alternatives = alternatives == null || alternatives.Length == 0 ? null : alternatives,
                error = (string)null
            };
        }

        /// <summary>
        /// Capability table of the server window, oldest version first: every installed version probed against its
        /// Openness, plus V19, V20 and V21 from the stored measurement when they are not installed or cannot be probed.
        /// </summary>
        public async Task<IReadOnlyList<TiaVersionCapabilityColumn>> GetCapabilityMatrixAsync(CancellationToken cancellationToken = default)
        {
            var columns = new List<(int Major, TiaVersionCapabilityColumn Column)>();
            foreach (var installation in TiaOpennessInstallPaths.GetInstalledInstallations().OrderBy(i => i.MajorVersion))
            {
                try
                {
                    columns.Add((installation.MajorVersion, new TiaVersionCapabilityColumn(
                        installation.VersionLabel,
                        await MissingFeaturesAsync(installation.MajorVersion, cancellationToken).ConfigureAwait(false),
                        null,
                        probed: true)));
                }
                catch (TiaMcpException ex)
                {
                    columns.Add((installation.MajorVersion, new TiaVersionCapabilityColumn(
                        installation.VersionLabel,
                        TiaVersionCapabilities.ReferenceMissing(installation.MajorVersion),
                        ex.Message,
                        probed: false)));
                }
            }

            foreach (var major in TiaVersionCapabilities.MeasuredMajorVersions.Where(m => columns.All(c => c.Major != m)))
            {
                columns.Add((major, new TiaVersionCapabilityColumn(
                    "V" + major.ToString(CultureInfo.InvariantCulture),
                    TiaVersionCapabilities.ReferenceMissing(major),
                    null,
                    probed: false,
                    installed: false)));
            }

            return columns.OrderBy(c => c.Major).Select(c => c.Column).ToList();
        }

        /// <summary>Feature ids the Openness of <paramref name="majorVersion"/> lacks, probed once per server run.</summary>
        private async Task<IReadOnlyList<string>> MissingFeaturesAsync(int majorVersion, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_missingFeatures.TryGetValue(majorVersion, out var cached))
                {
                    return cached;
                }
            }

            string[] missing;
            if (TiaOpennessInstallPaths.LoadedInstallation?.MajorVersion == majorVersion)
            {
                missing = TiaVersionCapabilities.MissingInThisProcess();
            }
            else
            {
                var worker = await GetDiscoveryWorkerAsync(majorVersion).ConfigureAwait(false)
                    ?? throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "The capabilities of TIA Portal V" + majorVersion + " need a worker process of that version, which is not available.",
                        "Make sure TiaMcpXE.Worker.exe is next to TiaMcpXE.UI.exe and " + InProcessSessionsEnvironmentVariable + " is not set.");
                var result = (JsonElement)await worker.ExecuteMcpInstanceMethodAsync(BridgeWorkerTarget.CapabilitiesMethod, null, cancellationToken, null)
                    .ConfigureAwait(false);
                missing = result.GetProperty("missing").EnumerateArray().Select(e => e.GetString()).ToArray();
            }

            lock (_gate)
            {
                _missingFeatures[majorVersion] = missing;
            }

            return missing;
        }

        /// <summary>Capabilities for TiaInstance(info): the summary and only the operations the version lacks.</summary>
        private static object CompactCapabilities(string versionLabel, IReadOnlyList<string> missing)
        {
            var features = TiaVersionCapabilities.Features.Where(f => missing.Contains(f.Id)).ToList();
            return new
            {
                version = versionLabel,
                summary = features.Count == 0
                    ? "Every tool and operation of this server works with this instance."
                    : "Every tool and operation works with this instance except the features listed under unavailable.",
                unavailable = features.Count == 0
                    ? null
                    : features.Select(f => new
                    {
                        feature = f.Id,
                        description = f.Description,
                        scope = f.Scope,
                        needs = f.SinceLabel + " or newer",
                        operations = f.Methods.Select(McpToolRegistry.DisplayName).Distinct().ToArray()
                    }).ToArray(),
                details = "TiaInstance(capabilities) lists every tool."
            };
        }

        private static string ReadLabel(StringLookupArgs args)
        {
            var label = args.Get("label", null)?.Trim();
            if (string.IsNullOrEmpty(label))
            {
                return null;
            }

            if (int.TryParse(label, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                throw new ArgumentException("args.label must not be a number (it would read as a process id); use a name such as 'plantA'.");
            }

            return label;
        }

        /// <summary>Process with this label (case-insensitive) while it runs; labels of exited processes are dropped.</summary>
        private int? FindLabel(string label)
        {
            int? found = null;
            lock (_gate)
            {
                foreach (var pair in _labels)
                {
                    if (string.Equals(pair.Value, label.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        found = pair.Key;
                        break;
                    }
                }
            }

            if (found.HasValue && !IsProcessAlive(found.Value))
            {
                lock (_gate)
                {
                    _labels.Remove(found.Value);
                }

                return null;
            }

            return found;
        }

        private string LabelOf(int processId)
        {
            lock (_gate)
            {
                return _labels.TryGetValue(processId, out var label) ? label : null;
            }
        }

        /// <summary>Refuses a label another running process already has (checked before anything is attached or started).</summary>
        private void CheckLabelFree(string label, int? processId)
        {
            if (label == null)
            {
                return;
            }

            var owner = FindLabel(label);
            if (owner.HasValue && owner != processId)
            {
                throw new TiaMcpException(
                    McpErrorCodes.AlreadyExists,
                    "The label '" + label + "' belongs to TIA Portal process " + owner.Value + ".",
                    "Bind that process with TiaInstance(attach, processId: \"" + label + "\") or choose another label.");
            }
        }

        private void ApplyLabel(string label, int processId, ITiaCallObserver observer)
        {
            if (label == null || processId <= 0)
            {
                return;
            }

            string previous;
            lock (_gate)
            {
                _labels.TryGetValue(processId, out previous);
                _labels[processId] = label;
            }

            PersistState();

            if (previous != null && !string.Equals(previous, label, StringComparison.Ordinal))
            {
                AddNotice(observer, "TIA Portal process " + processId + " was labeled '" + previous + "'; it is now '" + label + "'.");
            }
        }

        private static int ParseProcessId(string raw, string argumentName)
        {
            if (string.IsNullOrWhiteSpace(raw)
                || !int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId)
                || processId <= 0)
            {
                throw new ArgumentException("Missing or invalid args." + argumentName + " (TIA Portal process id from TiaInstance(list)).");
            }

            return processId;
        }

        private static bool IsProcessAlive(int processId)
        {
            if (processId <= 0)
            {
                return true;
            }

            return ProcessLiveness.IsRunning(processId);
        }

        private void DeliverPendingNotice(ClientState state, ITiaCallObserver observer)
        {
            string notice;
            lock (_gate)
            {
                notice = state.PendingNotice;
                state.PendingNotice = null;
            }

            if (notice != null)
            {
                AddNotice(observer, notice);
            }
        }

        private static void AddNotice(ITiaCallObserver observer, string notice)
        {
            (observer as ITiaCallContextSink)?.AddNotice(notice);
        }

        private static void RecordDefault(ITiaCallObserver observer, string key, string value)
        {
            if (value != null)
            {
                (observer as ITiaCallContextSink)?.RecordDefault(key, value);
            }
        }

        /// <summary>Wait for the project list before terminate; a TIA Portal that hangs must still be endable.</summary>
        private static readonly TimeSpan UnsavedCheckTimeout = TimeSpan.FromSeconds(8);

        /// <summary>
        /// Paths of the open projects that report unsaved changes; null when the instance did not answer within
        /// <see cref="UnsavedCheckTimeout"/> or the list failed (then nothing is known and the caller decides).
        /// </summary>
        private async Task<List<string>> TryReadUnsavedProjectsAsync(SessionEntry entry, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            try
            {
                var ready = entry.Ready.Task;
                if (await Task.WhenAny(ready, Task.Delay(UnsavedCheckTimeout, cancellationToken)).ConfigureAwait(false) != ready)
                {
                    return null;
                }

                var listTask = entry.Bridge.ExecuteMcpInstanceMethodAsync("tia.project.list", null, cancellationToken, observer);
                if (await Task.WhenAny(listTask, Task.Delay(UnsavedCheckTimeout, cancellationToken)).ConfigureAwait(false) != listTask)
                {
                    return null;
                }

                return UnsavedProjectPaths((JsonElement)Materialize(await listTask.ConfigureAwait(false)));
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                Log("Unsaved changes of TIA Portal process " + entry.Key + " could not be read before terminate: " + ex.Message);
                return null;
            }
        }

        /// <summary>Paths of the projects in a TiaProject(list) result whose unsavedChanges is true.</summary>
        internal static List<string> UnsavedProjectPaths(JsonElement projectList)
        {
            if (projectList.ValueKind != JsonValueKind.Object
                || !projectList.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return new List<string>();
            }

            return items.EnumerateArray()
                .Where(i => i.TryGetProperty("unsavedChanges", out var u) && u.ValueKind == JsonValueKind.True)
                .Select(i => i.TryGetProperty("path", out var p) ? p.GetString() : null)
                .Where(p => p != null)
                .ToList();
        }

        /// <summary>Idle time after which a session with the caller's client name no longer blocks terminate.</summary>
        internal static readonly TimeSpan OwnSessionIdle = TimeSpan.FromMinutes(2);

        /// <summary>
        /// A script client that opens a new MCP session per call leaves its earlier sessions bound: a session with
        /// the caller's client name that made no call for <see cref="OwnSessionIdle"/> does not count as another user of
        /// the instance.
        /// </summary>
        private bool IsOwnIdleSessionLocked(string clientId, ClientState caller, DateTime now)
        {
            return _clients.TryGetValue(clientId, out var other)
                && IsOwnIdleSession(other.Name, other.LastCallUtc, caller.Name, now);
        }

        internal static bool IsOwnIdleSession(string otherName, DateTime otherLastCallUtc, string callerName, DateTime now)
        {
            return !string.IsNullOrWhiteSpace(callerName)
                && string.Equals(otherName, callerName, StringComparison.Ordinal)
                && now - otherLastCallUtc >= OwnSessionIdle;
        }

        private string ClientDisplayNameLocked(string clientId)
        {
            return _clients.TryGetValue(clientId, out var state) ? DisplayName(state) : clientId;
        }

        private static string DisplayName(ClientState state)
        {
            var shortId = state.Id.Length > 8 ? state.Id.Substring(0, 8) : state.Id;
            return state.Name == null ? shortId : state.Name + " (" + shortId + ")";
        }

        private static string PrefixLog(ITiaSession bridge, string message)
        {
            var processId = bridge.PinnedProcessId ?? bridge.AttachedProcessId;
            return processId.HasValue ? "[PID " + processId.Value + "] " + message : message;
        }

        private void Log(string message)
        {
            RaiseLog("[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + message);
        }

        private void RaiseLog(string line)
        {
            EventHandler<string> handler;
            lock (_gate)
            {
                if (_logBacklog != null)
                {
                    if (_logBacklog.Count < 200)
                    {
                        _logBacklog.Add(line);
                    }

                    return;
                }

                handler = _logReceived;
            }

            handler?.Invoke(this, line);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(TiaSessionRouter));
            }
        }

        private sealed class SessionEntry
        {
            public SessionEntry(int key, string origin)
            {
                Key = key;
                Origin = origin;
            }

            /// <summary>TIA Portal process id (negative while a started process has no id yet).</summary>
            public int Key { get; set; }

            public string Origin { get; }

            public ITiaSession Bridge { get; set; }

            /// <summary>Completes when the session is attached; faults when the attach failed.</summary>
            public TaskCompletionSource<bool> Ready { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>Ids of the clients bound to this session (guarded by the router lock).</summary>
            public HashSet<string> Clients { get; } = new HashSet<string>(StringComparer.Ordinal);

            public WriteLease Lease { get; set; }

            /// <summary>
            /// Set when the last client vanished without release while a project had unsaved changes: the instance
            /// stays open for another client to take over; cleared when a client binds (guarded by the router lock).
            /// </summary>
            public string OrphanedFrom { get; set; }

            public DateTime? OrphanedSinceUtc { get; set; }
        }

        private sealed class ClientState
        {
            public string Id { get; set; }

            public string Name { get; set; }

            public int? Bound { get; set; }

            public bool AutoAttachSuppressed { get; set; }

            /// <summary>The binding came from attach, acquire, start or claim (not from auto-attach).</summary>
            public bool ExplicitlyBound { get; set; }

            /// <summary>Explicitly bound process that ended; blocks auto-attach until the client binds again.</summary>
            public int? LostProcessId { get; set; }

            /// <summary>Time of the client's last call (for TiaInstance(unlock) with force).</summary>
            public DateTime LastCallUtc { get; set; } = DateTime.UtcNow;

            /// <summary>Notice for the client's next call (its instance exited or was terminated).</summary>
            public string PendingNotice { get; set; }
        }

        private sealed class WriteLease
        {
            public string ClientId { get; set; }

            public string ClientName { get; set; }

            public TimeSpan Ttl { get; set; }

            public DateTime ExpiresUtc { get; set; }
        }

        /// <summary>
        /// Forwards notices of internal steps (attach, start) to the caller's call context without reporting start/end, so the
        /// caller's queue and execution timing stay those of its own call.
        /// </summary>
        private sealed class NoticeForwarder : ITiaCallObserver, ITiaCallContextSink
        {
            private readonly ITiaCallContextSink _inner;

            public NoticeForwarder(ITiaCallObserver observer)
            {
                _inner = observer as ITiaCallContextSink;
            }

            public void OnStarted()
            {
            }

            public void OnCompleted()
            {
            }

            public void AddNotice(string notice)
            {
                _inner?.AddNotice(notice);
            }

            public void RecordDefault(string key, string value)
            {
                _inner?.RecordDefault(key, value);
            }

            public void ReportProgress(int done, int total, string current)
            {
                _inner?.ReportProgress(done, total, current);
            }
        }
    }

    /// <summary>One TIA session of <see cref="TiaSessionRouter.GetInstanceStatuses"/>: process, status and bound clients.</summary>
    public sealed class TiaInstanceStatus
    {
        public TiaInstanceStatus(int? processId, string origin, TiaStatusSnapshot status, IReadOnlyList<string> clients)
        {
            ProcessId = processId;
            Origin = origin;
            Status = status ?? new TiaStatusSnapshot { State = "notAttached" };
            Clients = clients ?? Array.Empty<string>();
        }

        /// <summary>TIA Portal process id; null while a started process has no id yet.</summary>
        public int? ProcessId { get; }

        /// <summary>How the session came about (attach, start, ...).</summary>
        public string Origin { get; }

        public TiaStatusSnapshot Status { get; }

        /// <summary>Display names of the MCP clients bound to this instance.</summary>
        public IReadOnlyList<string> Clients { get; }

        /// <summary>Client holding the write lease (TiaInstance(lock)); null without an active lease.</summary>
        public string LeaseHolder { get; set; }

        public DateTime? LeaseExpiresUtc { get; set; }

        /// <summary>Calls queued behind the running one on this instance.</summary>
        public int QueueDepth { get; set; }

        /// <summary>TIA version label of the session's Openness (e.g. V21).</summary>
        public string Version { get; set; }

        /// <summary>WithUserInterface or WithoutUserInterface; null when unknown.</summary>
        public string Mode { get; set; }

        /// <summary>True when the server started this TIA Portal process.</summary>
        public bool OwnedByServer { get; set; }

        /// <summary>Client that vanished without release while a project had unsaved changes; null otherwise.</summary>
        public string OrphanedFrom { get; set; }

        /// <summary>Worker process and its state (e.g. "worker 4880", "worker 4880 (not answering)"), or "in UI process".</summary>
        public string Worker { get; set; }
    }
}
