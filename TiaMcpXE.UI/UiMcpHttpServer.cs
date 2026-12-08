// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI
{
    /// <summary>
    /// Local HTTP MCP endpoint hosted by the UI. Consumers (e.g. Cursor via mcp.json url) POST
    /// JSON-RPC requests to <c>/mcp</c>; routing is delegated to <see cref="McpJsonRpcDispatcher"/>
    /// which calls the in-process <see cref="ITiaMcpBridge"/> directly (no TCP self-loop).
    /// </summary>
    internal sealed class UiMcpHttpServer : IDisposable
    {
        private readonly HttpListener _listener = new HttpListener();
        private const string SessionHeader = "Mcp-Session-Id";

        private readonly ITiaMcpBridge _bridge;
        private readonly McpJsonRpcDispatcher _dispatcher;
        private readonly McpClientRegistry _clients;
        private readonly Action<string> _log;
        private readonly int _port;
        private CancellationTokenSource _cts;
        private Task _runTask;

        public UiMcpHttpServer(
            int port,
            ITiaMcpBridge bridge,
            Action<string> log,
            IMcpLog mcpLog = null,
            string logDirectory = null,
            McpClientRegistry clients = null)
        {
            _clients = clients;
            if (port < 1 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port));
            }

            _port = port;
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            _log = log ?? (_ => { });
            var options = McpDispatcherOptions.FromEnvironment(mcpLog);
            options.LogFilePath = logDirectory;
            _dispatcher = new McpJsonRpcDispatcher(InvokeBridgeAsync, "TiaMcpXE.UiHostedHttpMcp", options, AppAssemblyInfo.DisplayVersion);
            _listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
        }

        public int Port => _port;

        public void Start()
        {
            if (_runTask != null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            try
            {
                _listener.Start();
            }
            catch (HttpListenerException ex)
            {
                _cts?.Dispose();
                _cts = null;
                throw new InvalidOperationException(
                    TcpPortUtil.FormatAddressInUseError(_port, "MCP-HTTP (Cursor mcp.json URL)", ex),
                    ex);
            }

            _runTask = Task.Run(() => RunAsync(_cts.Token), _cts.Token);
            _log("MCP HTTP endpoint started: http://127.0.0.1:" + _port + "/mcp");
        }

        public void Stop()
        {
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
                if (_listener.IsListening)
                {
                    _listener.Stop();
                }
            }
            catch
            {
                // ignored
            }

            try
            {
                _runTask?.Wait(TimeSpan.FromSeconds(5));
            }
            catch
            {
                // ignored
            }
            finally
            {
                _runTask = null;
                _cts?.Dispose();
                _cts = null;
                _dispatcher.Dispose();
            }
        }

        public void Dispose()
        {
            Stop();
            _listener.Close();
        }

        private async Task RunAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (HttpListenerException)
                {
                    if (token.IsCancellationRequested || !_listener.IsListening)
                    {
                        break;
                    }

                    continue;
                }

                _ = Task.Run(() => HandleRequestAsync(context, token), token);
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken token)
        {
            var response = context.Response;
            response.ContentType = "application/json";
            response.ContentEncoding = new UTF8Encoding(false);

            try
            {
                var path = context.Request.Url?.AbsolutePath ?? string.Empty;
                if (!string.Equals(path, "/mcp", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(path, "/mcp/", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(response, 404, new { error = "Not found" }).ConfigureAwait(false);
                    return;
                }

                var refusal = McpHttpRequestGuard.Check(
                    context.Request.HttpMethod,
                    context.Request.Headers["Origin"],
                    context.Request.Headers["Host"],
                    context.Request.ContentType,
                    out var refusalStatus);
                if (refusal != null)
                {
                    _log("HTTP MCP request refused (" + refusalStatus + "): " + refusal);
                    await WriteJsonAsync(response, refusalStatus, new { error = refusal }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(response, 200, new
                    {
                        name = "TiaMcpXE.UiMcpHttpServer",
                        status = "ok",
                        endpoint = "/mcp"
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(context.Request.HttpMethod, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    // Streamable HTTP: the client ends its session; its TIA binding and leases are released.
                    var ended = _clients != null && _clients.Remove(context.Request.Headers[SessionHeader]);
                    response.StatusCode = ended ? 204 : 404;
                    return;
                }

                if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(response, 405, new { error = "Method not allowed" }).ConfigureAwait(false);
                    return;
                }

                string requestBody;
                using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                {
                    requestBody = await reader.ReadToEndAsync().ConfigureAwait(false);
                }

                using (var requestDoc = JsonDocument.Parse(requestBody))
                {
                    var root = requestDoc.RootElement;
                    var client = ResolveClient(context.Request.Headers[SessionHeader], IsInitializeRequest(root));
                    var rpcResponse = await _dispatcher.HandleAsync(root, client, token).ConfigureAwait(false);
                    if (client != null)
                    {
                        response.AddHeader(SessionHeader, client.Id);
                    }

                    if (rpcResponse == null)
                    {
                        // JSON-RPC notification: acknowledge with HTTP 204 (no body).
                        response.StatusCode = 204;
                        return;
                    }

                    await WriteJsonAsync(response, 200, rpcResponse).ConfigureAwait(false);
                }
            }
            catch (JsonException ex)
            {
                await WriteJsonAsync(
                    response,
                    200,
                    McpJsonRpcDispatcher.JsonRpcErrorResponse(null, JsonRpcErrorCodes.ParseError, "Parse error: " + ex.Message))
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log("HTTP MCP request failed: " + ex.Message);
                await WriteJsonAsync(
                    response,
                    200,
                    McpJsonRpcDispatcher.JsonRpcErrorResponse(null, JsonRpcErrorCodes.InternalError, "Internal error: " + ex.Message))
                    .ConfigureAwait(false);
            }
            finally
            {
                response.OutputStream.Close();
            }
        }

        /// <summary>
        /// MCP client of a request: <c>initialize</c> opens a new client context (its id is returned as
        /// <c>Mcp-Session-Id</c>); later requests carry that header. An unknown id (expired, or the UI restarted) gets a
        /// fresh context under the same id instead of HTTP 404, so the client keeps working and only loses its binding.
        /// Requests without the header share the dispatcher's default context, as before multi-client support.
        /// </summary>
        private McpClientContext ResolveClient(string sessionId, bool initialize)
        {
            if (_clients == null)
            {
                return null;
            }

            if (initialize && string.IsNullOrWhiteSpace(sessionId))
            {
                return _clients.CreateNew();
            }

            return string.IsNullOrWhiteSpace(sessionId) ? null : _clients.GetOrAdd(sessionId);
        }

        private static bool IsInitializeRequest(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("method", out var methodEl)
                || methodEl.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            return string.Equals(methodEl.GetString(), "initialize", StringComparison.Ordinal);
        }

        private Task<object> InvokeBridgeAsync(McpBridgeCall call, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return _bridge.ExecuteMcpInstanceMethodAsync(call.BridgeMethod, call.Arguments, ct, call);
        }

        private static async Task WriteJsonAsync(HttpListenerResponse response, int statusCode, object payload)
        {
            response.StatusCode = statusCode;
            var json = JsonSerializer.Serialize(payload);
            var bytes = Encoding.UTF8.GetBytes(json);
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }
    }
}
