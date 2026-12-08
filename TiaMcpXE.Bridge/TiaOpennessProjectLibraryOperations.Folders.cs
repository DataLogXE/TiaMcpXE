// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// User folders of the project library: create and delete type and master copy folders,
    /// move master copies between folders. Openness V21 offers Folders.Create(name) and Delete on user folders; types
    /// cannot be moved between folders, but typeCreateFromDocument can create a type directly in a folder.
    /// </summary>
    internal static partial class TiaOpennessProjectLibraryOperations
    {
        /// <summary>The TypeFolder or MasterCopyFolder root for kind types or masterCopies.</summary>
        private static object LibraryFolderRoot(object projectLibrary, string kind)
        {
            var key = (kind ?? "types").Trim().ToLowerInvariant();
            switch (key)
            {
                case "types":
                case "type":
                    return GetProperty(projectLibrary, "TypeFolder");
                case "mastercopies":
                case "mastercopy":
                    return GetProperty(projectLibrary, "MasterCopyFolder");
                default:
                    throw new ArgumentException("folderKind must be types or masterCopies, got '" + kind.Trim() + "'.");
            }
        }

        /// <summary>
        /// The folder at <paramref name="folderPath"/> (slash-separated) below <paramref name="root"/>; with
        /// <paramref name="create"/> missing folders are created. Null when a folder is missing and create is false.
        /// A leading segment with the root folder's own name ("Master copies/Templates", as masterCopiesList prints the
        /// path) is skipped unless the root holds a user folder of that name, so it is never created as a sub folder.
        /// </summary>
        internal static object ResolveLibraryFolder(object root, string folderPath, bool create, List<string> createdFolders = null)
        {
            var current = root;
            var walked = new List<string>();
            var segments = (folderPath ?? string.Empty).Split('/', '\\').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            if (segments.Count > 0
                && string.Equals(segments[0], TiaOpennessProjectOperations.GetStringProperty(root, "Name"), StringComparison.OrdinalIgnoreCase)
                && !(GetProperty(root, "Folders") as IEnumerable ?? new object[0]).Cast<object>()
                    .Any(f => string.Equals(TiaOpennessProjectOperations.GetStringProperty(f, "Name"), segments[0], StringComparison.OrdinalIgnoreCase)))
            {
                segments.RemoveAt(0);
            }

            foreach (var segment in segments)
            {
                var folders = GetProperty(current, "Folders")
                    ?? throw new InvalidOperationException("Folder '" + string.Join("/", walked) + "' has no sub folders.");
                var next = (folders as IEnumerable ?? new object[0]).Cast<object>()
                    .FirstOrDefault(f => string.Equals(TiaOpennessProjectOperations.GetStringProperty(f, "Name"), segment, StringComparison.OrdinalIgnoreCase));
                walked.Add(segment);
                if (next == null)
                {
                    if (!create)
                    {
                        return null;
                    }

                    next = InvokeUnwrapped(RequirePublicMethod(folders, "Create", 1), folders, new object[] { segment });
                    createdFolders?.Add(string.Join("/", walked));
                }

                current = next;
            }

            return current;
        }

        public static object CreateProjectLibraryFolder(object tiaPortalInstance, Type tiaPortalType, string projectKey, string folderKind, string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                throw new ArgumentException("args.folderPath is required, e.g. Motors/Pumps.");
            }

            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var created = new List<string>();
            ResolveLibraryFolder(LibraryFolderRoot(pl, folderKind), folderPath, create: true, createdFolders: created);
            return new { created = created.Count > 0, folderKind = (folderKind ?? "types").Trim(), folderPath = folderPath.Trim(), createdFolders = created };
        }

        public static object DeleteProjectLibraryFolder(object tiaPortalInstance, Type tiaPortalType, string projectKey, string folderKind, string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                throw new ArgumentException("args.folderPath is required; the root folder cannot be deleted.");
            }

            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var folder = ResolveLibraryFolder(LibraryFolderRoot(pl, folderKind), folderPath, create: false)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Library folder not found: " + folderPath.Trim() + ".", "Folders: TiaProjectLibrary(typesList) folderPath or masterCopiesList.");
            InvokeUnwrapped(RequirePublicMethod(folder, "Delete", 0), folder, new object[0]);
            return new { deleted = true, folderKind = (folderKind ?? "types").Trim(), folderPath = folderPath.Trim() };
        }

        /// <summary>Moves a master copy: CreateFrom(MasterCopy) in the target folder, then Delete of the original.</summary>
        public static object MoveProjectLibraryMasterCopy(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string masterCopyName, string sourceFolder, string targetFolder)
        {
            if (string.IsNullOrWhiteSpace(masterCopyName))
            {
                throw new ArgumentException("args.masterCopyName is required.");
            }

            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var root = LibraryFolderRoot(pl, "masterCopies");
            object from;
            if (string.IsNullOrWhiteSpace(sourceFolder))
            {
                // Without sourceFolder the master copy is searched in every folder; a name in several folders needs one.
                var holders = MasterCopyHolders(root, masterCopyName.Trim(), string.Empty).ToList();
                if (holders.Count == 0)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy '" + masterCopyName.Trim() + "' not found.", "TiaProjectLibrary(masterCopiesList) lists them.");
                }

                if (holders.Count > 1)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "Master copy '" + masterCopyName.Trim() + "' exists in several folders: "
                        + string.Join(", ", holders.Select(h => h.Path.Length == 0 ? "(root)" : h.Path)) + ".",
                        "Pass sourceFolder.");
                }

                from = holders[0].Folder;
                sourceFolder = holders[0].Path;
            }
            else
            {
                from = ResolveLibraryFolder(root, sourceFolder, create: false)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy folder not found: " + sourceFolder + ".", "TiaProjectLibrary(masterCopiesList) lists the folders.");
            }

            var copy = (GetProperty(from, "MasterCopies") as IEnumerable ?? new object[0]).Cast<object>()
                .FirstOrDefault(c => string.Equals(TiaOpennessProjectOperations.GetStringProperty(c, "Name"), masterCopyName.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy '" + masterCopyName.Trim() + "' not found in '" + sourceFolder + "'.", "TiaProjectLibrary(masterCopiesList) lists them.");
            var created = new List<string>();
            var to = ResolveLibraryFolder(root, targetFolder, create: true, createdFolders: created);
            if (ReferenceEquals(to, from) || Equals(to, from))
            {
                throw new ArgumentException("targetFolder is the folder the master copy is already in.");
            }

            var targetComposition = GetProperty(to, "MasterCopies");
            var createFrom = targetComposition.GetType().GetMethods()
                .FirstOrDefault(m => m.Name == "CreateFrom" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(copy))
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "MasterCopyComposition.CreateFrom(MasterCopy) is not available.");
            var moved = InvokeUnwrapped(createFrom, targetComposition, new[] { copy });
            InvokeUnwrapped(RequirePublicMethod(copy, "Delete", 0), copy, new object[0]);
            return new
            {
                moved = true,
                masterCopyName = TiaOpennessProjectOperations.GetStringProperty(moved, "Name"),
                fromFolder = (sourceFolder ?? string.Empty).Trim(),
                toFolder = (targetFolder ?? string.Empty).Trim(),
                createdFolders = created.Count > 0 ? created : null
            };
        }

        /// <summary>Every master copy folder below <paramref name="folder"/> that holds a master copy of that name.</summary>
        private static IEnumerable<(object Folder, string Path)> MasterCopyHolders(object folder, string name, string path)
        {
            if ((GetProperty(folder, "MasterCopies") as IEnumerable ?? new object[0]).Cast<object>()
                .Any(c => string.Equals(TiaOpennessProjectOperations.GetStringProperty(c, "Name"), name, StringComparison.OrdinalIgnoreCase)))
            {
                yield return (folder, path);
            }

            foreach (var sub in (GetProperty(folder, "Folders") as IEnumerable ?? new object[0]).Cast<object>())
            {
                var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name");
                foreach (var holder in MasterCopyHolders(sub, name, path.Length == 0 ? subName : path + "/" + subName))
                {
                    yield return holder;
                }
            }
        }
    }
}
