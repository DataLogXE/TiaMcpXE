// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Minimal line-based JSON TCP server for local MCP transport tests.
    /// </summary>
    public sealed class McpLocalTcpServer : IDisposable
    {
        private static readonly HashSet<string> DirectMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tia.version.info",
            "tia.project.list",
            "tia.project.create",
            "tia.project.open",
            "tia.project.save",
            "tia.project.close",
            "tia.project.compile",
            "tia.project.archive",
            "tia.project.retrieve",
            "tia.project.device.list",
            "tia.project.compatibility",
            "tia.project.device.get_details",
            "tia.project.device_item.get_details",
            "tia.project.device_item.set_details",
            "tia.project.device_item.address.set_start",
            "tia.project.device.create",
            "tia.project.hardware_type.search",
            "tia.project.hardware_type.catalog_search",
            "tia.project.device.delete",
            "tia.project.device.move",
            "tia.project.device.rename",
            "tia.project.device_item.plug_move",
            "tia.project.device_item.plug_copy",
            "tia.project.device_item.plug_locations.list",
            "tia.project.safety.offline_program.password.is_set",
            "tia.project.safety.offline_program.password.set",
            "tia.project.safety.offline_program.password.revoke",
            "tia.project.safety.offline_program.session.is_logged_on",
            "tia.project.safety.offline_program.session.login",
            "tia.project.safety.offline_program.session.logoff",
            "tia.project.plc.block.list",
            "tia.project.plc.block.export",
            "tia.project.plc.block.import",
            "tia.project.plc.block.delete",
            "tia.project.plc.block.group.list",
            "tia.project.plc.block.group.create",
            "tia.project.plc.block.group.delete",
            "tia.project.plc.block.group.rename",
            "tia.project.plc.tag_table.list",
            "tia.project.plc.tag_table.export",
            "tia.project.plc.tag_table.import",
            "tia.project.plc.tag_table.delete",
            "tia.project.plc.tag_table.group.list",
            "tia.project.plc.tag_table.group.create",
            "tia.project.plc.tag_table.group.delete",
            "tia.project.plc.tag_table.group.rename",
            "tia.project.plc.type.list",
            "tia.project.plc.type.export",
            "tia.project.plc.type.import",
            "tia.project.plc.type.delete",
            "tia.project.plc.type.group.list",
            "tia.project.plc.type.group.create",
            "tia.project.plc.type.group.delete",
            "tia.project.plc.type.group.rename",
            "tia.project.devicegroup.list",
            "tia.project.devicegroup.create",
            "tia.project.devicegroup.delete",
            "tia.project.devicegroup.rename",
            "tia.instance.list",
            "tia.instance.attach",
            "tia.instance.start",
            "tia.instance.disconnect",
            "tia.instance.terminate",
            "tia.instance.info",
            "tia.instance.use",
            "tia.instance.acquire",
            "tia.instance.lock",
            "tia.instance.unlock",
            "tia.library.master_copies.list",
            "tia.project.library.get",
            "tia.library.master_copy.create_from_device",
            "tia.library.master_copy.delete",
            "tia.library.harmonize",
            "tia.library.update",
            "tia.library.compare",
            "tia.project.library.harmonize",
            "tia.project.library.master_copy.create",
            "tia.project.library.type.create_from_document",
            "tia.project.library.type.create_from_block",
            "tia.project.library.type.create_from_version",
            "tia.project.library.type.export",
            "tia.project.library.master_copy.instantiate",
            "tia.project.library.master_copies.list",
            "tia.project.library.master_copy.delete",
            "tia.project.library.cleanup",
            "tia.project.library.instances.list"
        };
        private static readonly Dictionary<string, string> LegacyMethodAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ping", "tia.version.info" },
            { "tia.info", "tia.version.info" },
            { "tia.projects.count", "tia.project.list" },
            { "tia.projects.list", "tia.project.list" },
            { "tia.instances.list", "tia.instance.list" }
        };
        private const int DefaultTimeoutMs = 30000;
        private const int LongTimeoutMs = 180000;
        private const int VeryLongTimeoutMs = 300000;
        private const int MaxAllowedTimeoutMs = 1800000;

        private static readonly TimeSpan StopAcceptTaskWait = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan AcceptRetryDelay = TimeSpan.FromMilliseconds(50);
        private static readonly TimeSpan DefaultClientIdleTimeout = TimeSpan.FromMinutes(5);

        private readonly ITiaMcpBridge _bridge;
        private readonly McpClientRegistry _clients;
        private readonly IPEndPoint _endPoint;
        private readonly Action<string> _log;
        private readonly TimeSpan _clientIdleTimeout;
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private Task _runTask;
        private Socket _listenSocket;
        private int _stopLock;

        public McpLocalTcpServer(ITiaMcpBridge bridge, int port)
            : this(bridge, port, null, DefaultClientIdleTimeout)
        {
        }

        public McpLocalTcpServer(ITiaMcpBridge bridge, int port, Action<string> log)
            : this(bridge, port, log, DefaultClientIdleTimeout)
        {
        }

        public McpLocalTcpServer(ITiaMcpBridge bridge, int port, Action<string> log, TimeSpan clientIdleTimeout)
            : this(bridge, port, log, clientIdleTimeout, null)
        {
        }

        /// <param name="clients">
        /// Shared MCP client registry: requests with <c>clientId</c> (stdio adapter) run as that client, so its TIA binding
        /// survives the one-connection-per-request pattern; requests without it use the default client.
        /// </param>
        public McpLocalTcpServer(ITiaMcpBridge bridge, int port, Action<string> log, TimeSpan clientIdleTimeout, McpClientRegistry clients)
        {
            _clients = clients;
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _endPoint = new IPEndPoint(IPAddress.Loopback, port);
            _log = log ?? (_ => { });
            _clientIdleTimeout = clientIdleTimeout > TimeSpan.Zero ? clientIdleTimeout : DefaultClientIdleTimeout;
        }

        public int Port => _endPoint.Port;

        public void Start()
        {
            if (_runTask != null)
            {
                return;
            }

            if (_cts == null)
            {
                _cts = new CancellationTokenSource();
            }
            // Allow a second lifecycle on the same instance (Stop sets _runTask null and disposes the CTS).
            Interlocked.Exchange(ref _stopLock, 0);

            _listenSocket = CreateReusableListenerSocket(_endPoint.AddressFamily);
            try
            {
                _listenSocket.Bind(_endPoint);
                _listenSocket.Listen(256);
                _runTask = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                || ex.SocketErrorCode == SocketError.AccessDenied)
            {
                try
                {
                    _listenSocket?.Close(0);
                }
                catch (Exception closeEx) when (closeEx is SocketException || closeEx is ObjectDisposedException)
                {
                    // Listening already failed; closing the half-open socket is best effort.
                }

                _listenSocket = null;
                _runTask = null;
                throw new InvalidOperationException(
                    TcpPortUtil.FormatAddressInUseError(Port, "MCP-TCP (bridge)", ex),
                    ex);
            }
            catch
            {
                try
                {
                    _listenSocket?.Close(0);
                }
                catch (Exception closeEx) when (closeEx is SocketException || closeEx is ObjectDisposedException)
                {
                    // Listening already failed; closing the half-open socket is best effort.
                }

                _listenSocket = null;
                _runTask = null;
                throw;
            }
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref _stopLock, 1) != 0)
            {
                return;
            }

            try
            {
                _cts?.Cancel();
            }
            catch
            {
                // ignored
            }

            try
            {
                if (_listenSocket != null)
                {
                    // Unblocks a blocked Accept; avoid lingering TIME_WAIT issues when the app restarts.
                    _listenSocket.Close(0);
                }
            }
            catch
            {
                // ignored
            }

            _listenSocket = null;

            try
            {
                if (_runTask != null)
                {
                    if (!_runTask.IsCompleted)
                    {
                        if (!_runTask.Wait(StopAcceptTaskWait))
                        {
                            // Best effort: drop listener is gone; do not block shutdown indefinitely.
                        }
                    }
                    _runTask = null;
                }
            }
            catch
            {
                // ignored
            }

            try
            {
                _cts?.Dispose();
            }
            catch
            {
                // ignored
            }

            _cts = null;
        }

        public void Dispose()
        {
            Stop();
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var listener = _listenSocket;
                if (listener == null)
                {
                    break;
                }

                Socket workSocket;
                try
                {
                    workSocket = await listener.AcceptAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException ex)
                {
                    if (token.IsCancellationRequested || _listenSocket == null)
                    {
                        break;
                    }

                    _log("MCP TCP accept failed (" + ex.SocketErrorCode + "): " + ex.Message + "; retrying.");
                    try
                    {
                        await Task.Delay(AcceptRetryDelay, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    continue;
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    _log("MCP TCP accept threw " + ex.GetType().Name + ": " + ex.Message + "; retrying.");
                    try
                    {
                        await Task.Delay(AcceptRetryDelay, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    continue;
                }

                if (workSocket == null)
                {
                    continue;
                }

                _ = Task.Run(() => HandleClientAsync(workSocket, token), token);
            }
        }

        private static Socket CreateReusableListenerSocket(AddressFamily family)
        {
            // ReuseAddress + !ExclusiveAddressUse: faster clean bind after a force-kill / TIME_WAIT.
            var s = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
            s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            s.ExclusiveAddressUse = false;
            s.NoDelay = true;
            return s;
        }

        private async Task HandleClientAsync(Socket workSocket, CancellationToken token)
        {
            // NetworkStream(ownsSocket: true) closes the socket; do not also wrap the socket in using.
            var stream = new NetworkStream(workSocket, true);
            // Cancellation closes the socket, which unblocks the in-flight ReadLineAsync.
            using (var registration = token.Register(() =>
            {
                try
                {
                    workSocket.Close(0);
                }
                catch
                {
                    // ignored
                }
            }))
            using (stream)
            {
                try
                {
                    stream.ReadTimeout = (int)_clientIdleTimeout.TotalMilliseconds;
                }
                catch (ArgumentOutOfRangeException)
                {
                    // Some platforms reject very large or 0 values; ignore and rely on socket close.
                }
                catch (InvalidOperationException)
                {
                    // Stream not seekable / cannot configure; ignore.
                }

                var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);
                var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

                while (!token.IsCancellationRequested && workSocket.Connected)
                {
                    string line;
                    try
                    {
                        line = await reader.ReadLineAsync();
                    }
                    catch
                    {
                        break;
                    }

                    if (line == null)
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    McpResponse response;
                    try
                    {
                        var req = McpJson.DeserializeRequest(line);
                        response = await ProcessRequestAsync(req, token);
                    }
                    catch (Exception ex)
                    {
                        response = ErrorResponse(
                            null,
                            McpErrorCodes.InvalidArgument,
                            "Parse or handler error: " + ex.Message);
                    }

                    try
                    {
                        var json = JsonSerializer.Serialize(response) + "\n";
                        await writer.WriteAsync(json);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }

        private async Task<McpResponse> ProcessRequestAsync(McpRequest req, CancellationToken token)
        {
            if (req == null)
            {
                return ErrorResponse(null, McpErrorCodes.InvalidArgument, "Request body is empty or invalid");
            }

            var id = req.Id;
            var method = (req.Method ?? string.Empty).Trim();
            var warnings = new List<string>();
            var canonicalMethod = ResolveMethodAlias(method, warnings);

            if (string.Equals(canonicalMethod, "server.ping", StringComparison.OrdinalIgnoreCase))
            {
                return SuccessResponse(id, new { message = "pong" }, warnings);
            }

            if (string.Equals(canonicalMethod, "server.status", StringComparison.OrdinalIgnoreCase))
            {
                var st = new
                {
                    state = _bridge.ConnectionState.ToString(),
                    activeDll = _bridge.ActiveDllPath,
                    bridgeReady = _bridge.IsBridgeReady,
                    sessionConnected = _bridge.IsPortalConnected,
                    processId = _bridge.AttachedProcessId,
                    ownedByBridge = _bridge.IsPortalOwnedByBridge,
                    mode = _bridge.PortalMode
                };
                return SuccessResponse(id, st, warnings);
            }

            if (IsDirectMethod(canonicalMethod))
            {
                if (token.IsCancellationRequested)
                {
                    return ErrorResponse(id, McpErrorCodes.Timeout, "Cancelled", warnings);
                }

                try
                {
                    var args = req.CommandParams?.Args ?? new Dictionary<string, string>();
                    var timeoutMs = ResolveMethodTimeoutMs(canonicalMethod, args);
                    var executionTask = _bridge.ExecuteMcpInstanceMethodAsync(canonicalMethod, args, token, new TcpClientCall(ResolveClient(req)));
                    var completed = await Task.WhenAny(executionTask, Task.Delay(timeoutMs, token));
                    if (!ReferenceEquals(completed, executionTask))
                    {
                        warnings.Add("Operation timeout after " + timeoutMs + " ms; operation may still complete in background.");
                        return ErrorResponse(id, McpErrorCodes.Timeout, "Operation timed out after " + timeoutMs + " ms.", warnings);
                    }

                    var instanceResult = await executionTask;
                    return SuccessResponse(id, instanceResult, warnings);
                }
                catch (Exception ex)
                {
                    return ErrorResponse(id, MapErrorCode(ex), GetExceptionMessageForClient(ex), warnings);
                }
            }

            return ErrorResponse(id, McpErrorCodes.MethodNotFound, "Unknown method: " + method, warnings);
        }

        private McpClientContext ResolveClient(McpRequest req)
        {
            var id = string.IsNullOrWhiteSpace(req.ClientId) ? McpClientContext.DefaultId : req.ClientId.Trim();
            return _clients != null ? _clients.GetOrAdd(id, req.ClientName) : new McpClientContext(id, req.ClientName);
        }

        /// <summary>Carries the client identity of a line-RPC request to the session router.</summary>
        private sealed class TcpClientCall : ITiaCallObserver, ITiaClientCall
        {
            public TcpClientCall(McpClientContext client)
            {
                Client = client;
            }

            public McpClientContext Client { get; }

            public int? TargetProcessId { get; set; }

            public void OnStarted()
            {
            }

            public void OnCompleted()
            {
            }
        }

        /// <summary>TargetInvocationException only exposes a generic message; surface the inner (e.g. TIA) reason.</summary>
        private static string GetExceptionMessageForClient(Exception ex)
        {
            if (ex is DeviceCreateFailureException dce)
            {
                return dce.Message + "\n" + JsonSerializer.Serialize(
                    new
                    {
                        code = dce.Code,
                        attemptedTypeIdentifier = dce.AttemptedTypeIdentifier,
                        possibleCauses = dce.PossibleCauses
                    });
            }

            if (ex is System.Reflection.TargetInvocationException && ex.InnerException != null)
            {
                if (ex.InnerException is DeviceCreateFailureException dce2)
                {
                    return GetExceptionMessageForClient(dce2);
                }

                return ex.InnerException.GetType().Name + ": " + ex.InnerException.Message;
            }

            if (ex.InnerException != null && (ex is AggregateException || ex is InvalidOperationException))
            {
                return ex.GetType().Name + ": " + ex.Message + " | Inner: " + ex.InnerException.Message;
            }

            return ex.Message;
        }

        private static bool IsDirectMethod(string method)
        {
            return DirectMethods.Contains((method ?? string.Empty).Trim());
        }

        private static string ResolveMethodAlias(string method, IList<string> warnings)
        {
            var normalized = (method ?? string.Empty).Trim();
            if (LegacyMethodAliases.TryGetValue(normalized, out var canonical))
            {
                warnings?.Add("Deprecated method '" + normalized + "' used. Please migrate to '" + canonical + "'.");
                return canonical;
            }

            return normalized;
        }

        private static McpResponse SuccessResponse(string id, object data, IList<string> warnings)
        {
            return new McpResponse
            {
                Id = id,
                Ok = true,
                Code = McpErrorCodes.Ok,
                Data = data,
                Result = data,
                Diagnostics = BuildDiagnostics(warnings, null)
            };
        }

        private static McpResponse ErrorResponse(string id, string code, string error, IList<string> warnings = null)
        {
            return new McpResponse
            {
                Id = id,
                Ok = false,
                Code = code,
                Error = error,
                Diagnostics = BuildDiagnostics(warnings, error)
            };
        }

        private static McpDiagnostics BuildDiagnostics(IList<string> warnings, string error)
        {
            var hasWarnings = warnings != null && warnings.Count > 0;
            var hasError = !string.IsNullOrWhiteSpace(error);
            if (!hasWarnings && !hasError)
            {
                return null;
            }

            var diagnostics = new McpDiagnostics();
            if (hasWarnings)
            {
                diagnostics.Warnings = new List<string>(warnings);
            }

            if (hasError)
            {
                diagnostics.Errors = new List<string> { error };
            }

            return diagnostics;
        }

        private static string MapErrorCode(Exception ex)
        {
            if (ex is ArgumentException || ex is FormatException || ex is JsonException)
            {
                return McpErrorCodes.InvalidArgument;
            }

            if (ex is TimeoutException)
            {
                return McpErrorCodes.Timeout;
            }

            var message = ex?.Message ?? string.Empty;
            if (message.IndexOf("not connected", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return McpErrorCodes.NotConnected;
            }

            if (message.IndexOf("not ready", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("no active tia portal session", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return McpErrorCodes.NotConnected;
            }

            if (message.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("permission", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return McpErrorCodes.PermissionDenied;
            }

            if (message.IndexOf("not available", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("not supported", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return McpErrorCodes.OperationNotSupported;
            }

            return McpErrorCodes.InternalError;
        }

        private static int ResolveMethodTimeoutMs(string method, IDictionary<string, string> args)
        {
            if (TryGetTimeoutOverride(args, out var overridden))
            {
                return overridden;
            }

            var normalized = (method ?? string.Empty).Trim().ToLowerInvariant();
            if (normalized == "tia.project.compile")
            {
                return VeryLongTimeoutMs;
            }

            if (normalized == "tia.project.create"
                || normalized == "tia.project.open"
                || normalized == "tia.project.archive"
                || normalized == "tia.project.retrieve"
                || normalized == "tia.library.retrieve"
                || normalized == "tia.project.device.create"
                || normalized == "tia.project.devicegroup.create"
                || normalized == "tia.project.plc.block.group.create"
                || normalized == "tia.project.plc.tag_table.group.create"
                || normalized == "tia.project.plc.type.group.create"
                || normalized == "tia.project.hardware_type.catalog_search"
                || normalized == "tia.instance.start"
                || normalized == "tia.library.harmonize"
                || normalized == "tia.library.update"
                || normalized == "tia.library.compare"
                || normalized == "tia.project.library.harmonize"
                || normalized == "tia.project.library.type.create_from_document"
                || normalized == "tia.project.library.type.create_from_block"
                || normalized == "tia.project.library.type.create_from_version"
                || normalized == "tia.project.library.type.export"
                || normalized == "tia.project.library.master_copy.create"
                || normalized == "tia.library.master_copy.create_from_device"
                || normalized == "tia.library.master_copy.delete"
                || normalized == "tia.project.library.master_copy.instantiate"
                || normalized == "tia.project.library.cleanup"
                || normalized == "tia.project.library.instances.list")
            {
                return LongTimeoutMs;
            }

            return DefaultTimeoutMs;
        }

        private static bool TryGetTimeoutOverride(IDictionary<string, string> args, out int timeoutMs)
        {
            timeoutMs = 0;
            if (args == null || !args.TryGetValue("timeoutMs", out var raw))
            {
                return false;
            }

            if (!int.TryParse(raw, out var parsed) || parsed <= 0)
            {
                return false;
            }

            if (parsed > MaxAllowedTimeoutMs)
            {
                parsed = MaxAllowedTimeoutMs;
            }

            timeoutMs = parsed;
            return true;
        }
    }
}
