// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class PlcXlsxPatchesTests
    {
        private const string Inherited = "### Inherited from Type ###";

        // Header and row of a TIA V21 alarm instance text export (OpenPEData sample 044), shortened to two additional texts.
        private static List<string[]> AlarmRows()
        {
            return new List<string[]>
            {
                new[]
                {
                    "Location", "Alarm name", "Alarm class",
                    "\"Alarm text\" - English (United States) / [en-US] / Event text", "FieldInfo / \"Alarm text\" / Event text",
                    "\"Info text\" - English (United States) / [en-US] / Info text", "FieldInfo / \"Info text\" / Info text",
                    "\"Additional text 1\" - English (United States) / [en-US] / Additional text 1", "FieldInfo / \"Additional text 1\" / Additional text 1"
                },
                new[] { "FB_Alarm_DB", "Alarm_1", "Acknowledgement", "Pump alarm", "", "Pump info", "", Inherited, "" },
                new[] { "TO_Speed_5_0", "MC Alarm", Inherited, Inherited, "", Inherited, "", Inherited, "" }
            };
        }

        // Header and row of a TIA V21 ProDiag supervision export (OpenPEData sample 057).
        private static List<string[]> SupervisionRows()
        {
            return new List<string[]>
            {
                new[]
                {
                    "ProDiag FB Namespace", "ProDiag FB Name", "ID", "Supervised tag", "Name", "Label of Instance", "Trigger",
                    "Type of supervision", "Category", "Subcategory 1", "Subcategory 2", "Delay time", "Condition 1", "C1 trigger",
                    "Condition 2", "C2 trigger", "Condition 3", "C3 trigger",
                    "\"Specific text field\" - English (United States) / [en-US] / Event text", "FieldInfo / \"Specific text field\" / Event text",
                    "Tag 1 (SD_4)", "Tag 2 (SD_5)", "Tag 3 (SD_6)", "BelongsToUnit"
                },
                new[] { "", "ProDiag_FB", "1", "\"Tag_Bool_1\"", "Sup_1", "", "False", "O", "1", "", "", "T#0ms", "", "False", "", "False", "", "False", "Monitoring", "", "", "", "", "" }
            };
        }

        [TestMethod]
        public void AlarmTextChangesOnlyTheNamedCells()
        {
            var rows = AlarmRows();
            var changes = PlcXlsxPatches.ApplyAlarmTexts(
                rows,
                PlcXlsxPatches.ParseItems("[{\"location\":\"FB_Alarm_DB\",\"alarm\":\"Alarm_1\",\"alarmText\":\"Pump overload\",\"additionalText1\":\"Motor 1\"}]", "alarms"),
                "en-US");

            Assert.AreEqual(1, changes.Count);
            Assert.AreEqual("Pump overload", rows[1][3]);
            Assert.AreEqual("Pump info", rows[1][5], "A field the JSON does not name keeps its value.");
            Assert.AreEqual("Motor 1", rows[1][7]);
            Assert.AreEqual(Inherited, rows[2][3], "Other alarms stay as exported.");
        }

        /// <summary>TIA skips a row that inherits a text in one language and sets it in another, with a warning only.</summary>
        [TestMethod]
        public void InheritedAlarmTextNeedsAllLanguages()
        {
            List<string[]> Rows() => new List<string[]>
            {
                new[]
                {
                    "Location", "Alarm name", "\"Alarm text\" - English (United States) / [en-US] / Event text",
                    "\"Meldetext\" - German (Germany) / [de-DE] / Event text", "\"Info text\" - English (United States) / [en-US] / Info text"
                },
                new[] { "DB_Alarm", "Al1", Inherited, Inherited, Inherited }
            };
            const string one = "{\"location\":\"DB_Alarm\",\"alarm\":\"Al1\",\"alarmText\":\"Pump\"}";

            var ex = Assert.ThrowsException<ArgumentException>(() => PlcXlsxPatches.ApplyAlarmTexts(Rows(), PlcXlsxPatches.ParseItems("[" + one + "]", "alarms"), "en-US"));
            StringAssert.Contains(ex.Message, "[de-DE]");
            Assert.IsFalse(ex.Message.Contains("Info text"), "A field that is not written may stay inherited.");

            var rows = Rows();
            PlcXlsxPatches.ApplyAlarmTexts(
                rows, PlcXlsxPatches.ParseItems("[" + one + ",{\"location\":\"DB_Alarm\",\"alarm\":\"Al1\",\"alarmText\":\"Pumpe\",\"culture\":\"de-DE\"}]", "alarms"), "en-US");
            CollectionAssert.AreEqual(new[] { "DB_Alarm", "Al1", "Pump", "Pumpe", Inherited }, rows[1], "The German column is found by its culture, not by the English label.");
        }

        [TestMethod]
        public void NotTakenAlarmTextsAreFound()
        {
            var rows = AlarmRows();
            var changes = PlcXlsxPatches.ApplyAlarmTexts(
                rows, PlcXlsxPatches.ParseItems("[{\"location\":\"FB_Alarm_DB\",\"alarm\":\"Alarm_1\",\"alarmText\":\"Pump overload\"}]", "alarms"), "en-US");

            Assert.AreEqual(0, PlcXlsxPatches.NotTaken(rows, changes).Count);
            StringAssert.Contains(PlcXlsxPatches.NotTaken(AlarmRows(), changes).Single(), "FB_Alarm_DB/Alarm_1");
        }

        [TestMethod]
        public void AlarmTextNamesMissingAlarmAndLanguage()
        {
            var unknown = Assert.ThrowsException<ArgumentException>(() => PlcXlsxPatches.ApplyAlarmTexts(
                AlarmRows(), PlcXlsxPatches.ParseItems("[{\"location\":\"FB_Alarm_DB\",\"alarm\":\"Alarm_9\",\"alarmText\":\"x\"}]", "alarms"), "en-US"));
            StringAssert.Contains(unknown.Message, "FB_Alarm_DB/Alarm_1");

            var language = Assert.ThrowsException<ArgumentException>(() => PlcXlsxPatches.ApplyAlarmTexts(
                AlarmRows(), PlcXlsxPatches.ParseItems("[{\"location\":\"FB_Alarm_DB\",\"alarm\":\"Alarm_1\",\"alarmText\":\"x\",\"culture\":\"de-DE\"}]", "alarms"), "en-US"));
            StringAssert.Contains(language.Message, "de-DE");
        }

        [TestMethod]
        public void SupervisionIsChangedByIdAndAddedWithDefaults()
        {
            var rows = SupervisionRows();
            var changes = PlcXlsxPatches.ApplySupervisions(
                rows,
                PlcXlsxPatches.ParseItems(
                    "[{\"fb\":\"ProDiag_FB\",\"id\":\"1\",\"text\":\"Pump not running\"},"
                    + "{\"fb\":\"ProDiag_FB\",\"supervisedTag\":\"\\\"Tag_Bool_2\\\"\",\"name\":\"Sup_2\",\"type\":\"O\",\"category\":\"2\",\"tag1\":\"\\\"Speed\\\"\"}]",
                    "supervisions"),
                "en-US");

            Assert.AreEqual(2, changes.Count);
            Assert.AreEqual("updated", changes[0].Action);
            Assert.AreEqual("Pump not running", rows[1][18]);
            Assert.AreEqual("added", changes[1].Action);
            Assert.AreEqual(3, rows.Count);
            Assert.AreEqual("2", rows[2][2], "The new supervision gets the next free ID of its FB.");
            Assert.AreEqual("\"Tag_Bool_2\"", rows[2][3]);
            Assert.AreEqual("False", rows[2][6]);
            Assert.AreEqual("T#0ms", rows[2][11]);
            Assert.AreEqual("2", rows[2][8]);
            Assert.AreEqual("\"Speed\"", rows[2][20]);
        }

        [TestMethod]
        public void NewSupervisionNeedsTagAndType()
        {
            var ex = Assert.ThrowsException<ArgumentException>(() => PlcXlsxPatches.ApplySupervisions(
                SupervisionRows(), PlcXlsxPatches.ParseItems("[{\"fb\":\"ProDiag_FB\",\"name\":\"Sup_9\"}]", "supervisions"), "en-US"));
            StringAssert.Contains(ex.Message, "supervisedTag");
        }

        [TestMethod]
        public void SheetIsReplacedAndTheRestOfTheWorkbookKept()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                var source = Path.Combine(folder, "source.xlsx");
                var spec = new PlcAlarmTextListSpec { Name = "TL_Motor", ListRange = "Decimal" };
                spec.Entries.Add(("0", "0", "Off"));
                PlcAlarmTextListWorkbook.Write(source, new[] { spec }, "en-US");

                var rows = PlcXlsxSheet.Read(source, "TextListEntry");
                Assert.AreEqual("Off", rows[1][3]);
                rows[1][3] = "Stopped & idle";
                rows.Add(new[] { "TL_Motor", "1", "1", "Running" });

                var target = Path.Combine(folder, "target.xlsx");
                PlcXlsxSheet.WriteCopy(source, target, "TextListEntry", rows);

                var written = PlcXlsxSheet.Read(target, "TextListEntry");
                Assert.AreEqual(3, written.Count);
                Assert.AreEqual("Stopped & idle", written[1][3]);
                Assert.AreEqual("Running", written[2][3]);
                Assert.AreEqual("TL_Motor", PlcXlsxSheet.Read(target, "TextList")[1][0], "Other sheets are kept.");
                using (var zip = ZipFile.OpenRead(target))
                {
                    Assert.IsNotNull(zip.GetEntry("docProps/custom.xml"), "The FileContent property TIA checks is kept.");
                }
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
        }

        [TestMethod]
        public void ColumnNamesGoPastZ()
        {
            Assert.AreEqual("A", PlcXlsxSheet.ColumnName(0));
            Assert.AreEqual("Y", PlcXlsxSheet.ColumnName(24));
            Assert.AreEqual("AA", PlcXlsxSheet.ColumnName(26));
        }
    }
}
