// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>JSON helpers for line-based MCP requests (used by <see cref="McpLocalTcpServer"/> and tests).</summary>
    public static class McpJson
    {
        public static readonly JsonSerializerOptions ReadOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        public static McpRequest DeserializeRequest(string line)
        {
            return JsonSerializer.Deserialize<McpRequest>(line, ReadOptions);
        }
    }
}
