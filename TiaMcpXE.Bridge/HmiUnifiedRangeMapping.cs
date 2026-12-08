// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    public sealed class HmiRangeMappingEntry
    {
        public double From { get; set; }
        public double To { get; set; }
        public string Value { get; set; }
        public int Relevant { get; set; } = 1;
    }

    /// <summary>Parse and validate rangeEntries JSON for TagDynamization MappingTable (ConditionType Range).</summary>
    public static class HmiUnifiedRangeMapping
    {
        public static IReadOnlyList<HmiRangeMappingEntry> ParseRangeEntriesJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("rangeEntries is required when evaluationType is range.");
            }

            List<HmiRangeMappingEntry> entries;
            try
            {
                using (var doc = JsonDocument.Parse(json))
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    {
                        throw new FormatException("rangeEntries must be a JSON array.");
                    }

                    entries = new List<HmiRangeMappingEntry>();
                    foreach (var element in doc.RootElement.EnumerateArray())
                    {
                        entries.Add(ParseEntryElement(element));
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new FormatException("Invalid rangeEntries JSON: " + ex.Message, ex);
            }

            if (entries.Count == 0)
            {
                throw new ArgumentException("rangeEntries must contain at least one entry.");
            }

            return NormalizeAndValidateRangeEntries(entries);
        }

        private static HmiRangeMappingEntry ParseEntryElement(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Each rangeEntries item must be a JSON object.");
            }

            if (!TryReadDoubleProperty(element, "from", out var from))
            {
                throw new FormatException("Each rangeEntries item requires a numeric 'from' property.");
            }

            if (!TryReadDoubleProperty(element, "to", out var to))
            {
                throw new FormatException("Each rangeEntries item requires a numeric 'to' property.");
            }

            if (from > to)
            {
                throw new FormatException(
                    "rangeEntries item has from > to (" + from.ToString(CultureInfo.InvariantCulture)
                    + " > " + to.ToString(CultureInfo.InvariantCulture) + ").");
            }

            // "color" and "text" are what models write for a color or text band (live: the suggestedCall of a
            // rejected processValue binding carried {"from","to","color"} and failed again); they mean value.
            JsonElement valueProp = default;
            var hasValue = new[] { "value", "color", "text" }.Any(name => element.TryGetProperty(name, out valueProp)
                && valueProp.ValueKind == JsonValueKind.String);
            if (!hasValue)
            {
                throw new FormatException(
                    "Each rangeEntries item requires a string 'value' property (alias color or text), e.g. "
                    + "{\"from\":100,\"to\":32767,\"value\":\"#FF0000\"}.");
            }

            var value = valueProp.GetString();
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new FormatException("rangeEntries item 'value' must not be empty.");
            }

            var entry = new HmiRangeMappingEntry
            {
                From = from,
                To = to,
                Value = value.Trim()
            };

            if (element.TryGetProperty("relevant", out var relevantProp))
            {
                if (relevantProp.ValueKind == JsonValueKind.Number && relevantProp.TryGetInt32(out var relevant))
                {
                    entry.Relevant = relevant;
                }
                else if (relevantProp.ValueKind == JsonValueKind.True)
                {
                    entry.Relevant = 1;
                }
                else if (relevantProp.ValueKind == JsonValueKind.False)
                {
                    entry.Relevant = 0;
                }
                else
                {
                    throw new FormatException("rangeEntries item 'relevant' must be a number or boolean.");
                }
            }

            return entry;
        }

        private static bool TryReadDoubleProperty(JsonElement element, string name, out double value)
        {
            value = 0;
            if (!element.TryGetProperty(name, out var prop))
            {
                return false;
            }

            if (prop.ValueKind == JsonValueKind.Number)
            {
                return prop.TryGetDouble(out value);
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                return double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }

            return false;
        }

        private static IReadOnlyList<HmiRangeMappingEntry> NormalizeAndValidateRangeEntries(List<HmiRangeMappingEntry> entries)
        {
            var sorted = entries.OrderBy(e => e.From).ThenBy(e => e.To).ToList();
            var integerLike = sorted.All(e => IsWholeNumber(e.From) && IsWholeNumber(e.To));

            for (var i = 1; i < sorted.Count; i++)
            {
                var prev = sorted[i - 1];
                var current = sorted[i];

                if (current.From < prev.To)
                {
                    throw new ArgumentException(
                        "rangeEntries ranges must not overlap: ["
                        + prev.From.ToString(CultureInfo.InvariantCulture) + ","
                        + prev.To.ToString(CultureInfo.InvariantCulture) + "] overlaps ["
                        + current.From.ToString(CultureInfo.InvariantCulture) + ","
                        + current.To.ToString(CultureInfo.InvariantCulture) + "].");
                }

                if (current.From <= prev.To)
                {
                    var step = GetRangeBoundaryStep(prev.To, integerLike);
                    current.From = prev.To + step;

                    if (current.From > current.To)
                    {
                        throw new ArgumentException(
                            "rangeEntries band ["
                            + current.From.ToString(CultureInfo.InvariantCulture) + ","
                            + current.To.ToString(CultureInfo.InvariantCulture)
                            + "] is empty after boundary normalization; increase 'to' or use fewer bands.");
                    }
                }
            }

            return sorted;
        }

        private static double GetRangeBoundaryStep(double prevTo, bool integerLike)
        {
            if (integerLike)
            {
                return 1;
            }

            return NextAfter(prevTo, double.PositiveInfinity) - prevTo;
        }

        private static double NextAfter(double value, double direction)
        {
            if (double.IsNaN(value) || double.IsNaN(direction))
            {
                return double.NaN;
            }

            if (value == direction)
            {
                return direction;
            }

            var bits = BitConverter.DoubleToInt64Bits(value);
            if (value == 0)
            {
                bits = direction > 0 ? 1L : -1L;
            }
            else if (value < direction)
            {
                bits++;
            }
            else
            {
                bits--;
            }

            return BitConverter.Int64BitsToDouble(bits);
        }

        private static bool IsWholeNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return false;
            }

            return Math.Abs(value - Math.Truncate(value)) < 1e-9;
        }
    }
}
