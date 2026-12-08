// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Openness: global user library content (V21+) on
    /// <c>Siemens.Engineering.Library.UserGlobalLibrary</c> via reflection.
    /// </summary>
    internal static class TiaOpennessGlobalLibraryContentOperations
    {
        public static object GetOpenGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out var index);
            return new
            {
                index,
                name = TiaOpennessProjectOperations.GetStringProperty(lib, "Name"),
                path = TiaOpennessGlobalLibraryOperations.GetFilePathProperty(lib, "Path"),
                isReadOnly = GetBoolProperty(lib, "IsReadOnly"),
                isModified = GetBoolProperty(lib, "IsModified"),
                isWriteProtected = GetBoolProperty(lib, "IsWriteProtected"),
                author = TiaOpennessProjectOperations.GetStringProperty(lib, "Author"),
                version = TiaOpennessProjectOperations.GetStringProperty(lib, "Version"),
                family = TiaOpennessProjectOperations.GetStringProperty(lib, "Family"),
                copyright = TiaOpennessProjectOperations.GetStringProperty(lib, "Copyright"),
                size = GetNullableLongProperty(lib, "Size"),
                lastModified = GetNullableDateTimeString(lib, "LastModified"),
                lastModifiedBy = TiaOpennessProjectOperations.GetStringProperty(lib, "LastModifiedBy"),
                creationTime = GetNullableDateTimeString(lib, "CreationTime"),
                kind = lib.GetType().Name
            };
        }

        public static object ListGlobalLibraryFolders(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string root)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var r = (root ?? "both").Trim();
            var any = r.Length == 0
                || r.Equals("both", StringComparison.OrdinalIgnoreCase)
                || r.Equals("all", StringComparison.OrdinalIgnoreCase);
            var wantTypes = any || r.Equals("types", StringComparison.OrdinalIgnoreCase);
            var wantMc = any || r.Equals("master_copies", StringComparison.OrdinalIgnoreCase) || r.Equals("masterCopies", StringComparison.OrdinalIgnoreCase);

            var items = new List<object>();
            if (wantTypes)
            {
                var typeFolder = GetProperty(lib, "TypeFolder");
                if (typeFolder != null)
                {
                    ListTypeUserFoldersRecursive(
                        typeFolder,
                        "Types",
                        new List<string>(),
                        items,
                        "typeFolder");
                }
            }

            if (wantMc)
            {
                var mcRoot = GetProperty(lib, "MasterCopyFolder");
                if (mcRoot != null)
                {
                    ListMasterCopyUserFoldersRecursive(
                        mcRoot,
                        "Master copies",
                        new List<string>(),
                        items,
                        "masterCopyFolder");
                }
            }

            return new
            {
                count = items.Count,
                items,
                root = r,
                summary = items.Count + " folder(s)."
            };
        }

        public static object ListGlobalLibraryLanguages(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var langSettings = GetProperty(lib, "LanguageSettings");
            if (langSettings == null)
            {
                return new { count = 0, items = Array.Empty<object>(), summary = "No LanguageSettings on library." };
            }

            var langs = GetProperty(langSettings, "Languages");
            var items = new List<object>();
            if (langs is IEnumerable e)
            {
                var i = 0;
                foreach (var lang in e)
                {
                    var cult = GetProperty(lang, "Culture");
                    var cultureName = cult?.GetType()
                        .GetProperty("Name", BindingFlags.Instance | BindingFlags.Public)
                        ?.GetValue(cult, null) as string;
                    items.Add(
                        new
                        {
                            index = i,
                            culture = cultureName,
                            kind = lang?.GetType().Name
                        });
                    i++;
                }
            }

            return new
            {
                count = items.Count,
                items,
                editingLanguage = FormatLanguageHint(GetProperty(langSettings, "EditingLanguage")),
                referenceLanguage = FormatLanguageHint(GetProperty(langSettings, "ReferenceLanguage")),
                summary = items.Count + " language(s)."
            };
        }

        public static object ListGlobalLibraryTypes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string folderPath,
            int maxItems)
        {
            var cap = maxItems > 0 ? maxItems : 2000;
            if (cap > 10000)
            {
                cap = 10000;
            }

            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var typeFolder = GetProperty(lib, "TypeFolder");
            if (typeFolder == null)
            {
                return new { count = 0, items = Array.Empty<object>(), summary = "No TypeFolder on library." };
            }

            var rel = (folderPath ?? string.Empty).Trim();
            CollectLibraryTypeItems(
                typeFolder,
                rel,
                cap,
                out var items,
                out var truncated);

            return new
            {
                count = items.Count,
                folderPath = rel,
                truncated,
                maxItems = cap,
                items,
                summary = "Library types: " + items.Count + (truncated ? " (capped)" : string.Empty)
            };
        }

        /// <summary>Flat list of <see cref="SummarizeLibraryType"/> rows; used for types.list.</summary>
        private static void CollectLibraryTypeItems(
            object typeFolder,
            string folderPath,
            int cap,
            out List<object> items,
            out bool truncated)
        {
            var acc = new List<object>();
            var tOut = false;
            if (typeFolder == null)
            {
                items = acc;
                truncated = tOut;
                return;
            }

            var target = typeFolder;
            var rel = (folderPath ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(rel) && !rel.Equals(".", StringComparison.Ordinal))
            {
                target = ResolveTypeUserFolderByPath(typeFolder, rel) ?? typeFolder;
            }

            if (target == null)
            {
                target = typeFolder;
            }

            var n = 0;
            void Visit(object folderObj, string pathPrefix)
            {
                if (n >= cap)
                {
                    tOut = true;
                    return;
                }

                if (TryGetCompositionItem(folderObj, "Types", out var types) && types is IEnumerable te)
                {
                    foreach (var t in te)
                    {
                        if (n >= cap)
                        {
                            tOut = true;
                            return;
                        }

                        acc.Add(SummarizeLibraryType(t, pathPrefix));
                        n++;
                    }
                }

                if (TryGetCompositionItem(folderObj, "Folders", out var folders) && folders is IEnumerable fe)
                {
                    foreach (var sub in fe)
                    {
                        if (n >= cap)
                        {
                            tOut = true;
                            return;
                        }

                        var name = TiaOpennessProjectOperations.GetStringProperty(sub, "Name") ?? "?";
                        var nextPath = string.IsNullOrEmpty(pathPrefix) ? name : pathPrefix + "/" + name;
                        Visit(sub, nextPath);
                    }
                }
            }

            Visit(
                target,
                target == typeFolder ? string.Empty : TiaOpennessProjectOperations.GetStringProperty(target, "Name") ?? string.Empty);
            items = acc;
            truncated = tOut;
        }

        public static object GetGlobalLibraryType(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string typeName,
            string typeGuid)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            if (!string.IsNullOrWhiteSpace(typeGuid) && Guid.TryParse(typeGuid.Trim(), out var g))
            {
                if (TryInvokeFindGuid(lib, "FindType", g, out var o) && o != null)
                {
                    return new { found = true, by = "Guid", kind = "LibraryType", value = SummarizeLibraryType(o, null) };
                }

                if (TryInvokeFindGuid(lib, "FindVersion", g, out o) && o != null)
                {
                    return new { found = true, by = "Guid", kind = "LibraryTypeVersion", value = SummarizeLibraryTypeVersion(o, 0) };
                }

                if (FindLibraryTypeByGuidInTree(GetProperty(lib, "TypeFolder"), g, out var tByTree))
                {
                    return new { found = true, by = "Guid", kind = "LibraryType", value = SummarizeLibraryType(tByTree, null) };
                }

                if (FindLibraryTypeVersionByGuidInTree(GetProperty(lib, "TypeFolder"), g, out var vByTree))
                {
                    return new { found = true, by = "Guid", kind = "LibraryTypeVersion", value = SummarizeLibraryTypeVersion(vByTree, 0) };
                }

                return new
                {
                    found = false,
                    kind = (string)null,
                    typeGuid = typeGuid.Trim(),
                    message = "No type or version with the given Guid."
                };
            }

            if (string.IsNullOrWhiteSpace(typeName))
            {
                throw new ArgumentException("Set args.typeName or args.typeGuid for tia.library.type.get.");
            }

            var t = FindLibraryTypeByNameInTree(GetProperty(lib, "TypeFolder"), typeName.Trim());
            if (t == null)
            {
                return new
                {
                    found = false,
                    typeName = typeName.Trim(),
                    message = "Type not found under TypeFolder (recursive Find)."
                };
            }

            return new
            {
                found = true,
                by = "Name",
                value = SummarizeLibraryType(t, null)
            };
        }

        public static object ListGlobalLibraryTypeVersions(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string typeName,
            string typeGuid)
        {
            var t = ResolveLibraryTypeForNameOrGuid(tiaPortalInstance, tiaPortalType, libraryKey, typeName, typeGuid);
            var comp = GetProperty(t, "Versions");
            if (comp == null)
            {
                return new { count = 0, items = Array.Empty<object>(), message = "No Versions composition." };
            }

            var items = new List<object>();
            if (comp is IEnumerable e)
            {
                var i = 0;
                foreach (var v in e)
                {
                    items.Add(SummarizeLibraryTypeVersion(v, i));
                    i++;
                }
            }

            return new
            {
                typeName = TiaOpennessProjectOperations.GetStringProperty(t, "Name"),
                count = items.Count,
                items,
                summary = "Versions: " + items.Count
            };
        }

        public static object GetGlobalLibraryTypeVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string typeName,
            string typeGuid,
            string version,
            string versionIndex)
        {
            var t = ResolveLibraryTypeForNameOrGuid(tiaPortalInstance, tiaPortalType, libraryKey, typeName, typeGuid);
            var comp = GetProperty(t, "Versions");
            if (comp == null)
            {
                throw new InvalidOperationException("LibraryType has no Versions collection.");
            }

            object vers = null;
            if (comp is IEnumerable e)
            {
                if (!string.IsNullOrWhiteSpace(version) && Version.TryParse(version.Trim(), out var vParse))
                {
                    var findM = comp.GetType().GetMethod(
                        "Find",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { typeof(Version) },
                        null);
                    vers = findM?.Invoke(comp, new object[] { vParse });
                }
                else if (!string.IsNullOrWhiteSpace(versionIndex))
                {
                    if (int.TryParse(
                        versionIndex.Trim(),
                        NumberStyles.Any,
                        CultureInfo.InvariantCulture,
                        out var idx)
                        && idx >= 0)
                    {
                        var i = 0;
                        foreach (var v in e)
                        {
                            if (i == idx)
                            {
                                vers = v;
                                break;
                            }

                            i++;
                        }
                    }
                }
                else
                {
                    // default: IsDefault, else first
                    foreach (var v in e)
                    {
                        if (v != null && GetBoolProperty(v, "IsDefault"))
                        {
                            vers = v;
                            break;
                        }
                    }

                    if (vers == null)
                    {
                        vers = e.Cast<object>().FirstOrDefault();
                    }
                }
            }

            if (vers == null)
            {
                throw new InvalidOperationException(
                    "Version not found. Pass version (e.g. 1.0.0), or versionIndex (0-based), or leave both empty for default/first.");
            }

            return new
            {
                value = SummarizeLibraryTypeVersion(vers, 0),
                success = true
            };
        }

        public static object GetGlobalLibraryTypeBase(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string typeName,
            string typeGuid,
            string version)
        {
            var ver = GetLibraryTypeVersionObject(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                typeName,
                typeGuid,
                version);
            if (ver == null)
            {
                throw new InvalidOperationException("Could not resolve a LibraryTypeVersion (check typeName/typeGuid and version).");
            }

            var typeObj = GetProperty(ver, "TypeObject");
            var minVer = GetProperty(typeObj, "MinimumTargetDeviceVersion");
            // Dependencies is a LibraryTypeVersionAssociation of LibraryTypeVersion: the name sits on its TypeObject. The manual
            // warns that the attribute can throw on InWork versions, so that error is reported instead of failing the call.
            var dependItems = new List<object>();
            string dependenciesError = null;
            try
            {
                if (GetProperty(ver, "Dependencies") is IEnumerable d)
                {
                    foreach (var o in d)
                    {
                        var depType = GetProperty(o, "TypeObject");
                        dependItems.Add(
                            new
                            {
                                name = TiaOpennessProjectOperations.GetStringProperty(depType, "Name"),
                                typeGuid = GetProperty(depType, "Guid")?.ToString(),
                                version = FormatVersionValue(GetProperty(o, "VersionNumber")),
                                state = GetProperty(o, "State")?.ToString()
                            });
                    }
                }
            }
            catch (Exception ex) when (ex is TargetInvocationException || TiaOpennessExceptionClassifier.IsOpennessException(ex))
            {
                dependenciesError = "Dependencies not readable (state " + GetProperty(ver, "State") + "): " + (ex.InnerException ?? ex).Message;
            }

            return new
            {
                typeName = TiaOpennessProjectOperations.GetStringProperty(typeObj, "Name"),
                typeNamespace = TiaOpennessProjectOperations.GetStringProperty(typeObj, "Namespace"),
                minimumTargetDeviceVersion = minVer != null ? minVer.ToString() : null,
                version = SummarizeLibraryTypeVersion(ver, 0),
                dependencies = dependItems,
                dependenciesError
            };
        }

        /// <summary>
        /// Lists all <see cref="Siemens.Engineering.Library.MasterCopy"/> entries under the global
        /// user library <see cref="Siemens.Engineering.Library.MasterCopyFolder"/> tree (HMI, PLC, …)
        /// — no <see cref="Siemens.Engineering.Library.LibraryType"/> heuristics.
        /// </summary>
        public static object ListGlobalLibraryMasterCopies(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string filter)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var mcf = GetProperty(
                lib,
                "MasterCopyFolder");
            if (mcf == null)
            {
                return new
                {
                    count = 0,
                    items = Array.Empty<object>(),
                    filter = (filter ?? string.Empty).Trim(),
                    summary = "No MasterCopyFolder on library."
                };
            }

            var flt = (filter ?? string.Empty).Trim();
            var items = new List<object>();
            foreach (var row in EnumerateAllMasterCopySummaries(
                         mcf,
                         flt))
            {
                items.Add(
                    row);
            }

            return new
            {
                count = items.Count,
                items,
                filter = flt,
                note = "All master copies under the library’s Master copy folder (recursive), optional name filter (filter).",
                summary = "Master copies: " + items.Count
            };
        }

        /// <summary>Walks the master copy system/user folder tree; yields one row per <c>MasterCopy</c> object.</summary>
        private static IEnumerable<object> EnumerateAllMasterCopySummaries(
            object root,
            string filter)
        {
            if (root == null)
            {
                yield break;
            }

            var flt = (filter ?? string.Empty).Trim();
            var rootSegment = TiaOpennessProjectOperations.GetStringProperty(
                root,
                "Name");
            if (string.IsNullOrEmpty(rootSegment))
            {
                rootSegment = "Master copies";
            }

            var q = new Queue<(object folder, string folderPath)>();
            q.Enqueue(
                (
                    root, rootSegment));
            while (q.Count > 0)
            {
                var (f, currentPath) = q.Dequeue();
                if (TryGetCompositionItem(
                        f, "MasterCopies", out var mc) && mc is IEnumerable e1)
                {
                    foreach (var c in e1)
                    {
                        if (c == null)
                        {
                            continue;
                        }

                        var n = TiaOpennessProjectOperations.GetStringProperty(
                            c, "Name");
                        if (string.IsNullOrEmpty(n))
                        {
                            continue;
                        }

                        if (!string.IsNullOrEmpty(flt) && n.IndexOf(
                                flt, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        yield return new
                        {
                            name = n,
                            kind = c.GetType().Name,
                            folderPath = currentPath,
                            contents = TiaOpennessProjectLibraryOperations.DescribeMasterCopyContents(c)
                        };
                    }
                }

                if (TryGetCompositionItem(
                        f, "Folders", out var f2) && f2 is IEnumerable e2)
                {
                    foreach (var sub in e2)
                    {
                        if (sub == null)
                        {
                            continue;
                        }

                        var subName = TiaOpennessProjectOperations.GetStringProperty(
                            sub, "Name");
                        var subPath = string.IsNullOrEmpty(
                                subName)
                            ? currentPath
                            : currentPath + "/" + subName;
                        q.Enqueue(
                            (
                                sub, subPath));
                    }
                }
            }
        }

        public static object ExportGlobalLibraryTypeVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string targetPath,
            string typeName,
            string typeGuid,
            string version,
            string exportMode)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("args.targetPath (or exportPath) is required for tia.library.type.export.");
            }

            var ver = GetLibraryTypeVersionObject(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                typeName,
                typeGuid,
                version);
            if (ver == null)
            {
                throw new InvalidOperationException("Version not found for export.");
            }

            var file = new FileInfo(Path.GetFullPath(targetPath.Trim()));
            var exEnum = ResolveSiemensEngineeringType("Siemens.Engineering.ExportOptions", tiaPortalType, ver);
            object exVal;
            if (exEnum != null && exEnum.IsEnum)
            {
                try
                {
                    exVal = !string.IsNullOrWhiteSpace(exportMode)
                        ? Enum.Parse(exEnum, exportMode, true)
                        : Enum.Parse(exEnum, "WithDefaults");
                }
                catch
                {
                    exVal = Enum.Parse(exEnum, "WithDefaults");
                }
            }
            else
            {
                exVal = 1;
            }

            MethodInfo exportM = null;
            foreach (var c in new[] { ver.GetType() })
            {
                exportM = c.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(
                        m => m.Name == "Export"
                            && m.GetParameters().Length >= 2
                            && m.GetParameters()[0].ParameterType == typeof(FileInfo));
            }

            if (exportM == null)
            {
                throw new InvalidOperationException("LibraryTypeVersion.Export(FileInfo, …) not found.");
            }

            if (file.Directory != null && !file.Directory.Exists)
            {
                file.Directory.Create();
            }

            var ps = exportM.GetParameters();
            if (ps.Length == 2)
            {
                exportM.Invoke(ver, new object[] { file, exVal });
            }
            else
            {
                throw new InvalidOperationException("Export overload not supported: " + exportM);
            }

            return new
            {
                exported = true,
                path = file.FullName,
                exportMode = exVal?.ToString()
            };
        }

        public static object CreateGlobalLibraryTypeFromDocument(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string documentDirectory,
            string fileNameWithoutExtension,
            string importOptions,
            string addVersionTypeName,
            string createOptions)
        {
            if (string.IsNullOrWhiteSpace(documentDirectory))
            {
                throw new ArgumentException("args.documentDirectory is required for tia.library.type.create_from_document.");
            }

            if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            {
                throw new ArgumentException("args.fileNameWithoutExtension (or name) is required for tia.library.type.create_from_document.");
            }

            var dir = new DirectoryInfo(Path.GetFullPath(documentDirectory.Trim()));
            if (!dir.Exists)
            {
                throw new DirectoryNotFoundException("documentDirectory not found: " + dir.FullName);
            }

            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var asm = lib.GetType().Assembly;
            var importT = asm.GetType("Siemens.Engineering.Library.LibraryImportOptions", true);
            if (importT == null || !importT.IsEnum)
            {
                throw new InvalidOperationException("LibraryImportOptions not found as enum.");
            }

            if (!string.IsNullOrWhiteSpace(addVersionTypeName) && addVersionTypeName != "_")
            {
                var t = FindLibraryTypeByNameInTree(GetProperty(lib, "TypeFolder"), addVersionTypeName.Trim());
                if (t == null)
                {
                    throw new InvalidOperationException("LibraryType not found for addVersion: " + addVersionTypeName);
                }

                var versions = GetProperty(t, "Versions");
                if (versions == null)
                {
                    throw new InvalidOperationException("LibraryType has no Versions (cannot add from document).");
                }

                var cOptsT = asm.GetType("Siemens.Engineering.Library.Types.CreateOptions", true);
                var cVal = string.IsNullOrWhiteSpace(createOptions)
                    ? Enum.Parse(cOptsT, "None")
                    : Enum.Parse(cOptsT, createOptions, true);
                var iVal = string.IsNullOrWhiteSpace(importOptions)
                    ? Enum.Parse(importT, "None")
                    : Enum.Parse(importT, importOptions, true);

                var m = versions.GetType().GetMethod(
                    "CreateFromDocuments",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(DirectoryInfo), typeof(string), cOptsT, importT },
                    null);
                if (m == null)
                {
                    throw new InvalidOperationException("Versions.CreateFromDocuments(DirectoryInfo, string, CreateOptions, LibraryImportOptions) not found.");
                }

                InvokeCreateFromDocuments(m, versions, new object[] { dir, fileNameWithoutExtension.Trim(), cVal, iVal });
                return new
                {
                    created = true,
                    mode = "addVersion",
                    typeName = addVersionTypeName.Trim()
                };
            }

            {
                var typeRoot = GetProperty(lib, "TypeFolder");
                var types = GetProperty(typeRoot, "Types");
                if (types == null)
                {
                    throw new InvalidOperationException("TypeFolder.Types is null.");
                }

                var iVal2 = string.IsNullOrWhiteSpace(importOptions)
                    ? Enum.Parse(importT, "None")
                    : Enum.Parse(importT, importOptions, true);
                var createM = types.GetType()
                    .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(
                        m => m.Name == "CreateFromDocuments"
                            && m.GetParameters().Length == 3
                            && m.GetParameters()[0].ParameterType == typeof(DirectoryInfo)
                            && m.GetParameters()[1].ParameterType == typeof(string)
                            && m.GetParameters()[2].ParameterType == importT);
                if (createM == null)
                {
                    throw new InvalidOperationException("CreateFromDocuments(DirectoryInfo, string, LibraryImportOptions) not found on LibraryTypeComposition.");
                }

                InvokeCreateFromDocuments(createM, types, new object[] { dir, fileNameWithoutExtension.Trim(), iVal2 });
                return new
                {
                    created = true,
                    mode = "newType"
                };
            }
        }

        /// <summary>
        /// CreateFromDocuments on a global library: Openness V21 refuses it ("not currently supported to modify global
        /// libraries"), so the error names the way that works.
        /// </summary>
        private static void InvokeCreateFromDocuments(MethodInfo method, object target, object[] arguments)
        {
            try
            {
                method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                if ((ex.InnerException.Message ?? string.Empty).IndexOf("modify global libraries", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        ex.InnerException.Message,
                        "Openness V21 creates types from documents only in the project library: run TiaProjectLibrary(typeCreateFromDocument), "
                        + "then copy the type with TiaLibraryContent(update) (sourceScope project, targetScope global) and TiaLibrary(save).");
                }

                throw TiaOpennessExceptionClassifier.Unwrap(ex.InnerException);
            }
        }

        public static object InstantiateGlobalLibraryMasterCopyInProject(            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string projectKey,
            string masterCopyName,
            string targetFolderPath)
        {
            if (string.IsNullOrWhiteSpace(masterCopyName))
            {
                throw new ArgumentException("args.masterCopyName (or name) is required for tia.library.master_copy.instantiate.");
            }

            // An empty projectKey resolves to the only open project (ResolveOpenProject), like every other tool;
            // TiaDevice(create) with transferTemplate failed without an explicit path (reference run).
            var gLib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var src = FindMasterCopyInTree(GetProperty(gLib, "MasterCopyFolder"), masterCopyName.Trim());
            if (src == null)
            {
                throw new InvalidOperationException("Master copy not found in the global library: " + masterCopyName);
            }

            var prj = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                out _);
            var prjLib = GetProperty(prj, "ProjectLibrary");
            if (prjLib == null)
            {
                throw new InvalidOperationException("Project has no ProjectLibrary (open a full project in TIA).");
            }

            var mcRoot = GetProperty(prjLib, "MasterCopyFolder");
            if (mcRoot == null)
            {
                throw new InvalidOperationException("ProjectLibrary has no MasterCopyFolder.");
            }

            var targetFolder = (object)mcRoot;
            var tfp = (targetFolderPath ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(tfp) && tfp != "." && tfp != "/")
            {
                var resolved = ResolveMasterCopyUserFolderByPath(mcRoot, tfp);
                if (resolved == null)
                {
                    throw new InvalidOperationException("Target master copy folder not found: " + tfp);
                }

                targetFolder = resolved;
            }

            var mComp = GetProperty(targetFolder, "MasterCopies");
            if (mComp == null)
            {
                throw new InvalidOperationException("Target folder has no MasterCopies collection.");
            }

            var mCreateFrom = mComp.GetType().GetMethod(
                "CreateFrom",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { src.GetType() },
                null);
            if (mCreateFrom == null)
            {
                throw new InvalidOperationException("MasterCopyComposition.CreateFrom(MasterCopy) not found.");
            }

            var created = mCreateFrom.Invoke(mComp, new object[] { src });
            return new
            {
                created = true,
                projectPath = projectKey.Trim(),
                masterCopyName = masterCopyName.Trim(),
                targetFolderPath = tfp,
                newMasterCopy = new
                {
                    name = TiaOpennessProjectOperations.GetStringProperty(created, "Name"),
                    kind = created?.GetType().Name
                }
            };
        }

        /// <summary>Deletes one master copy from the open user global library (optional <c>targetFolderPath</c> for a subfolder).</summary>
        public static object DeleteGlobalLibraryMasterCopy(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string masterCopyName,
            string targetFolderPath)
        {
            if (string.IsNullOrWhiteSpace(libraryKey))
            {
                throw new ArgumentException("args.library (or name/path) is required for tia.library.master_copy.delete.");
            }

            if (string.IsNullOrWhiteSpace(masterCopyName))
            {
                throw new ArgumentException("args.masterCopyName (or name) is required for tia.library.master_copy.delete.");
            }

            var gLib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance, tiaPortalType, libraryKey, out _);
            if (GetBoolProperty(gLib, "IsReadOnly")
                || GetBoolProperty(gLib, "IsWriteProtected"))
            {
                throw new InvalidOperationException("Global library is read-only or write-protected; cannot delete master copy.");
            }

            var mcRoot = GetProperty(gLib, "MasterCopyFolder");
            if (mcRoot == null)
            {
                throw new InvalidOperationException("Global library has no MasterCopyFolder.");
            }

            var searchRoot = (object)mcRoot;
            var tfp = (targetFolderPath ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(tfp) && tfp != "." && tfp != "/")
            {
                var resolved = ResolveMasterCopyUserFolderByPath(mcRoot, tfp);
                if (resolved == null)
                {
                    throw new InvalidOperationException("Master copy folder not found: " + tfp);
                }

                searchRoot = resolved;
            }

            var copy = FindMasterCopyInTree(searchRoot, masterCopyName.Trim());
            if (copy == null)
            {
                throw new InvalidOperationException("Master copy not in global library: " + masterCopyName);
            }

            if (!TiaOpennessProjectLibraryOperations.TryDeleteOpennessObject(copy, out var hint))
            {
                throw new InvalidOperationException("Delete not supported for " + copy.GetType().Name + ".");
            }

            return new
            {
                deleted = true,
                library = libraryKey.Trim(),
                masterCopyName = masterCopyName.Trim(),
                targetFolderPath = tfp,
                hint
            };
        }

        /// <summary>
        /// Puts a <see cref="Siemens.Engineering.HW.Device"/> from the project into
        /// <c>UserGlobalLibrary.MasterCopyFolder</c> as a new <c>MasterCopy</c> (Openness <c>MasterCopyComposition.Create</c>).
        /// </summary>
        public static object CreateGlobalLibraryMasterCopyFromProjectDevice(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string projectKey,
            string device,
            string targetFolderPath,
            string newName)
        {
            if (string.IsNullOrWhiteSpace(libraryKey))
            {
                throw new ArgumentException("args.library (or name/path) is required for tia.library.master_copy.create_from_device.");
            }

            if (string.IsNullOrWhiteSpace(projectKey))
            {
                throw new ArgumentException("args.path (open project) is required for tia.library.master_copy.create_from_device.");
            }

            if (string.IsNullOrWhiteSpace(device))
            {
                throw new ArgumentException("args.device is required for tia.library.master_copy.create_from_device.");
            }

            var gLib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            if (GetBoolProperty(gLib, "IsReadOnly")
                || GetBoolProperty(gLib, "IsWriteProtected"))
            {
                throw new InvalidOperationException("Global library is read-only or write-protected; cannot add master copy.");
            }

            var prj = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, device.Trim(), out var dev, out var dh))
            {
                throw new InvalidOperationException("Device not found: " + device + ". " + dh);
            }

            var mcRoot = GetProperty(gLib, "MasterCopyFolder");
            if (mcRoot == null)
            {
                throw new InvalidOperationException("Global library has no MasterCopyFolder.");
            }

            var targetFolder = (object)mcRoot;
            var tfp = (targetFolderPath ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(tfp) && tfp != "." && tfp != "/")
            {
                var resolved = ResolveMasterCopyUserFolderByPath(mcRoot, tfp);
                if (resolved == null)
                {
                    throw new InvalidOperationException("Target master copy folder not found: " + tfp);
                }

                targetFolder = resolved;
            }

            var mComp = GetProperty(targetFolder, "MasterCopies");
            if (mComp == null)
            {
                throw new InvalidOperationException("Target folder has no MasterCopies collection.");
            }

            var nn = (newName ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(nn) && nn != "_")
            {
                if (TiaOpennessProjectOperations.TryInvokeAny(
                        mComp, "Create", out var mcn, dev, nn))
                {
                    return new
                    {
                        created = true,
                        library = libraryKey.Trim(),
                        projectPath = projectKey.Trim(),
                        device = device.Trim(),
                        targetFolderPath = tfp,
                        newMasterCopy = new
                        {
                            name = TiaOpennessProjectOperations.GetStringProperty(mcn, "Name"),
                            kind = mcn?.GetType().Name
                        }
                    };
                }
            }

            var mCreate = mComp.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "Create" && x.GetParameters().Length == 1
                        && x.GetParameters()[0].ParameterType.IsInstanceOfType(dev));
            if (mCreate == null)
            {
                mCreate = mComp.GetType()
                    .GetMethod(
                        "Create",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { dev.GetType() },
                        null);
            }

            if (mCreate == null)
            {
                throw new InvalidOperationException(
                    "MasterCopyComposition.Create for " + dev.GetType().Name
                    + " not found; this device may not be a valid master copy source in this TIA version.");
            }

            var mc = mCreate.Invoke(mComp, new object[] { dev });
            return new
            {
                created = true,
                library = libraryKey.Trim(),
                projectPath = projectKey.Trim(),
                device = device.Trim(),
                targetFolderPath = tfp,
                newMasterCopy = new
                {
                    name = TiaOpennessProjectOperations.GetStringProperty(mc, "Name"),
                    kind = mc?.GetType().Name
                }
            };
        }

        public static object CleanUpGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string allTypes)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            var wantAll = allTypes == null
                || allTypes.Equals("true", StringComparison.OrdinalIgnoreCase)
                || allTypes.Equals("1", StringComparison.OrdinalIgnoreCase);
            if (!wantAll)
            {
                return new
                {
                    success = false,
                    message = "tia.library.cleanup: pass allTypes=true to run CleanUpLibrary for every LibraryType under the TypeFolder (optional safety gate)."
                };
            }

            var tRoot = GetProperty(lib, "TypeFolder");
            var allTypesList = new List<object>();
            CollectAllLibraryTypeSelections(tRoot, allTypesList);
            if (allTypesList.Count == 0)
            {
                return new { cleaned = false, message = "No LibraryType elements found to pass to CleanUpLibrary." };
            }

            var m = lib.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "CleanUpLibrary" && x.GetParameters().Length == 1);
            if (m == null)
            {
                throw new InvalidOperationException("UserGlobalLibrary.CleanUpLibrary not found on this TIA build.");
            }

            var libT = lib.GetType().Assembly.GetType("Siemens.Engineering.Library.Types.LibraryType", true);
            var listT = typeof(List<>).MakeGenericType(libT);
            var list = Activator.CreateInstance(listT);
            var add = listT.GetMethod("Add", new[] { libT });
            foreach (var o in allTypesList)
            {
                add.Invoke(list, new[] { o });
            }

            m.Invoke(lib, new object[] { list });
            return new
            {
                cleaned = true,
                selectionCount = allTypesList.Count,
                message = "CleanUpLibrary(IEnumerable) invoked for all types under the global TypeFolder."
            };
        }

        /// <summary>
        /// Harmonize project instances with types in an <b>open global</b> user library (<c>ILibrary.HarmonizeProject</c>).
        /// Per Siemens: when called on a global library, the project library is harmonized first, then the project.
        /// </summary>
        public static object HarmonizeOpenGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string globalLibraryKey,
            string projectKey,
            string harmonizeMode,
            string allTypesInLibrary,
            string typeNameList)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                globalLibraryKey,
                out _);
            return TiaOpennessProjectLibraryOperations.HarmonizeILibrary(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                lib,
                harmonizeMode,
                allTypesInLibrary,
                typeNameList);
        }

        private static void CollectAllLibraryTypeSelections(object typeFolder, List<object> bag)
        {
            if (typeFolder == null)
            {
                return;
            }

            if (TryGetCompositionItem(typeFolder, "Types", out var types) && types is IEnumerable e)
            {
                foreach (var t in e)
                {
                    if (t != null)
                    {
                        bag.Add(t);
                    }
                }
            }

            if (TryGetCompositionItem(typeFolder, "Folders", out var folders) && folders is IEnumerable fe)
            {
                foreach (var f in fe)
                {
                    CollectAllLibraryTypeSelections(f, bag);
                }
            }
        }

        /// <summary>Resolves a <c>LibraryTypeVersion</c> in an <b>open global</b> user library (by name/guid and version string).</summary>
        internal static object GetLibraryTypeVersionObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string typeName,
            string typeGuid,
            string version)
        {
            var t = ResolveLibraryTypeForNameOrGuid(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                typeName,
                typeGuid);
            if (t == null)
            {
                return null;
            }

            var comp = GetProperty(t, "Versions");
            if (!(comp is IEnumerable e))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(version) && Version.TryParse(version.Trim(), out var vParse))
            {
                return comp.GetType()
                    .GetMethod(
                        "Find",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { typeof(Version) },
                        null)
                    ?.Invoke(comp, new object[] { vParse });
            }

            foreach (var o in e)
            {
                if (o != null && GetBoolProperty(o, "IsDefault"))
                {
                    return o;
                }
            }

            return e.Cast<object>().FirstOrDefault();
        }

        private static object ResolveLibraryTypeForNameOrGuid(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string typeName,
            string typeGuid)
        {
            var lib = TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                tiaPortalInstance,
                tiaPortalType,
                libraryKey,
                out _);
            if (!string.IsNullOrWhiteSpace(typeGuid) && Guid.TryParse(typeGuid.Trim(), out var g))
            {
                if (TryInvokeFindGuid(lib, "FindType", g, out var t) && t != null)
                {
                    return t;
                }

                if (FindLibraryTypeByGuidInTree(GetProperty(lib, "TypeFolder"), g, out t))
                {
                    return t;
                }

                throw new InvalidOperationException("No LibraryType for typeGuid: " + typeGuid);
            }

            if (string.IsNullOrWhiteSpace(typeName))
            {
                throw new ArgumentException("Set args.typeName (or typeGuid) for the library type.");
            }

            var t2 = FindLibraryTypeByNameInTree(GetProperty(lib, "TypeFolder"), typeName.Trim());
            if (t2 == null)
            {
                throw new InvalidOperationException("Type not found: " + typeName);
            }

            return t2;
        }

        private static bool TryInvokeFindGuid(object lib, string methodName, Guid g, out object o)
        {
            o = null;
            if (lib == null)
            {
                return false;
            }

            var m = lib.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(Guid) },
                null);
            if (m == null)
            {
                return false;
            }

            o = m.Invoke(lib, new object[] { g });
            return o != null;
        }

        private static bool FindLibraryTypeByGuidInTree(object typeFolder, Guid g, out object t)
        {
            t = null;
            if (typeFolder == null)
            {
                return false;
            }

            if (TryGetCompositionItem(typeFolder, "Types", out var types) && types is IEnumerable e)
            {
                foreach (var o in e)
                {
                    if (o is null)
                    {
                        continue;
                    }

                    if (GetGuidProperty(o, "Guid") == g)
                    {
                        t = o;
                        return true;
                    }
                }
            }

            if (TryGetCompositionItem(typeFolder, "Folders", out var folders) && folders is IEnumerable f)
            {
                foreach (var sub in f)
                {
                    if (FindLibraryTypeByGuidInTree(sub, g, out t))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool FindLibraryTypeVersionByGuidInTree(object typeFolder, Guid g, out object v)
        {
            v = null;
            if (typeFolder == null)
            {
                return false;
            }

            if (TryGetCompositionItem(typeFolder, "Types", out var types) && types is IEnumerable e)
            {
                foreach (var t in e)
                {
                    var comp = t == null ? null : GetProperty(t, "Versions");
                    if (comp is IEnumerable vEnum)
                    {
                        foreach (var o in vEnum)
                        {
                            if (o != null && GetGuidProperty(o, "Guid") == g)
                            {
                                v = o;
                                return true;
                            }
                        }
                    }
                }
            }

            if (TryGetCompositionItem(typeFolder, "Folders", out var folders) && folders is IEnumerable f2)
            {
                foreach (var sub in f2)
                {
                    if (FindLibraryTypeVersionByGuidInTree(sub, g, out v))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static object FindLibraryTypeByNameInTree(object typeFolder, string name)
        {
            if (typeFolder == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            if (TryGetCompositionItem(typeFolder, "Types", out var types))
            {
                var findM = types.GetType().GetMethod(
                    "Find",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                var t = findM?.Invoke(types, new object[] { name });
                if (t != null)
                {
                    return t;
                }
            }

            if (TryGetCompositionItem(typeFolder, "Folders", out var folders) && folders is IEnumerable f)
            {
                foreach (var sub in f)
                {
                    var t2 = FindLibraryTypeByNameInTree(sub, name);
                    if (t2 != null)
                    {
                        return t2;
                    }
                }
            }

            return null;
        }

        private static object ResolveTypeUserFolderByPath(object typeFolderRoot, string rel)
        {
            if (typeFolderRoot == null || string.IsNullOrEmpty(rel))
            {
                return null;
            }

            var parts = rel.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return null;
            }

            object cur = typeFolderRoot;
            foreach (var part in parts)
            {
                if (TryGetCompositionItem(cur, "Folders", out var f) && f is IEnumerable e)
                {
                    object found = null;
                    foreach (var s in e)
                    {
                        if (TiaOpennessProjectOperations.GetStringProperty(s, "Name") == part)
                        {
                            found = s;
                            break;
                        }
                    }

                    if (found == null)
                    {
                        return null;
                    }

                    cur = found;
                }
                else
                {
                    return null;
                }
            }

            return cur;
        }

        private static object FindMasterCopyInTree(object root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (TryGetCompositionItem(root, "MasterCopies", out var mc) && mc != null)
            {
                var mFind = mc.GetType().GetMethod(
                    "Find",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                var t = mFind?.Invoke(mc, new object[] { name });
                if (t != null)
                {
                    return t;
                }
            }

            if (TryGetCompositionItem(root, "Folders", out var folders) && folders is IEnumerable e)
            {
                foreach (var s in e)
                {
                    var t2 = FindMasterCopyInTree(s, name);
                    if (t2 != null)
                    {
                        return t2;
                    }
                }
            }

            return null;
        }

        private static object ResolveMasterCopyUserFolderByPath(object mcRoot, string rel)
        {
            if (mcRoot == null || string.IsNullOrEmpty(rel))
            {
                return null;
            }

            return ResolveTypeUserFolderByPath(mcRoot, rel);
        }

        private static object SummarizeLibraryType(object t, string folderPath)
        {
            if (t == null)
            {
                return null;
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(t, "Name"),
                typeNamespace = TiaOpennessProjectOperations.GetStringProperty(t, "Namespace"),
                guid = GetGuidProperty(t, "Guid")?.ToString("D", CultureInfo.InvariantCulture),
                folderPath,
                doNotUse = GetBoolProperty(t, "DoNotUse"),
                author = TiaOpennessProjectOperations.GetStringProperty(t, "Author")
            };
        }

        private static object SummarizeLibraryTypeVersion(object v, int index)
        {
            if (v == null)
            {
                return null;
            }

            var typeObj = GetProperty(v, "TypeObject");
            return new
            {
                index,
                typeName = TiaOpennessProjectOperations.GetStringProperty(typeObj, "Name"),
                versionNumber = FormatVersionValue(GetProperty(v, "VersionNumber")),
                isDefault = GetBoolProperty(v, "IsDefault"),
                author = TiaOpennessProjectOperations.GetStringProperty(v, "Author"),
                guid = GetGuidProperty(v, "Guid")?.ToString("D", CultureInfo.InvariantCulture),
                state = GetProperty(v, "State")?.ToString(),
                modifiedDate = GetNullableDateTimeString(v, "ModifiedDate")
            };
        }

        private static Guid? GetGuidProperty(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            var v = p?.GetValue(o, null);
            return v is Guid g
                ? g
                : null;
        }

        private static string FormatVersionValue(object o)
        {
            if (o == null)
            {
                return null;
            }

            return o is Version v
                ? v.ToString()
                : o.ToString();
        }

        private static string FormatLanguageHint(object lang)
        {
            if (lang == null)
            {
                return null;
            }

            var c = GetProperty(lang, "Culture");
            return c?.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(c, null) as string;
        }

        private static long? GetNullableLongProperty(object o, string p)
        {
            if (o == null)
            {
                return null;
            }

            var pr = o.GetType().GetProperty(p, BindingFlags.Instance | BindingFlags.Public);
            if (pr == null)
            {
                return null;
            }

            var v = pr.GetValue(o, null);
            if (v is long l)
            {
                return l;
            }

            if (v is int i)
            {
                return i;
            }

            return null;
        }

        private static string GetNullableDateTimeString(object o, string p)
        {
            if (o == null)
            {
                return null;
            }

            var pr = o.GetType().GetProperty(p, BindingFlags.Instance | BindingFlags.Public);
            if (pr == null)
            {
                return null;
            }

            var v = pr.GetValue(o, null);
            return v is DateTime d ? d.ToString("o", CultureInfo.InvariantCulture) : v?.ToString();
        }

        private static Type ResolveSiemensEngineeringType(
            string fullName,
            Type tiaPortalType,
            object anyOpennessObject)
        {
            var t = tiaPortalType?.Assembly.GetType(fullName, false, false);
            if (t != null)
            {
                return t;
            }

            if (anyOpennessObject != null)
            {
                t = anyOpennessObject.GetType().Assembly.GetType(fullName, false, false);
            }

            return t;
        }

        private static object GetProperty(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            return o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(o, null);
        }

        private static bool GetBoolProperty(object o, string name)
        {
            if (o == null)
            {
                return false;
            }

            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            var v = p?.GetValue(o, null);
            return v is bool b && b;
        }

        private static bool TryGetCompositionItem(object folderObj, string name, out object comp)
        {
            comp = GetProperty(folderObj, name);
            return comp != null;
        }

        private static void ListTypeUserFoldersRecursive(
            object folder,
            string rootName,
            List<string> path,
            List<object> items,
            string entryKind)
        {
            if (folder == null)
            {
                return;
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(folder, "Name");
            if (!string.IsNullOrEmpty(name))
            {
                path = new List<string>(path) { name };
            }

            items.Add(
                new
                {
                    kind = entryKind,
                    name = name ?? rootName,
                    fullPath = string.Join("/", path),
                });

            if (TryGetCompositionItem(folder, "Folders", out var folders) && folders is IEnumerable e)
            {
                foreach (var f in e)
                {
                    ListTypeUserFoldersRecursive(
                        f,
                        rootName,
                        path,
                        items,
                        "typeFolder");
                }
            }
        }

        private static void ListMasterCopyUserFoldersRecursive(
            object folder,
            string rootName,
            List<string> path,
            List<object> items,
            string entryKind)
        {
            if (folder == null)
            {
                return;
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(folder, "Name");
            if (!string.IsNullOrEmpty(name))
            {
                path = new List<string>(path) { name };
            }

            items.Add(
                new
                {
                    kind = entryKind,
                    name = name ?? rootName,
                    fullPath = string.Join("/", path),
                });

            if (TryGetCompositionItem(folder, "Folders", out var folders) && folders is IEnumerable e)
            {
                foreach (var f in e)
                {
                    ListMasterCopyUserFoldersRecursive(
                        f,
                        rootName,
                        path,
                        items,
                        "masterCopyFolder");
                }
            }
        }
    }
}
