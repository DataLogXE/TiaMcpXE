// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Openness library comparison: <c>GlobalLibrary.CompareToLibrary(ProjectLibrary)</c> (manual 5.6.6). The result
    /// tree (LibraryCompareResultElement: LeftName, RightName, ComparisonResult, DetailedInformation, Elements) is walked
    /// completely, so every type, version, master copy and folder that differs is reported with its path, the
    /// DetailedInformation text and, for differing types, versions and master copies, the property differences of
    /// <c>Left.CompareTo(Right)</c> (the root state alone was too coarse).
    /// </summary>
    internal static class TiaOpennessLibraryCompareOperations
    {
        private const int DefaultMaxItems = 500;

        /// <summary>Compares an open user global library to the project library of an open project.</summary>
        public static object CompareGlobalLibraryToProjectLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string globalLibraryKey,
            string projectKey,
            bool includeIdentical = false,
            int maxItems = DefaultMaxItems)
        {
            var globalLib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                globalLibraryKey,
                out _);
            var projectLib = TiaOpennessProjectLibraryOperations.GetProjectLibraryObject(
                tiaPortalInstance,
                tiaPortalType,
                projectKey);
            var m = globalLib.GetType().GetMethod(
                "CompareToLibrary",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { projectLib.GetType() },
                null);
            if (m == null)
            {
                foreach (var cand in globalLib.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (cand.Name != "CompareToLibrary" || cand.GetParameters().Length != 1)
                    {
                        continue;
                    }

                    var p0 = cand.GetParameters()[0].ParameterType;
                    if (p0.IsInstanceOfType(projectLib) || p0.IsAssignableFrom(projectLib.GetType()))
                    {
                        m = cand;
                        break;
                    }
                }
            }

            if (m == null)
            {
                throw new InvalidOperationException(
                    "CompareToLibrary(ProjectLibrary) not found on " + globalLib.GetType().Name
                    + " — check TIA Openness version.");
            }

            var result = m.Invoke(globalLib, new object[] { projectLib });
            var root = GetValue(result, "RootElement");
            var items = new List<object>();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var truncated = false;
            if (root != null)
            {
                Walk(root, string.Empty, includeIdentical, maxItems <= 0 ? DefaultMaxItems : maxItems, items, counts, ref truncated);
            }

            return new
            {
                compared = true,
                left = "global library " + TiaOpennessProjectOperations.GetStringProperty(globalLib, "Name"),
                right = "project library",
                rootResult = GetValue(root, "ComparisonResult")?.ToString(),
                counts,
                itemCount = items.Count,
                truncated = truncated ? (bool?)true : null,
                items = items.ToArray()
            };
        }

        /// <summary>
        /// Adds every element that differs (a container whose only difference is its content is represented by its children)
        /// and, with includeIdentical, the identical ones too; then its children.
        /// </summary>
        private static void Walk(
            object element,
            string parentPath,
            bool includeIdentical,
            int maxItems,
            List<object> items,
            Dictionary<string, int> counts,
            ref bool truncated)
        {
            var state = GetValue(element, "ComparisonResult")?.ToString() ?? "?";
            // TIA names the missing side "Does not exist" (localized); the other side names the object.
            var leftName = state == "LeftMissing" ? null : GetValue(element, "LeftName") as string;
            var rightName = state == "RightMissing" ? null : GetValue(element, "RightName") as string;
            var name = string.IsNullOrEmpty(leftName) ? rightName : leftName;
            var path = string.IsNullOrEmpty(parentPath) ? name ?? string.Empty : parentPath + "/" + name;
            counts[state] = counts.TryGetValue(state, out var n) ? n + 1 : 1;

            var identical = state == "ObjectsIdentical" || state == "ContainerContentsIdentical";
            if (includeIdentical || (!identical && state != "ContainerContentsDifferent"))
            {
                if (items.Count >= maxItems)
                {
                    truncated = true;
                }
                else
                {
                    var left = GetValue(element, "Left");
                    var right = GetValue(element, "Right");
                    var detailedInformation = GetValue(element, "DetailedInformation") as string;
                    string differencesError = null;
                    var differences = state == "ObjectsDifferent" ? ReadPropertyDifferences(left, right, out differencesError) : null;
                    items.Add(new
                    {
                        path,
                        result = state,
                        leftName = string.IsNullOrEmpty(leftName) ? null : leftName,
                        rightName = string.IsNullOrEmpty(rightName) ? null : rightName,
                        objectType = (left ?? right)?.GetType().Name,
                        detailedInformation = string.IsNullOrWhiteSpace(detailedInformation) ? null : detailedInformation.Trim(),
                        differences,
                        differencesError
                    });
                }
            }

            // Identical containers hold only identical content.
            if (identical && !includeIdentical)
            {
                return;
            }

            foreach (var child in (GetValue(element, "Elements") as IEnumerable ?? new object[0]).Cast<object>())
            {
                Walk(child, path, includeIdentical, maxItems, items, counts, ref truncated);
            }
        }

        /// <summary>
        /// Property differences of two differing library objects. LibraryCompareResultElement.DetailedInformation is only a
        /// text; the per-property result (DetailedCompareResult.Properties: Description, DetailCompareStatus, LeftValue,
        /// RightValue) comes from <c>CompareTo</c>, which V21 offers on LibraryType, LibraryTypeVersion and MasterCopy
        /// (manual "Comparing libraries"). Other object kinds (folders) return null.
        /// </summary>
        internal static object[] ReadPropertyDifferences(object left, object right, out string error)
        {
            error = null;
            if (left == null || right == null)
            {
                return null;
            }

            var compareTo = left.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "CompareTo" && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType.IsInstanceOfType(right));
            if (compareTo == null)
            {
                return null;
            }

            object details;
            try
            {
                details = compareTo.Invoke(left, new[] { right });
            }
            catch (TargetInvocationException ex)
            {
                // Keep the item; report why its property details are missing.
                error = (ex.InnerException ?? ex).Message;
                return null;
            }

            var properties = (GetValue(details, "Properties") as IEnumerable ?? new object[0]).Cast<object>()
                .Select(p => new
                {
                    property = GetValue(p, "Description")?.ToString(),
                    status = GetValue(p, "DetailCompareStatus")?.ToString(),
                    left = GetValue(p, "LeftValue")?.ToString(),
                    right = GetValue(p, "RightValue")?.ToString()
                })
                .Where(p => p.status != "ObjectsIdentical")
                .Cast<object>()
                .ToArray();
            return properties.Length == 0 ? null : properties;
        }

        private static object GetValue(object instance, string propertyName)
        {
            return instance?.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(instance, null);
        }
    }
}
