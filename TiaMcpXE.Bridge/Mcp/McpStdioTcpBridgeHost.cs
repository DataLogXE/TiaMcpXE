// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Stdio MCP host: forwards JSON-RPC from stdin/stdout to a loopback <see cref="McpLocalTcpServer"/>
    /// via <see cref="BridgeTcpClient"/>. Call <see cref="Run"/> from any process entrypoint that owns stdio (e.g. tests or custom launchers).
    /// </summary>
    public static class McpStdioTcpBridgeHost
    {
        /// <summary>
        /// Value passed to <see cref="McpJsonRpcDispatcher"/> for MCP <c>clientInfo.name</c> / tracing; keep stable for clients.
        /// </summary>
        public const string StdioDispatcherClientName = "TiaMcpXE.CursorMcpAdapter";

        /// <summary>
        /// Parses <c>--host</c> / <c>--port</c>, binds stdio MCP, and relays requests to TCP until stdin ends or the process exits.
        /// </summary>
        /// <returns>Exit code suitable for process Main (0 on normal stdin EOF).</returns>
        public static int Run(string[] args)
        {
            var host = TiaMcpDefaults.LoopbackHost;
            var port = TiaMcpDefaults.TcpBridgePort;
            ParseArgs(args, ref host, ref port);

            // One adapter process is one MCP client: the id travels with every TCP request so the UI keeps this
            // client's TIA binding apart from other clients.
            var bridgeClient = new BridgeTcpClient(host, port)
            {
                ClientId = Guid.NewGuid().ToString("N"),
                ClientName = "stdio adapter"
            };
            var dispatcher = new McpJsonRpcDispatcher(
                (method, callArgs, ct) => InvokeBridgeOverTcpAsync(bridgeClient, method, callArgs, ct),
                StdioDispatcherClientName);

            var channel = new StdioJsonRpcChannel(Console.OpenStandardInput(), Console.OpenStandardOutput());
            var writeGate = new object();
            var pending = new List<Task>();
            while (true)
            {
                JsonDocument requestDoc;
                try
                {
                    requestDoc = channel.ReadMessage();
                }
                catch (EndOfStreamException)
                {
                    Task.WaitAll(Snapshot(pending), TimeSpan.FromSeconds(30));
                    return 0;
                }
                catch (Exception ex)
                {
                    Write(channel, writeGate, McpJsonRpcDispatcher.JsonRpcErrorResponse(
                        null,
                        JsonRpcErrorCodes.ParseError,
                        "Invalid JSON-RPC frame: " + ex.Message));
                    continue;
                }

                JsonElement root;
                using (requestDoc)
                {
                    root = requestDoc.RootElement.Clone();
                }

                // Requests run concurrently so stdin keeps being read: a notifications/cancelled can reach a running
                // call, and quick calls (help, status) are not stuck behind a long TIA operation.
                var task = Task.Run(() => HandleOneAsync(dispatcher, channel, writeGate, root));
                lock (pending)
                {
                    pending.RemoveAll(t => t.IsCompleted);
                    pending.Add(task);
                }
            }
        }

        private static async Task HandleOneAsync(McpJsonRpcDispatcher dispatcher, StdioJsonRpcChannel channel, object writeGate, JsonElement root)
        {
            object response;
            try
            {
                response = await dispatcher.HandleAsync(root, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                response = McpJsonRpcDispatcher.JsonRpcErrorResponse(
                    null,
                    JsonRpcErrorCodes.InternalError,
                    "Internal error: " + ex.Message);
            }

            if (response != null)
            {
                Write(channel, writeGate, response);
            }
        }

        private static void Write(StdioJsonRpcChannel channel, object writeGate, object message)
        {
            var element = JsonSerializer.SerializeToElement(message);
            lock (writeGate)
            {
                channel.WriteMessage(element);
            }
        }

        private static Task[] Snapshot(List<Task> pending)
        {
            lock (pending)
            {
                return pending.ToArray();
            }
        }

        private static async Task<object> InvokeBridgeOverTcpAsync(
            BridgeTcpClient client,
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken)
        {
            try
            {
                return await client.InvokeAsync(method, arguments, cancellationToken).ConfigureAwait(false);
            }
            catch (BridgeTcpException ex)
            {
                throw new McpToolInvocationException(ex.Message);
            }
        }

        private static void ParseArgs(string[] args, ref string host, ref int port)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var current = args[i];
                if (string.Equals(current, "--host", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    host = args[++i];
                    continue;
                }

                if (string.Equals(current, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out var parsedPort) && parsedPort > 0 && parsedPort < 65536)
                    {
                        port = parsedPort;
                    }
                }
            }
        }
    }
}
