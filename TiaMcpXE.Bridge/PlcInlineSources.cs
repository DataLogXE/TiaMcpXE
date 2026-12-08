// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// External source texts passed inline to TiaPlcSoftware(sourceImport) (sources or sourceText + fileName) instead of
    /// sourcePath. Live test pump: a client without file tools had to write the SCL files with an editor first.
    /// The texts are written to a temporary directory that the import deletes afterwards.
    /// </summary>
    public static class PlcInlineSources
    {
        public static readonly string[] Extensions = { ".scl", ".db", ".udt", ".awl" };

        /// <summary>
        /// File name and text of every inline source; empty when neither sources nor sourceText is given. Rejects an
        /// unsafe or duplicate file name, an unsupported extension, and sourcePath together with inline sources.
        /// </summary>
        public static List<KeyValuePair<string, string>> Parse(string sourcesJson, string sourceText, string fileName, string sourcePath)
        {
            var result = new List<KeyValuePair<string, string>>();
            var hasJson = !string.IsNullOrWhiteSpace(sourcesJson);
            var hasText = sourceText != null;
            if (!hasJson && !hasText)
            {
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    throw new ArgumentException("args.fileName names the file of args.sourceText; pass sourceText too.");
                }

                return result;
            }

            if (!string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException(
                    "Pass either sourcePath (files on disk) or inline sources (sources, or sourceText with fileName), not both.");
            }

            if (hasJson && hasText)
            {
                throw new ArgumentException("Pass either sources (JSON array) or sourceText with fileName, not both.");
            }

            if (hasText)
            {
                result.Add(new KeyValuePair<string, string>(CheckFileName(fileName), sourceText));
                return result;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(sourcesJson);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException(
                    "args.sources must be a JSON array like [{\"name\":\"PumpControl.scl\",\"text\":\"FUNCTION_BLOCK ...\"}]: " + ex.Message);
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
                {
                    throw new ArgumentException(
                        "args.sources must be a non-empty JSON array like [{\"name\":\"PumpControl.scl\",\"text\":\"FUNCTION_BLOCK ...\"}].");
                }

                foreach (var element in document.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object
                        || !element.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
                        || !element.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
                    {
                        throw new ArgumentException("Every entry of args.sources needs the strings name and text.");
                    }

                    var checkedName = CheckFileName(name.GetString());
                    if (result.Any(r => string.Equals(r.Key, checkedName, StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new ArgumentException("args.sources names '" + checkedName + "' twice.");
                    }

                    result.Add(new KeyValuePair<string, string>(checkedName, text.GetString()));
                }
            }

            return result;
        }

        /// <summary>Writes the sources (UTF-8 with BOM, as TIA writes them) to a new directory under %TEMP%\TiaMcpXE\sources.</summary>
        public static string WriteToTemporaryDirectory(IEnumerable<KeyValuePair<string, string>> sources)
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "sources", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            foreach (var source in sources)
            {
                File.WriteAllText(Path.Combine(directory, source.Key), source.Value ?? string.Empty, new UTF8Encoding(true));
            }

            return directory;
        }

        private static string CheckFileName(string fileName)
        {
            var name = (fileName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                throw new ArgumentException("Every inline source needs a file name such as PumpControl.scl (fileName or sources[].name).");
            }

            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains("..") || name != Path.GetFileName(name))
            {
                throw new ArgumentException("Source file name '" + name + "' must be a plain file name without folders.");
            }

            if (!Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    "Source file name '" + name + "' needs one of the extensions " + string.Join(", ", Extensions) + ".");
            }

            return name;
        }
    }
}
