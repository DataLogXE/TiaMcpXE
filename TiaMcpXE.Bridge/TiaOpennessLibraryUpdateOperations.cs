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
    /// TIA Openness <c>ILibrary.UpdateLibrary</c> (manual 5.6.26) via reflection.
    /// </summary>
    internal static class TiaOpennessLibraryUpdateOperations
    {
        /// <param name="sourceScope"><c>global</c> or <c>project</c> (project = project library of <paramref name="sourceProjectKey"/>).</param>
        /// <param name="targetScope"><c>global</c> or <c>project</c>.</param>
        public static object UpdateLibraryBetween(
            object tiaPortalInstance,
            Type tiaPortalType,
            string sourceScope,
            string sourceGlobalLibraryKey,
            string sourceProjectKey,
            string targetScope,
            string targetGlobalLibraryKey,
            string targetProjectKey,
            string allTypesInLibrary,
            string typeNameList,
            string forceUpdateMode,
            string deleteUnusedVersionsMode,
            string structureConflictResolutionMode)
        {
            var sourceLib = ResolveILibrary(
                tiaPortalInstance,
                tiaPortalType,
                sourceScope,
                sourceGlobalLibraryKey,
                sourceProjectKey);
            var targetLib = ResolveILibrary(
                tiaPortalInstance,
                tiaPortalType,
                targetScope,
                targetGlobalLibraryKey,
                targetProjectKey);
            if (ReferenceEquals(sourceLib, targetLib))
            {
                throw new InvalidOperationException("source and target must be different library instances.");
            }

            var selection = TiaOpennessProjectLibraryOperations.BuildLibraryTypeFolderSelection(
                sourceLib,
                allTypesInLibrary,
                typeNameList);
            var m = sourceLib.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "UpdateLibrary" && x.GetParameters().Length == 5
                        && typeof(IEnumerable).IsAssignableFrom(x.GetParameters()[0].ParameterType));
            if (m == null)
            {
                throw new InvalidOperationException(
                    "ILibrary.UpdateLibrary(IEnumerable, ILibrary, Force, Delete, Structure) not found on " + sourceLib.GetType().Name);
            }

            var ps = m.GetParameters();
            var forceT = ResolveUpdateLibraryEnum(ps[2].ParameterType, tiaPortalType.Assembly, sourceLib.GetType().Assembly, "ForceUpdateMode");
            var delT = ResolveUpdateLibraryEnum(ps[3].ParameterType, tiaPortalType.Assembly, sourceLib.GetType().Assembly, "DeleteUnusedVersionsMode");
            var structT = ResolveUpdateLibraryEnum(ps[4].ParameterType, tiaPortalType.Assembly, sourceLib.GetType().Assembly, "StructureConflictResolutionMode");
            if (!forceT.IsEnum || !delT.IsEnum || !structT.IsEnum)
            {
                var names = string.Join(
                    ", ",
                    ps.Skip(2).Select(
                        p => p.ParameterType.FullName ?? p.ParameterType.Name));
                throw new InvalidOperationException(
                    "UpdateLibrary could not resolve enum types for parameters 3–5 (got: " + names + ").");
            }

            var forceVal = ParseForceUpdateMode(forceT, forceUpdateMode);
            var delVal = ParseDeleteUnusedMode(delT, deleteUnusedVersionsMode);
            var structVal = ParseStructureMode(structT, structureConflictResolutionMode);
            var selectionArg = CoerceSelectionToEnumerableType(
                selection,
                ps[0].ParameterType);

            m.Invoke(
                sourceLib,
                new object[] { selectionArg, targetLib, forceVal, delVal, structVal });
            return new
            {
                updated = true,
                sourceKind = sourceLib.GetType().Name,
                targetKind = targetLib.GetType().Name,
                selectionCount = selection.Length,
                forceUpdateMode = forceVal?.ToString(),
                deleteUnusedVersionsMode = delVal?.ToString(),
                structureConflictResolutionMode = structVal?.ToString()
            };
        }

        /// <summary>
        /// TIA V21 expects <c>IEnumerable&lt;ILibraryTypeOrFolderSelection&gt;</c> (or array), not a CLR <c>object[]</c>.
        /// </summary>
        private static object CoerceSelectionToEnumerableType(
            object[] selection,
            Type firstParameterType)
        {
            if (selection == null || selection.Length == 0)
            {
                throw new InvalidOperationException("UpdateLibrary selection is empty.");
            }

            var elementType = GetEnumerableElementType(firstParameterType);
            if (elementType == null)
            {
                throw new InvalidOperationException(
                    "Could not infer element type for UpdateLibrary first parameter: " + (firstParameterType?.FullName ?? "null"));
            }

            if (firstParameterType.IsArray)
            {
                var arr = Array.CreateInstance(elementType, selection.Length);
                for (var i = 0; i < selection.Length; i++)
                {
                    if (!elementType.IsInstanceOfType(selection[i]))
                    {
                        throw new InvalidOperationException(
                            "Selection item is not " + elementType.Name + ": " + selection[i]?.GetType().Name);
                    }

                    arr.SetValue(selection[i], i);
                }

                return arr;
            }

            var listT = typeof(List<>).MakeGenericType(elementType);
            var list = Activator.CreateInstance(listT);
            var add = listT.GetMethod("Add", new[] { elementType });
            if (add == null)
            {
                throw new InvalidOperationException("List<" + elementType.Name + ">.Add not found.");
            }

            foreach (var o in selection)
            {
                if (o == null)
                {
                    continue;
                }

                if (!elementType.IsInstanceOfType(o))
                {
                    throw new InvalidOperationException(
                        "Selection item is not " + elementType.Name + ": " + o.GetType().Name);
                }

                add.Invoke(list, new object[] { o });
            }

            return list;
        }

        private static Type GetEnumerableElementType(Type firstParameterType)
        {
            if (firstParameterType == null)
            {
                return null;
            }

            if (firstParameterType.IsArray)
            {
                return firstParameterType.GetElementType();
            }

            if (firstParameterType.IsGenericType
                && firstParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                return firstParameterType.GetGenericArguments()[0];
            }

            foreach (var i in firstParameterType.GetInterfaces())
            {
                if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                {
                    return i.GetGenericArguments()[0];
                }
            }

            return null;
        }

        private static Type ResolveUpdateLibraryEnum(
            Type fromMethod,
            System.Reflection.Assembly portalAsm,
            System.Reflection.Assembly libraryAsm,
            string typeName)
        {
            if (fromMethod != null && fromMethod.IsEnum)
            {
                return fromMethod;
            }

            return FindEnumType(portalAsm, typeName) ?? FindEnumType(libraryAsm, typeName);
        }

        private static Type FindEnumType(System.Reflection.Assembly asm, string typeName)
        {
            if (asm == null)
            {
                return null;
            }

            var candidates = new[]
            {
                "Siemens.Engineering." + typeName,
                "Siemens.Engineering.Library." + typeName,
                "Siemens.Engineering.Compiler." + typeName
            };
            foreach (var c in candidates)
            {
                var t = asm.GetType(c, false, false);
                if (t != null && t.IsEnum)
                {
                    return t;
                }
            }

            try
            {
                foreach (var t in asm.GetTypes())
                {
                    if (t.IsEnum && string.Equals(t.Name, typeName, StringComparison.Ordinal))
                    {
                        return t;
                    }
                }
            }
            catch (ReflectionTypeLoadException ex)
            {
                // Some types of the assembly could not be loaded; search the ones that could.
                return ex.Types.FirstOrDefault(t => t != null && t.IsEnum && string.Equals(t.Name, typeName, StringComparison.Ordinal));
            }

            return null;
        }

        private static object ResolveILibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string scope,
            string globalKey,
            string projectKey)
        {
            var s = (scope ?? "project").Trim();
            if (s.Equals("global", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(globalKey))
                {
                    throw new ArgumentException("args.sourceLibrary (or targetLibrary) is required when sourceScope/targetScope is global.");
                }

                return TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                    tiaPortalInstance,
                    tiaPortalType,
                    globalKey,
                    out _);
            }

            if (s.Equals("project", StringComparison.OrdinalIgnoreCase))
            {
                return TiaOpennessProjectLibraryOperations.GetProjectLibraryObject(
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey);
            }

            throw new ArgumentException("sourceScope and targetScope must be 'global' or 'project' (default: project).");
        }

        private static object ParseForceUpdateMode(Type t, string raw)
        {
            var s = (raw ?? "SetOnlyHigherUpdatedVersionAsDefault").Trim();
            if (s.Equals("higher", StringComparison.OrdinalIgnoreCase) || s.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                s = "SetOnlyHigherUpdatedVersionAsDefault";
            }
            else if (s.Equals("any", StringComparison.OrdinalIgnoreCase) || s.Equals("force", StringComparison.OrdinalIgnoreCase))
            {
                s = "ForceSetAnyUpdatedVersionAsDefault";
            }
            else if (s.Equals("none", StringComparison.OrdinalIgnoreCase) || s.Equals("nochange", StringComparison.OrdinalIgnoreCase))
            {
                s = "NoDefaultVersionChange";
            }

            return Enum.Parse(t, s, true);
        }

        private static object ParseDeleteUnusedMode(Type t, string raw)
        {
            var s = (raw ?? "DoNotDelete").Trim();
            if (s.Equals("auto", StringComparison.OrdinalIgnoreCase) || s.Equals("delete", StringComparison.OrdinalIgnoreCase))
            {
                s = "AutomaticallyDelete";
            }
            else if (s.Equals("keep", StringComparison.OrdinalIgnoreCase))
            {
                s = "DoNotDelete";
            }

            return Enum.Parse(t, s, true);
        }

        private static object ParseStructureMode(Type t, string raw)
        {
            var s = (raw ?? "UpdateStructure").Trim();
            if (s.Equals("retain", StringComparison.OrdinalIgnoreCase) || s.Equals("keep", StringComparison.OrdinalIgnoreCase))
            {
                s = "RetainStructure";
            }
            else if (s.Equals("cancel", StringComparison.OrdinalIgnoreCase) || s.Equals("abort", StringComparison.OrdinalIgnoreCase))
            {
                s = "CancelIfStructureConflicts";
            }
            else if (s.Equals("update", StringComparison.OrdinalIgnoreCase))
            {
                s = "UpdateStructure";
            }

            return Enum.Parse(t, s, true);
        }
    }
}
