// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// JSON arguments of bulk operations (tagCreate tags, alarm create alarms, attributes objects): parsed into ordered
    /// name/value pairs with every value as text, numbers and booleans as their JSON text.
    /// </summary>
    internal static class McpBulkArguments
    {
        /// <summary>Upper bound per bulk call; larger sets are split by the caller.</summary>
        public const int MaxItems = 500;

        /// <summary>A JSON object of name to value in written order.</summary>
        public static List<KeyValuePair<string, string>> ParseObject(string json, string argumentName)
        {
            if (!(Parse(json, argumentName) is JsonObject obj) || obj.Count == 0)
            {
                throw new ArgumentException(argumentName + " must be a non-empty JSON object of attribute name to value.");
            }

            return ToPairs(obj);
        }

        /// <summary>A JSON array of objects, e.g. [{"tagName":"A","dataType":"Bool"}].</summary>
        public static List<List<KeyValuePair<string, string>>> ParseObjectList(string json, string argumentName)
        {
            if (!(Parse(json, argumentName) is JsonArray array) || array.Count == 0)
            {
                throw new ArgumentException(argumentName + " must be a non-empty JSON array of objects.");
            }

            if (array.Count > MaxItems)
            {
                throw new ArgumentException(argumentName + " has " + array.Count + " entries; pass at most " + MaxItems + " per call.");
            }

            var list = new List<List<KeyValuePair<string, string>>>();
            for (var i = 0; i < array.Count; i++)
            {
                if (!(array[i] is JsonObject obj))
                {
                    throw new ArgumentException(argumentName + "[" + i + "] is not a JSON object.");
                }

                list.Add(ToPairs(obj));
            }

            return list;
        }

        /// <summary>The value of <paramref name="key"/> (case-insensitive) or null.</summary>
        public static string Get(IEnumerable<KeyValuePair<string, string>> pairs, string key)
        {
            return pairs.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
        }

        private static JsonNode Parse(string json, string argumentName)
        {
            try
            {
                return JsonNode.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException(argumentName + " is not valid JSON: " + ex.Message, ex);
            }
        }

        private static List<KeyValuePair<string, string>> ToPairs(JsonObject obj)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (var pair in obj)
            {
                string text;
                if (pair.Value == null)
                {
                    text = null;
                }
                else if (pair.Value is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var s))
                {
                    text = s;
                }
                else
                {
                    text = pair.Value.ToJsonString();
                }

                pairs.Add(new KeyValuePair<string, string>(pair.Key.Trim(), text));
            }

            return pairs;
        }
    }
}
