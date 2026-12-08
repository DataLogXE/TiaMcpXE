// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One text row of a project text export: its ViewPath and the cell text per header (e.g. "en-US*", "de-DE").</summary>
    internal sealed class ProjectTextRow
    {
        public string ViewPath { get; set; }

        public Dictionary<string, string> Cells { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// The .xlsx layout of ProjectBase.ExportProjectTexts (live V21): sheet1 row 1 holds Category, ViewPath, Internal ID,
    /// Substitutions, the source culture marked with "*", the target culture and ref="n" columns; cells are shared
    /// strings. ImportProjectTexts accepts the same file with only some rows, and inline strings in the text cells.
    /// </summary>
    internal static class ProjectTextsWorkbook
    {
        private static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string SheetEntry = "xl/worksheets/sheet1.xml";
        private const string SharedStringsEntry = "xl/sharedStrings.xml";

        internal static List<ProjectTextRow> Read(string path, out List<string> headers)
        {
            using (var zip = ZipFile.OpenRead(path))
            {
                var shared = ReadSharedStrings(zip);
                var sheet = LoadXml(zip.GetEntry(SheetEntry));
                var rows = sheet.Descendants(X + "row").ToList();
                var headerByColumn = rows.Count == 0
                    ? new Dictionary<string, string>()
                    : rows[0].Elements(X + "c").ToDictionary(c => Column((string)c.Attribute("r")), c => CellText(c, shared));
                headers = headerByColumn.Values.ToList();
                var result = new List<ProjectTextRow>();
                foreach (var row in rows.Skip(1))
                {
                    var item = new ProjectTextRow();
                    foreach (var cell in row.Elements(X + "c"))
                    {
                        if (headerByColumn.TryGetValue(Column((string)cell.Attribute("r")), out var header))
                        {
                            item.Cells[header] = CellText(cell, shared);
                        }
                    }

                    item.ViewPath = item.Cells.TryGetValue("ViewPath", out var viewPath) ? viewPath : null;
                    result.Add(item);
                }

                return result;
            }
        }

        /// <summary>
        /// Copies <paramref name="sourcePath"/> to <paramref name="targetPath"/> with only the header row and the rows of
        /// <paramref name="texts"/> (ViewPath to header to new text); other cells of those rows stay as exported.
        /// </summary>
        internal static int WriteSubset(string sourcePath, string targetPath, IDictionary<string, Dictionary<string, string>> texts)
        {
            File.Copy(sourcePath, targetPath, true);
            using (var zip = ZipFile.Open(targetPath, ZipArchiveMode.Update))
            {
                var shared = ReadSharedStrings(zip);
                var entry = zip.GetEntry(SheetEntry);
                var sheet = LoadXml(entry);
                var data = sheet.Descendants(X + "sheetData").Single();
                var rows = data.Elements(X + "row").ToList();
                var headerByColumn = rows[0].Elements(X + "c").ToDictionary(c => Column((string)c.Attribute("r")), c => CellText(c, shared));
                var keep = new List<XElement> { rows[0] };
                foreach (var row in rows.Skip(1))
                {
                    var cells = row.Elements(X + "c").ToList();
                    var viewPathCell = cells.FirstOrDefault(c => headerByColumn.TryGetValue(Column((string)c.Attribute("r")), out var h) && h == "ViewPath");
                    if (viewPathCell == null || !texts.TryGetValue(CellText(viewPathCell, shared), out var newTexts))
                    {
                        continue;
                    }

                    foreach (var pair in newTexts)
                    {
                        var column = headerByColumn.FirstOrDefault(h => h.Value == pair.Key).Key;
                        if (column == null)
                        {
                            continue;
                        }

                        var cell = cells.FirstOrDefault(c => Column((string)c.Attribute("r")) == column);
                        if (cell == null)
                        {
                            cell = new XElement(X + "c", new XAttribute("r", column + "0"));
                            var after = cells.LastOrDefault(c => string.CompareOrdinal(PadColumn(Column((string)c.Attribute("r"))), PadColumn(column)) < 0);
                            if (after == null)
                            {
                                row.AddFirst(cell);
                            }
                            else
                            {
                                after.AddAfterSelf(cell);
                            }

                            cells = row.Elements(X + "c").ToList();
                        }

                        cell.RemoveNodes();
                        cell.SetAttributeValue("t", "inlineStr");
                        cell.Add(new XElement(X + "is", new XElement(X + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), pair.Value ?? string.Empty)));
                    }

                    keep.Add(row);
                }

                data.RemoveNodes();
                for (var i = 0; i < keep.Count; i++)
                {
                    var number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    keep[i].SetAttributeValue("r", number);
                    foreach (var cell in keep[i].Elements(X + "c"))
                    {
                        cell.SetAttributeValue("r", Column((string)cell.Attribute("r")) + number);
                    }

                    data.Add(keep[i]);
                }

                entry.Delete();
                using (var stream = zip.CreateEntry(SheetEntry).Open())
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    sheet.Save(writer, SaveOptions.DisableFormatting);
                }

                return keep.Count - 1;
            }
        }

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var entry = zip.GetEntry(SharedStringsEntry);
            return entry == null
                ? new List<string>()
                : LoadXml(entry).Root.Elements(X + "si").Select(si => string.Concat(si.Descendants(X + "t").Select(t => t.Value))).ToList();
        }

        private static XDocument LoadXml(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            {
                return XDocument.Load(stream);
            }
        }

        private static string CellText(XElement cell, IReadOnlyList<string> shared)
        {
            var type = (string)cell.Attribute("t");
            if (type == "s")
            {
                return int.TryParse(cell.Element(X + "v")?.Value, out var index) && index >= 0 && index < shared.Count ? shared[index] : string.Empty;
            }

            if (type == "inlineStr")
            {
                return string.Concat(cell.Descendants(X + "t").Select(t => t.Value));
            }

            return cell.Element(X + "v")?.Value ?? string.Empty;
        }

        private static string Column(string reference)
        {
            return Regex.Match(reference ?? string.Empty, "^[A-Z]+").Value;
        }

        private static string PadColumn(string column)
        {
            return column.PadLeft(3, ' ');
        }
    }
}
