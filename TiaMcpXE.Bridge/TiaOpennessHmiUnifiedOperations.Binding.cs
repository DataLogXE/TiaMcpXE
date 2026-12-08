// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Arguments of TiaHmiUnified(itemBindTag, screen) as the caller passed them (trimmed, empty as null).</summary>
    internal sealed class HmiTagBindingArgs
    {
        public string Device { get; set; }
        public string ScreenName { get; set; }
        public string Name { get; set; }
        public string TagName { get; set; }
        public string TagTable { get; set; }
        public string Binding { get; set; }
        public string PropertyName { get; set; }
        public string EvaluationType { get; set; }
        public string ColorFalse { get; set; }
        public string ColorTrue { get; set; }
        public string BitPosition { get; set; }
        public string RangeEntries { get; set; }
        public string Threshold { get; set; }
        public string ValueAbove { get; set; }
        public string ValueBelow { get; set; }
    }

    /// <summary>What itemBindTag will do: binding mode, target property, evaluation, and which of them were derived.</summary>
    internal sealed class HmiTagBindingPlan
    {
        public const string ProcessValueBinding = "processValue";
        public const string DynamizationBinding = "dynamization";
        public const string PressedStateBinding = "pressedState";
        public const string Direct = "direct";
        public const string SingleBit = "singleBit";
        public const string Range = "range";

        public string Binding { get; set; }
        public string PropertyName { get; set; }
        public string EvaluationType { get; set; }

        /// <summary>True when the bands come from threshold / valueAbove / valueBelow.</summary>
        public bool UsesThreshold { get; set; }

        /// <summary>Choices the caller left out, in words (e.g. "binding dynamization (propertyName BackColor)").</summary>
        public List<string> Derived { get; } = new List<string>();
    }

    /// <summary>Value range of a numeric HMI data type, used to check and complete range dynamizations.</summary>
    internal sealed class HmiNumericRange
    {
        public string DataType { get; set; }
        public double Min { get; set; }
        public double Max { get; set; }
        public bool IsInteger { get; set; }
        public int BitCount { get; set; }
    }

    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string BindTagMethod = "tia.project.hmi_unified.screen.item.bind_tag";

        /// <summary>
        /// Decides binding, property and evaluation of itemBindTag from the arguments before TIA is touched. A left-out
        /// binding or evaluationType is derived (propertyName other than ProcessValue means dynamization; rangeEntries or
        /// threshold mean range; colorFalse/colorTrue mean singleBit). Arguments that contradict each other or would be
        /// ignored are rejected with the corrected call in details.suggestedCall. Live test: binding
        /// processValue with BackColor range entries re-bound ProcessValue and answered updated true, so the agent
        /// reported a BackColor dynamization that was never created.
        /// </summary>
        internal static HmiTagBindingPlan PlanTagBinding(HmiTagBindingArgs args)
        {
            var plan = new HmiTagBindingPlan();
            var property = Clean(args.PropertyName);
            var isProcessValueProperty = property == null || string.Equals(property, "ProcessValue", StringComparison.OrdinalIgnoreCase);
            var hasRange = Clean(args.RangeEntries) != null;
            var hasThreshold = Clean(args.Threshold) != null || Clean(args.ValueAbove) != null || Clean(args.ValueBelow) != null;
            var hasBit = Clean(args.ColorFalse) != null || Clean(args.ColorTrue) != null || Clean(args.BitPosition) != null;
            var mappingGroups = new List<string>();
            if (hasRange)
            {
                mappingGroups.Add("rangeEntries");
            }

            if (hasThreshold)
            {
                mappingGroups.Add("threshold/valueAbove/valueBelow");
            }

            if (hasBit)
            {
                mappingGroups.Add("colorFalse/colorTrue/bitPosition");
            }

            if (mappingGroups.Count > 1)
            {
                throw BindingError(
                    "Pass only one way to map the tag value: " + string.Join(" or ", mappingGroups) + ".",
                    "rangeEntries: value bands; threshold + valueAbove (+ valueBelow): one limit; colorFalse + colorTrue: one bit.",
                    null);
            }

            var evaluation = NormalizeEvaluationType(args.EvaluationType);
            var mappedEvaluation = hasRange || hasThreshold
                ? HmiTagBindingPlan.Range
                : hasBit ? HmiTagBindingPlan.SingleBit : null;
            if (evaluation != null && mappedEvaluation != null && evaluation != mappedEvaluation)
            {
                throw BindingError(
                    "evaluationType " + evaluation + " does not fit " + mappingGroups[0] + " (that is evaluationType " + mappedEvaluation + ").",
                    "Leave evaluationType out; it follows from the mapping arguments.",
                    Suggested(args, args.Binding, property, null));
            }

            if (evaluation == HmiTagBindingPlan.Range && mappedEvaluation == null)
            {
                throw BindingError(
                    "evaluationType range needs rangeEntries or threshold + valueAbove.",
                    "Example: threshold 100, valueAbove 0xFFFF0000 (red above 100), valueBelow 0xFFFFFFFF; or rangeEntries "
                    + "[{\"from\":0,\"to\":100,\"value\":\"0xFFFFFFFF\"},{\"from\":101,\"to\":32767,\"value\":\"0xFFFF0000\"}].",
                    null);
            }

            if (evaluation == HmiTagBindingPlan.SingleBit && mappedEvaluation == null)
            {
                throw BindingError(
                    "evaluationType singleBit needs colorFalse and colorTrue.",
                    "Example: colorFalse 0xFF808080 (bit 0), colorTrue 0xFF00AA00 (bit 1), optional bitPosition.",
                    null);
            }

            if (hasThreshold && Clean(args.ValueAbove) == null)
            {
                throw BindingError(
                    "threshold needs valueAbove (the value when the tag is greater than threshold).",
                    "Example: threshold 100, valueAbove 0xFFFF0000, optional valueBelow (default: the current static value of the property).",
                    null);
            }

            if (hasThreshold && Clean(args.Threshold) == null)
            {
                throw BindingError(
                    "valueAbove/valueBelow need threshold (the limit, e.g. 100).",
                    "Example: threshold 100, valueAbove 0xFFFF0000.",
                    null);
            }

            if (hasThreshold && !double.TryParse(Clean(args.Threshold), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                throw BindingError("threshold must be a number (e.g. 100 or 12.5), got '" + Clean(args.Threshold) + "'.", null, null);
            }

            var finalEvaluation = mappedEvaluation ?? evaluation ?? HmiTagBindingPlan.Direct;
            var binding = NormalizeBinding(args.Binding);
            if (property != null && (binding == null || binding == HmiTagBindingPlan.PressedStateBinding)
                && (string.Equals(property, "PressedStateTags", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(property, "PressedStateTag", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(property, "PressedState", StringComparison.OrdinalIgnoreCase)))
            {
                // PressedStateTags is a composition, not a property that can be dynamized; TIA answers "Dynamization type
                // not supported" (live test, toggle switch). It means binding pressedState.
                binding = HmiTagBindingPlan.PressedStateBinding;
                property = null;
                isProcessValueProperty = true;
                plan.Derived.Add("binding pressedState (propertyName " + Clean(args.PropertyName) + " is the pressed state composition, not a property)");
            }

            if (binding == null)
            {
                if (isProcessValueProperty && finalEvaluation == HmiTagBindingPlan.Direct)
                {
                    binding = HmiTagBindingPlan.ProcessValueBinding;
                    plan.Derived.Add("binding processValue (no propertyName: the tag value is shown in ProcessValue)");
                }
                else
                {
                    binding = HmiTagBindingPlan.DynamizationBinding;
                    plan.Derived.Add("binding dynamization (propertyName " + (property ?? "ProcessValue") + ")");
                }
            }

            if (binding == HmiTagBindingPlan.ProcessValueBinding)
            {
                var ignored = new List<string>();
                if (!isProcessValueProperty)
                {
                    ignored.Add("propertyName " + property);
                }

                if (finalEvaluation != HmiTagBindingPlan.Direct)
                {
                    ignored.Add(mappingGroups.Count > 0 ? mappingGroups[0] : "evaluationType " + finalEvaluation);
                }

                if (ignored.Count > 0)
                {
                    throw BindingError(
                        "binding processValue only shows the tag value in ProcessValue (direct) and cannot use " + string.Join(", ", ignored) + ".",
                        "To change " + (isProcessValueProperty ? "ProcessValue" : property) + " depending on the tag value, use binding "
                        + "dynamization (or leave binding out); the ProcessValue binding of the item stays. Call details.suggestedCall.",
                        Suggested(args, HmiTagBindingPlan.DynamizationBinding, property ?? "ProcessValue", args.EvaluationType));
                }

                plan.PropertyName = "ProcessValue";
            }
            else if (binding == HmiTagBindingPlan.PressedStateBinding)
            {
                if (property != null || finalEvaluation != HmiTagBindingPlan.Direct)
                {
                    throw BindingError(
                        "binding pressedState links the tag to the pressed state of a button and takes no propertyName or mapping arguments.",
                        "To change a property depending on the tag value, use binding dynamization (or leave binding out).",
                        Suggested(args, HmiTagBindingPlan.DynamizationBinding, property, args.EvaluationType));
                }

                plan.PropertyName = null;
            }
            else
            {
                if (property == null)
                {
                    throw BindingError(
                        "binding dynamization needs propertyName: the item property that follows the tag (e.g. BackColor, Visible, ForeColor).",
                        "Property names of the item: TiaHmiUnified(itemGet, screen) with detail full. To show the tag value in an IO field, "
                        + "leave binding and propertyName out.",
                        null);
                }

                plan.PropertyName = property;
            }

            if (evaluation == null && mappedEvaluation != null)
            {
                plan.Derived.Add("evaluationType " + mappedEvaluation + " (from " + mappingGroups[0] + ")");
            }

            plan.Binding = binding;
            plan.EvaluationType = binding == HmiTagBindingPlan.PressedStateBinding ? null : finalEvaluation;
            plan.UsesThreshold = hasThreshold;
            return plan;
        }

        private static string Clean(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static string NormalizeBinding(string binding)
        {
            var key = Clean(binding)?.Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
            switch (key)
            {
                case null:
                    return null;
                case "processvalue":
                    return HmiTagBindingPlan.ProcessValueBinding;
                case "dynamization":
                case "dynamisation":
                case "tagdynamization":
                    return HmiTagBindingPlan.DynamizationBinding;
                case "pressedstate":
                case "pressedstatetag":
                case "pressedstatetags":
                    return HmiTagBindingPlan.PressedStateBinding;
                default:
                    throw BindingError(
                        "binding '" + binding.Trim() + "' is unknown; valid: processValue, dynamization, pressedState (or leave it out).",
                        "Leave binding out: without propertyName the tag value is shown in ProcessValue, with propertyName the property is dynamized.",
                        null);
            }
        }

        private static string NormalizeEvaluationType(string evaluationType)
        {
            var key = Clean(evaluationType)?.Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
            switch (key)
            {
                case null:
                    return null;
                case "direct":
                case "none":
                    return HmiTagBindingPlan.Direct;
                case "singlebit":
                case "bit":
                    return HmiTagBindingPlan.SingleBit;
                case "range":
                case "ranges":
                case "threshold":
                    return HmiTagBindingPlan.Range;
                default:
                    throw BindingError(
                        "evaluationType '" + evaluationType.Trim() + "' is unknown; valid: direct, singleBit, range (or leave it out).",
                        "It follows from the mapping arguments: rangeEntries or threshold mean range, colorFalse/colorTrue mean singleBit, none means direct.",
                        null);
            }
        }

        /// <summary>
        /// Hint for a Bool tag on a property that is no color (e.g. Visible): singleBit only maps colors and threshold needs a
        /// numeric tag, so the working mapping is rangeEntries with one band per bit value (reference run).
        /// </summary>
        internal static string BoolRangeEntriesHint(string property)
        {
            return "For a Bool tag on " + property + " use rangeEntries with one band per value, e.g. "
                + "[{\"from\":0,\"to\":0,\"value\":\"false\"},{\"from\":1,\"to\":1,\"value\":\"true\"}].";
        }

        private static TiaMcpException BindingError(string message, string hint, object suggestedCall)
        {
            return new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "TiaHmiUnified(itemBindTag, screen): " + message + " Nothing was changed.",
                hint,
                details: suggestedCall == null ? null : new { suggestedCall });
        }

        /// <summary>The caller's call with binding, propertyName and evaluationType replaced (null leaves a key out).</summary>
        private static Dictionary<string, string> Suggested(HmiTagBindingArgs args, string binding, string propertyName, string evaluationType)
        {
            var call = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["operation"] = "itemBindTag",
                ["objectKind"] = "screen"
            };

            void Add(string key, string value)
            {
                if (Clean(value) != null)
                {
                    call[key] = value.Trim();
                }
            }

            Add("device", args.Device);
            Add("screenName", args.ScreenName);
            Add("name", args.Name);
            Add("tagName", args.TagName);
            Add("tagTable", args.TagTable);
            Add("binding", binding);
            Add("propertyName", propertyName);
            Add("evaluationType", evaluationType);
            Add("colorFalse", args.ColorFalse);
            Add("colorTrue", args.ColorTrue);
            Add("bitPosition", args.BitPosition);
            Add("rangeEntries", args.RangeEntries);
            Add("threshold", args.Threshold);
            Add("valueAbove", args.ValueAbove);
            Add("valueBelow", args.ValueBelow);
            return call;
        }

        // ------------------------------------------------------------------
        // Values: colors and numeric data types
        // ------------------------------------------------------------------

        /// <summary>CSS color names agents write instead of hex (e.g. "red"), as 0xAARRGGBB.</summary>
        private static readonly Dictionary<string, string> ColorNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["red"] = "0xFFFF0000",
            ["darkred"] = "0xFF8B0000",
            ["green"] = "0xFF008000",
            ["lime"] = "0xFF00FF00",
            ["darkgreen"] = "0xFF006400",
            ["blue"] = "0xFF0000FF",
            ["lightblue"] = "0xFFADD8E6",
            ["yellow"] = "0xFFFFFF00",
            ["orange"] = "0xFFFFA500",
            ["white"] = "0xFFFFFFFF",
            ["black"] = "0xFF000000",
            ["gray"] = "0xFF808080",
            ["grey"] = "0xFF808080",
            ["lightgray"] = "0xFFD3D3D3",
            ["lightgrey"] = "0xFFD3D3D3",
            ["darkgray"] = "0xFFA9A9A9",
            ["darkgrey"] = "0xFFA9A9A9",
            ["silver"] = "0xFFC0C0C0",
            ["transparent"] = "0x00FFFFFF"
        };

        /// <summary>
        /// A color as 0xAARRGGBB: accepts 0xAARRGGBB, 0xRRGGBB / #RRGGBB (opaque), #AARRGGBB and CSS names (red, green, gray, ...).
        /// Throws INVALID_ARGUMENT naming <paramref name="argument"/> otherwise.
        /// </summary>
        internal static string NormalizeColorValue(string value, string argument)
        {
            var text = Clean(value);
            if (text == null)
            {
                return null;
            }

            if (ColorNames.TryGetValue(text.Replace(" ", string.Empty), out var named))
            {
                return named;
            }

            var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? text.Substring(2)
                : text.StartsWith("#", StringComparison.Ordinal) ? text.Substring(1) : text;
            if ((hex.Length == 6 || hex.Length == 8) && hex.All(Uri.IsHexDigit))
            {
                return "0x" + (hex.Length == 6 ? "FF" : string.Empty) + hex.ToUpperInvariant();
            }

            throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "TiaHmiUnified(itemBindTag, screen): " + argument + " '" + text + "' is no color. Nothing was changed.",
                "Colors are 0xAARRGGBB (alpha first, e.g. 0xFFFF0000 = red), #RRGGBB, or a name: "
                + string.Join(", ", ColorNames.Keys.Where(k => !k.EndsWith("grey", StringComparison.Ordinal))) + ".");
        }

        /// <summary>Largest whole numbers below ±2^63 that a double holds exactly, the band limits for Real and LReal tags.</summary>
        private const double MappingLimitMax = 9223372036854774784d;
        private const double MappingLimitMin = -9223372036854774784d;

        /// <summary>Value range of an HMI data type (Int, Real, Word, ...); null for non-numeric types such as Bool or WString.</summary>
        internal static HmiNumericRange NumericRangeOf(string dataType)
        {
            var key = Clean(dataType);
            if (key == null)
            {
                return null;
            }

            HmiNumericRange Range(double min, double max, bool integer, int bits)
            {
                return new HmiNumericRange { DataType = key, Min = min, Max = max, IsInteger = integer, BitCount = bits };
            }

            switch (key.ToUpperInvariant())
            {
                case "SINT": return Range(sbyte.MinValue, sbyte.MaxValue, true, 8);
                case "USINT":
                case "BYTE": return Range(0, byte.MaxValue, true, 8);
                case "INT": return Range(short.MinValue, short.MaxValue, true, 16);
                case "UINT":
                case "WORD": return Range(0, ushort.MaxValue, true, 16);
                case "DINT": return Range(int.MinValue, int.MaxValue, true, 32);
                case "UDINT":
                case "DWORD": return Range(0, uint.MaxValue, true, 32);
                case "LINT": return Range(long.MinValue, long.MaxValue, true, 64);
                case "ULINT":
                case "LWORD": return Range(0, ulong.MaxValue, true, 64);
                // Range mapping limits are whole 64-bit numbers in TIA, also for Real tags (live: 90.5 is stored
                // as 90, the Real maximum 3.4e38 cannot be stored), so bands for floating point tags span that range.
                case "REAL": return Range(MappingLimitMin, MappingLimitMax, true, 32);
                case "LREAL": return Range(MappingLimitMin, MappingLimitMax, true, 64);
                default: return null;
            }
        }

        /// <summary>
        /// Two bands for threshold: valueBelow up to and including <paramref name="threshold"/>, valueAbove above it, over the
        /// whole value range of the tag. Without valueBelow only the band above is created.
        /// </summary>
        internal static List<HmiRangeMappingEntry> ThresholdEntries(double threshold, string valueAbove, string valueBelow, HmiNumericRange range)
        {
            var above = range.IsInteger ? Math.Floor(threshold) + 1 : NextUp(threshold);
            if (threshold < range.Min || above > range.Max)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "TiaHmiUnified(itemBindTag, screen): threshold " + Format(threshold) + " is outside the value range of the tag ("
                    + range.DataType + ": " + Format(range.Min) + " .. " + Format(range.Max) + "). Nothing was changed.",
                    "Pick a threshold inside the tag range.");
            }

            var entries = new List<HmiRangeMappingEntry>();
            if (valueBelow != null)
            {
                entries.Add(new HmiRangeMappingEntry { From = range.Min, To = range.IsInteger ? Math.Floor(threshold) : threshold, Value = valueBelow });
            }

            entries.Add(new HmiRangeMappingEntry { From = above, To = range.Max, Value = valueAbove });
            return entries;
        }

        /// <summary>
        /// Checks range bands against the tag data type: a band entirely outside is rejected (it never applies), a band that
        /// reaches beyond is clipped, and uncovered values are named in <paramref name="notices"/> (the property keeps its
        /// static value there).
        /// </summary>
        internal static List<HmiRangeMappingEntry> FitRangeEntriesToType(
            IReadOnlyList<HmiRangeMappingEntry> entries,
            HmiNumericRange range,
            string tagName,
            string propertyName,
            List<string> notices)
        {
            var fitted = new List<HmiRangeMappingEntry>();
            foreach (var entry in entries.OrderBy(e => e.From))
            {
                if (entry.To < range.Min || entry.From > range.Max)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "TiaHmiUnified(itemBindTag, screen): band [" + Format(entry.From) + ", " + Format(entry.To) + "] never applies: tag '"
                        + tagName + "' is " + range.DataType + " (" + Format(range.Min) + " .. " + Format(range.Max) + "). Nothing was changed.",
                        "Use bands inside the tag range, or threshold + valueAbove + valueBelow to cover the whole range.");
                }

                var clipped = new HmiRangeMappingEntry
                {
                    From = Math.Max(entry.From, range.Min),
                    To = Math.Min(entry.To, range.Max),
                    Value = entry.Value,
                    Relevant = entry.Relevant
                };
                if (range.IsInteger && (clipped.From != Math.Truncate(clipped.From) || clipped.To != Math.Truncate(clipped.To)))
                {
                    notices.Add("Band [" + Format(clipped.From) + ", " + Format(clipped.To) + "]: TIA stores band limits as whole numbers and "
                        + "truncates the fraction (90.5 becomes 90).");
                }

                if (clipped.From != entry.From || clipped.To != entry.To)
                {
                    notices.Add("Band [" + Format(entry.From) + ", " + Format(entry.To) + "] was clipped to [" + Format(clipped.From) + ", "
                        + Format(clipped.To) + "], the range of " + range.DataType + ".");
                }

                fitted.Add(clipped);
            }

            var gaps = new List<string>();
            var next = range.Min;
            foreach (var entry in fitted)
            {
                if (entry.From > next)
                {
                    gaps.Add(Format(next) + " .. " + Format(range.IsInteger ? entry.From - 1 : entry.From));
                }

                next = Math.Max(next, range.IsInteger ? entry.To + 1 : entry.To);
            }

            if (next < range.Max)
            {
                gaps.Add(Format(next) + " .. " + Format(range.Max));
            }

            if (gaps.Count > 0)
            {
                notices.Add("No band covers " + string.Join(", ", gaps) + " of tag '" + tagName + "' (" + range.DataType + "); " + propertyName
                    + " keeps its static value there. Add bands for these values if they occur.");
            }

            return fitted;
        }

        private static double NextUp(double value)
        {
            if (double.IsNaN(value) || double.IsPositiveInfinity(value))
            {
                return value;
            }

            if (value == 0)
            {
                return double.Epsilon;
            }

            var bits = BitConverter.DoubleToInt64Bits(value);
            return BitConverter.Int64BitsToDouble(value > 0 ? bits + 1 : bits - 1);
        }

        private static string Format(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The dynamization of one property as {propertyName, dynamizationType, tag, conditionType, entries[] {from, to,
        /// condition, value}, scriptCode}; reads the mapping table entries, which the attribute reader does not list.
        /// </summary>
        private static Dictionary<string, object> DescribeDynamization(object dynamization)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);

            void Put(string key, object raw)
            {
                var value = HmiAttributeReader.ToJsonValue(raw, 0, null);
                if (value != null && !(value is string s && s.Length == 0))
                {
                    result[key] = value;
                }
            }

            Put("propertyName", TryReadPropertyOrAttribute(dynamization, "PropertyName"));
            Put("dynamizationType", TryReadPropertyOrAttribute(dynamization, "DynamizationType"));
            Put("tag", GetRawEngineeringMember(dynamization, "Tag"));
            var converter = GetRawEngineeringMember(dynamization, "ValueConverter");
            var table = converter == null ? null : GetRawEngineeringMember(converter, "MappingTable");
            if (table != null)
            {
                var conditionType = Convert.ToString(TryReadPropertyOrAttribute(table, "ConditionType"), CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(conditionType) && !string.Equals(conditionType, "None", StringComparison.OrdinalIgnoreCase))
                {
                    result["conditionType"] = conditionType;
                    var entries = new List<object>();
                    foreach (var entry in EnumerateComposition(GetRawEngineeringMember(table, "Entries")))
                    {
                        var described = new Dictionary<string, object>(StringComparer.Ordinal);
                        // Relevant: bit mask a bitmask/single-bit entry evaluates (read-only, derived by TIA).
                        foreach (var name in new[] { "From", "To", "Condition", "Relevant", "Value" })
                        {
                            var value = HmiAttributeReader.ToJsonValue(GetRawEngineeringMember(entry, name), 0, null);
                            if (value != null)
                            {
                                described[char.ToLowerInvariant(name[0]) + name.Substring(1)] = value;
                            }
                        }

                        entries.Add(described);
                    }

                    result["entries"] = entries;
                }
            }

            Put("scriptCode", TryReadPropertyOrAttribute(dynamization, "ScriptCode"));
            var trigger = GetRawEngineeringMember(dynamization, "Trigger");
            if (trigger != null)
            {
                // Script dynamization: when the script runs. Tags only for type Tags, the cycle only for CustomCycle;
                // with other types TIA keeps placeholders there ([""]).
                var triggerType = Convert.ToString(TryReadPropertyOrAttribute(trigger, "Type"), CultureInfo.InvariantCulture);
                Put("triggerType", triggerType);
                if (string.Equals(triggerType, "Tags", StringComparison.Ordinal))
                {
                    Put("triggerTags", GetRawEngineeringMember(trigger, "Tags"));
                }
                else if (string.Equals(triggerType, "CustomCycle", StringComparison.Ordinal))
                {
                    Put("customDuration", TryReadPropertyOrAttribute(trigger, "CustomDuration"));
                }
            }

            return result;
        }

        /// <summary>One sentence on what a dynamization does, e.g. "BackColor of 'IO1' follows tag 'T1' (range): 0 .. 100 → 0xFFFFFFFF, ...".</summary>
        internal static string DescribeDynamizationText(string itemName, IDictionary<string, object> dynamization)
        {
            object Get(string key)
            {
                return dynamization.TryGetValue(key, out var v) ? v : null;
            }

            var property = Convert.ToString(Get("propertyName"), CultureInfo.InvariantCulture);
            var type = Convert.ToString(Get("dynamizationType"), CultureInfo.InvariantCulture);
            if (string.Equals(type, "Script", StringComparison.OrdinalIgnoreCase))
            {
                return property + " of '" + itemName + "' is computed by a script.";
            }

            var text = property + " of '" + itemName + "' follows tag '" + Get("tag") + "'";
            var condition = Convert.ToString(Get("conditionType"), CultureInfo.InvariantCulture);
            if (!(Get("entries") is IEnumerable<object> entries) || string.IsNullOrEmpty(condition))
            {
                return text + (string.Equals(property, "ProcessValue", StringComparison.OrdinalIgnoreCase)
                    ? " (the tag value is shown)."
                    : " directly (the tag value is the property value).");
            }

            var bands = entries.OfType<IDictionary<string, object>>().Select(e =>
            {
                var from = e.TryGetValue("from", out var f) ? f : null;
                var to = e.TryGetValue("to", out var t) ? t : null;
                var cond = e.TryGetValue("condition", out var c) ? c : null;
                var relevant = e.TryGetValue("relevant", out var r) ? r : null;
                var value = e.TryGetValue("value", out var v) ? v : null;
                var when = from != null || to != null
                    ? Convert.ToString(from, CultureInfo.InvariantCulture) + " .. " + Convert.ToString(to, CultureInfo.InvariantCulture)
                    : BitConditionText(cond, relevant);
                return when + " -> " + Convert.ToString(value, CultureInfo.InvariantCulture);
            });
            return text + " (" + condition + "): " + string.Join(", ", bands) + ".";
        }

        /// <summary>
        /// Single-bit condition as words: 0 is "bit off" ("bit n off" when the Relevant mask names bit n), 1 shifted by n
        /// is "bit n on" (see <see cref="SingleBitCondition"/>).
        /// </summary>
        private static string BitConditionText(object condition, object relevant = null)
        {
            var bit = SingleBitNumber(condition);
            if (bit == -1)
            {
                var relevantBit = SingleBitNumber(relevant);
                return relevantBit >= 0 ? "bit " + relevantBit + " off" : "bit off";
            }

            return bit >= 0 ? "bit " + bit + " on" : "condition " + Convert.ToString(condition, CultureInfo.InvariantCulture);
        }

        /// <summary>Bit number of a single-bit mask (1 shifted by n); -1 for 0; -2 for anything else (null, several bits, not a number).</summary>
        internal static int SingleBitNumber(object mask)
        {
            if (mask == null)
            {
                return -2;
            }

            var text = Convert.ToString(mask, CultureInfo.InvariantCulture);
            ulong value;
            if (ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unsigned))
            {
                value = unsigned;
            }
            else if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var signed))
            {
                value = unchecked((ulong)signed);
            }
            else
            {
                return -2;
            }

            if (value == 0)
            {
                return -1;
            }

            for (var bit = 0; bit < 64; bit++)
            {
                if (value == 1UL << bit)
                {
                    return bit;
                }
            }

            return -2;
        }

        /// <summary>
        /// Removes the dynamization (tag or script) of <paramref name="propertyName"/> on a screen or screen item, so the
        /// property shows its static value again; reports the removed dynamization.
        /// </summary>
        public static object UnbindScreenItemProperty(object target, string propertyName)
        {
            const string method = "tia.project.hmi_unified.screen.item.unbind";
            RequireName(propertyName, method);
            var bindingTarget = ResolveBindingTarget(target, propertyName.Trim(), "itemUnbind", out var interfaceProperty, out var isInterface);
            if (isInterface)
            {
                // A faceplate interface property is bound by a tag name in Value (tag parameter) or by its own
                // dynamizations; both are removed, as partDelete on Interface/<name> does.
                if (!UnbindInterfaceProperty(bindingTarget, out var previous, out var removedDynamizations))
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "Interface property " + interfaceProperty + " of '" + ObjectName(target) + "' is not bound; nothing was changed.",
                        "Read it with TiaHmiUnified(partGet, screen) and partPath Interface/" + interfaceProperty + ".");
                }

                return new
                {
                    removed = true,
                    summary = "Interface property " + interfaceProperty + " of '" + ObjectName(target) + "' is no longer bound"
                        + (previous is string text && text.Length > 0 ? " to '" + text + "'." : "."),
                    name = ObjectName(target),
                    propertyName = "Interface/" + interfaceProperty,
                    previousValue = HmiAttributeReader.ToJsonValue(previous, 0, null),
                    removedDynamizations = removedDynamizations.Count > 0 ? removedDynamizations : null
                };
            }

            var dynamizations = GetProperty(target, "Dynamizations")
                ?? throw new InvalidOperationException(target.GetType().Name + " has no Dynamizations composition.");
            var property = interfaceProperty;
            var existing = InvokeFind(dynamizations, property);
            if (existing == null)
            {
                var dynamized = EnumerateComposition(dynamizations).Cast<object>()
                    .Select(d => Convert.ToString(TryReadPropertyOrAttribute(d, "PropertyName"), CultureInfo.InvariantCulture))
                    .Where(n => !string.IsNullOrEmpty(n))
                    .ToList();
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    property + " of '" + ObjectName(target) + "' is not dynamized; nothing was changed.",
                    dynamized.Count == 0 ? "The item has no dynamizations." : "Dynamized properties: " + string.Join(", ", dynamized) + ".",
                    details: new { dynamized });
            }

            var removed = DescribeDynamization(existing);
            InvokeDelete(existing, "Dynamization not found.");
            if (InvokeFind(dynamizations, property) != null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "TIA did not remove the dynamization of " + property + " on '" + ObjectName(target) + "'.",
                    "Read the state with TiaHmiUnified(itemGet, screen) before you retry.");
            }

            var staticValue = HmiAttributeReader.ToJsonValue(GetRawEngineeringMember(target, property), 0, null);
            return new
            {
                removed = true,
                verified = true,
                summary = property + " of '" + ObjectName(target) + "' is no longer dynamized and shows its static value"
                    + (staticValue == null ? "." : " " + Convert.ToString(staticValue, CultureInfo.InvariantCulture) + "."),
                name = ObjectName(target),
                propertyName = property,
                removedDynamization = removed
            };
        }

        /// <summary>Property names of a screen item, for "did you mean" when propertyName is unknown.</summary>
        private static void RequireItemProperty(object item, string propertyName, string operation)
        {
            var known = KnownMemberNames(item);
            if (known.Count == 0 || known.Contains(propertyName, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            var similar = SimilarNames(propertyName, known, 5);
            throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "TiaHmiUnified(" + operation + ", screen): " + item.GetType().Name + " '" + ObjectName(item) + "' has no property '"
                + propertyName + "'." + (similar.Count > 0 ? " Did you mean " + string.Join(", ", similar) + "?" : string.Empty)
                + " Nothing was changed.",
                "All property names of the item: TiaHmiUnified(itemGet, screen) with detail full.",
                details: similar.Count > 0 ? new { didYouMean = similar } : null);
        }

        /// <summary>
        /// The object whose Dynamizations take the binding of <paramref name="propertyName"/>: the screen item itself, or an
        /// element of its Interface composition (faceplate containers, custom controls) when the name is an interface
        /// property ("InHouseOrOnSite" or "Interface/InHouseOrOnSite"). An interface element keeps its own Dynamizations,
        /// keyed by its PropertyName. <paramref name="property"/> is the exact name to dynamize.
        /// </summary>
        internal static object ResolveBindingTarget(object item, string propertyName, string operation, out string property, out bool isInterface)
        {
            const string prefix = "Interface/";
            var explicitInterface = propertyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            var name = explicitInterface ? propertyName.Substring(prefix.Length).Trim() : propertyName;
            var interfaces = GetProperty(item, "Interface");
            var interfaceNames = IsPartComposition(interfaces)
                ? EnumerateComposition(interfaces).Cast<object>()
                    .Select(e => TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName"))
                    .Where(n => !string.IsNullOrEmpty(n))
                    .ToList()
                : new List<string>();
            var known = KnownMemberNames(item);
            if (!explicitInterface && (known.Count == 0 || known.Contains(name, StringComparer.OrdinalIgnoreCase) || interfaceNames.Count == 0))
            {
                RequireItemProperty(item, name, operation);
                property = CanonicalPropertyName(item, name);
                isInterface = false;
                return item;
            }

            var element = EnumerateComposition(interfaces).Cast<object>()
                .FirstOrDefault(e => string.Equals(TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName"), name, StringComparison.OrdinalIgnoreCase));
            if (element == null)
            {
                var similar = SimilarNames(name, interfaceNames, 5);
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "TiaHmiUnified(" + operation + ", screen): " + item.GetType().Name + " '" + ObjectName(item) + "' has neither a property nor an "
                    + "interface property '" + name + "'." + (similar.Count > 0 ? " Did you mean " + string.Join(", ", similar) + "?" : string.Empty)
                    + " Nothing was changed.",
                    interfaceNames.Count == 0
                        ? "The item has no Interface; all property names: TiaHmiUnified(itemGet, screen) with detail full."
                        : "Interface properties: " + string.Join(", ", interfaceNames) + ".",
                    details: new { interfaceProperties = interfaceNames, didYouMean = similar.Count > 0 ? similar : null });
            }

            property = TiaOpennessProjectOperations.GetStringProperty(element, "PropertyName");
            isInterface = true;
            return element;
        }

        /// <summary>Exact case of a property name of the item (Dynamizations.Find is case-sensitive).</summary>
        private static string CanonicalPropertyName(object item, string propertyName)
        {
            return KnownMemberNames(item).FirstOrDefault(n => string.Equals(n, propertyName, StringComparison.OrdinalIgnoreCase)) ?? propertyName;
        }

        private static bool IsColorProperty(object item, string propertyName)
        {
            var property = FindPropertyInHierarchy(item.GetType(), propertyName);
            return property != null
                ? string.Equals(property.PropertyType.Name, "Color", StringComparison.Ordinal)
                : propertyName.EndsWith("Color", StringComparison.OrdinalIgnoreCase);
        }
    }
}
