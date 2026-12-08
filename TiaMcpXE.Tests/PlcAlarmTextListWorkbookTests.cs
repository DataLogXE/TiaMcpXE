// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class PlcAlarmTextListWorkbookTests
    {
        [TestMethod]
        public void JsonTextListsBecomeTheExportLayout()
        {
            // Text lists could only be created from an XLSX copied out of a TIA export.
            var lists = PlcAlarmTextListWorkbook.Parse(
                "[{\"name\":\"TL_Test\",\"entries\":[{\"from\":\"0\",\"text\":\"Off\"},{\"from\":2,\"to\":5,\"text\":\"Fault <A&B>\"}]}]");
            Assert.AreEqual(1, lists.Count);
            Assert.AreEqual("Decimal", lists[0].ListRange);
            Assert.AreEqual(("2", "5", "Fault <A&B>"), lists[0].Entries[1]);
            Assert.AreEqual("0", lists[0].Entries[0].To);

            var path = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"), "lists.xlsx");
            try
            {
                PlcAlarmTextListWorkbook.Write(path, lists, "en-US");
                using (var zip = ZipFile.OpenRead(path))
                {
                    var workbook = Read(zip, "xl/workbook.xml");
                    StringAssert.Contains(workbook, "name=\"TextList\"");
                    StringAssert.Contains(workbook, "name=\"TextListEntry\"");
                    StringAssert.Contains(Read(zip, "docProps/custom.xml"), ">Alarm text lists<");
                    var shared = Read(zip, "xl/sharedStrings.xml");
                    StringAssert.Contains(shared, ">Text [en-US]<");
                    StringAssert.Contains(shared, ">Comment [en-US]<");
                    StringAssert.Contains(shared, ">&lt;No value&gt;<");
                    StringAssert.Contains(shared, ">Fault &lt;A&amp;B&gt;<");
                    StringAssert.Contains(Read(zip, "xl/worksheets/sheet2.xml"), "r=\"D3\"");
                }
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), recursive: true);
            }
        }

        [TestMethod]
        public void InvalidTextListsAreRejected()
        {
            Assert.ThrowsException<ArgumentException>(() => PlcAlarmTextListWorkbook.Parse("[]"));
            Assert.ThrowsException<ArgumentException>(() => PlcAlarmTextListWorkbook.Parse("[{\"entries\":[]}]"));
            Assert.ThrowsException<ArgumentException>(() => PlcAlarmTextListWorkbook.Parse("[{\"name\":\"A\"},{\"name\":\"a\"}]"));
            Assert.ThrowsException<ArgumentException>(() => PlcAlarmTextListWorkbook.Parse("[{\"name\":\"A\",\"entries\":[{\"text\":\"x\"}]}]"));
        }

        private static string Read(ZipArchive zip, string name)
        {
            using (var reader = new StreamReader(zip.GetEntry(name).Open()))
            {
                return reader.ReadToEnd();
            }
        }
    }
}
