// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Openness: global (user) libraries on <c>TiaPortal.GlobalLibraries</c> (Siemens.Engineering
    /// manual, Functions on libraries). All access via reflection on the installed API.
    /// </summary>
    internal static class TiaOpennessGlobalLibraryOperations
    {
        private const string OpenModeTypeFullName = "Siemens.Engineering.OpenMode";
        private const string UserGlobalLibraryTypeFullName = "Siemens.Engineering.Library.UserGlobalLibrary";

        public static object ListOpenGlobalLibraries(object tiaPortalInstance, Type tiaPortalType)
        {
            var composition = GetGlobalLibrariesComposition(tiaPortalInstance, tiaPortalType);
            var openItems = new List<object>();
            var index = 0;
            foreach (var lib in EnumerateComposition(composition))
            {
                if (!TryGetOpenGlobalLibraryListRow(lib, out var name, out var path, out var isReadOnly, out var isModified, out var author))
                {
                    continue;
                }

                openItems.Add(
                    new
                    {
                        index,
                        name,
                        path,
                        isReadOnly,
                        isModified,
                        author
                    });
                index++;
            }

            var infoItems = TryGetGlobalLibraryInfosList(composition);
            return new
            {
                count = openItems.Count,
                items = openItems,
                infoItems = infoItems ?? (object)Array.Empty<object>(),
                infoCount = infoItems?.Count ?? 0,
                summary = openItems.Count == 0
                    ? "No open global libraries in portal session (0)."
                    : "Open global libraries: " + openItems.Count
            };
        }

        public static object OpenGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryFilePath,
            bool useOpenWithUpgrade,
            string openModeHint)
        {
            var full = TiaMcpPathGuard.EnsureFileExists(libraryFilePath, "global library");
            var fileInfo = new FileInfo(full);
            var composition = GetGlobalLibrariesComposition(tiaPortalInstance, tiaPortalType);
            var compositionType = composition.GetType();

            if (useOpenWithUpgrade)
            {
                // GlobalLibraries.OpenWithUpgrade(FileInfo) has no OpenMode: the upgraded library is always opened writable.
                if (string.Equals(ResolveGlobalLibraryOpenModeValue(tiaPortalType, openModeHint)?.ToString(), "ReadOnly", StringComparison.Ordinal))
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "openMode ReadOnly cannot be combined with upgrade: Openness OpenWithUpgrade(FileInfo) takes no OpenMode and opens the upgraded library writable. Nothing was opened.",
                        "Open with upgrade: true and openMode ReadWrite (or omit openMode), or open a library of the current version with openMode ReadOnly.");
                }

                var m = compositionType.GetMethod(
                    "OpenWithUpgrade",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(FileInfo) },
                    null);
                if (m != null)
                {
                    var result = m.Invoke(composition, new object[] { fileInfo });
                    return new
                    {
                        opened = true,
                        path = full,
                        usedUpgrade = true,
                        kind = result?.GetType().Name
                    };
                }
            }

            var openModeType = ResolveSiemensEnumType(
                tiaPortalType.Assembly,
                OpenModeTypeFullName,
                tiaPortalType.Assembly);
            if (openModeType == null)
            {
                throw new InvalidOperationException("Siemens.Engineering.OpenMode type not found for GlobalLibraries.Open.");
            }

            var open = compositionType.GetMethod(
                "Open",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(FileInfo), openModeType },
                null);
            if (open == null)
            {
                throw new InvalidOperationException("GlobalLibraries.Open(FileInfo, OpenMode) not found.");
            }

            var mode = ResolveGlobalLibraryOpenModeValue(tiaPortalType, openModeHint);
            var opened = open.Invoke(composition, new object[] { fileInfo, mode });
            return new
            {
                opened = true,
                path = full,
                usedUpgrade = false,
                openMode = mode?.ToString(),
                kind = opened?.GetType().Name
            };
        }

        public static object CreateGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string targetDirectory,
            string libraryName,
            string author,
            string comment)
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("args.directory is required for tia.library.create.", nameof(targetDirectory));
            }

            if (string.IsNullOrWhiteSpace(libraryName))
            {
                throw new ArgumentException("args.name is required for tia.library.create.", nameof(libraryName));
            }

            var directoryInfo = new DirectoryInfo(Path.GetFullPath(targetDirectory));
            if (!directoryInfo.Exists)
            {
                directoryInfo.Create();
            }

            var composition = GetGlobalLibrariesComposition(tiaPortalInstance, tiaPortalType);
            if (!TryInvokeCreateOnComposition(composition, directoryInfo, libraryName.Trim(), author, comment, out var created, out var createDiag))
            {
                throw new InvalidOperationException(
                    "GlobalLibraries.Create could not be invoked. Diagnostics: " + createDiag);
            }

            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? libraryName.Trim(),
                path = GetFilePathProperty(created, "Path") ?? targetDirectory,
                createDiag,
                kind = created?.GetType().Name
            };
        }

        public static object SaveGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey)
        {
            var lib = ResolveOpenGlobalLibrary(tiaPortalInstance, tiaPortalType, libraryKey, out _);
            var save = lib.GetType().GetMethod("Save", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (save == null)
            {
                throw new InvalidOperationException("Library object has no public parameterless Save().");
            }

            save.Invoke(lib, null);
            return new
            {
                saved = true,
                name = TiaOpennessProjectOperations.GetStringProperty(lib, "Name"),
                path = GetFilePathProperty(lib, "Path")
            };
        }

        public static object CloseGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey)
        {
            if (string.IsNullOrWhiteSpace(libraryKey))
            {
                throw new ArgumentException("Set args.library, args.path, or args.name to select an open global library.", nameof(libraryKey));
            }

            if (CountReadableOpenGlobalLibraries(tiaPortalInstance, tiaPortalType) == 0)
            {
                return new
                {
                    closed = true,
                    alreadyClosed = true,
                    name = libraryKey.Trim(),
                    path = (string)null,
                    noOpenUserLibraries = true
                };
            }

            var lib = ResolveOpenGlobalLibrary(tiaPortalInstance, tiaPortalType, libraryKey, out _);
            TrySnapshotGlobalLibraryNamePath(lib, out var nameT, out var pathT);
            var close = lib.GetType().GetMethod("Close", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (close == null)
            {
                throw new InvalidOperationException("Library object has no public parameterless Close().");
            }

            try
            {
                close.Invoke(lib, null);
            }
            catch (TargetInvocationException ex) when (IsGlobalLibraryRedundantCloseException(ex))
            {
                return new
                {
                    closed = true,
                    alreadyClosed = true,
                    name = nameT ?? libraryKey.Trim(),
                    path = pathT
                };
            }

            return new
            {
                closed = true,
                alreadyClosed = false,
                name = nameT ?? TiaOpennessProjectOperations.GetStringProperty(lib, "Name"),
                path = pathT ?? GetFilePathProperty(lib, "Path")
            };
        }

        public static object ArchiveGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            string targetDirectory,
            string targetName,
            string archivationModeHint)
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("args.archiveDirectory is required (directory for archive output).", nameof(targetDirectory));
            }

            var lib = ResolveOpenGlobalLibrary(tiaPortalInstance, tiaPortalType, libraryKey, out _);
            var libraryFilePath = GetFilePathProperty(lib, "Path");

            if (string.IsNullOrWhiteSpace(targetName))
            {
                var n = TiaOpennessProjectOperations.GetStringProperty(lib, "Name");
                var baseName = string.IsNullOrWhiteSpace(n) ? "LibraryArchive" : n;
                targetName = baseName;
            }
            else
            {
                targetName = targetName.Trim();
            }

            // Openness: second parameter is the archive file *name* in the directory (incl. extension, e.g. .zal21).
            targetName = Path.GetFileName(targetName);
            if (string.IsNullOrWhiteSpace(targetName))
            {
                throw new ArgumentException("args.archiveName resolved to an empty file name.");
            }

            // V21: archivation enum may live in a different assembly than UserGlobalLibrary; prefer signature on the instance type.
            if (!TryResolveUserGlobalLibraryArchiveMethod(lib, out var archive, out var modeType))
            {
                throw new InvalidOperationException(
                    "UserGlobalLibrary.Archive(DirectoryInfo, string, <LibraryArchivationMode>) not found.");
            }

            var modeValue = ParseOrDefaultLibraryArchivationMode(modeType, archivationModeHint);
            var compressed = TiaMcpGlobalLibraryArchiveName.IsCompressedArchivationMode(modeValue.ToString());
            targetName = TiaMcpGlobalLibraryArchiveName.NormalizeForArchiveOutput(targetName, libraryFilePath, modeValue.ToString());
            var targetDir = new DirectoryInfo(Path.GetFullPath(targetDirectory));
            if (targetDir.Parent != null && !targetDir.Parent.Exists)
            {
                throw new DirectoryNotFoundException("Parent of archive directory does not exist: " + targetDir.FullName);
            }

            if (!targetDir.Exists)
            {
                targetDir.Create();
            }

            var entriesBefore = new HashSet<string>(
                targetDir.EnumerateFileSystemInfos().Select(e => e.FullName),
                StringComparer.OrdinalIgnoreCase);

            try
            {
                archive.Invoke(lib, new object[] { targetDir, targetName, modeValue });
            }
            catch (TargetInvocationException ex)
            {
                var inner = ex.InnerException;
                throw new InvalidOperationException(
                    "Global library Archive failed: " + (inner?.Message ?? ex.Message), inner);
            }

            // None and DiscardRestorableData write no zip and TIA picks the file extension, so report what was actually created.
            targetDir.Refresh();
            var created = targetDir.EnumerateFileSystemInfos()
                .Select(e => e.FullName)
                .Where(p => !entriesBefore.Contains(p))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var zipPath = Path.Combine(targetDir.FullName, targetName);
            return new
            {
                archived = true,
                archiveDirectory = targetDir.FullName,
                archiveName = targetName,
                path = compressed ? zipPath : (created.Count == 1 ? created[0] : null),
                createdEntries = created,
                archivationMode = modeValue.ToString(),
                retrievable = compressed,
                note = compressed
                    ? null
                    : "Mode " + modeValue + " creates no .zal archive (TIA decides the file extension) and cannot be retrieved with TiaLibrary(retrieve)."
            };
        }

        public static object RetrieveGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string archiveFilePath,
            string targetDirectory,
            string openModeHint,
            bool useRetrieveWithUpgrade)
        {
            if (string.IsNullOrWhiteSpace(archiveFilePath) || !File.Exists(archiveFilePath))
            {
                throw new FileNotFoundException("args.archivePath must be an existing archive file (.zal*).", archiveFilePath);
            }

            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("args.targetDirectory is required for tia.library.retrieve.", nameof(targetDirectory));
            }

            var archiveFile = new FileInfo(Path.GetFullPath(archiveFilePath));
            var destDir = new DirectoryInfo(Path.GetFullPath(targetDirectory));

            TiaMcpArchiveRetrieveGuard.EnsureNativeRetrieveTargetAvailable(
                destDir.FullName,
                archiveFile.FullName,
                TiaArchiveObjectKind.Library);
            var archiveObjectName = TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                archiveFile.FullName,
                TiaArchiveObjectKind.Library);
            var expectedFilePath = TiaMcpArchiveRetrieveGuard.GetExpectedNativeRetrievedFilePath(
                destDir.FullName,
                archiveFile.FullName,
                TiaArchiveObjectKind.Library);

            if (!destDir.Exists)
            {
                destDir.Create();
            }

            var composition = GetGlobalLibrariesComposition(tiaPortalInstance, tiaPortalType);
            var openMode = ResolveRetrieveOpenModeValue(tiaPortalType, openModeHint);
            var restored = InvokeRetrieveGlobalLibrary(
                composition,
                archiveFile,
                destDir,
                openMode,
                useRetrieveWithUpgrade);
            TiaMcpArchiveRetrieveGuard.WaitForPostRetrieveSettle();
            TiaMcpArchiveRetrieveGuard.EnsureRetrievedFileExists(
                destDir.FullName,
                archiveFile.FullName,
                TiaArchiveObjectKind.Library,
                useNativePath: true);

            var restoredPath = GetFilePathProperty(restored, "Path");
            if (string.IsNullOrWhiteSpace(restoredPath))
            {
                restoredPath = expectedFilePath;
            }

            var restoredName = TiaOpennessProjectOperations.GetStringProperty(restored, "Name") ?? archiveObjectName;

            return new
            {
                retrieved = true,
                archivePath = archiveFile.FullName,
                targetDirectory = destDir.FullName,
                name = restoredName,
                expectedFilePath,
                usedUpgrade = useRetrieveWithUpgrade,
                openMode = openMode?.ToString(),
                kind = restored?.GetType().Name,
                opened = true,
                path = restoredPath
            };
        }

        private static object InvokeRetrieveGlobalLibrary(
            object globalLibrariesComposition,
            FileInfo archiveFile,
            DirectoryInfo targetDirectory,
            object openMode,
            bool useRetrieveWithUpgrade)
        {
            if (useRetrieveWithUpgrade
                && TiaOpennessProjectOperations.TryInvokeAny(
                    globalLibrariesComposition,
                    "RetrieveWithUpgrade",
                    out var upgraded,
                    archiveFile,
                    targetDirectory,
                    openMode))
            {
                return upgraded;
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(
                globalLibrariesComposition,
                "Retrieve",
                out var retrieved,
                archiveFile,
                targetDirectory,
                openMode))
            {
                return retrieved;
            }

            throw new InvalidOperationException(
                "GlobalLibraries.Retrieve / RetrieveWithUpgrade not found on this TIA build.");
        }

        internal static object GetGlobalLibrariesComposition(object tiaPortalInstance, Type tiaPortalType)
        {
            var p = tiaPortalType.GetProperty("GlobalLibraries", BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                throw new InvalidOperationException("TiaPortal.GlobalLibraries not found (requires Siemens.Engineering with library API).");
            }

            return p.GetValue(tiaPortalInstance, null)
                ?? throw new InvalidOperationException("TiaPortal.GlobalLibraries returned null.");
        }

        internal static object ResolveOpenGlobalLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string libraryKey,
            out int matchIndex)
        {
            matchIndex = -1;
            if (string.IsNullOrWhiteSpace(libraryKey))
            {
                throw new ArgumentException("Set args.library, args.path, or args.name to select an open global library.", nameof(libraryKey));
            }

            var key = libraryKey.Trim();
            TiaMcpPathGuard.EnsureOpenKeyFileExistsIfPathLike(key, "global library");
            var wantPath = TiaMcpPathGuard.TryGetFullPathIfFileExists(key);
            var list = new List<object>();
            var composition = GetGlobalLibrariesComposition(tiaPortalInstance, tiaPortalType);
            foreach (var lib in EnumerateComposition(composition))
            {
                list.Add(lib);
            }

            for (var i = 0; i < list.Count; i++)
            {
                if (!TryReadGlobalLibraryNameAndPath(list[i], out var n, out var path))
                {
                    continue;
                }

                if (wantPath != null && path != null
                    && string.Equals(Path.GetFullPath(path), wantPath, StringComparison.OrdinalIgnoreCase))
                {
                    matchIndex = i;
                    return list[i];
                }

                if (n != null && n.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    matchIndex = i;
                    return list[i];
                }

                if (i.ToString() == key)
                {
                    matchIndex = i;
                    return list[i];
                }
            }

            // No fallback to "the only open library": GlobalLibraries also lists libraries opened in the UI, so a mistyped or
            // stale key would otherwise close, clean up or update a different library.
            var open = list
                .Select((lib, i) => TryReadGlobalLibraryNameAndPath(lib, out var n, out var p) ? i + ": " + (n ?? "?") + (p == null ? string.Empty : " (" + p + ")") : null)
                .Where(s => s != null)
                .ToList();
            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "No open global library matches key '" + libraryKey + "'. Nothing was changed.",
                open.Count == 0
                    ? "No global library is open; open one with TiaLibrary(open)."
                    : "Open global libraries (index: name (path)): " + string.Join("; ", open) + ". Pass the name, the file path or the index as library.");
        }

        private static IEnumerable EnumerateComposition(object composition)
        {
            if (composition is IEnumerable e)
            {
                foreach (var o in e)
                {
                    yield return o;
                }
            }
        }

        private static int CountReadableOpenGlobalLibraries(object tiaPortalInstance, Type tiaPortalType)
        {
            var composition = GetGlobalLibrariesComposition(tiaPortalInstance, tiaPortalType);
            var n = 0;
            foreach (var lib in EnumerateComposition(composition))
            {
                if (TryReadGlobalLibraryNameAndPath(lib, out _, out _))
                {
                    n++;
                }
            }

            return n;
        }

        private static bool TryReadGlobalLibraryNameAndPath(object lib, out string name, out string path)
        {
            name = null;
            path = null;
            if (lib == null)
            {
                return false;
            }

            try
            {
                path = GetFilePathProperty(lib, "Path");
                name = TiaOpennessProjectOperations.GetStringProperty(lib, "Name");
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetOpenGlobalLibraryListRow(
            object lib,
            out string name,
            out string path,
            out bool isReadOnly,
            out bool isModified,
            out string author)
        {
            name = null;
            path = null;
            author = null;
            isReadOnly = false;
            isModified = false;
            if (lib == null)
            {
                return false;
            }

            try
            {
                name = TiaOpennessProjectOperations.GetStringProperty(lib, "Name");
                path = GetFilePathProperty(lib, "Path");
                isReadOnly = GetBoolProperty(lib, "IsReadOnly");
                isModified = GetBoolProperty(lib, "IsModified");
                author = TiaOpennessProjectOperations.GetStringProperty(lib, "Author");
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsGlobalLibraryRedundantCloseException(TargetInvocationException ex)
        {
            for (var c = ex.InnerException; c != null; c = c.InnerException)
            {
                var t = c.GetType().Name;
                if (t.IndexOf("Disposed", StringComparison.Ordinal) >= 0)
                {
                    return true;
                }

                var m = c.Message ?? string.Empty;
                if (m.IndexOf("disposed", StringComparison.OrdinalIgnoreCase) >= 0
                    && m.IndexOf("not possible", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                if (m.IndexOf("was closed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void TrySnapshotGlobalLibraryNamePath(object lib, out string name, out string path)
        {
            name = null;
            path = null;
            if (lib == null)
            {
                return;
            }

            try
            {
                name = TiaOpennessProjectOperations.GetStringProperty(lib, "Name");
                path = GetFilePathProperty(lib, "Path");
            }
            catch
            {
                // Best-effort before close; TIA can already report disposed.
            }
        }

        private static List<object> TryGetGlobalLibraryInfosList(object composition)
        {
            try
            {
                var m = composition
                    .GetType()
                    .GetMethod("GetGlobalLibraryInfos", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (m == null)
                {
                    return null;
                }

                var raw = m.Invoke(composition, null);
                if (raw is not IEnumerable e)
                {
                    return new List<object>();
                }

                var list = new List<object>();
                foreach (var o in e)
                {
                    list.Add(
                        new
                        {
                            name = TiaOpennessProjectOperations.GetStringProperty(o, "Name"),
                            path = GetFilePathProperty(o, "Path"),
                            isOpen = GetBoolProperty(o, "IsOpen"),
                            isReadOnly = GetBoolProperty(o, "IsReadOnly"),
                            libraryType = o?.GetType().GetProperty("LibraryType", BindingFlags.Instance | BindingFlags.Public)
                                ?.GetValue(o, null)
                                ?.ToString()
                        });
                }

                return list;
            }
            catch
            {
                return new List<object>();
            }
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

        internal static string GetFilePathProperty(object o, string property)
        {
            if (o == null)
            {
                return null;
            }

            var p = o.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public);
            var v = p?.GetValue(o, null);
            if (v is FileInfo fi)
            {
                return fi.FullName;
            }

            return v is string s ? s : v?.ToString();
        }

        /// <summary>
        /// TIA V21+ may expose <c>Create&lt;T&gt;(DirectoryInfo, string)</c> only; close the generic on
        /// <see cref="UserGlobalLibraryTypeFullName"/> and invoke.
        /// </summary>
        private static bool TryGenericCreateUserGlobalLibrary(
            object composition,
            List<MethodInfo> allCreate,
            DirectoryInfo targetDirectory,
            string libraryName,
            out object created,
            List<string> lastErrors)
        {
            created = null;
            var fallbackT = ResolveUserGlobalLibraryType(composition);

            foreach (var m in allCreate)
            {
                if (!m.IsGenericMethodDefinition)
                {
                    continue;
                }

                var genParams = m.GetGenericArguments();
                if (genParams.Length != 1)
                {
                    continue;
                }

                var typeArg = ResolveTypeArgumentForGenericCreate(
                    genParams[0],
                    composition,
                    fallbackT);
                if (typeArg == null)
                {
                    continue;
                }

                MethodInfo concrete;
                try
                {
                    concrete = m.MakeGenericMethod(typeArg);
                }
                catch (Exception ex)
                {
                    if (lastErrors != null && lastErrors.Count < 5)
                    {
                        lastErrors.Add("MakeGenericMethod: " + ex.Message);
                    }

                    continue;
                }

                if (concrete.ContainsGenericParameters)
                {
                    continue;
                }

                var ps = concrete.GetParameters();
                if (ps.Length == 2
                    && ps[0].ParameterType == typeof(DirectoryInfo)
                    && ps[1].ParameterType == typeof(string))
                {
                    try
                    {
                        created = concrete.Invoke(
                            composition,
                            new object[] { targetDirectory, libraryName });
                        if (created != null)
                        {
                            return true;
                        }
                    }
                    catch (TargetInvocationException ex)
                    {
                        if (lastErrors != null && lastErrors.Count < 5)
                        {
                            lastErrors.Add("Create<T>(DirectoryInfo, string): " + (ex.InnerException?.Message ?? ex.Message));
                        }
                    }
                    catch (Exception ex)
                    {
                        if (lastErrors != null && lastErrors.Count < 5)
                        {
                            lastErrors.Add("Create<T>(DirectoryInfo, string): " + ex.Message);
                        }
                    }
                }
            }

            return false;
        }

        private static Type ResolveTypeArgumentForGenericCreate(
            Type genericTypeParameter,
            object composition,
            Type userGlobalLibraryType)
        {
            if (genericTypeParameter is null)
            {
                return null;
            }

            if (!genericTypeParameter.IsGenericParameter)
            {
                return genericTypeParameter;
            }

            // Prefer a concrete class or interface constraint (Openness: T is often the library class).
            foreach (var c in genericTypeParameter.GetGenericParameterConstraints())
            {
                if (c is { IsClass: true, IsInterface: false, IsValueType: false, IsGenericTypeDefinition: false } && c != typeof(object) && c != typeof(ValueType))
                {
                    return c;
                }
            }

            foreach (var c in genericTypeParameter.GetGenericParameterConstraints())
            {
                if (c is { IsInterface: true, IsGenericType: false, IsGenericTypeDefinition: false })
                {
                    return c;
                }
            }

            return userGlobalLibraryType;
        }

        private static Type ResolveUserGlobalLibraryType(object composition)
        {
            if (composition == null)
            {
                return null;
            }

            var a = composition.GetType().Assembly;
            var t = a.GetType(UserGlobalLibraryTypeFullName, false, false);
            if (t != null)
            {
                return t;
            }

            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (string.IsNullOrEmpty(asm.FullName) || asm.FullName.IndexOf("Siemens", StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    t = asm.GetType(UserGlobalLibraryTypeFullName, false, false);
                    if (t != null)
                    {
                        return t;
                    }
                }
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is System.IO.FileLoadException || ex is BadImageFormatException)
            {
                // An assembly that cannot be inspected (dynamic or not loadable) holds no Openness type.
            }

            return null;
        }

        private static bool TryInvokeCreateOnComposition(
            object composition,
            DirectoryInfo targetDirectory,
            string libraryName,
            string author,
            string comment,
            out object created,
            out string createDiag)
        {
            createDiag = null;
            created = null;
            var t = composition.GetType();
            var allCreate = t.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => string.Equals(m.Name, "Create", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (allCreate.Count == 0)
            {
                createDiag = "no Create on GlobalLibraryComposition (type: " + t.FullName + ")";
                return false;
            }

            var lastErrors = new List<string>(8);

            if (TryGenericCreateUserGlobalLibrary(
                composition,
                allCreate,
                targetDirectory,
                libraryName,
                out created,
                lastErrors))
            {
                createDiag = "Create<TUserGlobalLibrary>(DirectoryInfo, name)";
                return true;
            }

            var createMethods = allCreate.Where(m => !m.IsGenericMethodDefinition).ToList();

            // Documented: Create(DirectoryInfo, string) — try first (non-generic).
            if (TryCreateSignature(
                composition,
                createMethods,
                new object[] { targetDirectory, libraryName },
                out created,
                lastErrors))
            {
                createDiag = "Create(DirectoryInfo, name)";
                return true;
            }

            if (!string.IsNullOrWhiteSpace(author))
            {
                if (TryCreateSignature(
                    composition,
                    createMethods,
                    new object[] { targetDirectory, author, libraryName },
                    out created,
                    lastErrors))
                {
                    createDiag = "Create(DirectoryInfo, author, name)";
                    return true;
                }

                if (TryCreateSignature(
                    composition,
                    createMethods,
                    new object[] { targetDirectory, libraryName, author },
                    out created,
                    lastErrors))
                {
                    createDiag = "Create(DirectoryInfo, name, author)";
                    return true;
                }
            }

            if (!string.IsNullOrWhiteSpace(author) && !string.IsNullOrWhiteSpace(comment))
            {
                if (TryCreateSignature(
                    composition,
                    createMethods,
                    new object[] { targetDirectory, author, libraryName, comment },
                    out created,
                    lastErrors))
                {
                    createDiag = "Create(DirectoryInfo, author, name, comment)";
                    return true;
                }

                if (TryCreateSignature(
                    composition,
                    createMethods,
                    new object[] { targetDirectory, libraryName, author, comment },
                    out created,
                    lastErrors))
                {
                    createDiag = "Create(DirectoryInfo, name, author, comment)";
                    return true;
                }
            }

            // e.g. Create(string, DirectoryInfo) or (string, string) per Openness variant
            if (TryHeuristicCreateInvocations(
                composition,
                createMethods,
                targetDirectory,
                libraryName,
                author,
                comment,
                out created,
                lastErrors))
            {
                createDiag = "Create (heuristic binding)";
                return true;
            }

            var errorTail = lastErrors.Count > 0
                ? " | last invoke(s): " + string.Join(" | ", lastErrors)
                : string.Empty;
            createDiag = "no matching Create signature succeeded" + errorTail;
            return false;
        }

        /// <summary>
        /// Tries all public <c>Create</c> overloads, filling parameters by type (e.g. string path vs <see cref="DirectoryInfo"/>).
        /// </summary>
        private static bool TryHeuristicCreateInvocations(
            object composition,
            List<MethodInfo> createMethods,
            DirectoryInfo targetDirectory,
            string libraryName,
            string author,
            string comment,
            out object created,
            ICollection<string> lastErrors)
        {
            created = null;
            var dir = targetDirectory ?? new DirectoryInfo(".");
            var name = libraryName ?? string.Empty;
            var fullPath = dir.FullName;
            var auth = author ?? string.Empty;
            var cmt = comment ?? string.Empty;

            foreach (var m in createMethods
                .OrderBy(x => x.GetParameters().Length)
                .ThenBy(x => x.GetParameters().Count(p => p.ParameterType == typeof(string))))
            {
                if (!TryBuildHeuristicCreateArgs(
                    m,
                    dir,
                    name,
                    auth,
                    cmt,
                    fullPath,
                    out var args))
                {
                    continue;
                }

                try
                {
                    var r = m.Invoke(composition, args);
                    if (r != null)
                    {
                        created = r;
                        return true;
                    }
                }
                catch (TargetInvocationException ex)
                {
                    if (lastErrors != null)
                    {
                        var msg = m.Name + ": " + (ex.InnerException?.Message ?? ex.Message);
                        if (lastErrors is List<string> l && l.Count < 5)
                        {
                            l.Add(msg);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (lastErrors != null)
                    {
                        var msg = m.Name + ": " + ex.Message;
                        if (lastErrors is List<string> l2 && l2.Count < 5)
                        {
                            l2.Add(msg);
                        }
                    }
                }
            }

            return false;
        }

        private static bool TryBuildHeuristicCreateArgs(
            MethodInfo m,
            DirectoryInfo targetDirectory,
            string libraryName,
            string author,
            string comment,
            string fullParentPath,
            out object[] args)
        {
            args = null;
            var ps = m.GetParameters();
            if (ps.Length == 0)
            {
                return false;
            }

            if (m.IsGenericMethodDefinition)
            {
                return false;
            }

            if (m.GetParameters().Any(p => p.IsOut))
            {
                return false;
            }

            var built = new object[ps.Length];
            for (var i = 0; i < ps.Length; i++)
            {
                var pt = ps[i].ParameterType;
                var u = Nullable.GetUnderlyingType(pt) ?? pt;
                if (u == typeof(DirectoryInfo))
                {
                    built[i] = targetDirectory;
                    continue;
                }

                if (u == typeof(string))
                {
                    // Favour: library folder name, author, then comment, then parent full path, then default.
                    if (i == 0)
                    {
                        built[i] = fullParentPath;
                    }
                    else if (i == 1)
                    {
                        built[i] = libraryName;
                    }
                    else if (i == 2)
                    {
                        built[i] = author;
                    }
                    else
                    {
                        built[i] = string.IsNullOrEmpty(comment) ? string.Empty : comment;
                    }

                    continue;
                }

                if (u == typeof(int))
                {
                    built[i] = 0;
                    continue;
                }

                if (u == typeof(uint))
                {
                    built[i] = 0u;
                    continue;
                }

                if (u == typeof(bool))
                {
                    built[i] = false;
                    continue;
                }

                if (u == typeof(object))
                {
                    built[i] = null;
                    continue;
                }

                if (u.IsEnum)
                {
                    built[i] = Enum.GetValues(u).GetValue(0) ?? Enum.ToObject(u, 0);
                    continue;
                }

                if (typeof(Delegate).IsAssignableFrom(u))
                {
                    return false;
                }

                if (!u.IsValueType && !u.IsEnum)
                {
                    built[i] = null;
                    if (!CanAssignToParameter(ps[i], null))
                    {
                        return false;
                    }

                    continue;
                }

                return false;
            }

            for (var i = 0; i < built.Length; i++)
            {
                if (!CanAssignToParameter(ps[i], built[i]))
                {
                    return false;
                }
            }

            args = built;
            return true;
        }

        private static bool TryCreateSignature(
            object composition,
            List<MethodInfo> createMethods,
            object[] values,
            out object created,
            ICollection<string> lastErrors = null)
        {
            created = null;
            foreach (var m in createMethods)
            {
                var ps = m.GetParameters();
                if (ps.Length != values.Length)
                {
                    continue;
                }

                var args = new object[values.Length];
                var allMatch = true;
                for (var i = 0; i < values.Length; i++)
                {
                    if (!CanAssignToParameter(ps[i], values[i]))
                    {
                        allMatch = false;
                        break;
                    }

                    args[i] = values[i];
                }

                if (!allMatch)
                {
                    continue;
                }

                try
                {
                    created = m.Invoke(composition, args);
                    if (created != null)
                    {
                        return true;
                    }
                }
                catch (TargetInvocationException ex)
                {
                    if (lastErrors is List<string> l && l.Count < 5)
                    {
                        l.Add(m + ": " + (ex.InnerException?.Message ?? ex.Message));
                    }
                }
                catch (Exception ex)
                {
                    if (lastErrors is List<string> l2 && l2.Count < 5)
                    {
                        l2.Add(m + ": " + ex.Message);
                    }
                }
            }

            return false;
        }

        private static bool TryResolveUserGlobalLibraryArchiveMethod(
            object lib,
            out MethodInfo archive,
            out Type modeType)
        {
            archive = null;
            modeType = null;
            if (lib is null)
            {
                return false;
            }

            var t = lib.GetType();
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(m.Name, "Archive", StringComparison.Ordinal))
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length != 3)
                {
                    continue;
                }

                if (ps[0].ParameterType != typeof(DirectoryInfo) || ps[1].ParameterType != typeof(string))
                {
                    continue;
                }

                var third = ps[2].ParameterType;
                if (!third.IsEnum)
                {
                    continue;
                }

                archive = m;
                modeType = third;
                return true;
            }

            return false;
        }

        private static bool CanAssignToParameter(ParameterInfo p, object value)
        {
            if (value == null)
            {
                return !p.ParameterType.IsValueType || Nullable.GetUnderlyingType(p.ParameterType) != null;
            }

            return p.ParameterType.IsInstanceOfType(value);
        }

        private static Type ResolveSiemensEnumType(Assembly a, string fullName, params Assembly[] fallbacks)
        {
            if (a != null)
            {
                var t = a.GetType(fullName, false);
                if (t != null)
                {
                    return t;
                }
            }

            foreach (var fb in fallbacks)
            {
                if (fb == null)
                {
                    continue;
                }

                var t = fb.GetType(fullName, false);
                if (t != null)
                {
                    return t;
                }
            }

            return ScanAssembliesForTypeFullName(fullName);
        }

        private static Type ScanAssembliesForTypeFullName(string fullName)
        {
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm == null
                        || string.IsNullOrEmpty(asm.FullName)
                        || asm.FullName.IndexOf("Siemens", StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    var t = asm.GetType(fullName, false);
                    if (t != null)
                    {
                        return t;
                    }
                }
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is System.IO.FileLoadException || ex is BadImageFormatException)
            {
                // An assembly that cannot be inspected (dynamic or not loadable) holds no Openness type.
            }

            return null;
        }

        /// <summary>
        /// Siemens.Engineering.OpenMode value for GlobalLibraries.Open and UserGlobalLibrary.Retrieve: ReadOnly or ReadWrite
        /// (V21 enum; default ReadWrite). An unknown hint is rejected instead of silently opening writable.
        /// </summary>
        private static object ResolveGlobalLibraryOpenModeValue(Type tiaPortalType, string hint)
        {
            var modeType = ResolveSiemensEnumType(tiaPortalType.Assembly, OpenModeTypeFullName, tiaPortalType.Assembly);
            if (modeType == null)
            {
                throw new InvalidOperationException("Siemens.Engineering.OpenMode type not found.");
            }

            return ParseEnumNameStrict(modeType, string.IsNullOrWhiteSpace(hint) ? "ReadWrite" : hint, "openMode");
        }

        private static object ResolveRetrieveOpenModeValue(Type tiaPortalType, string hint)
        {
            return ResolveGlobalLibraryOpenModeValue(tiaPortalType, hint);
        }

        /// <summary>LibraryArchivationMode value (default Compressed); an unknown hint is rejected.</summary>
        internal static object ParseOrDefaultLibraryArchivationMode(Type modeType, string hint)
        {
            return ParseEnumNameStrict(modeType, string.IsNullOrWhiteSpace(hint) ? "Compressed" : hint, "archivationMode");
        }

        /// <summary>Enum member named <paramref name="value"/> (case-insensitive, no numeric values); otherwise INVALID_ARGUMENT.</summary>
        internal static object ParseEnumNameStrict(Type enumType, string value, string argumentName)
        {
            var names = Enum.GetNames(enumType);
            var match = names.FirstOrDefault(n => string.Equals(n, value?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    argumentName + " '" + value + "' is unknown. Nothing was changed.",
                    "Valid values: " + string.Join(", ", names) + ".");
            }

            return Enum.Parse(enumType, match);
        }
    }
}
