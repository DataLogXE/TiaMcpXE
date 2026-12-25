// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>One changed or added row of a <see cref="PlcXlsxPatches"/> run.</summary>
    internal sealed class PlcXlsxRowChange
    {
        public string Key { get; set; }

        public string Action { get; set; }

        public List<string> Columns { get; } = new List<string>();

        /// <summary>Row in the sheet and the text cells written there (column index and value).</summary>
        public int RowIndex { get; set; }

        public Dictionary<int, string> Cells { get; } = new Dictionary<int, string>();
    }

    /// <summary>
    /// Applies JSON changes to the rows of TIA's alarm instance text and ProDiag supervision exports (layouts taken from TIA
    /// V21 exports, OpenPEData samples 044, 052 and 057). Rows and columns the JSON does not name stay as exported, so
    /// inherited values ("### Inherited from Type ###") and other languages are imported unchanged.
    /// </summary>
    internal static class PlcXlsxPatches
    {
        internal const string InstanceAlarmSheet = "Instance alarms";
        internal const string SupervisionSheet = "ProDiag Supervisions";
        internal const string InheritedText = "### Inherited from Type ###";

        private static readonly string[] AlarmTextFields =
        {
            "alarmText:Alarm text", "infoText:Info text",
            "additionalText1:Additional text 1", "additionalText2:Additional text 2", "additionalText3:Additional text 3",
            "additionalText4:Additional text 4", "additionalText5:Additional text 5", "additionalText6:Additional text 6",
            "additionalText7:Additional text 7", "additionalText8:Additional text 8", "additionalText9:Additional text 9"
        };

        private static readonly Dictionary<string, string> SupervisionColumns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["fbNamespace"] = "ProDiag FB Namespace",
            ["fb"] = "ProDiag FB Name",
            ["id"] = "ID",
            ["supervisedTag"] = "Supervised tag",
            ["name"] = "Name",
            ["instanceLabel"] = "Label of Instance",
            ["trigger"] = "Trigger",
            ["type"] = "Type of supervision",
            ["category"] = "Category",
            ["subcategory1"] = "Subcategory 1",
            ["subcategory2"] = "Subcategory 2",
            ["delayTime"] = "Delay time",
            ["condition1"] = "Condition 1",
            ["condition1Trigger"] = "C1 trigger",
            ["condition2"] = "Condition 2",
            ["condition2Trigger"] = "C2 trigger",
            ["condition3"] = "Condition 3",
            ["condition3Trigger"] = "C3 trigger",
            ["belongsToUnit"] = "BelongsToUnit"
        };

        /// <summary>Defaults of a new supervision row, as TIA exports them for an unset value.</summary>
        private static readonly Dictionary<string, string> SupervisionDefaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Trigger"] = "False",
            ["Delay time"] = "T#0ms",
            ["C1 trigger"] = "False",
            ["C2 trigger"] = "False",
            ["C3 trigger"] = "False"
        };

        internal static JsonArray ParseItems(string json, string argumentName)
        {
            JsonNode root;
            try
            {
                root = JsonNode.Parse(json ?? string.Empty);
            }
            catch (Exception ex)
            {
                throw new ArgumentException(argumentName + " is not valid JSON: " + ex.Message, ex);
            }

            if (root is JsonObject single)
            {
                root = new JsonArray(single.DeepClone());
            }

            if (!(root is JsonArray array) || array.Count == 0 || array.Any(n => !(n is JsonObject)))
            {
                throw new ArgumentException(argumentName + " must be a JSON array of objects.");
            }

            return array;
        }

        /// <summary>
        /// Changes alarm instance texts: every item names location and alarm (as in the export) and the fields to set:
        /// alarmClass, alarmText, infoText, additionalText1..9 in <c>culture</c> (item) or <paramref name="defaultCulture"/>.
        /// </summary>
        internal static List<PlcXlsxRowChange> ApplyAlarmTexts(List<string[]> rows, JsonArray items, string defaultCulture)
        {
            var header = RequireHeader(rows, "Location", InstanceAlarmSheet);
            var location = Column(header, "Location");
            var alarm = RequireColumn(header, "Alarm name", InstanceAlarmSheet);
            var changes = new List<PlcXlsxRowChange>();
            foreach (JsonObject item in items)
            {
                var loc = Text(item, "location") ?? throw new ArgumentException("Every alarms item needs location (the Location column of the export, e.g. the instance DB).");
                var name = Text(item, "alarm") ?? Text(item, "alarmName") ?? throw new ArgumentException("Every alarms item needs alarm (the Alarm name column of the export).");
                var culture = Text(item, "culture") ?? defaultCulture;
                var rowIndex = FindRow(rows, r => Same(Cell(r, location), loc) && Same(Cell(r, alarm), name));
                if (rowIndex < 0)
                {
                    throw new ArgumentException(
                        "Alarm '" + name + "' at '" + loc + "' is not in the export; alarms: "
                        + string.Join(", ", rows.Skip(1).Take(20).Select(r => Cell(r, location) + "/" + Cell(r, alarm))) + (rows.Count > 21 ? ", ..." : string.Empty) + ".");
                }

                var change = new PlcXlsxRowChange { Key = loc + "/" + name, Action = "updated" };
                var alarmClass = Text(item, "alarmClass");
                if (alarmClass != null)
                {
                    SetCell(rows, rowIndex, RequireColumn(header, "Alarm class", InstanceAlarmSheet), alarmClass);
                    change.Columns.Add("Alarm class");
                }

                foreach (var field in AlarmTextFields)
                {
                    var key = field.Substring(0, field.IndexOf(':'));
                    var value = Text(item, key);
                    if (value == null)
                    {
                        continue;
                    }

                    var column = TextColumn(header, field.Substring(field.IndexOf(':') + 1), culture, InstanceAlarmSheet);
                    SetCell(rows, rowIndex, column, value);
                    change.Columns.Add(header[column]);
                    change.Cells[column] = value;
                }

                if (change.Columns.Count == 0)
                {
                    throw new ArgumentException("Alarm '" + name + "' at '" + loc + "': nothing to set (alarmClass, alarmText, infoText or additionalText1..9).");
                }

                change.RowIndex = rowIndex;
                changes.Add(change);
            }

            RequireSameInheritance(rows, header, changes);
            return changes;
        }

        /// <summary>
        /// TIA imports a row only when a text is inherited from the type alarm in all languages or in none, and reports a
        /// refused row just as a warning in its log. So a mixed row is refused before the import, with the missing languages.
        /// </summary>
        private static void RequireSameInheritance(List<string[]> rows, string[] header, List<PlcXlsxRowChange> changes)
        {
            foreach (var change in changes)
            {
                foreach (var column in change.Cells.Keys)
                {
                    var field = header[column].Substring(header[column].LastIndexOf(" / ", StringComparison.Ordinal));
                    var languages = Enumerable.Range(0, header.Length)
                        .Where(c => header[c].StartsWith("\"", StringComparison.Ordinal) && header[c].EndsWith("]" + field, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    var inherited = languages.Where(c => Same(Cell(rows[change.RowIndex], c), InheritedText)).ToList();
                    if (inherited.Count == 0 || inherited.Count == languages.Count)
                    {
                        continue;
                    }

                    throw new ArgumentException(
                        "Alarm '" + change.Key + "': TIA takes a text only when it is inherited from the type alarm in all languages or in none. "
                        + "Still inherited: " + string.Join("; ", inherited.Select(c => header[c]))
                        + ". Add one alarms item per language (same location and alarm, with culture and the text of that language).");
                }
            }
        }

        /// <summary>Changed alarm texts that a new export does not show (key and column), so TIA did not take them.</summary>
        internal static List<string> NotTaken(List<string[]> rows, List<PlcXlsxRowChange> changes)
        {
            var header = RequireHeader(rows, "Location", InstanceAlarmSheet);
            var location = Column(header, "Location");
            var alarm = RequireColumn(header, "Alarm name", InstanceAlarmSheet);
            var missing = new List<string>();
            foreach (var change in changes)
            {
                var row = rows.Skip(1).FirstOrDefault(r => Same(Cell(r, location) + "/" + Cell(r, alarm), change.Key));
                missing.AddRange(change.Cells
                    .Where(c => row == null || !string.Equals(Cell(row, c.Key).Trim(), (c.Value ?? string.Empty).Trim(), StringComparison.Ordinal))
                    .Select(c => change.Key + ": " + header[c.Key]));
            }

            return missing;
        }

        /// <summary>
        /// Changes or adds ProDiag supervisions: an item with fb and id (or fb and name) that exists is changed, otherwise a row
        /// is added (fb, supervisedTag and type needed; id defaults to the next free one of the FB). text goes to the
        /// "Specific text field" column of <c>culture</c>; <c>columns</c> sets further export columns by their header.
        /// </summary>
        internal static List<PlcXlsxRowChange> ApplySupervisions(List<string[]> rows, JsonArray items, string defaultCulture)
        {
            var header = RequireHeader(rows, "ProDiag FB Name", SupervisionSheet);
            var fbColumn = RequireColumn(header, "ProDiag FB Name", SupervisionSheet);
            var idColumn = RequireColumn(header, "ID", SupervisionSheet);
            var nameColumn = RequireColumn(header, "Name", SupervisionSheet);
            var changes = new List<PlcXlsxRowChange>();
            foreach (JsonObject item in items)
            {
                var fb = Text(item, "fb") ?? throw new ArgumentException("Every supervisions item needs fb (the ProDiag FB Name column, e.g. ProDiag_FB).");
                var id = Text(item, "id");
                var name = Text(item, "name");
                var rowIndex = id != null
                    ? FindRow(rows, r => Same(Cell(r, fbColumn), fb) && Same(Cell(r, idColumn), id))
                    : name != null ? FindRow(rows, r => Same(Cell(r, fbColumn), fb) && Same(Cell(r, nameColumn), name)) : -1;
                var change = new PlcXlsxRowChange();
                if (rowIndex < 0)
                {
                    if (Text(item, "supervisedTag") == null || Text(item, "type") == null)
                    {
                        throw new ArgumentException(
                            "Supervision " + (id ?? name ?? "(new)") + " of '" + fb + "' does not exist; a new supervision needs supervisedTag and type "
                            + "(Type of supervision as exported, e.g. O for operand).");
                    }

                    var row = new string[header.Length];
                    for (var c = 0; c < row.Length; c++)
                    {
                        row[c] = SupervisionDefaults.TryGetValue(header[c], out var d) ? d : string.Empty;
                    }

                    row[fbColumn] = fb;
                    row[idColumn] = id ?? NextSupervisionId(rows, fbColumn, idColumn, fb);
                    rows.Add(row);
                    rowIndex = rows.Count - 1;
                    change.Action = "added";
                }
                else
                {
                    change.Action = "updated";
                }

                foreach (var pair in item)
                {
                    if (pair.Key == "fb" || pair.Key == "culture" || pair.Key == "text" || pair.Key == "columns"
                        || (pair.Key == "id" && change.Action == "updated"))
                    {
                        continue;
                    }

                    if (!SupervisionColumns.TryGetValue(pair.Key, out var headerName))
                    {
                        if (pair.Key.StartsWith("tag", StringComparison.OrdinalIgnoreCase)
                            && int.TryParse(pair.Key.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tagNumber))
                        {
                            var tagColumn = Array.FindIndex(header, h => h.StartsWith("Tag " + tagNumber + " ", StringComparison.OrdinalIgnoreCase) || Same(h, "Tag " + tagNumber));
                            if (tagColumn < 0)
                            {
                                throw new ArgumentException("The export has no column Tag " + tagNumber + ".");
                            }

                            SetCell(rows, rowIndex, tagColumn, Text(item, pair.Key));
                            change.Columns.Add(header[tagColumn]);
                            continue;
                        }

                        throw new ArgumentException(
                            "Unknown supervisions key '" + pair.Key + "'; use " + string.Join(", ", SupervisionColumns.Keys)
                            + ", tag1..3, text, culture or columns {\"<export header>\": value}.");
                    }

                    var column = RequireColumn(header, headerName, SupervisionSheet);
                    SetCell(rows, rowIndex, column, Text(item, pair.Key));
                    change.Columns.Add(headerName);
                }

                var text = Text(item, "text");
                if (text != null)
                {
                    var column = TextColumn(header, "Specific text field", Text(item, "culture") ?? defaultCulture, SupervisionSheet);
                    SetCell(rows, rowIndex, column, text);
                    change.Columns.Add(header[column]);
                }

                if (item["columns"] is JsonObject extra)
                {
                    foreach (var pair in extra)
                    {
                        var column = RequireColumn(header, pair.Key, SupervisionSheet);
                        SetCell(rows, rowIndex, column, pair.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : pair.Value?.ToJsonString() ?? string.Empty);
                        change.Columns.Add(pair.Key);
                    }
                }

                change.Key = fb + "/" + Cell(rows[rowIndex], idColumn) + (string.IsNullOrEmpty(Cell(rows[rowIndex], nameColumn)) ? string.Empty : " " + Cell(rows[rowIndex], nameColumn));
                changes.Add(change);
            }

            return changes;
        }

        private static string NextSupervisionId(List<string[]> rows, int fbColumn, int idColumn, string fb)
        {
            var max = rows.Skip(1)
                .Where(r => Same(Cell(r, fbColumn), fb))
                .Select(r => int.TryParse(Cell(r, idColumn), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max();
            return (max + 1).ToString(CultureInfo.InvariantCulture);
        }

        private static string[] RequireHeader(List<string[]> rows, string firstColumn, string sheet)
        {
            if (rows.Count == 0 || Column(rows[0], firstColumn) < 0)
            {
                throw new ArgumentException("Sheet '" + sheet + "' of the export has no header row with " + firstColumn + ".");
            }

            return rows[0];
        }

        private static int Column(string[] header, string name)
        {
            return Array.FindIndex(header, h => Same(h, name));
        }

        private static int RequireColumn(string[] header, string name, string sheet)
        {
            var index = Column(header, name);
            if (index < 0)
            {
                throw new ArgumentException("Sheet '" + sheet + "' of the export has no column '" + name + "'.");
            }

            return index;
        }

        /// <summary>Column of a language dependent field, header <c>"Alarm text" - English (United States) / [en-US] / Event text</c>.</summary>
        internal static int TextColumn(string[] header, string label, string culture, string sheet)
        {
            // TIA writes the first part in the column's own language ("Meldetext" - German (Germany) / [de-DE] / Event text);
            // only the last part is the same in every language.
            var field = " / " + (label == "Alarm text" || label == "Specific text field" ? "Event text" : label);
            var tag = "[" + culture + "]" + field;
            var index = Array.FindIndex(header, h => h.StartsWith("\"", StringComparison.Ordinal) && h.EndsWith(tag, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                var available = header.Where(h => h.StartsWith("\"", StringComparison.Ordinal) && h.EndsWith("]" + field, StringComparison.OrdinalIgnoreCase)).ToList();
                throw new ArgumentException(
                    "Sheet '" + sheet + "' of the export has no column for " + label + " in " + culture + "; "
                    + (available.Count == 0 ? "the export has no " + label + " column." : "columns: " + string.Join("; ", available) + "."));
            }

            return index;
        }

        private static int FindRow(List<string[]> rows, Func<string[], bool> match)
        {
            for (var i = 1; i < rows.Count; i++)
            {
                if (match(rows[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private static void SetCell(List<string[]> rows, int rowIndex, int column, string value)
        {
            var row = rows[rowIndex];
            if (row.Length <= column)
            {
                Array.Resize(ref row, Math.Max(column + 1, rows[0].Length));
                for (var i = 0; i < row.Length; i++)
                {
                    row[i] = row[i] ?? string.Empty;
                }

                rows[rowIndex] = row;
            }

            row[column] = value ?? string.Empty;
        }

        private static string Cell(string[] row, int column)
        {
            return column >= 0 && column < row.Length ? row[column] ?? string.Empty : string.Empty;
        }

        private static bool Same(string a, string b)
        {
            return string.Equals((a ?? string.Empty).Trim().Trim('"'), (b ?? string.Empty).Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
        }

        private static string Text(JsonObject o, string key)
        {
            var node = o[key];
            return node == null ? null : node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToJsonString();
        }
    }
}
