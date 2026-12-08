// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>One PLC alarm text list for <see cref="PlcAlarmTextListWorkbook"/>.</summary>
    internal sealed class PlcAlarmTextListSpec
    {
        public string Name { get; set; }

        /// <summary>ListRange as TIA exports it, e.g. Decimal.</summary>
        public string ListRange { get; set; }

        public string Comment { get; set; }

        public List<(string From, string To, string Text)> Entries { get; } = new List<(string From, string To, string Text)>();
    }

    /// <summary>
    /// Writes the Excel layout that PlcAlarmTextListProvider.ExportToXlsx produces and ImportFromXlsx reads (taken from a TIA V21
    /// export): sheets TextList (Name, ListRange, Comment [culture]) and TextListEntry (Parent, From, To, Text [culture]), custom
    /// property FileContent "Alarm text lists". Lets a client create text lists from JSON without a template file.
    /// </summary>
    internal static class PlcAlarmTextListWorkbook
    {
        /// <summary>Placeholder TIA writes for an empty cell.</summary>
        internal const string NoValue = "<No value>";

        internal static List<PlcAlarmTextListSpec> Parse(string textListsJson)
        {
            JsonNode root;
            try
            {
                root = JsonNode.Parse(textListsJson ?? string.Empty);
            }
            catch (Exception ex)
            {
                throw new ArgumentException("textLists is not valid JSON: " + ex.Message, ex);
            }

            if (root is JsonObject single)
            {
                root = new JsonArray(single.DeepClone());
            }

            if (!(root is JsonArray array) || array.Count == 0)
            {
                throw new ArgumentException("textLists must be a JSON array of {name, listRange, comment, entries:[{from, to, text}]}.");
            }

            var lists = new List<PlcAlarmTextListSpec>();
            foreach (var node in array)
            {
                if (!(node is JsonObject o))
                {
                    throw new ArgumentException("Every textLists item must be an object with name and entries.");
                }

                var spec = new PlcAlarmTextListSpec
                {
                    Name = Text(o, "name"),
                    ListRange = Text(o, "listRange") ?? "Decimal",
                    Comment = Text(o, "comment")
                };
                if (string.IsNullOrWhiteSpace(spec.Name))
                {
                    throw new ArgumentException("A text list without name: every textLists item needs name.");
                }

                if (o["entries"] is JsonArray entries)
                {
                    foreach (var e in entries)
                    {
                        if (!(e is JsonObject entry))
                        {
                            throw new ArgumentException("Entries of '" + spec.Name + "' must be objects {from, to, text}.");
                        }

                        var from = Text(entry, "from") ?? Text(entry, "value");
                        if (string.IsNullOrWhiteSpace(from))
                        {
                            throw new ArgumentException("An entry of '" + spec.Name + "' has no from.");
                        }

                        spec.Entries.Add((from, Text(entry, "to") ?? from, Text(entry, "text") ?? string.Empty));
                    }
                }

                lists.Add(spec);
            }

            var duplicate = lists.GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
            {
                throw new ArgumentException("Text list '" + duplicate.Key + "' is given twice.");
            }

            return lists;
        }

        internal static void Write(string path, IReadOnlyList<PlcAlarmTextListSpec> lists, string culture)
        {
            var sheet1 = new List<string[]> { new[] { "Name", "ListRange", "Comment [" + culture + "]" } };
            var sheet2 = new List<string[]> { new[] { "Parent", "From", "To", "Text [" + culture + "]" } };
            foreach (var list in lists)
            {
                sheet1.Add(new[] { list.Name, list.ListRange, Cell(list.Comment) });
                foreach (var entry in list.Entries)
                {
                    sheet2.Add(new[] { list.Name, entry.From, entry.To, Cell(entry.Text) });
                }
            }

            var shared = new List<string>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            string Sheet(List<string[]> rows)
            {
                var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><x:worksheet xmlns:x=\"" + Main + "\"><x:sheetData>");
                for (var r = 0; r < rows.Count; r++)
                {
                    sb.Append("<x:row r=\"").Append(r + 1).Append("\">");
                    for (var c = 0; c < rows[r].Length; c++)
                    {
                        var value = rows[r][c] ?? string.Empty;
                        if (!index.TryGetValue(value, out var i))
                        {
                            i = shared.Count;
                            index[value] = i;
                            shared.Add(value);
                        }

                        sb.Append("<x:c r=\"").Append((char)('A' + c)).Append(r + 1).Append("\" s=\"0\" t=\"s\"><x:v>").Append(i).Append("</x:v></x:c>");
                    }

                    sb.Append("</x:row>");
                }

                return sb.Append("</x:sheetData></x:worksheet>").ToString();
            }

            var sheet1Xml = Sheet(sheet1);
            var sheet2Xml = Sheet(sheet2);
            var sst = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><x:sst uniqueCount=\"" + shared.Count + "\" xmlns:x=\"" + Main + "\">");
            foreach (var s in shared)
            {
                sst.Append("<x:si><x:t xml:space=\"preserve\">").Append(SecurityElement.Escape(s)).Append("</x:t></x:si>");
            }

            sst.Append("</x:sst>");

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Add(zip, "[Content_Types].xml", ContentTypes);
                Add(zip, "_rels/.rels", RootRels);
                Add(zip, "docProps/custom.xml", CustomProperties);
                Add(zip, "xl/workbook.xml", Workbook);
                Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
                Add(zip, "xl/styles.xml", Styles);
                Add(zip, "xl/worksheets/sheet1.xml", sheet1Xml);
                Add(zip, "xl/worksheets/sheet2.xml", sheet2Xml);
                Add(zip, "xl/sharedStrings.xml", sst.ToString());
            }
        }

        private static string Text(JsonObject o, string key)
        {
            var node = o[key];
            return node == null ? null : node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToJsonString();
        }

        private static string Cell(string value)
        {
            return string.IsNullOrEmpty(value) ? NoValue : value;
        }

        private static void Add(ZipArchive zip, string name, string content)
        {
            using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        private const string ContentTypes =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\" />"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\" />"
            + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\" />"
            + "<Override PartName=\"/docProps/custom.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.custom-properties+xml\" />"
            + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\" />"
            + "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\" />"
            + "<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\" />"
            + "</Types>";

        private const string RootRels =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Type=\"" + Rel + "/officeDocument\" Target=\"/xl/workbook.xml\" Id=\"R1\" />"
            + "<Relationship Type=\"" + Rel + "/custom-properties\" Target=\"/docProps/custom.xml\" Id=\"R2\" />"
            + "</Relationships>";

        private const string CustomProperties =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><op:Properties xmlns:op=\"http://schemas.openxmlformats.org/officeDocument/2006/custom-properties\">"
            + "<op:property fmtid=\"{D5CDD505-2E9C-101B-9397-08002B2CF9AE}\" pid=\"2\" name=\"FileVersion\"><vt:lpwstr xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">1</vt:lpwstr></op:property>"
            + "<op:property fmtid=\"{D5CDD505-2E9C-101B-9397-08002B2CF9AE}\" pid=\"3\" name=\"FileContent\"><vt:lpwstr xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">Alarm text lists</vt:lpwstr></op:property>"
            + "</op:Properties>";

        private const string Workbook =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><x:workbook xmlns:x=\"" + Main + "\"><x:sheets>"
            + "<x:sheet name=\"TextList\" sheetId=\"1\" r:id=\"R3\" xmlns:r=\"" + Rel + "\" />"
            + "<x:sheet name=\"TextListEntry\" sheetId=\"2\" r:id=\"R4\" xmlns:r=\"" + Rel + "\" />"
            + "</x:sheets></x:workbook>";

        private const string WorkbookRels =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Type=\"" + Rel + "/styles\" Target=\"/xl/styles.xml\" Id=\"R5\" />"
            + "<Relationship Type=\"" + Rel + "/worksheet\" Target=\"/xl/worksheets/sheet1.xml\" Id=\"R3\" />"
            + "<Relationship Type=\"" + Rel + "/worksheet\" Target=\"/xl/worksheets/sheet2.xml\" Id=\"R4\" />"
            + "<Relationship Type=\"" + Rel + "/sharedStrings\" Target=\"/xl/sharedStrings.xml\" Id=\"R6\" />"
            + "</Relationships>";

        private const string Styles =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><x:styleSheet xmlns:x=\"" + Main + "\"><x:numFmts count=\"0\" />"
            + "<x:fonts count=\"1\"><x:font><x:sz val=\"11\" /><x:name val=\"Calibri\" /></x:font></x:fonts>"
            + "<x:fills count=\"2\"><x:fill><x:patternFill patternType=\"none\" /></x:fill><x:fill><x:patternFill patternType=\"gray125\" /></x:fill></x:fills>"
            + "<x:borders count=\"1\"><x:border><x:left /><x:right /><x:top /><x:bottom /><x:diagonal /></x:border></x:borders>"
            + "<x:cellStyleXfs count=\"1\"><x:xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" /></x:cellStyleXfs>"
            + "<x:cellXfs count=\"1\"><x:xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\" /></x:cellXfs>"
            + "<x:cellStyles count=\"1\"><x:cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\" /></x:cellStyles>"
            + "<x:dxfs count=\"0\" /><x:tableStyles count=\"0\" /></x:styleSheet>";
    }
}
