// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Single source of truth for default endpoints used by the bridge, the UI host,
    /// <see cref="McpStdioTcpBridgeHost"/> (optional stdio MCP), and the smoke-test scripts.
    /// </summary>
    public static class TiaMcpDefaults
    {
        /// <summary>Default loopback TCP port for <see cref="McpLocalTcpServer"/>.</summary>
        public const int TcpBridgePort = 47123;

        /// <summary>Default loopback HTTP port for the UI-hosted MCP endpoint (Cursor mcp.json url).</summary>
        public const int HttpMcpPort = 47124;

        /// <summary>Default HTTP path of the UI-hosted MCP endpoint.</summary>
        public const string McpHttpPath = "/mcp";

        /// <summary>Default loopback host for all local MCP transports.</summary>
        public const string LoopbackHost = "127.0.0.1";

        /// <summary>Server key for Cursor <c>mcp.json</c> (see the "MCP client setup" dialog of the UI).</summary>
        public const string CursorMcpServerName = "tia-mcp-xe";
    }
}
