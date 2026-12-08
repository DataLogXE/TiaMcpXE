// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;
using System.Text.Json.Nodes;
using JsonValueKind = System.Text.Json.JsonValueKind;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Coerce MCP JSON argument nodes to CLR values for Openness <c>SetAttribute</c> and similar calls.
    /// </summary>
    internal static class TiaOpennessJsonCoercion
    {
        internal static object JsonNodeToClrValue(JsonNode n)
        {
            if (n == null)
            {
                return null;
            }

            if (n is JsonValue jv)
            {
                return jv.GetValueKind() switch
                {
                    JsonValueKind.String => jv.GetValue<string>(),
                    JsonValueKind.Number => jv.TryGetValue<int>(out var i) ? i
                        : (jv.TryGetValue<long>(out var l) ? l
                            : (jv.TryGetValue<double>(out var d) ? d : jv.ToString())),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Null => null,
                    _ => jv.ToString()
                };
            }

            return n.ToJsonString();
        }
    }
}
