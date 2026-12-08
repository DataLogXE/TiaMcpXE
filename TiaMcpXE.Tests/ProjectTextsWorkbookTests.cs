// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>The project text .xlsx (shape of an ExportProjectTexts file read live) and the text list rows in it.</summary>
    [TestClass]
    public sealed class ProjectTextsWorkbookTests
    {
        private const string Prefix = @"McpBacklog\HMI_1\Text and graphic lists\TL_Lang\Text_list_entry_";

        private static string Shared(params string[] values)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?><x:sst xmlns:x=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + string.Concat(values.Select(v => "<x:si><x:t xml:space=\"preserve\">" + System.Security.SecurityElement.Escape(v) + "</x:t></x:si>"))
                + "</x:sst>";
        }

        private static string Row(int r, params int[] sharedIndexes)
        {
            var columns = "ABCDEFG";
            return "<x:row r=\"" + r + "\">" + string.Concat(sharedIndexes.Select((s, i) => "<x:c r=\"" + columns[i] + r + "\" s=\"0\" t=\"s\"><x:v>" + s + "</x:v></x:c>")) + "</x:row>";
        }

        /// <summary>Folders of this test's workbooks, removed after each test (they piled up in %TEMP%).</summary>
        private readonly List<string> _folders = new List<string>();

        [TestCleanup]
        public void DeleteWorkbooks()
        {
            foreach (var folder in _folders.Where(Directory.Exists))
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private string CreateExport()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"));
            _folders.Add(folder);
            var path = Path.Combine(folder, "export.xlsx");
            Directory.CreateDirectory(folder);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                void Add(string name, string text)
                {
                    using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)))
                    {
                        writer.Write(text);
                    }
                }

                // 0-6 header, 7 category, 8-10 view paths (entry 10 before entry 2), 11 id, 12 empty, 13 other row path
                Add("xl/sharedStrings.xml", Shared(
                    "Category", "ViewPath", "Internal ID", "Substitutions", "en-US*", "de-DE", "ref=\"0\"",
                    "<TextListEntryCategory>", Prefix + "10\\Text", Prefix + "2\\Text", Prefix + "1\\Text", "id", string.Empty,
                    @"McpBacklog\HMI_1\Screens\Main\Title"));
                Add("xl/worksheets/sheet1.xml",
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><x:worksheet xmlns:x=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><x:sheetData>"
                    + Row(1, 0, 1, 2, 3, 4, 5, 6) + Row(2, 7, 13, 11, 12, 12, 12) + Row(3, 7, 8, 11, 12, 12, 12) + Row(4, 7, 9, 11, 12, 12, 12)
                    + Row(5, 7, 10, 11, 12, 12, 12)
                    + "</x:sheetData></x:worksheet>");
            }

            return path;
        }

        [TestMethod]
        public void EntryRowsOfOneListAreOrderedByEntryNumber()
        {
            var rows = ProjectTextsWorkbook.Read(CreateExport(), out var headers);
            CollectionAssert.AreEqual(new[] { "Category", "ViewPath", "Internal ID", "Substitutions", "en-US*", "de-DE", "ref=\"0\"" }, headers);
            var entries = TiaOpennessHmiUnifiedOperations.EntryRows(rows, @"\HMI_1\Text and graphic lists\TL_Lang\Text_list_entry_");
            CollectionAssert.AreEqual(new[] { Prefix + "1\\Text", Prefix + "2\\Text", Prefix + "10\\Text" }, entries.Select(r => r.ViewPath).ToList());
        }

        [TestMethod]
        public void SubsetKeepsTheHeaderAndTheChosenRowsWithNewTexts()
        {
            var source = CreateExport();
            var target = source.Replace(".xlsx", "_import.xlsx");
            var count = ProjectTextsWorkbook.WriteSubset(source, target, new Dictionary<string, Dictionary<string, string>>
            {
                [Prefix + "2\\Text"] = new Dictionary<string, string> { ["en-US*"] = "Two", ["de-DE"] = "Zwei & <drei>" }
            });

            Assert.AreEqual(1, count);
            var rows = ProjectTextsWorkbook.Read(target, out var headers);
            Assert.AreEqual(7, headers.Count);
            Assert.AreEqual(1, rows.Count);
            Assert.AreEqual(Prefix + "2\\Text", rows[0].ViewPath);
            Assert.AreEqual("Two", rows[0].Cells["en-US*"]);
            Assert.AreEqual("Zwei & <drei>", rows[0].Cells["de-DE"]);
            Assert.AreEqual("id", rows[0].Cells["Internal ID"]);
        }
    }
}
