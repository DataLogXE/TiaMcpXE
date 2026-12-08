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
    /// <summary>
    /// Cross references of one Openness object via <c>GetService&lt;CrossReferenceService&gt;.GetCrossReferences(CrossReferenceFilter)</c>
    /// (Siemens.Engineering.CrossReference, Siemens.Engineering.Base.dll). Shared by STEP 7 objects (blocks, tags, tag
    /// tables, types) and WinCC Unified objects (screens, screen items, tags, alarms, alarm classes, connections).
    /// Result shape (v21): CrossReferenceResult.Sources[] → SourceObject (Name, TypeName, Address, Device, Path,
    /// References[], Children[]) → ReferenceObject (… Locations[]) → Location (Name, Access, Address, ReferenceLocation,
    /// ReferenceType, ReferencedAs, ReferencedAsName, TypeName).
    /// </summary>
    internal static class TiaOpennessCrossReferences
    {
        internal const string ServiceTypeFullName = "Siemens.Engineering.CrossReference.CrossReferenceService";

        /// <summary>Cap per collection so a heavily used object cannot blow up the MCP payload.</summary>
        internal const int MaxItems = 200;

        /// <summary>Nesting cap for SourceObject.Children (struct members of members of …).</summary>
        private const int MaxChildDepth = 4;

        private static readonly string[] ObjectFields = { "Name", "TypeName", "Address", "Device", "Path" };

        private static readonly string[] LocationFields =
        {
            "Name", "Access", "Address", "ReferenceLocation", "ReferenceType", "ReferencedAs", "ReferencedAsName", "TypeName"
        };

        /// <summary>User filter → CrossReferenceFilter value name.</summary>
        internal static string NormalizeFilter(string filter)
        {
            var f = (filter ?? string.Empty).Trim();
            if (f.Length == 0)
            {
                return "AllObjects";
            }

            switch (f.ToLowerInvariant())
            {
                case "all":
                case "allobjects":
                    return "AllObjects";
                case "withreferences":
                case "used":
                case "objectswithreferences":
                    return "ObjectsWithReferences";
                case "withoutreferences":
                case "objectswithoutreferences":
                    return "ObjectsWithoutReferences";
                case "unused":
                case "unusedobjects":
                    return "UnusedObjects";
                default:
                    throw new ArgumentException(
                        "Unknown cross-reference filter '" + f + "'. Allowed: all, withReferences, withoutReferences, unused.");
            }
        }

        /// <summary>
        /// Returns the CrossReferenceService of <paramref name="target"/>, or null when the object registers none.
        /// </summary>
        internal static object TryGetService(object target)
        {
            var service = TiaOpennessEngineeringServiceInfos.TryGetServiceByRegisteredType(target, IsServiceType);
            if (service != null)
            {
                return service;
            }

            var serviceType = FindServiceType(target);
            return serviceType == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(target, serviceType);
        }

        /// <summary>
        /// Runs GetCrossReferences(filter) on <paramref name="target"/> and returns
        /// <c>{ name, serviceAvailable, filter, count, truncated, items[] }</c>; items are the source objects.
        /// </summary>
        internal static Dictionary<string, object> List(object target, string targetName, string filter)
        {
            var filterName = NormalizeFilter(filter);
            var result = new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = targetName };
            var service = TryGetService(target);
            if (service == null)
            {
                result["serviceAvailable"] = false;
                result["notSupportedByOpenness"] = true;
                result["count"] = 0;
                result["items"] = Array.Empty<object>();
                result["hint"] = "CrossReferenceService is not registered on " + target.GetType().Name
                    + " in this Openness version. Registered services: "
                    + TiaOpennessEngineeringServiceInfos.FormatRegisteredServiceTypes(target, 12);
                return result;
            }

            var method = service.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "GetCrossReferences"
                    && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType.IsEnum)
                ?? throw new InvalidOperationException(
                    "GetCrossReferences(CrossReferenceFilter) not found on " + service.GetType().FullName + ".");
            var filterType = method.GetParameters()[0].ParameterType;
            if (!Enum.GetNames(filterType).Contains(filterName, StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    filterType.Name + "." + filterName + " does not exist in this Openness version. Available: "
                    + string.Join(", ", Enum.GetNames(filterType)) + ".");
            }

            object crossReferences;
            try
            {
                crossReferences = method.Invoke(service, new[] { Enum.Parse(filterType, filterName) });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }

            var items = new List<object>();
            var truncated = false;
            foreach (var source in Enumerate(GetProperty(crossReferences, "Sources")))
            {
                if (items.Count >= MaxItems)
                {
                    truncated = true;
                    break;
                }

                items.Add(DescribeSource(source, 0));
            }

            result["serviceAvailable"] = true;
            result["filter"] = filterName;
            result["count"] = items.Count;
            result["truncated"] = truncated;
            result["items"] = items;
            return result;
        }

        private static Dictionary<string, object> DescribeSource(object source, int depth)
        {
            var described = DescribeFields(source, ObjectFields);
            described["references"] = Enumerate(GetProperty(source, "References"))
                .Take(MaxItems)
                .Select(r =>
                {
                    var reference = DescribeFields(r, ObjectFields);
                    reference["locations"] = Enumerate(GetProperty(r, "Locations"))
                        .Take(MaxItems)
                        .Select(l => (object)DescribeFields(l, LocationFields))
                        .ToList();
                    return (object)reference;
                })
                .ToList();

            if (depth < MaxChildDepth)
            {
                var children = Enumerate(GetProperty(source, "Children")).Take(MaxItems).ToList();
                if (children.Count > 0)
                {
                    described["children"] = children.Select(c => (object)DescribeSource(c, depth + 1)).ToList();
                }
            }

            return described;
        }

        private static Dictionary<string, object> DescribeFields(object entry, IEnumerable<string> fields)
        {
            var described = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                object value;
                try
                {
                    value = GetProperty(entry, field);
                }
                catch (TargetInvocationException)
                {
                    // Openness throws for fields that do not apply to this kind of entry; leave them out.
                    continue;
                }

                var coerced = Coerce(value);
                if (coerced != null && !(coerced is string s && s.Length == 0))
                {
                    described[char.ToLowerInvariant(field[0]) + field.Substring(1)] = coerced;
                }
            }

            return described;
        }

        /// <summary>Scalars as is, enums as names, Openness objects (e.g. Device) by their Name.</summary>
        private static object Coerce(object value)
        {
            if (value == null)
            {
                return null;
            }

            if (value is Enum e)
            {
                return e.ToString();
            }

            if (value is string || value.GetType().IsPrimitive || value is decimal)
            {
                return value;
            }

            var name = GetProperty(value, "Name") as string;
            return !string.IsNullOrEmpty(name) ? name : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static IEnumerable<object> Enumerate(object composition)
        {
            if (!(composition is IEnumerable en) || composition is string)
            {
                yield break;
            }

            foreach (var item in en)
            {
                if (item != null)
                {
                    yield return item;
                }
            }
        }

        private static object GetProperty(object o, string name)
        {
            return o?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);
        }

        private static bool IsServiceType(Type type)
        {
            return type != null && string.Equals(type.FullName, ServiceTypeFullName, StringComparison.Ordinal);
        }

        private static Type FindServiceType(object context)
        {
            var fromContext = context?.GetType().Assembly.GetType(ServiceTypeFullName, false);
            if (fromContext != null)
            {
                return fromContext;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!(assembly.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                {
                    continue;
                }

                var type = assembly.GetType(ServiceTypeFullName, false);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }
    }
}
