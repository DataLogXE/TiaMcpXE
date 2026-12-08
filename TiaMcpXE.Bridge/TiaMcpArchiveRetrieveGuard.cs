// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    internal enum TiaArchiveObjectKind
    {
        Project,
        Library
    }

    /// <summary>
    /// Reads project/library names from compressed TIA archives and guards retrieve targets
    /// before Openness Retrieve runs.
    /// </summary>
    internal static class TiaMcpArchiveRetrieveGuard
    {
        internal const int PostRetrieveSettleMs = 2000;

        private static readonly XNamespace DataInfoNs =
            "http://www.siemens.com/2007/07/Automation/CommonServices/DataInfoValueData";

        private static readonly Regex ProjectRootEntryPattern = new(
            @"\.ap\d+(_\d+)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex LibraryRootEntryPattern = new(
            @"\.al\d+$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static string ReadArchiveObjectName(string archivePath, TiaArchiveObjectKind expectedKind)
        {
            return ReadArchiveRootEntry(archivePath, expectedKind).ObjectName;
        }

        public static string ReadArchiveRootFileName(string archivePath, TiaArchiveObjectKind expectedKind)
        {
            return ReadArchiveRootEntry(archivePath, expectedKind).EntryFileName;
        }

        public static string GetExpectedRetrievedFolder(
            string targetDirectory,
            string archivePath,
            TiaArchiveObjectKind expectedKind)
        {
            var filePath = GetExpectedRetrievedFilePath(targetDirectory, archivePath, expectedKind);
            var folder = Path.GetDirectoryName(filePath);
            return !string.IsNullOrEmpty(folder)
                ? folder
                : Path.GetFullPath(targetDirectory);
        }

        /// <summary>
        /// Expected on-disk path after native Openness Retrieve (XML object name + extension from archive root entry).
        /// </summary>
        public static string GetExpectedNativeRetrievedFilePath(
            string targetDirectory,
            string archivePath,
            TiaArchiveObjectKind expectedKind)
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("Target directory is required.", nameof(targetDirectory));
            }

            var objectName = ReadArchiveObjectName(archivePath, expectedKind);
            var ext = Path.GetExtension(ReadArchiveRootFileName(archivePath, expectedKind));
            if (string.IsNullOrEmpty(ext))
            {
                throw new InvalidOperationException("Archive root entry has no file extension: " + archivePath);
            }

            return Path.GetFullPath(Path.Combine(
                Path.GetFullPath(targetDirectory),
                objectName,
                objectName + ext));
        }

        /// <summary>
        /// Expected path from the ZIP entry layout (legacy; not used for native Retrieve guard checks).
        /// </summary>
        public static string GetExpectedRetrievedFilePath(
            string targetDirectory,
            string archivePath,
            TiaArchiveObjectKind expectedKind)
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("Target directory is required.", nameof(targetDirectory));
            }

            var entry = ReadArchiveRootEntry(archivePath, expectedKind);
            return Path.GetFullPath(Path.Combine(
                Path.GetFullPath(targetDirectory),
                NormalizeZipEntryPath(entry.EntryRelativePath)));
        }

        public static void EnsureRetrievedFileExists(string expectedFilePath)
        {
            if (string.IsNullOrWhiteSpace(expectedFilePath))
            {
                throw new ArgumentException("Expected file path is required.", nameof(expectedFilePath));
            }

            if (!File.Exists(expectedFilePath))
            {
                throw new InvalidOperationException(
                    "Retrieve completed but expected file was not found: " + expectedFilePath
                    + ". Use expectedFilePath from the retrieve response for subsequent open calls.");
            }
        }

        public static void EnsureRetrievedFileExists(
            string targetDirectory,
            string archivePath,
            TiaArchiveObjectKind expectedKind,
            bool useNativePath)
        {
            var expectedFilePath = useNativePath
                ? GetExpectedNativeRetrievedFilePath(targetDirectory, archivePath, expectedKind)
                : GetExpectedRetrievedFilePath(targetDirectory, archivePath, expectedKind);
            EnsureRetrievedFileExists(expectedFilePath);
        }

        /// <summary>
        /// Extracts a compressed TIA project/library archive to disk without calling Openness Retrieve.
        /// </summary>
        public static string ExtractArchiveToDirectory(
            string archivePath,
            string targetDirectory,
            TiaArchiveObjectKind expectedKind)
        {
            if (string.IsNullOrWhiteSpace(archivePath))
            {
                throw new ArgumentException("Archive path is required.", nameof(archivePath));
            }

            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("Target directory is required.", nameof(targetDirectory));
            }

            var fullArchivePath = Path.GetFullPath(archivePath);
            TiaMcpPathGuard.EnsureFileExists(fullArchivePath, expectedKind == TiaArchiveObjectKind.Project ? "project archive" : "library archive");
            EnsureRetrieveTargetAvailable(targetDirectory, fullArchivePath, expectedKind, useNativePath: false);

            var destRoot = Path.GetFullPath(targetDirectory);
            var destRootPrefix = destRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? destRoot
                : destRoot + Path.DirectorySeparatorChar;
            if (!Directory.Exists(destRoot))
            {
                Directory.CreateDirectory(destRoot);
            }

            using (var zip = ZipFile.OpenRead(fullArchivePath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    var relativePath = entry.FullName
                        .Replace('/', Path.DirectorySeparatorChar)
                        .Replace('\\', Path.DirectorySeparatorChar);
                    var destinationPath = Path.GetFullPath(Path.Combine(destRoot, relativePath));
                    if (!destinationPath.StartsWith(destRootPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Archive entry escapes target directory: " + entry.FullName);
                    }

                    var destinationDirectory = Path.GetDirectoryName(destinationPath);
                    if (!string.IsNullOrEmpty(destinationDirectory) && !Directory.Exists(destinationDirectory))
                    {
                        Directory.CreateDirectory(destinationDirectory);
                    }

                    entry.ExtractToFile(destinationPath, overwrite: false);
                }
            }

            var expectedFilePath = GetExpectedRetrievedFilePath(targetDirectory, fullArchivePath, expectedKind);
            EnsureRetrievedFileExists(expectedFilePath);
            return expectedFilePath;
        }

        private static ArchiveRootEntryInfo ReadArchiveRootEntry(string archivePath, TiaArchiveObjectKind expectedKind)
        {
            if (string.IsNullOrWhiteSpace(archivePath))
            {
                throw new ArgumentException("Archive path is required.", nameof(archivePath));
            }

            var fullArchivePath = Path.GetFullPath(archivePath);
            if (!File.Exists(fullArchivePath))
            {
                throw new FileNotFoundException("Archive file not found.", fullArchivePath);
            }

            var entryPattern = expectedKind == TiaArchiveObjectKind.Project
                ? ProjectRootEntryPattern
                : LibraryRootEntryPattern;
            var expectedType = expectedKind == TiaArchiveObjectKind.Project ? "Project" : "Library";

            using (var zip = ZipFile.OpenRead(fullArchivePath))
            {
                var entry = zip.Entries
                    .Where(e => !string.IsNullOrEmpty(e.Name) && entryPattern.IsMatch(e.FullName))
                    .OrderBy(e => e.FullName.Count(c => c == '/' || c == '\\'))
                    .ThenBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();

                if (entry == null)
                {
                    throw new InvalidOperationException(
                        "No .ap* or .al* root entry found in archive: " + fullArchivePath);
                }

                using (var stream = entry.Open())
                {
                    var document = XDocument.Load(stream);
                    var data = document.Root;
                    if (data == null)
                    {
                        throw new InvalidOperationException(
                            "Archive entry contains no XML root: " + entry.FullName);
                    }

                    var typeAttr = data.Attribute("Type")?.Value?.Trim();
                    if (!string.IsNullOrEmpty(typeAttr)
                        && !string.Equals(typeAttr, expectedType, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            "Archive entry Type is '" + typeAttr + "' but expected '" + expectedType + "'.");
                    }

                    var name = data.Attribute("Name")?.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        throw new InvalidOperationException(
                            "Archive XML has no Name attribute: " + entry.FullName);
                    }

                    return new ArchiveRootEntryInfo(name, entry.Name, entry.FullName);
                }
            }
        }

        private static string NormalizeZipEntryPath(string zipEntryFullName)
        {
            return zipEntryFullName
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
        }

        private sealed class ArchiveRootEntryInfo
        {
            internal ArchiveRootEntryInfo(string objectName, string entryFileName, string entryRelativePath)
            {
                ObjectName = objectName;
                EntryFileName = entryFileName;
                EntryRelativePath = entryRelativePath;
            }

            internal string ObjectName { get; }

            internal string EntryFileName { get; }

            internal string EntryRelativePath { get; }
        }

        public static void EnsureRetrieveTargetAvailable(
            string targetDirectory,
            string archivePath,
            TiaArchiveObjectKind expectedKind,
            bool useNativePath = true)
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("Target directory is required.", nameof(targetDirectory));
            }

            var expectedFilePath = useNativePath
                ? GetExpectedNativeRetrievedFilePath(targetDirectory, archivePath, expectedKind)
                : GetExpectedRetrievedFilePath(targetDirectory, archivePath, expectedKind);
            if (File.Exists(expectedFilePath))
            {
                var label = expectedKind == TiaArchiveObjectKind.Project ? "project" : "library";
                throw new InvalidOperationException(
                    "Cannot retrieve " + label + ": file already exists: " + expectedFilePath);
            }
        }

        public static void EnsureNativeRetrieveTargetAvailable(
            string targetDirectory,
            string archivePath,
            TiaArchiveObjectKind expectedKind)
        {
            EnsureRetrieveTargetAvailable(targetDirectory, archivePath, expectedKind, useNativePath: true);
        }

        public static void WaitForPostRetrieveSettle()
        {
            Thread.Sleep(PostRetrieveSettleMs);
        }
    }
}
