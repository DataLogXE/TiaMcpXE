// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI;

/// <summary>
/// Builds MCP client configuration for the UI-hosted HTTP MCP endpoint: the Cursor <c>mcp.json</c> snippet
/// and the Claude Code <c>claude mcp add</c> command.
/// </summary>
internal static class CursorMcpConfig
{
    public static string BuildJson(int httpPort)
    {
        var url = BuildMcpUrl(httpPort);
        var builder = new StringBuilder();
        builder.AppendLine("{");
        builder.AppendLine("  \"mcpServers\": {");
        builder.AppendLine("    \"" + TiaMcpDefaults.CursorMcpServerName + "\": {");
        builder.AppendLine("      \"url\": \"" + url + "\"");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.Append('}');
        return builder.ToString();
    }

    /// <summary>
    /// Claude Code CLI command registering the endpoint for the current user in the current project only
    /// (local scope, stored in <c>~/.claude.json</c>; nothing is written to the repository).
    /// </summary>
    public static string BuildClaudeCodeCommand(int httpPort)
    {
        return "claude mcp add --transport http --scope local "
            + TiaMcpDefaults.CursorMcpServerName + " " + BuildMcpUrl(httpPort);
    }

    public static string BuildMcpUrl(int httpPort)
    {
        return "http://" + TiaMcpDefaults.LoopbackHost + ":" + httpPort + TiaMcpDefaults.McpHttpPath;
    }
}
