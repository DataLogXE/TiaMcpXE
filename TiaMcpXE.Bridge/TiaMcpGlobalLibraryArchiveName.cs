// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;

namespace TiaMcpXE.Bridge
{
    /// <summary>Derives a valid TIA global library archive file name (<c>*.zal*</c>) for <c>UserGlobalLibrary.Archive</c>.</summary>
    internal static class TiaMcpGlobalLibraryArchiveName
    {
        /// <summary>
        /// TIA's API uses the string as the output file name. If it has no <c>.zal*</c> suffix, TIA creates
        /// a name without extension. Derive <c>.zal{version}</c> from the open library's <c>*.al*</c> path.
        /// </summary>
        public static string NormalizeForArchiveOutput(string targetName, string libraryFilePath)
        {
            if (string.IsNullOrWhiteSpace(targetName))
            {
                return targetName;
            }

            var ext = Path.GetExtension(targetName);
            if (IsZalLibraryArchiveExtension(ext))
            {
                return targetName;
            }

            if (ext.StartsWith(".al", StringComparison.OrdinalIgnoreCase) && ext.Length > 1)
            {
                var baseName = Path.GetFileNameWithoutExtension(targetName);
                return baseName + ".z" + ext.Substring(1);
            }

            if (string.IsNullOrWhiteSpace(libraryFilePath))
            {
                return targetName;
            }

            var libExt = Path.GetExtension(libraryFilePath);
            if (string.IsNullOrEmpty(libExt) || !libExt.StartsWith(".al", StringComparison.OrdinalIgnoreCase))
            {
                return targetName;
            }

            var nameOnly = string.IsNullOrEmpty(ext)
                ? targetName
                : Path.GetFileNameWithoutExtension(targetName);
            return nameOnly + ".z" + libExt.Substring(1);
        }

        /// <summary>
        /// Archive output name for a <c>LibraryArchivationMode</c>. Compressed and DiscardRestorableDataAndCompressed create a
        /// zip archive under exactly this name, so it gets the <c>.zal*</c> suffix. None and DiscardRestorableData create no zip
        /// and TIA decides the library file extension itself (manual "Archiving and retrieving global libraries"), so a
        /// <c>.zal*</c> suffix is removed instead of added.
        /// </summary>
        public static string NormalizeForArchiveOutput(string targetName, string libraryFilePath, string archivationMode)
        {
            if (IsCompressedArchivationMode(archivationMode))
            {
                return NormalizeForArchiveOutput(targetName, libraryFilePath);
            }

            if (string.IsNullOrWhiteSpace(targetName) || !IsZalLibraryArchiveExtension(Path.GetExtension(targetName)))
            {
                return targetName;
            }

            return Path.GetFileNameWithoutExtension(targetName);
        }

        /// <summary>True for the archivation modes that write a retrievable zip archive (<c>*Compressed</c>).</summary>
        public static bool IsCompressedArchivationMode(string archivationMode)
        {
            return !string.IsNullOrEmpty(archivationMode)
                && archivationMode.EndsWith("Compressed", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsZalLibraryArchiveExtension(string ext)
        {
            if (string.IsNullOrEmpty(ext) || ext[0] != '.')
            {
                return false;
            }

            return ext.StartsWith(".zal", StringComparison.OrdinalIgnoreCase);
        }
    }
}
