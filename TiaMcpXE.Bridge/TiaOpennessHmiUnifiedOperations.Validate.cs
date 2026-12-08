// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Checks without compiling and cross references for WinCC Unified objects: <c>Validate</c> (HmiBase, UIBase,
    /// HmiConnection, HmiRuntimeSetting) and <c>GetService&lt;CrossReferenceService&gt;</c> on screens, screen items,
    /// tags, alarms, alarm classes and connections. Bridge methods: <c>tia.project.hmi_unified.&lt;kind&gt;.validate</c>
    /// and <c>.cross_reference_list</c>.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        /// <summary>objectKind → HmiSoftware composition for the alarm kinds resolved by name.</summary>
        private static readonly IReadOnlyDictionary<string, string> AlarmCompositions =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["alarm_class"] = "AlarmClasses",
                ["discrete_alarm"] = "DiscreteAlarms",
                ["analog_alarm"] = "AnalogAlarms"
            };

        /// <summary>Bridge segments whose objects offer Validate in Openness V21.</summary>
        internal static readonly string[] ValidatableSegments =
        {
            "screen", "tag", "connection", "alarm_class", "discrete_alarm", "analog_alarm", "data_log", "alarm_log",
            "audit_trail", "logging_tag", "opc_ua_alarm_type", "runtime_setting"
        };

        /// <summary>Bridge segments documented with a CrossReferenceService in Openness V21.</summary>
        internal static readonly string[] CrossReferenceSegments =
        {
            "screen", "tag", "connection", "alarm_class", "discrete_alarm", "analog_alarm"
        };

        /// <summary>
        /// Runs <c>Validate</c> on one Unified object and flattens the results into
        /// <c>{ name, valid, count, errorCount, warningCount, items[{ propertyName, errors[], warnings[] }] }</c>.
        /// </summary>
        public static object ValidateObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string segment,
            HmiObjectSelector selector)
        {
            var method = "tia.project.hmi_unified." + segment + ".validate";
            var target = ResolveSelectedObject(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, segment, selector, method, out var name);
            var validate = target.GetType().GetMethod("Validate", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (validate == null)
            {
                return new
                {
                    name,
                    validated = false,
                    notSupportedByOpenness = true,
                    hint = target.GetType().Name + " has no Validate() in this Openness version; compile the HMI software "
                        + "(TiaHmiUnified(compile, software)) to check it."
                };
            }

            // HmiValidationResult carries Errors and Warnings per property; only errors make the object invalid.
            var results = InvokeAndUnwrap(validate, target, null);
            var errorCount = 0;
            var warningCount = 0;
            var items = new List<object>();
            foreach (var r in EnumerateComposition(results).Cast<object>())
            {
                var (errors, warnings) = ReadValidationLists(r);
                errorCount += errors.Count;
                warningCount += warnings.Count;
                items.Add(new
                {
                    propertyName = TiaOpennessProjectOperations.GetStringProperty(r, "PropertyName"),
                    errors,
                    warnings
                });
            }

            return new { name, validated = true, valid = errorCount == 0, count = items.Count, errorCount, warningCount, items };
        }

        /// <summary>Lists the cross references of one Unified object (see <see cref="TiaOpennessCrossReferences"/>).</summary>
        public static object CrossReferenceListObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string segment,
            HmiObjectSelector selector,
            string filter)
        {
            var method = "tia.project.hmi_unified." + segment + ".cross_reference_list";
            var target = ResolveSelectedObject(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, segment, selector, method, out var name);
            return TiaOpennessCrossReferences.List(target, name, filter);
        }

        /// <summary>Arguments that select one Unified object for validate and crossReferenceList.</summary>
        public sealed class HmiObjectSelector
        {
            public string Name;
            public string ScreenName;
            public string TagTable;
            public string TagName;
            public string Scope;
        }

        private static object ResolveSelectedObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string segment,
            HmiObjectSelector selector,
            string method,
            out string displayName)
        {
            selector = selector ?? new HmiObjectSelector();
            switch (segment)
            {
                case "screen":
                {
                    RequireName(selector.ScreenName, method);
                    if (string.IsNullOrWhiteSpace(selector.Name))
                    {
                        displayName = selector.ScreenName.Trim();
                        return ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, selector.ScreenName, method);
                    }

                    displayName = selector.ScreenName.Trim() + "/" + selector.Name.Trim();
                    return ResolveScreenItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, selector.ScreenName, selector.Name, method);
                }

                case "tag":
                    RequireName(selector.Name, method);
                    displayName = selector.Name.Trim();
                    return ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, selector.Name, selector.TagTable, method);

                case "connection":
                    displayName = (selector.Name ?? string.Empty).Trim();
                    return ResolveConnection(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, selector.Name, method);

                case "logging_tag":
                {
                    RequireName(selector.Name, method);
                    var loggingTag = ResolveLoggingTag(
                        tiaPortalInstance, tiaPortalType, projectKey, deviceKey, selector.TagName, selector.TagTable, selector.Name, method);
                    displayName = loggingTag.TagName + "/" + loggingTag.Name;
                    return loggingTag.LoggingTag;
                }

                case "runtime_setting":
                {
                    var scope = NormalizeScope(selector.Scope);
                    if (!HmiRuntimeSettingScopeCatalog.TryGetScope(scope, out var definition))
                    {
                        throw new ArgumentException(
                            "Unknown scope '" + scope + "'. Valid scopes: " + string.Join(", ", HmiRuntimeSettingScopeCatalog.AllScopes) + ".");
                    }

                    displayName = definition.Scope;
                    var runtimeSettings = ResolveRuntimeSettings(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
                    return ResolveRuntimeScopeObject(runtimeSettings, definition);
                }
            }

            RequireName(selector.Name, method);
            displayName = selector.Name.Trim();
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            if (AlarmCompositions.TryGetValue(segment, out var compositionName))
            {
                var composition = GetProperty(hmi, compositionName)
                    ?? throw new InvalidOperationException("HmiSoftware." + compositionName + " is not available in this Openness version.");
                return InvokeFind(composition, displayName)
                    ?? throw new InvalidOperationException(
                        "Not found in HmiSoftware." + compositionName + ": " + displayName + ". Use TiaHmiUnified(list) with the same objectKind.");
            }

            if (HmiObjectFamilies.TryGetValue(segment, out var family))
            {
                return FindInFamily(FamilyComposition(hmi, family), family, displayName);
            }

            throw new ArgumentException("validate and crossReferenceList do not support HMI object segment '" + segment + "'.");
        }
    }
}
