// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Identity of one connected MCP client (an HTTP <c>Mcp-Session-Id</c>, one stdio adapter process, or one TCP
    /// client id). The session router keeps the client's TIA binding under <see cref="Id"/>, jobs and leases are owned
    /// by it, and JSON-RPC request ids are scoped by it.
    /// </summary>
    public sealed class McpClientContext
    {
        /// <summary>Id of the context used when a transport supplies no client identity.</summary>
        public const string DefaultId = "default";

        private long _lastActivityTicks;
        private string _name;

        public McpClientContext(string id, string name = null)
        {
            Id = string.IsNullOrWhiteSpace(id) ? DefaultId : id.Trim();
            _name = name;
            CreatedUtc = DateTime.UtcNow;
            _lastActivityTicks = CreatedUtc.Ticks;
        }

        public string Id { get; }

        /// <summary><c>clientInfo.name</c> from <c>initialize</c> (or a transport label); null when unknown.</summary>
        public string Name
        {
            get => Volatile.Read(ref _name);
            set => Volatile.Write(ref _name, string.IsNullOrWhiteSpace(value) ? null : value.Trim());
        }

        /// <summary>Short label for logs and status output: name and id prefix.</summary>
        public string DisplayName
        {
            get
            {
                var shortId = Id.Length > 8 ? Id.Substring(0, 8) : Id;
                var name = Name;
                return name == null ? shortId : name + " (" + shortId + ")";
            }
        }

        public DateTime CreatedUtc { get; }

        public DateTime LastActivityUtc => new DateTime(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);

        public void Touch()
        {
            Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>New context with a random id (HTTP sessions, stdio adapter).</summary>
        public static McpClientContext CreateNew(string name = null)
        {
            return new McpClientContext(Guid.NewGuid().ToString("N"), name);
        }
    }

    /// <summary>Implemented by bridge call observers that know the calling MCP client (see <see cref="McpBridgeCall"/>).</summary>
    public interface ITiaClientCall
    {
        McpClientContext Client { get; }

        /// <summary>TIA Portal process the session router sent the call to (null until routed or for instance-free calls).</summary>
        int? TargetProcessId { get; set; }
    }

    /// <summary>
    /// Registry of live MCP client contexts shared by the transports of one server process. Contexts expire after
    /// <see cref="IdleTimeout"/> without requests; <see cref="ClientRemoved"/> lets the session router release the
    /// client's TIA binding and leases.
    /// </summary>
    public sealed class McpClientRegistry : IDisposable
    {
        /// <summary>Environment variable with the client idle timeout in minutes (default 30).</summary>
        public const string IdleTimeoutEnvironmentVariable = "TIA_MCP_CLIENT_IDLE_MIN";

        private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

        /// <summary>A context whose activity spans less than this counts as a one-shot script client.</summary>
        private static readonly TimeSpan ShortLivedSpan = TimeSpan.FromMinutes(1);

        private static readonly TimeSpan ShortLivedIdleTimeout = TimeSpan.FromMinutes(5);

        private readonly object _gate = new object();
        private readonly Dictionary<string, McpClientContext> _clients = new Dictionary<string, McpClientContext>(StringComparer.Ordinal);
        private readonly Timer _sweepTimer;

        public McpClientRegistry(TimeSpan? idleTimeout = null)
        {
            IdleTimeout = idleTimeout ?? FromEnvironment();
            _sweepTimer = new Timer(_ => RemoveExpired(DateTime.UtcNow), null, SweepInterval, SweepInterval);
        }

        public TimeSpan IdleTimeout { get; }

        /// <summary>Raised (outside the registry lock) after a context was removed explicitly or by expiry.</summary>
        public event Action<McpClientContext> ClientRemoved;

        /// <summary>
        /// True while a client holds a TIA binding or lease (set by the session router); such clients only expire after
        /// <see cref="IdleTimeout"/>, never through the short rule for one-shot script clients.
        /// </summary>
        public Func<McpClientContext, bool> IsInUse { get; set; }

        /// <summary>Returns the context with <paramref name="id"/>, creating it when unknown; refreshes its activity.</summary>
        public McpClientContext GetOrAdd(string id, string name = null)
        {
            var key = string.IsNullOrWhiteSpace(id) ? McpClientContext.DefaultId : id.Trim();
            McpClientContext context;
            lock (_gate)
            {
                if (!_clients.TryGetValue(key, out context))
                {
                    context = new McpClientContext(key, name);
                    _clients[key] = context;
                }
            }

            if (name != null && context.Name == null)
            {
                context.Name = name;
            }

            context.Touch();
            return context;
        }

        /// <summary>Registers a new context with a random id.</summary>
        public McpClientContext CreateNew(string name = null)
        {
            var context = McpClientContext.CreateNew(name);
            lock (_gate)
            {
                _clients[context.Id] = context;
            }

            return context;
        }

        public bool TryGet(string id, out McpClientContext context)
        {
            context = null;
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            lock (_gate)
            {
                if (!_clients.TryGetValue(id.Trim(), out context))
                {
                    return false;
                }
            }

            context.Touch();
            return true;
        }

        public bool Remove(string id)
        {
            McpClientContext context;
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(id) || !_clients.TryGetValue(id.Trim(), out context))
                {
                    return false;
                }

                _clients.Remove(context.Id);
            }

            ClientRemoved?.Invoke(context);
            return true;
        }

        public IReadOnlyList<McpClientContext> Snapshot()
        {
            lock (_gate)
            {
                return _clients.Values.OrderBy(c => c.CreatedUtc).ToArray();
            }
        }

        /// <summary>Removes contexts idle longer than <see cref="IdleTimeout"/>; the default context never expires.</summary>
        public int RemoveExpired(DateTime nowUtc)
        {
            List<McpClientContext> expired;
            lock (_gate)
            {
                // One-shot script clients (a new MCP session per run, no DELETE at the end) are active for seconds only; they
                // expire after 5 minutes instead of the full idle timeout (50+ stale sessions).
                var inUse = IsInUse;
                expired = _clients.Values
                    .Where(c => c.Id != McpClientContext.DefaultId
                        && (nowUtc - c.LastActivityUtc > IdleTimeout
                            || (c.LastActivityUtc - c.CreatedUtc < ShortLivedSpan && nowUtc - c.LastActivityUtc > ShortLivedIdleTimeout
                                && (inUse == null || !inUse(c)))))
                    .ToList();
                foreach (var context in expired)
                {
                    _clients.Remove(context.Id);
                }
            }

            foreach (var context in expired)
            {
                ClientRemoved?.Invoke(context);
            }

            return expired.Count;
        }

        public void Dispose()
        {
            _sweepTimer.Dispose();
        }

        private static TimeSpan FromEnvironment()
        {
            var minutes = McpDispatcherOptions.ReadIntEnvironment(IdleTimeoutEnvironmentVariable);
            return minutes.HasValue && minutes.Value > 0 ? TimeSpan.FromMinutes(minutes.Value) : TimeSpan.FromMinutes(30);
        }
    }
}
