// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>Post-processing of compact tool result JSON text.</summary>
    public static class McpToolResultText
    {
        /// <summary>
        /// Appends <paramref name="fields"/> as top-level properties when <paramref name="compactJson"/> is a JSON object.
        /// Existing properties are never overwritten; arrays, scalars and invalid JSON are returned unchanged.
        /// </summary>
        public static string AppendFields(
            string compactJson,
            IReadOnlyList<KeyValuePair<string, object>> fields,
            JsonSerializerOptions options)
        {
            if (string.IsNullOrEmpty(compactJson) || fields == null || fields.Count == 0)
            {
                return compactJson;
            }

            var trimmed = compactJson.TrimEnd();
            if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
            {
                return compactJson;
            }

            var existing = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                using (var doc = JsonDocument.Parse(trimmed))
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        return compactJson;
                    }

                    foreach (var property in doc.RootElement.EnumerateObject())
                    {
                        existing.Add(property.Name);
                    }
                }
            }
            catch (JsonException)
            {
                return compactJson;
            }

            var sb = new StringBuilder(trimmed, 0, trimmed.Length - 1, trimmed.Length + 64);
            var hasProperties = existing.Count > 0;
            foreach (var field in fields)
            {
                if (field.Value == null || existing.Contains(field.Key))
                {
                    continue;
                }

                if (hasProperties)
                {
                    sb.Append(',');
                }

                sb.Append(JsonSerializer.Serialize(field.Key, options)).Append(':').Append(JsonSerializer.Serialize(field.Value, options));
                existing.Add(field.Key);
                hasProperties = true;
            }

            return sb.Append('}').ToString();
        }
    }
}
