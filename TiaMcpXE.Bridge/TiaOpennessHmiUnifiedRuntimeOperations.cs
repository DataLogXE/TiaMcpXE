// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        // ------------------------------------------------------------------
        // Runtime settings (HmiSoftware.RuntimeSettings)
        // ------------------------------------------------------------------

        public static object ListLanguageAndFonts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var runtimeSettings = ResolveRuntimeSettings(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.language_and_font.list");
            var items = EnumerateLanguageAndFontEntries(runtimeSettings)
                .Select(entry => MapLanguageAndFontEntry(entry.Index, entry.Item))
                .ToList();
            return new { count = items.Count, items };
        }

        public static object GetLanguageAndFont(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string index,
            string language)
        {
            var runtimeSettings = ResolveRuntimeSettings(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.language_and_font.get");
            var entry = ResolveLanguageAndFontEntry(runtimeSettings, index, language, "tia.project.hmi_unified.language_and_font.get");
            return MapLanguageAndFontEntry(entry.Index, entry.Item);
        }

        public static object SetLanguageAndFont(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string index,
            string language,
            string attribute,
            string value)
        {
            if (string.IsNullOrWhiteSpace(attribute))
            {
                throw new ArgumentException("args.attribute is required for tia.project.hmi_unified.language_and_font.set.");
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args.value is required for tia.project.hmi_unified.language_and_font.set.");
            }

            if (!HmiRuntimeSettingScopeCatalog.IsLanguageAndFontWritable(attribute))
            {
                throw new InvalidOperationException(
                    "Attribute '" + attribute.Trim()
                    + "' is not writable on LanguageAndFonts. Allowed: "
                    + string.Join(", ", HmiRuntimeSettingScopeCatalog.LanguageAndFontWriteProperties) + ".");
            }

            var runtimeSettings = ResolveRuntimeSettings(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.language_and_font.set");
            var entry = ResolveLanguageAndFontEntry(runtimeSettings, index, language, "tia.project.hmi_unified.language_and_font.set");
            SetObjectAttributeOrProperty(entry.Item, attribute.Trim(), value);
            return new
            {
                updated = true,
                index = entry.Index,
                language = TiaOpennessProjectOperations.GetStringProperty(entry.Item, "Language"),
                attribute = attribute.Trim(),
                value
            };
        }

        public static object GetRuntimeSetting(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string scope)
        {
            var normalizedScope = NormalizeScope(scope);
            if (!HmiRuntimeSettingScopeCatalog.TryGetScope(normalizedScope, out var definition))
            {
                throw new ArgumentException(
                    "Unknown scope '" + (scope ?? string.Empty)
                    + "'. Valid scopes: " + string.Join(", ", HmiRuntimeSettingScopeCatalog.AllScopes) + ".");
            }

            var runtimeSettings = ResolveRuntimeSettings(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.runtime_setting.get");
            var target = ResolveRuntimeScopeObject(runtimeSettings, definition);
            var properties = ReadRuntimeScopeProperties(target, definition);
            return new { scope = definition.Scope, properties };
        }

        public static object SetRuntimeSetting(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string scope,
            string attribute,
            string value)
        {
            if (string.IsNullOrWhiteSpace(attribute))
            {
                throw new ArgumentException("args.attribute is required for tia.project.hmi_unified.runtime_setting.set.");
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args.value is required for tia.project.hmi_unified.runtime_setting.set.");
            }

            var normalizedScope = NormalizeScope(scope);
            if (!HmiRuntimeSettingScopeCatalog.TryGetScope(normalizedScope, out var definition))
            {
                throw new ArgumentException(
                    "Unknown scope '" + (scope ?? string.Empty)
                    + "'. Valid scopes: " + string.Join(", ", HmiRuntimeSettingScopeCatalog.AllScopes) + ".");
            }

            var attr = attribute.Trim();
            if (definition.IsRoot && HmiRuntimeSettingScopeCatalog.IsDeprecatedRootWriteProperty(attr))
            {
                throw new InvalidOperationException(
                    "OperateAsOpcServer on root is deprecated in Openness v21. "
                    + "Use scope opcUa and attribute ActAsOPCServer instead.");
            }

            var runtimeSettings = ResolveRuntimeSettings(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.runtime_setting.set");
            var target = ResolveRuntimeScopeObject(runtimeSettings, definition);
            ValidateWritableRuntimeAttribute(target, definition, attr);
            SetObjectAttributeOrProperty(target, attr, value);
            return new { updated = true, scope = definition.Scope, attribute = attr, value };
        }

        private static string NormalizeScope(string scope)
        {
            return string.IsNullOrWhiteSpace(scope)
                ? HmiRuntimeSettingScopeCatalog.DefaultScope
                : scope.Trim();
        }

        private static object ResolveRuntimeSettings(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod);
            var runtimeSettings = GetProperty(hmi, "RuntimeSettings");
            if (runtimeSettings == null)
            {
                throw new InvalidOperationException(
                    "RuntimeSettings not found on HmiSoftware for device. The station must expose WinCC Unified HmiSoftware.");
            }

            return runtimeSettings;
        }

        private static object ResolveRuntimeScopeObject(object runtimeSettings, HmiRuntimeSettingScopeCatalog.ScopeDefinition definition)
        {
            if (definition.IsRoot)
            {
                return runtimeSettings;
            }

            object nested = null;
            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(definition.NestedPropertyName))
            {
                candidates.Add(definition.NestedPropertyName);
            }

            candidates.AddRange(definition.NestedPropertyFallbacks);

            foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                nested = TryGetNestedRuntimeProperty(runtimeSettings, candidate);
                if (nested != null)
                {
                    break;
                }
            }

            if (nested == null)
            {
                var hint = string.IsNullOrWhiteSpace(definition.DeviceConstraint)
                    ? string.Empty
                    : " " + definition.DeviceConstraint;
                throw new InvalidOperationException(
                    "Runtime settings scope '" + definition.Scope
                    + "' is not available on this device (" + definition.OpennessTypeHint + ")." + hint);
            }

            return nested;
        }

        private static object TryGetNestedRuntimeProperty(object runtimeSettings, string propertyName)
        {
            try
            {
                var value = GetProperty(runtimeSettings, propertyName);
                return IsMissingEngineeringMember(value) ? null : value;
            }
            catch
            {
                return null;
            }
        }

        private static Dictionary<string, object> ReadRuntimeScopeProperties(
            object target,
            HmiRuntimeSettingScopeCatalog.ScopeDefinition definition)
        {
            if (definition.DynamicAttributes)
            {
                return ReadDynamicRuntimeAttributes(target);
            }

            // Typed properties first; device-specific settings that Openness exposes only as dynamic attributes follow.
            var properties = ReadObjectProperties(target, definition.ReadProperties);
            foreach (var pair in ReadDynamicRuntimeAttributes(target))
            {
                if (!properties.ContainsKey(pair.Key))
                {
                    properties[pair.Key] = pair.Value;
                }
            }

            return properties;
        }

        private static Dictionary<string, object> ReadDynamicRuntimeAttributes(object target)
        {
            var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in EnumerateAttributeInfos(target))
            {
                var name = info.Name;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                dict[name] = TryReadPropertyOrAttribute(target, name);
            }

            return dict;
        }

        private static void ValidateWritableRuntimeAttribute(
            object target,
            HmiRuntimeSettingScopeCatalog.ScopeDefinition definition,
            string attribute)
        {
            if (definition.DynamicAttributes)
            {
                var infos = EnumerateAttributeInfos(target).ToList();
                if (infos.Count > 0)
                {
                    var match = infos.FirstOrDefault(info =>
                        string.Equals(info.Name, attribute, StringComparison.OrdinalIgnoreCase));
                    if (match == null || !match.Writable)
                    {
                        throw new InvalidOperationException(
                            "Attribute '" + attribute + "' is not writable or not found on scope '"
                            + definition.Scope + "'. Use TiaHmiUnified(get, runtimeSetting) with scope "
                            + definition.Scope + " to inspect available attributes.");
                    }

                    return;
                }
            }

            if (!definition.WriteProperties.Any(name =>
                    string.Equals(name, attribute, StringComparison.OrdinalIgnoreCase))
                && !EnumerateAttributeInfos(target).Any(info =>
                    info.Writable && string.Equals(info.Name, attribute, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    "Attribute '" + attribute + "' is not writable on scope '" + definition.Scope
                    + "'. Allowed: " + string.Join(", ", definition.WriteProperties) + ".");
            }
        }

        private static IEnumerable<RuntimeAttributeInfo> EnumerateAttributeInfos(object target)
        {
            if (target == null)
            {
                yield break;
            }

            var method = target.GetType().GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (method == null)
            {
                yield break;
            }

            object infos;
            try
            {
                infos = method.Invoke(target, null);
            }
            catch
            {
                yield break;
            }

            if (infos is IEnumerable sequence)
            {
                foreach (var info in sequence)
                {
                    if (info == null)
                    {
                        continue;
                    }

                    var name = TiaOpennessProjectOperations.GetStringProperty(info, "Name")
                        ?? TiaOpennessProjectOperations.GetStringProperty(info, "AttributeName");
                    var writable = IsAttributeInfoWritable(info) ?? ReadBoolProperty(info, "IsWritable");
                    yield return new RuntimeAttributeInfo(name, writable ?? false);
                }
            }
        }

        private static bool? ReadBoolProperty(object o, string name)
        {
            try
            {
                var prop = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                if (prop != null && prop.PropertyType == typeof(bool) && prop.CanRead)
                {
                    return (bool)prop.GetValue(o, null);
                }
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is AmbiguousMatchException)
            {
                // The flag cannot be read on this object; the caller uses the default.
            }

            return null;
        }

        private sealed class RuntimeAttributeInfo
        {
            public RuntimeAttributeInfo(string name, bool writable)
            {
                Name = name;
                Writable = writable;
            }

            public string Name { get; }

            public bool Writable { get; }
        }

        private static List<LanguageAndFontEntry> EnumerateLanguageAndFontEntries(object runtimeSettings)
        {
            var association = GetProperty(runtimeSettings, "LanguageAndFonts");
            var entries = new List<LanguageAndFontEntry>();
            if (association == null)
            {
                return entries;
            }

            var index = 0;
            if (association is IEnumerable sequence)
            {
                foreach (var item in sequence)
                {
                    if (item != null)
                    {
                        entries.Add(new LanguageAndFontEntry(index, item));
                        index++;
                    }
                }
            }

            return entries;
        }

        private static LanguageAndFontEntry ResolveLanguageAndFontEntry(
            object runtimeSettings,
            string index,
            string language,
            string forMethod)
        {
            var hasIndex = !string.IsNullOrWhiteSpace(index);
            var hasLanguage = !string.IsNullOrWhiteSpace(language);
            if (hasIndex == hasLanguage)
            {
                throw new ArgumentException(
                    "Provide exactly one of args.index or args.language for " + forMethod + ".");
            }

            var entries = EnumerateLanguageAndFontEntries(runtimeSettings);
            if (entries.Count == 0)
            {
                throw new InvalidOperationException("LanguageAndFonts association is empty on this device.");
            }

            if (hasIndex)
            {
                if (!int.TryParse(index.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)
                    || idx < 0)
                {
                    throw new ArgumentException("args.index must be a non-negative integer for " + forMethod + ".");
                }

                var match = entries.FirstOrDefault(e => e.Index == idx);
                if (match == null)
                {
                    throw new InvalidOperationException(
                        "LanguageAndFonts index " + idx + " not found (count=" + entries.Count + ").");
                }

                return match;
            }

            var languageQuery = language.Trim();
            var matches = entries
                .Where(e => LanguageAndFontMatches(
                    TiaOpennessProjectOperations.GetStringProperty(e.Item, "Language"),
                    ResolveLanguageAndFontCulture(e.Item),
                    languageQuery))
                .ToList();

            if (matches.Count == 0)
            {
                throw new InvalidOperationException("LanguageAndFonts entry not found for language: " + languageQuery + ".");
            }

            if (matches.Count > 1)
            {
                throw new InvalidOperationException(
                    "Language '" + languageQuery + "' matches multiple LanguageAndFonts entries; use args.index instead.");
            }

            return matches[0];
        }

        private static Dictionary<string, object> MapLanguageAndFontEntry(int index, object item)
        {
            var props = ReadObjectProperties(item, HmiRuntimeSettingScopeCatalog.LanguageAndFontReadProperties);
            var mapped = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["index"] = index
            };

            foreach (var pair in props)
            {
                mapped[ToCamelCase(pair.Key)] = pair.Value;
            }

            var culture = ResolveLanguageAndFontCulture(item);
            if (culture != null)
            {
                mapped["culture"] = culture;
            }

            return mapped;
        }

        /// <summary>
        /// True when <paramref name="query"/> names the entry: the culture (e.g. de-DE) exactly, or a part of the display
        /// name (e.g. German (Germany)). An entry of an inactive project language exposes only the display name, so the
        /// culture is also derived from it.
        /// </summary>
        internal static bool LanguageAndFontMatches(string displayName, string culture, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return false;
            }

            var q = query.Trim();
            var name = displayName ?? string.Empty;
            if (name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            var entryCulture = culture ?? CultureNameFromDisplayName(name);
            return entryCulture != null && string.Equals(entryCulture, q, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Culture name (e.g. de-DE) of a LanguageAndFont entry, from Language.Culture or its display name.</summary>
        private static string ResolveLanguageAndFontCulture(object item)
        {
            var languageObject = GetProperty(item, "Language");
            if (languageObject != null && !(languageObject is string))
            {
                if (GetProperty(languageObject, "Culture") is CultureInfo ci && !string.IsNullOrEmpty(ci.Name))
                {
                    return ci.Name;
                }
            }

            return CultureNameFromDisplayName(TiaOpennessProjectOperations.GetStringProperty(item, "Language"));
        }

        /// <summary>Maps a TIA language display name such as "German (Germany)" to its culture name, or null.</summary>
        internal static string CultureNameFromDisplayName(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return null;
            }

            var name = displayName.Trim();
            foreach (var ci in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
            {
                if (string.Equals(ci.EnglishName, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ci.DisplayName, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ci.NativeName, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ci.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return ci.Name;
                }
            }

            return null;
        }

        private static string ToCamelCase(string name)
        {
            if (string.IsNullOrEmpty(name) || char.IsLower(name[0]))
            {
                return name;
            }

            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        private sealed class LanguageAndFontEntry
        {
            public LanguageAndFontEntry(int index, object item)
            {
                Index = index;
                Item = item;
            }

            public int Index { get; }

            public object Item { get; }
        }
    }
}
