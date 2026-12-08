// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Single source of truth for WinCC Unified <see cref="HmiRuntimeSetting"/> MCP scopes,
    /// Openness nested property paths, and read/write whitelists (TIA Portal Openness v21).
    /// </summary>
    public static class HmiRuntimeSettingScopeCatalog
    {
        public const string DefaultScope = "root";

        public static readonly string[] AllScopes =
        {
            "root",
            "opcUa",
            "maxLogin",
            "processDiagnostics",
            "reporting",
            "upss",
            "unifiedTag",
            "telemetry"
        };

        public static readonly string[] LanguageAndFontReadProperties =
        {
            "Order",
            "Language",
            "Enable",
            "EnableForLogging",
            "DefaultFont",
            "FixedFont1",
            "FixedFont2",
            "FixedFont3",
            "FixedFont4"
        };

        public static readonly string[] LanguageAndFontWriteProperties =
        {
            "Enable",
            "EnableForLogging"
        };

        private static readonly string[] RootDeprecatedWriteProperties =
        {
            "OperateAsOpcServer"
        };

        private static readonly ScopeDefinition[] Definitions =
        {
            new ScopeDefinition(
                "root",
                null,
                "HmiRuntimeSetting",
                null,
                new[]
                {
                    "StartScreen",
                    "GMPEnabled",
                    "BitSelectionStrategyForResourceLists",
                    "AutoLogOffURL",
                    "CentralPanning",
                    "CentralZooming",
                    "EnableLanguageCompatibleFontFamilies",
                    "OperateAsOpcServer"
                },
                new[]
                {
                    "StartScreen",
                    "GMPEnabled",
                    "BitSelectionStrategyForResourceLists",
                    "AutoLogOffURL",
                    "CentralPanning",
                    "CentralZooming",
                    "EnableLanguageCompatibleFontFamilies"
                }),
            new ScopeDefinition(
                "opcUa",
                "OpcUaServerRuntimeSettings",
                "HmiOpcUaServerRuntimeSettings",
                null,
                new[] { "ActAsOPCServer" },
                new[] { "ActAsOPCServer" }),
            new ScopeDefinition(
                "maxLogin",
                "MaxLoginRuntimeSettings",
                "HmiMaxLoginRuntimeSettings",
                null,
                new[] { "EnableLockAfterNumberOfAttempts", "MaxLoginErrors" },
                new[] { "EnableLockAfterNumberOfAttempts", "MaxLoginErrors" }),
            new ScopeDefinition(
                "processDiagnostics",
                "ProcessDiagnosticsRuntimeSettings",
                "HmiProcessDiagnosticsRuntimeSettings",
                null,
                new[] { "EnableProcessDiagnostics" },
                new[] { "EnableProcessDiagnostics" }),
            new ScopeDefinition(
                "reporting",
                "HmiReportingSettings",
                "HmiReportingSettings",
                null,
                Array.Empty<string>(),
                Array.Empty<string>(),
                dynamicAttributes: true),
            new ScopeDefinition(
                "upss",
                "HmiUpssRuntimeSettings",
                "HmiUpssRuntimeSettings",
                "Unified PC V20 and newer only; not supported on Unified Comfort/Basic panels.",
                new[] { "PersistencyStrategy", "GlobalScopePersistencyAuthorization" },
                new[] { "PersistencyStrategy", "GlobalScopePersistencyAuthorization" }),
            new ScopeDefinition(
                "unifiedTag",
                "HmiUnifiedTagSettings",
                "HmiUnifiedTagSettings",
                "Unified PC V20 and newer only; not supported on Unified Comfort/Basic panels.",
                new[]
                {
                    "IgnoreInitialQCNotifications",
                    "IgnoreTimestampNotifications",
                    "TagOptimizationActive"
                },
                new[]
                {
                    "IgnoreInitialQCNotifications",
                    "IgnoreTimestampNotifications",
                    "TagOptimizationActive"
                }),
            new ScopeDefinition(
                "telemetry",
                "TelemetryRuntimeSettings",
                "HmiTelemetryRuntimeSettings",
                "Available when the device exposes TelemetryRuntimeSettings on RuntimeSettings.",
                Array.Empty<string>(),
                Array.Empty<string>(),
                dynamicAttributes: true,
                nestedPropertyFallbacks: new[] { "HmiTelemetryRuntimeSettings", "TelemetrySettings" })
        };

        public static bool TryGetScope(string scope, out ScopeDefinition definition)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(scope))
            {
                scope = DefaultScope;
            }

            var normalized = scope.Trim();
            definition = Definitions.FirstOrDefault(d =>
                string.Equals(d.Scope, normalized, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public static bool IsDeprecatedRootWriteProperty(string attribute)
        {
            return RootDeprecatedWriteProperties.Any(name =>
                string.Equals(name, attribute, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsLanguageAndFontWritable(string attribute)
        {
            return LanguageAndFontWriteProperties.Any(name =>
                string.Equals(name, attribute, StringComparison.OrdinalIgnoreCase));
        }

        public sealed class ScopeDefinition
        {
            public ScopeDefinition(
                string scope,
                string nestedPropertyName,
                string opennessTypeHint,
                string deviceConstraint,
                string[] readProperties,
                string[] writeProperties,
                bool dynamicAttributes = false,
                string[] nestedPropertyFallbacks = null)
            {
                Scope = scope;
                NestedPropertyName = nestedPropertyName;
                OpennessTypeHint = opennessTypeHint;
                DeviceConstraint = deviceConstraint;
                ReadProperties = readProperties ?? Array.Empty<string>();
                WriteProperties = writeProperties ?? Array.Empty<string>();
                DynamicAttributes = dynamicAttributes;
                NestedPropertyFallbacks = nestedPropertyFallbacks ?? Array.Empty<string>();
            }

            public string Scope { get; }

            public string NestedPropertyName { get; }

            public string OpennessTypeHint { get; }

            public string DeviceConstraint { get; }

            public string[] ReadProperties { get; }

            public string[] WriteProperties { get; }

            public bool DynamicAttributes { get; }

            public string[] NestedPropertyFallbacks { get; }

            public bool IsRoot => string.IsNullOrEmpty(NestedPropertyName);
        }
    }
}
