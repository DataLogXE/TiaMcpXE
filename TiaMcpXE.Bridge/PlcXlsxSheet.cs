// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reads one sheet of an XLSX that TIA exported and writes a copy with that sheet replaced, everything else (other
    /// sheets, custom properties such as FileContent, styles) kept byte for byte. Used to change alarm instance texts and
    /// ProDiag supervisions from JSON: export, change cells, import.
    /// </summary>
    internal static class PlcXlsxSheet
    {
        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";

        /// <summary>Rows of sheet <paramref name="sheetName"/>; each row as wide as its last cell, missing cells empty.</summary>
        internal static List<string[]> Read(string path, string sheetName)
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                var shared = ReadSharedStrings(zip);
                var sheet = LoadXml(zip, SheetEntryName(zip, sheetName));
                var rows = new List<string[]>();
                foreach (var row in sheet.Descendants(Main + "row"))
                {
                    var cells = new SortedDictionary<int, string>();
                    foreach (var c in row.Elements(Main + "c"))
                    {
                        var column = ColumnIndex((string)c.Attribute("r"), cells.Count == 0 ? 0 : cells.Keys.Last() + 1);
                        cells[column] = CellText(c, shared);
                    }

                    var width = cells.Count == 0 ? 0 : cells.Keys.Last() + 1;
                    var values = new string[width];
                    for (var i = 0; i < width; i++)
                    {
                        values[i] = cells.TryGetValue(i, out var v) ? v : string.Empty;
                    }

                    rows.Add(values);
                }

                return rows;
            }
        }

        /// <summary>Copies <paramref name="sourcePath"/> to <paramref name="targetPath"/> with the rows of one sheet replaced (inline strings).</summary>
        internal static void WriteCopy(string sourcePath, string targetPath, string sheetName, IReadOnlyList<string[]> rows)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
            File.Copy(sourcePath, targetPath, overwrite: true);
            using (var zip = ZipFile.Open(targetPath, ZipArchiveMode.Update))
            {
                var entryName = SheetEntryName(zip, sheetName);
                var sheet = LoadXml(zip, entryName);
                var sheetData = sheet.Root?.Element(Main + "sheetData")
                    ?? throw new InvalidDataException("Sheet '" + sheetName + "' has no sheetData.");
                sheetData.ReplaceWith(BuildSheetData(rows));

                // A stale dimension would make TIA read a smaller range than the rows now span.
                sheet.Root.Element(Main + "dimension")?.Remove();
                zip.GetEntry(entryName).Delete();
                using (var writer = new StreamWriter(zip.CreateEntry(entryName).Open(), new UTF8Encoding(false)))
                {
                    sheet.Save(writer, SaveOptions.DisableFormatting);
                }
            }
        }

        /// <summary>Column letters (A, B, ..., AA) of a 0-based column index.</summary>
        internal static string ColumnName(int index)
        {
            var name = string.Empty;
            for (var n = index + 1; n > 0; n = (n - 1) / 26)
            {
                name = (char)('A' + (n - 1) % 26) + name;
            }

            return name;
        }

        private static XElement BuildSheetData(IReadOnlyList<string[]> rows)
        {
            var data = new XElement(Main + "sheetData");
            for (var r = 0; r < rows.Count; r++)
            {
                var row = new XElement(Main + "row", new XAttribute("r", r + 1));
                var values = rows[r] ?? Array.Empty<string>();
                for (var c = 0; c < values.Length; c++)
                {
                    row.Add(new XElement(
                        Main + "c",
                        new XAttribute("r", ColumnName(c) + (r + 1)),
                        new XAttribute("t", "inlineStr"),
                        new XElement(Main + "is", new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), values[c] ?? string.Empty))));
                }

                data.Add(row);
            }

            return data;
        }

        private static int ColumnIndex(string reference, int fallback)
        {
            if (string.IsNullOrEmpty(reference))
            {
                return fallback;
            }

            var index = 0;
            var letters = 0;
            foreach (var ch in reference)
            {
                if (ch < 'A' || ch > 'Z')
                {
                    break;
                }

                index = index * 26 + (ch - 'A' + 1);
                letters++;
            }

            return letters == 0 ? fallback : index - 1;
        }

        private static string CellText(XElement c, IReadOnlyList<string> shared)
        {
            var type = (string)c.Attribute("t");
            if (type == "inlineStr")
            {
                return string.Concat(c.Descendants(Main + "t").Select(t => t.Value));
            }

            var value = c.Element(Main + "v")?.Value ?? string.Empty;
            if (type == "s" && int.TryParse(value, out var i) && i >= 0 && i < shared.Count)
            {
                return shared[i];
            }

            return value;
        }

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var entry = zip.GetEntry("xl/sharedStrings.xml");
            if (entry == null)
            {
                return new List<string>();
            }

            using (var stream = entry.Open())
            {
                return XDocument.Load(stream).Root?.Elements(Main + "si")
                    .Select(si => string.Concat(si.Descendants(Main + "t").Select(t => t.Value)))
                    .ToList() ?? new List<string>();
            }
        }

        private static string SheetEntryName(ZipArchive zip, string sheetName)
        {
            var workbook = LoadXml(zip, "xl/workbook.xml");
            var sheet = workbook.Descendants(Main + "sheet")
                .FirstOrDefault(s => string.Equals((string)s.Attribute("name"), sheetName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException(
                    "The workbook has no sheet '" + sheetName + "'; sheets: "
                    + string.Join(", ", workbook.Descendants(Main + "sheet").Select(s => (string)s.Attribute("name"))) + ".");
            var id = (string)sheet.Attribute(Rel + "id");
            var rels = LoadXml(zip, "xl/_rels/workbook.xml.rels");
            var target = (string)rels.Descendants(PackageRel + "Relationship").FirstOrDefault(r => (string)r.Attribute("Id") == id)?.Attribute("Target")
                ?? throw new InvalidDataException("Sheet '" + sheetName + "' has no relationship target.");
            return target.StartsWith("/", StringComparison.Ordinal) ? target.Substring(1) : "xl/" + target;
        }

        private static XDocument LoadXml(ZipArchive zip, string entryName)
        {
            var entry = zip.GetEntry(entryName) ?? throw new InvalidDataException("The workbook has no part " + entryName + ".");
            using (var stream = entry.Open())
            {
                return XDocument.Load(stream);
            }
        }
    }
}
