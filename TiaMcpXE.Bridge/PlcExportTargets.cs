// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>Parsing of list-valued MCP arguments (JSON array or comma/semicolon/newline separated text).</summary>
    public static class PlcObjectSelection
    {
        public static IReadOnlyList<string> ParseList(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return Array.Empty<string>();
            }

            var trimmed = raw.Trim();
            IEnumerable<string> values;
            if (trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    values = JsonSerializer.Deserialize<string[]>(trimmed) ?? Array.Empty<string>();
                }
                catch (JsonException ex)
                {
                    throw new ArgumentException("names must be a JSON array of strings or a comma separated list: " + ex.Message);
                }
            }
            else
            {
                values = trimmed.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            }

            return values
                .Select(v => v?.Trim())
                .Where(v => !string.IsNullOrEmpty(v))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>
    /// Export target rules: a path ending in <c>.xml</c> is a file (single object only), any other path is a directory
    /// that is created when missing; without a path the default directory under <c>%TEMP%\TiaMcpXE\exports</c> is used.
    /// </summary>
    public static class PlcExportTargetResolver
    {
        public sealed class Target
        {
            public string Directory { get; set; }

            /// <summary>Full file path when the target names a single .xml file; otherwise null.</summary>
            public string File { get; set; }
        }

        /// <summary>Root of default exports (<c>%TEMP%\TiaMcpXE\exports</c>).</summary>
        public static string ExportsRoot => Path.Combine(Path.GetTempPath(), "TiaMcpXE", "exports");

        /// <summary>
        /// %TEMP%\TiaMcpXE\exports\tia&lt;process id&gt;\&lt;project&gt;\&lt;device&gt;\&lt;kind&gt;: one folder per TIA Portal process,
        /// so two instances with projects of the same name do not overwrite each other's default exports.
        /// Without a process (unit tests) the process segment is left out.
        /// </summary>
        public static string DefaultDirectory(string project, string device, string kindFolder)
        {
            var root = TiaMcpCallContext.TiaProcessId is int processId
                ? Path.Combine(ExportsRoot, "tia" + processId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : ExportsRoot;
            return Path.Combine(root, SanitizeSegment(project), SanitizeSegment(device), SanitizeSegment(kindFolder));
        }

        public static Target Resolve(string targetPath, bool multipleObjects, string defaultDirectory)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return new Target { Directory = defaultDirectory };
            }

            var full = Path.GetFullPath(targetPath.Trim());
            if (full.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                if (multipleObjects)
                {
                    throw new ArgumentException(
                        "targetPath '" + full + "' names one .xml file, but the selection exports several objects; pass a directory.");
                }

                return new Target { Directory = Path.GetDirectoryName(full), File = full };
            }

            if (System.IO.File.Exists(full))
            {
                throw new ArgumentException(
                    "targetPath '" + full + "' is an existing file; pass a directory or a path ending in .xml.");
            }

            return new Target { Directory = full };
        }

        public static string FileNameFor(string objectName)
        {
            return SanitizeSegment(objectName) + ".xml";
        }

        private static string SanitizeSegment(string value)
        {
            var text = string.IsNullOrWhiteSpace(value) ? "_" : value.Trim();
            var invalid = Path.GetInvalidFileNameChars();
            return new string(text.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        }
    }
}
