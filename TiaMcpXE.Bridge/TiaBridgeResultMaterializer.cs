// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Materializes bridge method results into thread-safe JSON values on the Openness STA thread.
    /// Prevents cross-thread COM access when MCP handlers serialize responses on pool threads.
    /// </summary>
    internal static class TiaBridgeResultMaterializer
    {
        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = false
        };

        /// <summary>
        /// Serializes <paramref name="result"/> on the current (STA) thread and returns a cloned <see cref="JsonElement"/>.
        /// </summary>
        internal static object Materialize(object result)
        {
            if (result == null)
            {
                return null;
            }

            if (result is JsonElement element)
            {
                return element.Clone();
            }

            var json = JsonSerializer.Serialize(result, SerializerOptions);
            using (var document = JsonDocument.Parse(json))
            {
                return document.RootElement.Clone();
            }
        }

        /// <summary>
        /// Adds <paramref name="name"/> to an object result (materialized or not); other results are wrapped as
        /// {result, name}.
        /// </summary>
        internal static object WithField(object result, string name, object value)
        {
            var materialized = Materialize(result);
            var node = materialized is JsonElement element ? JsonNode.Parse(element.GetRawText()) : null;
            var valueNode = JsonNode.Parse(JsonSerializer.Serialize(value, SerializerOptions));
            if (node is JsonObject obj)
            {
                obj[name] = valueNode;
                return Materialize(obj);
            }

            return Materialize(new JsonObject { ["result"] = node, [name] = valueNode });
        }

        /// <summary>
        /// summaryOnly for bulk results: drops the entries of items[] whose status is exported (or ok) and adds itemsOmitted,
        /// so a bulk export of 100+ objects returns counts and only skipped or failed entries.
        /// </summary>
        internal static object OmitSucceededItems(object materialized)
        {
            if (!(materialized is JsonElement root) || root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return materialized;
            }

            bool Succeeded(JsonElement item)
            {
                return item.ValueKind == JsonValueKind.Object && item.TryGetProperty("status", out var status)
                    && status.ValueKind == JsonValueKind.String
                    && (status.GetString() == "exported" || status.GetString() == "ok" || status.GetString() == "imported");
            }

            var omitted = 0;
            using (var stream = new System.IO.MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    foreach (var property in root.EnumerateObject())
                    {
                        if (property.NameEquals("items"))
                        {
                            writer.WritePropertyName("items");
                            writer.WriteStartArray();
                            foreach (var item in property.Value.EnumerateArray())
                            {
                                if (Succeeded(item))
                                {
                                    omitted++;
                                    continue;
                                }

                                item.WriteTo(writer);
                            }

                            writer.WriteEndArray();
                        }
                        else
                        {
                            property.WriteTo(writer);
                        }
                    }

                    writer.WriteNumber("itemsOmitted", omitted);
                    writer.WriteEndObject();
                }

                using (var document = JsonDocument.Parse(stream.ToArray()))
                {
                    return document.RootElement.Clone();
                }
            }
        }
    }
}
