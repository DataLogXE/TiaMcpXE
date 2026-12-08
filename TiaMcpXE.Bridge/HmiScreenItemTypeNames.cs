// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Short names of the WinCC Unified screen item types (subclasses of HmiScreenItemBase in
    /// Siemens.Engineering.WinCCUnified.dll) and the closest name for an unknown itemType, so itemCreate answers
    /// TextField with HmiTextBox instead of an internal error.
    /// </summary>
    public static class HmiScreenItemTypeNames
    {
        private const string ScreenItemBaseTypeName = "Siemens.Engineering.HmiUnified.UI.Base.HmiScreenItemBase";

        /// <summary>Common types for the itemCreate documentation (checked against the V21 assembly).</summary>
        public const string CommonTypesDescription =
            "HmiButton, HmiIOField, HmiTextBox, HmiText, HmiRectangle, HmiCircle, HmiLine, HmiBar, HmiGauge, "
            + "HmiSlider, HmiToggleSwitch, HmiSymbolicIOField, HmiCheckBoxGroup, HmiGraphicView, HmiScreenWindow, "
            + "HmiAlarmControl, HmiTrendControl, HmiFaceplateContainer";

        /// <summary>Words agents use for a screen item, mapped to the Openness type.</summary>
        private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TextField"] = "HmiTextBox",
            ["TextInput"] = "HmiTextBox",
            ["InputField"] = "HmiIOField",
            ["IOField"] = "HmiIOField",
            ["OutputField"] = "HmiIOField",
            ["NumericField"] = "HmiIOField",
            ["StaticText"] = "HmiText",
            ["TextLabel"] = "HmiText",
            ["Label"] = "HmiText",
            ["Lamp"] = "HmiCircle",
            ["Indicator"] = "HmiCircle",
            ["Switch"] = "HmiToggleSwitch",
            ["Toggle"] = "HmiToggleSwitch",
            ["Picture"] = "HmiGraphicView",
            ["Image"] = "HmiGraphicView",
            ["GraphicIOField"] = "HmiGraphicView",
            ["ComboBox"] = "HmiSymbolicIOField",
            ["DropDown"] = "HmiSymbolicIOField",
            ["CheckBox"] = "HmiCheckBoxGroup",
            ["RadioButton"] = "HmiRadioButtonGroup",
            ["Trend"] = "HmiTrendControl",
            ["TrendView"] = "HmiTrendControl",
            ["AlarmView"] = "HmiAlarmControl",
            ["Faceplate"] = "HmiFaceplateContainer",
            ["ScreenWindow"] = "HmiScreenWindow",
            ["Rect"] = "HmiRectangle"
        };

        /// <summary>
        /// Types the assembly declares but whose Create answers "Not supported" in Openness V21, with the type that is
        /// created instead (live test: four failed attempts with HmiLabel).
        /// </summary>
        private static readonly Dictionary<string, string> NotCreatable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["HmiLabel"] = "HmiText"
        };

        /// <summary>
        /// The creatable type for <paramref name="itemType"/>: HmiLabel (also with namespace or without the Hmi prefix)
        /// becomes HmiText and <paramref name="notice"/> says so; any other name is returned unchanged.
        /// </summary>
        public static string ReplaceNotCreatable(string itemType, out string notice)
        {
            notice = null;
            var name = (itemType ?? string.Empty).Trim();
            var shortName = name.Substring(name.LastIndexOf('.') + 1);
            var withPrefix = shortName.StartsWith("Hmi", StringComparison.OrdinalIgnoreCase) ? shortName : "Hmi" + shortName;
            if (!NotCreatable.TryGetValue(withPrefix, out var replacement))
            {
                return itemType;
            }

            notice = "itemType '" + name + "' cannot be created through Openness (Create answers \"Not supported\"); created "
                + replacement + " instead, which shows a static text (attribute Text).";
            return replacement;
        }

        /// <summary>
        /// Public screen item types of the Unified assembly that can be created (base classes ending in Base are left
        /// out), sorted by name.
        /// </summary>
        public static List<string> FromAssembly(Assembly unifiedAssembly)
        {
            var baseType = unifiedAssembly?.GetType(ScreenItemBaseTypeName, false, false);
            if (baseType == null)
            {
                return new List<string>();
            }

            Type[] types;
            try
            {
                types = unifiedAssembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).ToArray();
            }

            return types
                .Where(t => t.IsPublic && t.IsClass && !t.IsAbstract && baseType.IsAssignableFrom(t))
                .Where(t => !t.Name.EndsWith("Base", StringComparison.Ordinal))
                .Where(t => !NotCreatable.ContainsKey(t.Name))
                .Select(t => t.Name)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>The valid name meant by <paramref name="itemType"/>: an alias, the name with Hmi prefix, or a close spelling.</summary>
        public static string Suggest(string itemType, IReadOnlyCollection<string> valid)
        {
            var name = (itemType ?? string.Empty).Trim();
            if (name.Length == 0 || valid == null || valid.Count == 0)
            {
                return null;
            }

            var shortName = name.Substring(name.LastIndexOf('.') + 1);
            var bare = shortName.StartsWith("Hmi", StringComparison.OrdinalIgnoreCase) ? shortName.Substring(3) : shortName;
            if ((Aliases.TryGetValue(shortName, out var alias) || Aliases.TryGetValue(bare, out alias))
                && valid.Contains(alias, StringComparer.Ordinal))
            {
                return alias;
            }

            var withPrefix = shortName.StartsWith("Hmi", StringComparison.OrdinalIgnoreCase) ? shortName : "Hmi" + shortName;
            var exact = valid.FirstOrDefault(v => string.Equals(v, withPrefix, StringComparison.OrdinalIgnoreCase));
            return exact ?? McpArgumentValidator.Suggest(withPrefix, valid);
        }

        /// <summary>INVALID_ARGUMENT for an unknown itemType, with didYouMean and the valid names.</summary>
        public static TiaMcpException UnknownType(string itemType, IReadOnlyCollection<string> valid)
        {
            var didYouMean = Suggest(itemType, valid);
            return new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "Unknown screen item type '" + (itemType ?? string.Empty).Trim() + "'."
                + (didYouMean == null ? string.Empty : " Did you mean '" + didYouMean + "'?"),
                "Use a short name of the WinCC Unified assembly (or the full type name). Valid: "
                + (valid.Count == 0 ? CommonTypesDescription : string.Join(", ", valid)) + ".",
                details: new { itemType, didYouMean, validTypes = valid });
        }
    }
}
