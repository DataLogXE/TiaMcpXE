// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Thrown by <see cref="McpJsonRpcDispatcher.BridgeInvoker"/> implementations and tools/call
    /// argument validation to surface a tool error as the canonical MCP envelope
    /// (<c>{ isError: true, content: [...] }</c>) instead of a JSON-RPC protocol error.
    /// </summary>
    public sealed class McpToolInvocationException : Exception
    {
        public McpToolInvocationException(string message) : base(message)
        {
        }

        public McpToolInvocationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
