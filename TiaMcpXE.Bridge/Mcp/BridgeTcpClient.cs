// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Minimal line-based JSON-RPC client that talks to an in-process or out-of-process
    /// <see cref="McpLocalTcpServer"/>. Used by <see cref="McpStdioTcpBridgeHost"/> (stdio MCP process)
    /// to relay tool calls to a UI-hosted bridge over loopback TCP.
    /// </summary>
    public sealed class BridgeTcpClient
    {
        private readonly string _host;
        private readonly int _port;

        public BridgeTcpClient(string host, int port)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _port = port;
        }

        /// <summary>MCP client identity sent with every request so the server keeps this client's TIA binding.</summary>
        public string ClientId { get; set; }

        /// <summary>Optional client display name sent with <see cref="ClientId"/>.</summary>
        public string ClientName { get; set; }

        /// <summary>Synchronous one-shot call. Opens a fresh TCP connection per request.</summary>
        public object Invoke(string method, IDictionary<string, string> args)
        {
            return InvokeAsync(method, args, CancellationToken.None).GetAwaiter().GetResult();
        }

        /// <summary>Async one-shot call. Opens a fresh TCP connection per request.</summary>
        public async Task<object> InvokeAsync(
            string method,
            IDictionary<string, string> args,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var request = new McpRequest
            {
                Id = Guid.NewGuid().ToString("N"),
                Method = method,
                ClientId = ClientId,
                ClientName = ClientName,
                CommandParams = new McpCommandParams
                {
                    Args = args == null
                        ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(args, StringComparer.OrdinalIgnoreCase)
                }
            };

            using (var client = new TcpClient())
            {
                await ConnectAsync(client, _host, _port, cancellationToken).ConfigureAwait(false);
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, true))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true })
                {
                    var requestLine = JsonSerializer.Serialize(request);
                    await writer.WriteLineAsync(requestLine).ConfigureAwait(false);
                    var responseLine = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(responseLine))
                    {
                        throw new BridgeTcpException("Bridge returned no response.");
                    }

                    var response = JsonSerializer.Deserialize<McpResponse>(responseLine, McpJson.ReadOptions);
                    if (response == null)
                    {
                        throw new BridgeTcpException("Bridge response could not be parsed.");
                    }

                    if (!response.Ok)
                    {
                        var code = string.IsNullOrWhiteSpace(response.Code) ? "INTERNAL_ERROR" : response.Code;
                        var message = string.IsNullOrWhiteSpace(response.Error) ? "Unknown bridge error." : response.Error;
                        throw new BridgeTcpException(code + ": " + message);
                    }

                    return response.Data ?? response.Result ?? new { };
                }
            }
        }

        private static async Task ConnectAsync(TcpClient client, string host, int port, CancellationToken token)
        {
            // net48 TcpClient.ConnectAsync has no CancellationToken overload; emulate by closing the
            // socket on cancel so the in-flight connect throws.
            using (token.Register(() =>
            {
                try
                {
                    client.Close();
                }
                catch
                {
                    // ignored
                }
            }))
            {
                try
                {
                    await client.ConnectAsync(host, port).ConfigureAwait(false);
                }
                catch (ObjectDisposedException) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
                catch (SocketException) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
            }
        }
    }

    /// <summary>Thrown by <see cref="BridgeTcpClient"/> for transport, parse, and bridge-side errors.</summary>
    public sealed class BridgeTcpException : Exception
    {
        public BridgeTcpException(string message) : base(message)
        {
        }
    }
}
