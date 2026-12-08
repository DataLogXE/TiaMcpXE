// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Validates that project/library files exist on disk before Openness Open/Retrieve is invoked.
    /// </summary>
    internal static class TiaMcpPathGuard
    {
        private static readonly Regex TiaProjectFilePattern = new(
            @"\.ap\d+(_\d+)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex TiaLibraryFilePattern = new(
            @"\.al\d+$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static string EnsureFileExists(string path, string objectLabel)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new FileNotFoundException(
                    Capitalize(objectLabel) + " file path is missing.",
                    path);
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path.Trim());
            }
            catch (Exception ex)
            {
                throw new FileNotFoundException(
                    Capitalize(objectLabel) + " file path is invalid: " + ex.Message,
                    path);
            }

            if (!File.Exists(fullPath))
            {
                var hint = TryGetSimilarPathHint(fullPath);
                throw new FileNotFoundException(
                    Capitalize(objectLabel) + " file not found: " + fullPath
                    + ". File must exist before calling Openness."
                    + hint,
                    fullPath);
            }

            return fullPath;
        }

        /// <summary>
        /// Full path of an existing file or folder (TiaProjectFile reads project folders, .apNN/.alNN files and
        /// .zapNN/.zalNN archives); throws like <see cref="EnsureFileExists"/> when neither exists.
        /// </summary>
        public static string EnsureFileOrDirectoryExists(string path, string objectLabel)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new FileNotFoundException(Capitalize(objectLabel) + " path is missing.", path);
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path.Trim().Trim('"'));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new FileNotFoundException(Capitalize(objectLabel) + " path is invalid: " + ex.Message, path);
            }

            return Directory.Exists(fullPath) ? fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : EnsureFileExists(fullPath, objectLabel);
        }

        /// <summary>
        /// Full path of an output folder that must not lie in <paramref name="protectedDirectory"/> (nothing but TIA
        /// Portal writes into a project folder); the folder itself may be missing.
        /// </summary>
        public static string EnsureOutputDirectoryOutside(string path, string protectedDirectory, string argumentName)
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path.Trim().Trim('"'));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new ArgumentException("args." + argumentName + " is no valid path: " + ex.Message);
            }

            if (File.Exists(fullPath))
            {
                throw new ArgumentException("args." + argumentName + " must be a folder, but a file of that name exists: " + fullPath);
            }

            if (!string.IsNullOrEmpty(protectedDirectory) && IsSameOrBelow(fullPath, protectedDirectory))
            {
                throw new ArgumentException(
                    "args." + argumentName + " must not lie in the project folder " + protectedDirectory + "; choose a folder outside of it.");
            }

            return fullPath;
        }

        /// <summary>True when <paramref name="path"/> is <paramref name="directory"/> or lies below it (case-insensitive).</summary>
        public static bool IsSameOrBelow(string path, string directory)
        {
            var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var candidate = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase)
                || candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        public static void EnsureOpenKeyFileExistsIfPathLike(string key, string objectLabel)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }

            var trimmed = key.Trim();
            if (!LooksLikeTiaProjectFile(trimmed) && !LooksLikeTiaLibraryFile(trimmed))
            {
                return;
            }

            if (File.Exists(trimmed))
            {
                return;
            }

            EnsureFileExists(trimmed, objectLabel);
        }

        public static string TryGetFullPathIfFileExists(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return null;
                }

                if (!File.Exists(path))
                {
                    return null;
                }

                return Path.GetFullPath(path);
            }
            catch
            {
                return null;
            }
        }

        public static bool LooksLikeTiaProjectFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var fileName = Path.GetFileName(path.Trim());
            return !string.IsNullOrEmpty(fileName) && TiaProjectFilePattern.IsMatch(fileName);
        }

        public static bool LooksLikeTiaLibraryFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var fileName = Path.GetFileName(path.Trim());
            return !string.IsNullOrEmpty(fileName) && TiaLibraryFilePattern.IsMatch(fileName);
        }

        private static string TryGetSimilarPathHint(string missingFullPath)
        {
            if (string.IsNullOrWhiteSpace(missingFullPath))
            {
                return string.Empty;
            }

            var segments = missingFullPath
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.None);
            for (var i = 0; i < segments.Length; i++)
            {
                if (!string.Equals(segments[i], "Libraries", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var alternate = string.Join(
                    Path.DirectorySeparatorChar.ToString(),
                    segments.Where((_, index) => index != i));
                if (File.Exists(alternate))
                {
                    return " Did you mean: " + alternate + "?";
                }
            }

            return string.Empty;
        }

        private static string Capitalize(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return char.ToUpperInvariant(value[0]) + value.Substring(1);
        }
    }
}
