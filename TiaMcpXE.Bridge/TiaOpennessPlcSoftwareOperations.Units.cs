// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Content of software units: PlcUnit and PlcSafetyUnit carry the same BlockGroup, TypeGroup, TagTableGroup and
    /// ExternalSourceGroup as PlcSoftware, so the block, type and tag table operations run on the unit named in the argument
    /// <c>unit</c>. <see cref="EnterUnitScope"/> sets it for one bridge call; <see cref="ResolvePlcSoftware(object, Type, string, string, string, out string, out string)"/>
    /// then returns the unit instead of the PLC software.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private static readonly string[] UnitScopePrefixes =
        {
            "tia.project.plc.block.", "tia.project.plc.type.", "tia.project.plc.tag_table.",
            PlcFeatureMethodPrefix + "supervision.", PlcFeatureMethodPrefix + "snapshot.",
            PlcFeatureMethodPrefix + "start_values.", PlcFeatureMethodPrefix + "live."
        };

        /// <summary>Methods below <see cref="UnitScopePrefixes"/> that work on the whole PLC or on the units themselves.</summary>
        private static readonly string[] UnitScopeExclusions =
        {
            "tia.project.plc.block.unit.", "tia.project.plc.block.compare", "tia.project.plc.block.checksum."
        };

        [ThreadStatic]
        private static UnitScope _unitScope;

        /// <summary>True when the bridge method takes the argument <c>unit</c> through <see cref="EnterUnitScope"/>.</summary>
        internal static bool SupportsUnitScope(string method)
        {
            return method != null
                && UnitScopePrefixes.Any(p => method.StartsWith(p, StringComparison.Ordinal))
                && !UnitScopeExclusions.Any(p => method.StartsWith(p, StringComparison.Ordinal));
        }

        /// <summary>
        /// Selects the software unit for the PLC software operations of this thread until disposed. Always entered, also
        /// without a unit: a read that runs between the items of another call must not inherit the unit of that call.
        /// </summary>
        internal static IDisposable EnterUnitScope(string method, string unitName)
        {
            var name = SupportsUnitScope(method) && !string.IsNullOrWhiteSpace(unitName) ? unitName.Trim() : null;
            return _unitScope = new UnitScope(name, _unitScope);
        }

        private sealed class UnitScope : IDisposable
        {
            private readonly UnitScope _previous;

            public UnitScope(string unitName, UnitScope previous)
            {
                UnitName = unitName;
                _previous = previous;
            }

            public string UnitName { get; }

            /// <summary>The PLC software the resolved unit belongs to.</summary>
            public object PlcSoftware { get; set; }

            public object Unit { get; set; }

            public void Dispose()
            {
                _unitScope = _previous;
            }
        }

        /// <summary>The unit of the current scope in <paramref name="plcSoftware"/>, or the PLC software itself without a scope.</summary>
        private static object ApplyUnitScope(object plcSoftware, string deviceName)
        {
            var scope = _unitScope;
            if (scope?.UnitName == null)
            {
                return plcSoftware;
            }

            scope.Unit = FindUnit(UnitGroupOf(plcSoftware, deviceName), scope.UnitName);
            scope.PlcSoftware = plcSoftware;
            return scope.Unit;
        }

        /// <summary>The PLC software of <paramref name="owner"/>, which is the PLC software or the unit of the current scope.</summary>
        private static object PlcSoftwareOf(object owner)
        {
            return _unitScope?.Unit != null && ReferenceEquals(owner, _unitScope.Unit) ? _unitScope.PlcSoftware : owner;
        }

        /// <summary>Device part of the model cache key: names are unique only within one unit.</summary>
        private static string UnitCacheDevice(string deviceName)
        {
            return _unitScope?.UnitName == null ? deviceName : deviceName + "\u001Funit\u001F" + _unitScope.UnitName;
        }

        private static object UnitGroupOf(object plcSoftware, string deviceName)
        {
            var providerType = plcSoftware.GetType().Assembly.GetType("Siemens.Engineering.SW.Units.PlcUnitProvider", false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcUnitProvider not found.");
            var provider = GetGenericService(plcSoftware, providerType)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "PLC '" + deviceName + "' offers no PlcUnitProvider: this CPU does not support software units.");
            return GetProperty(provider, "UnitGroup") ?? throw new InvalidOperationException("PlcUnitProvider.UnitGroup not found.");
        }

        /// <summary>A software unit or the safety unit by name.</summary>
        private static object FindUnit(object unitGroup, string unitName)
        {
            var names = new List<string>();
            foreach (var composition in new[] { "Units", "SafetyUnits" })
            {
                foreach (var unit in (GetProperty(unitGroup, composition) as IEnumerable ?? new object[0]).Cast<object>())
                {
                    var name = TiaOpennessProjectOperations.GetStringProperty(unit, "Name");
                    if (string.Equals(name, unitName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return unit;
                    }

                    names.Add(name);
                }
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "Software unit not found: " + unitName.Trim() + ". Available: " + (names.Count == 0 ? "none" : string.Join(", ", names)) + ".",
                "TiaPlcSoftware(unitList) lists the units.");
        }

        /// <summary>Changes name, author, comment and namespace preset of a software unit or the safety unit; only given values change.</summary>
        public static object SetPlcUnit(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name,
            string newName, string author, string comment, string culture, string namespacePreset)
        {
            var method = BlockKind.BridgeMethodPrefix + ".unit.set";
            RequireArg(name, "name", method);
            if (newName == null && author == null && comment == null && namespacePreset == null)
            {
                throw new ArgumentException("Pass at least one of newName, author, comment or namespacePreset.");
            }

            var unit = RequirePlcUnit(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, method, out var deviceName);
            var before = DescribeUnit(unit);
            if (author != null)
            {
                SetOpennessValue(unit, "Author", author);
            }

            if (namespacePreset != null)
            {
                SetOpennessValue(unit, "NamespacePreset", namespacePreset);
            }

            if (comment != null)
            {
                SetMemberComment(unit, comment, culture, TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _));
            }

            // Last, so an invalid value above leaves the unit under the name the caller knows.
            if (!string.IsNullOrWhiteSpace(newName))
            {
                SetOpennessValue(unit, "Name", newName.Trim());
            }

            return new { changed = true, device = deviceName, before, after = DescribeUnit(unit) };
        }

        private static object DescribeUnit(object unit)
        {
            var comment = TryGetProperty(unit, "Comment");
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(unit, "Name"),
                author = TryGetProperty(unit, "Author")?.ToString(),
                namespacePreset = TryGetProperty(unit, "NamespacePreset")?.ToString(),
                comment = comment == null ? null : PlcMultilingualText.Read(comment)
            };
        }

        /// <summary>PlcUnitComposition of a PLC, for units created from a master copy.</summary>
        internal static object UnitCompositionOf(object plcSoftware, string deviceName)
        {
            return GetProperty(UnitGroupOf(plcSoftware, deviceName), "Units") ?? throw new InvalidOperationException("Units composition not found.");
        }

        /// <summary>
        /// Documents of the type folders (TypeGroup.Documents, from V20 with a name): named value types, which have no
        /// PlcType. Null when this Openness version has no such composition.
        /// </summary>
        private static object[] CollectTypeDocuments(object startGroup, string startPath, string filter)
        {
            var found = false;
            var documents = new List<object>();
            void Walk(object group, string path)
            {
                if (GetProperty(group, "Documents") is IEnumerable items)
                {
                    found = true;
                    foreach (var document in items)
                    {
                        var name = TiaOpennessProjectOperations.GetStringProperty(document, "Name");
                        if (filter.Length == 0 || (name ?? string.Empty).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            documents.Add(new { name, groupPath = path });
                        }
                    }
                }

                foreach (var sub in (GetProperty(group, "Groups") as IEnumerable ?? new object[0]).Cast<object>())
                {
                    var name = TiaOpennessProjectOperations.GetStringProperty(sub, "Name");
                    Walk(sub, string.IsNullOrEmpty(path) ? name : path + "/" + name);
                }
            }

            Walk(startGroup, startPath);
            return found ? documents.ToArray() : null;
        }
    }
}
