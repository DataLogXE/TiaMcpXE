// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Portal reads only files of its own or an older version; projects and exports move only upwards
    /// (V19, then V20, then V21). Before an import, open or retrieve this guard reads the TIA version of every file the call names
    /// and refuses a file of a newer version than the instance with a clear error, instead of the error TIA raises. The
    /// version comes from the file name (<c>.ap21</c>, <c>.zap21</c>, <c>.al21</c>, <c>.zal21</c>) or from the SimaticML
    /// element <c>&lt;Engineering version="V21" /&gt;</c>. Files without a recognizable version pass unchanged.
    /// </summary>
    public static class TiaFileVersionGuard
    {
        /// <summary>Arguments that name files or folders to read; <c>path</c> only for open (elsewhere it is the open project).</summary>
        private static readonly string[] FileArguments =
        {
            "sourcePath", "sourceFile", "archivePath", "importDir", "documentDirectory"
        };

        private static readonly Regex MethodPattern = new Regex(
            @"(\.import|\.import_xml|\.open|\.retrieve|\.create_from_document|\.document\.write)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex VersionedExtension = new Regex(
            @"\.(?:z?ap|z?al)(?<major>\d{2})$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex EngineeringVersion = new Regex(
            @"<Engineering\s+version\s*=\s*""V(?<major>\d{2})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>Bytes read from the start of an XML file; the Engineering element is the first child of Document.</summary>
        private const int XmlHeadBytes = 64 * 1024;

        /// <summary>XML files checked in one folder at most (the rest are not read).</summary>
        private const int MaxFilesPerFolder = 200;

        /// <summary>
        /// Throws <c>NOT_SUPPORTED_IN_VERSION</c> when <paramref name="method"/> reads a file of a newer TIA Portal version than
        /// <paramref name="instanceMajor"/> (default: the Openness loaded in this process).
        /// </summary>
        internal static void ThrowIfNewer(string method, StringLookupArgs args, int? instanceMajor = null)
        {
            var major = instanceMajor ?? TiaOpennessInstallPaths.LoadedInstallation?.MajorVersion;
            if (!major.HasValue || string.IsNullOrEmpty(method) || !MethodPattern.IsMatch(method))
            {
                return;
            }

            var keys = method == "tia.project.open" || method == "tia.library.open"
                ? FileArguments.Concat(new[] { "path" })
                : FileArguments;
            foreach (var key in keys)
            {
                var value = args.Get(key, null);
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var fileName = key == "importDir" ? args.Get("fileName", null) : null;
                var newest = Candidates(value.Trim(), fileName)
                    .Select(file => (File: file, Major: VersionOf(file)))
                    .Where(c => c.Major.HasValue && c.Major.Value > major.Value)
                    .OrderByDescending(c => c.Major.Value)
                    .FirstOrDefault();
                if (newest.File != null)
                {
                    var fileVersion = "V" + newest.Major.Value.ToString(CultureInfo.InvariantCulture);
                    var instanceVersion = "V" + major.Value.ToString(CultureInfo.InvariantCulture);
                    throw new TiaMcpException(
                        McpErrorCodes.NotSupportedInVersion,
                        "'" + newest.File + "' was written by TIA Portal " + fileVersion + "; this instance runs TIA Portal "
                        + instanceVersion + ", which cannot read files of a newer version. Projects, libraries and exports move "
                        + "only upwards, from an older to a newer TIA Portal version.",
                        "Use a TIA Portal " + fileVersion + " instance (TiaInstance(acquire) with version " + fileVersion
                        + "), or export the object again from a " + instanceVersion + " or older project.",
                        details: new { file = newest.File, fileVersion, instanceVersion, argument = key });
                }
            }
        }

        /// <summary>TIA Portal major version a file was written by, or null when it cannot be told.</summary>
        public static int? VersionOf(string file)
        {
            var match = VersionedExtension.Match(Path.GetExtension(file) ?? string.Empty);
            if (match.Success)
            {
                return int.Parse(match.Groups["major"].Value, CultureInfo.InvariantCulture);
            }

            if (!string.Equals(Path.GetExtension(file), ".xml", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            {
                return null;
            }

            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buffer = new byte[XmlHeadBytes];
                    var read = stream.Read(buffer, 0, buffer.Length);
                    var head = Encoding.UTF8.GetString(buffer, 0, read);
                    var xml = EngineeringVersion.Match(head);
                    return xml.Success ? int.Parse(xml.Groups["major"].Value, CultureInfo.InvariantCulture) : (int?)null;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Unreadable here means unreadable for TIA too; TIA reports that itself.
                return null;
            }
        }

        private static IEnumerable<string> Candidates(string value, string fileName)
        {
            if (Directory.Exists(value))
            {
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    return new[] { Path.Combine(value, fileName.Trim()) };
                }

                return Directory.EnumerateFiles(value, "*.xml", SearchOption.TopDirectoryOnly).Take(MaxFilesPerFolder);
            }

            return new[] { value };
        }
    }
}
