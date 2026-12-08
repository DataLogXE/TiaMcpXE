// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private static readonly HashSet<string> CoreHmiTagXmlAttributeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Connection", "PlcName", "PlcTag", "InitialValue",
            "InitialMinValue", "InitialMaxValue", "Comment",
            "LinearScaling", "PlcStartValue", "PlcEndValue", "HmiStartValue", "HmiEndValue",
            "Scope", "DataType", "Persistent", "AcquisitionCycle", "AcquisitionMode", "Name"
        };

        private static readonly HashSet<string> TagTableXmlReservedElements = new HashSet<string>(StringComparer.Ordinal)
        {
            "HmiTagComposition", "HmiDiscreteAlarmComposition"
        };

        public static object ExportTagTableXml(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tableName,
            string exportDir,
            string fileName,
            bool includeAlarms)
        {
            RequireName(tableName, "tia.project.hmi_unified.tag_table.export_xml");
            RequireDirectory(exportDir, "exportDir", "tia.project.hmi_unified.tag_table.export_xml");

            var hmi = ResolveHmiSoftware(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                "tia.project.hmi_unified.tag_table.export_xml");
            var table = FindTagTable(hmi, tableName);
            if (table == null)
            {
                throw new InvalidOperationException("Tag table not found: " + tableName.Trim());
            }

            var root = BuildTagTableXml(table);
            var tagCount = root.Element("HmiTagComposition")?.Elements("HmiTag").Count() ?? 0;

            var alarmCount = 0;
            if (includeAlarms)
            {
                alarmCount = ExportTagTableDiscreteAlarmsXml(root, hmi, table);
            }

            var filePath = ResolveXmlFilePath(exportDir, tableName.Trim(), fileName);
            WriteXmlDocument(root, filePath);
            HmiXmlImportPolicy.RecordExport("tagTable", deviceKey, tableName, DateTime.UtcNow);

            return new
            {
                exported = true,
                exportDir = Path.GetFullPath(exportDir.Trim()),
                file = filePath,
                tagCount,
                alarmCount,
                includeAlarms,
                hint = "To read tags use TiaHmiUnified(list | get, tag) without a file; to change them use set/tag, create/tag "
                    + "(TiaBatch for many). A re-import deletes and recreates the whole table; see TiaHmiUnified(help, topic="
                    + HmiXmlImportPolicy.HelpTopic + ")."
            };
        }

        public static object ImportTagTableXml(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tableName,
            string importDir,
            string fileName,
            bool includeAlarms,
            string justification = null,
            string missingOperation = null,
            bool confirmReplace = false,
            bool saveFirst = false)
        {
            RequireName(tableName, "tia.project.hmi_unified.tag_table.import_xml");
            RequireDirectory(importDir, "importDir", "tia.project.hmi_unified.tag_table.import_xml");
            var reason = HmiXmlImportPolicy.RequireJustification(justification, missingOperation, "tag table '" + tableName.Trim() + "'");

            var filePath = ResolveXmlFilePath(importDir, tableName.Trim(), fileName);
            var root = ReadXmlDocument(filePath, HmiUnifiedXmlFormat.TagTableRootName);

            var xmlTableName = root.Element("Name")?.Value;
            if (!string.IsNullOrWhiteSpace(xmlTableName)
                && !string.Equals(xmlTableName, tableName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "XML Name '" + xmlTableName + "' does not match requested table name '" + tableName.Trim() + "'.");
            }

            var hmi = ResolveHmiSoftware(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                "tia.project.hmi_unified.tag_table.import_xml");
            var tagTables = GetProperty(hmi, "TagTables");
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var tiaPortal = tiaPortalInstance;

            var roundTripHint = HmiXmlImportPolicy.RoundTripHint("tagTable", deviceKey, tableName, DateTime.UtcNow);
            var currentTable = FindTagTable(hmi, tableName);
            if (currentTable != null && !confirmReplace && EnumerateComposition(GetProperty(currentTable, "Tags")).Cast<object>().Any())
            {
                // A replace deletes every tag of the table; show the differences and the direct calls first.
                return PlanTagTableImport(currentTable, root, tableName.Trim(), deviceKey, includeAlarms, roundTripHint);
            }

            var saved = EnsureSavedBeforeImport(tiaPortalInstance, tiaPortalType, projectKey, saveFirst, "tag table '" + tableName.Trim() + "'");
            var warnings = new List<string>();
            object resultTable = null;
            var tagCount = 0;
            var alarmCount = 0;

            RunWithExclusiveAccessIfAny(
                tiaPortal,
                "Import HMI tag table '" + tableName.Trim() + "'",
                () =>
                {
                    var existing = InvokeFind(tagTables, tableName.Trim());
                    if (existing == null)
                    {
                        // An existing table inside a tag table group is replaced in that group.
                        var inGroup = EnumerateTagTables(hmi).FirstOrDefault(t =>
                            t.GroupPath.Length > 0
                            && string.Equals(ObjectName(t.Table), tableName.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (inGroup != null)
                        {
                            existing = inGroup.Table;
                            tagTables = inGroup.Composition;
                        }
                    }

                    if (existing != null)
                    {
                        if (!TryInvokeDeleteWithBool(existing, includeAlarms))
                        {
                            InvokeDelete(existing, "Tag table '" + tableName.Trim() + "' not found.");
                        }
                    }

                    resultTable = InvokeCreate(tagTables, tableName.Trim());

                    var ctx = new HmiUnifiedXmlImportContext
                    {
                        TagTableForReferences = resultTable,
                        TolerantImport = true
                    };

                    ImportEngineeringObjectXml(root, resultTable, ctx, TagTableXmlReservedElements);
                    warnings.AddRange(ctx.Warnings);

                    var tagsElement = root.Element("HmiTagComposition");
                    if (tagsElement != null)
                    {
                        tagCount = ImportTagTableTagsXml(tagsElement, hmi, resultTable, warnings);
                    }

                    if (includeAlarms)
                    {
                        alarmCount = ImportTagTableDiscreteAlarmsXml(root, hmi, resultTable, tiaPortal, project, warnings);
                    }

                    return null;
                });

            return new
            {
                imported = true,
                importDir = Path.GetFullPath(importDir.Trim()),
                file = filePath,
                name = tableName.Trim(),
                justification = reason,
                replaced = currentTable != null,
                saved,
                tagCount,
                alarmCount,
                includeAlarms,
                warnings = warnings.ToArray(),
                hint = roundTripHint
            };
        }

        private static int ExportTagTableDiscreteAlarmsXml(XElement root, object hmi, object tagTable)
        {
            var discreteAlarms = GetProperty(hmi, "DiscreteAlarms");
            if (discreteAlarms == null)
            {
                return 0;
            }

            var tagNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tag in EnumerateComposition(GetProperty(tagTable, "Tags")))
            {
                var n = TiaOpennessProjectOperations.GetStringProperty(tag, "Name");
                if (!string.IsNullOrEmpty(n))
                {
                    tagNames.Add(n);
                }
            }

            if (tagNames.Count == 0)
            {
                return 0;
            }

            var alarmsElement = new XElement("HmiDiscreteAlarmComposition");
            root.Add(alarmsElement);
            var count = 0;

            foreach (var alarm in EnumerateComposition(discreteAlarms))
            {
                var raisedTag = TiaOpennessProjectOperations.GetStringProperty(alarm, "RaisedStateTag");
                if (string.IsNullOrEmpty(raisedTag) || !tagNames.Contains(raisedTag))
                {
                    continue;
                }

                var alarmElement = new XElement("HmiDiscreteAlarm");
                alarmsElement.Add(alarmElement);
                ExportDiscreteAlarmXml(alarmElement, alarm);
                count++;
            }

            return count;
        }

        private static void ExportDiscreteAlarmXml(XElement alarmElement, object alarm)
        {
            foreach (var name in new[]
            {
                "AlarmClass", "Area", "Id", "Name", "Priority", "RaisedStateTag", "RaisedStateTagBitNumber", "TriggerMode"
            })
            {
                HmiUnifiedXmlFormat.SetScalarElement(alarmElement, name, TryReadPropertyOrAttribute(alarm, name));
            }

            var eventText = TryGetAttributeValue(alarm, "EventText");
            if (IsMultilingualTextValue(eventText))
            {
                ExportMultilingualTextXml(alarmElement, "EventText", eventText);
            }

            var infoText = TryGetAttributeValue(alarm, "InfoText");
            if (IsMultilingualTextValue(infoText))
            {
                ExportMultilingualTextXml(alarmElement, "InfoText", infoText);
            }

            var paramTags = TryGetAttributeValue(alarm, "AlarmParameterTags");
            if (paramTags is IEnumerable tags)
            {
                var tagsElement = new XElement("AlarmParameterTags");
                alarmElement.Add(tagsElement);
                foreach (var tag in tags)
                {
                    HmiUnifiedXmlFormat.SetScalarElement(tagsElement, "Tag", tag);
                }
            }
        }

        private static int ImportTagTableTagsXml(XElement tagsElement, object hmi, object tagTable, List<string> warnings)
        {
            // V21 manual (Tags.Create): Create(name) on any Tags composition creates the tag in the default tag table;
            // the target table is the second argument of Create(name, tagTableName). Always on HmiSoftware.Tags, as
            // create/tag does: on the Tags of a table inside a tag table group, TIA V21 Upd. 3 casts the group to the
            // device and the TIA process ends (InvalidCastException HmiUnknown -> IHmiDevice).
            var tags = GetProperty(hmi, "Tags");
            var tableName = ObjectName(tagTable);
            var created = new List<(XElement Element, object Tag)>();

            foreach (var tagElement in tagsElement.Elements("HmiTag"))
            {
                var tagName = tagElement.Element("Name")?.Value;
                if (string.IsNullOrWhiteSpace(tagName))
                {
                    continue;
                }

                try
                {
                    var tag = InvokeCreateTwoArg(tags, tagName.Trim(), tableName);
                    if (TryReadPropertyOrAttribute(tag, "TagTableName") is string actualTable
                        && actualTable.Length > 0
                        && !string.Equals(actualTable, tableName, StringComparison.Ordinal))
                    {
                        warnings.Add("HMI tag '" + tagName.Trim() + "' was created in tag table '" + actualTable
                            + "' instead of '" + tableName + "'.");
                    }

                    ImportHmiTagCoreAttributesXml(tagElement, tag, tagTable, warnings);
                    created.Add((tagElement, tag));
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Error creating HMI tag '" + tagName.Trim() + "': " + ex.Message, ex);
                }
            }

            foreach (var (tagElement, tag) in created)
            {
                ImportHmiTagRemainingAttributesXml(tagElement, tag, tagTable, warnings);
            }

            return created.Count;
        }

        private static void ImportHmiTagCoreAttributesXml(
            XElement tagElement,
            object tag,
            object tagTable,
            List<string> warnings)
        {
            var ctx = new HmiUnifiedXmlImportContext
            {
                TagTableForReferences = tagTable,
                AllowedAttributeNames = CoreHmiTagXmlAttributeNames,
                TolerantImport = true
            };

            ImportEngineeringObjectXml(tagElement, tag, ctx, TagTableXmlReservedElements);
            warnings.AddRange(ctx.Warnings);

            ImportHmiTagRangeXml(tagElement, tag, warnings);
            ImportHmiTagScalingXml(tagElement, tag, warnings);

            var commentElement = tagElement.Element("Comment");
            if (commentElement != null)
            {
                var comment = TryGetAttributeValue(tag, "Comment");
                if (IsMultilingualTextValue(comment))
                {
                    ImportMultilingualTextXml(commentElement, comment, ctx);
                    warnings.AddRange(ctx.Warnings);
                }
            }
        }

        private static void ImportHmiTagRemainingAttributesXml(
            XElement tagElement,
            object tag,
            object tagTable,
            List<string> warnings)
        {
            var infos = GetAttributeInfoEntries(tag);
            foreach (var info in infos)
            {
                if (CoreHmiTagXmlAttributeNames.Contains(info.Name) || !info.ReadWrite)
                {
                    continue;
                }

                var child = tagElement.Element(info.Name);
                if (child == null || IsUnchangedXmlScalar(tag, info.Name, child))
                {
                    continue;
                }

                var ctx = new HmiUnifiedXmlImportContext
                {
                    TagTableForReferences = tagTable,
                    TolerantImport = true
                };

                try
                {
                    ImportAttributeElement(child, tag, info.Name, ctx);
                    warnings.AddRange(ctx.Warnings);
                }
                catch (Exception ex)
                {
                    warnings.Add("Skipped HmiTag attribute '" + info.Name + "': " + ex.Message);
                }
            }
        }

        private static void ImportHmiTagRangeXml(XElement tagElement, object tag, List<string> warnings)
        {
            ImportNestedRangeValue(tagElement.Element("InitialMinValue"), GetProperty(tag, "InitialMinValue"), warnings);
            ImportNestedRangeValue(tagElement.Element("InitialMaxValue"), GetProperty(tag, "InitialMaxValue"), warnings);
        }

        private static void ImportNestedRangeValue(XElement rangeElement, object rangeObj, List<string> warnings)
        {
            if (rangeElement == null || rangeObj == null)
            {
                return;
            }

            var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
            ImportEngineeringObjectXml(rangeElement, rangeObj, ctx, null);
            warnings.AddRange(ctx.Warnings);
        }

        private static void ImportHmiTagScalingXml(XElement tagElement, object tag, List<string> warnings)
        {
            foreach (var name in new[] { "LinearScaling", "PlcStartValue", "PlcEndValue", "HmiStartValue", "HmiEndValue" })
            {
                var child = tagElement.Element(name);
                if (child == null || IsUnchangedXmlScalar(tag, name, child))
                {
                    continue;
                }

                try
                {
                    SetObjectAttributeOrProperty(tag, name, HmiUnifiedXmlFormat.GetElementText(child));
                }
                catch (Exception ex)
                {
                    warnings.Add("Skipped scaling attribute '" + name + "': " + ex.Message);
                }
            }
        }

        private static int ImportTagTableDiscreteAlarmsXml(
            XElement root,
            object hmi,
            object tagTable,
            object tiaPortal,
            object project,
            List<string> warnings)
        {
            var alarmsElement = root.Element("HmiDiscreteAlarmComposition");
            if (alarmsElement == null)
            {
                return 0;
            }

            var alarmElements = alarmsElement.Elements("HmiDiscreteAlarm").ToList();
            if (alarmElements.Count == 0)
            {
                return 0;
            }

            var imported = 0;
            TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortal,
                project,
                "Import HMI discrete alarms",
                () =>
                {
                    imported = ImportTagTableDiscreteAlarmsCore(alarmElements, hmi, tagTable, warnings);
                    return null;
                });

            return imported;
        }

        private static int ImportTagTableDiscreteAlarmsCore(
            IList<XElement> alarmElements,
            object hmi,
            object tagTable,
            List<string> warnings)
        {
            var discreteAlarms = GetProperty(hmi, "DiscreteAlarms");
            if (discreteAlarms == null)
            {
                warnings.Add("No DiscreteAlarms composition on HmiSoftware; alarm import skipped.");
                return 0;
            }

            var tagNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tag in EnumerateComposition(GetProperty(tagTable, "Tags")))
            {
                var n = TiaOpennessProjectOperations.GetStringProperty(tag, "Name");
                if (!string.IsNullOrEmpty(n))
                {
                    tagNames.Add(n);
                }
            }

            var existing = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var alarm in EnumerateComposition(discreteAlarms))
            {
                var raisedTag = TiaOpennessProjectOperations.GetStringProperty(alarm, "RaisedStateTag");
                if (string.IsNullOrEmpty(raisedTag) || !tagNames.Contains(raisedTag))
                {
                    continue;
                }

                var bit = Convert.ToString(TryReadPropertyOrAttribute(alarm, "RaisedStateTagBitNumber"), CultureInfo.InvariantCulture);
                var key = raisedTag + "|" + bit;
                if (existing.ContainsKey(key))
                {
                    try
                    {
                        InvokeDelete(alarm, "duplicate alarm");
                    }
                    catch (Exception ex)
                    {
                        warnings.Add("Failed to delete duplicate alarm " + key + ": " + ex.Message);
                    }
                }
                else
                {
                    existing[key] = alarm;
                }
            }

            uint nextId = 1;
            foreach (var alarm in EnumerateComposition(discreteAlarms))
            {
                var idObj = TryReadPropertyOrAttribute(alarm, "Id");
                if (uint.TryParse(Convert.ToString(idObj, CultureInfo.InvariantCulture), out var id) && id >= nextId)
                {
                    nextId = id + 1;
                }
            }

            var imported = 0;
            foreach (var alarmElement in alarmElements)
            {
                try
                {
                    ImportSingleDiscreteAlarmXml(alarmElement, discreteAlarms, existing, ref nextId);
                    imported++;
                }
                catch (Exception ex)
                {
                    warnings.Add("Discrete alarm import failed: " + ex.Message);
                }
            }

            return imported;
        }

        private static void ImportSingleDiscreteAlarmXml(
            XElement alarmElement,
            object discreteAlarms,
            Dictionary<string, object> existingByKey,
            ref uint nextId)
        {
            var tag = alarmElement.Element("RaisedStateTag")?.Value ?? string.Empty;
            var bitText = alarmElement.Element("RaisedStateTagBitNumber")?.Value ?? "0";
            var key = tag + "|" + bitText;

            object alarm;
            var createdNew = false;
            if (!existingByKey.TryGetValue(key, out alarm))
            {
                var alarmName = "HmiDiscreteAlarm_" + (++nextId).ToString(CultureInfo.InvariantCulture);
                alarm = InvokeCreate(discreteAlarms, alarmName);
                existingByKey[key] = alarm;
                createdNew = true;
            }

            foreach (var name in new[] { "AlarmClass", "Area", "Priority", "RaisedStateTag", "RaisedStateTagBitNumber", "TriggerMode" })
            {
                var el = alarmElement.Element(name);
                if (el == null)
                {
                    continue;
                }

                SetObjectAttributeOrProperty(alarm, name, HmiUnifiedXmlFormat.GetElementText(el));
            }

            if (createdNew)
            {
                SetObjectAttributeOrProperty(alarm, "Id", nextId.ToString(CultureInfo.InvariantCulture));
            }

            var paramTagsElement = alarmElement.Element("AlarmParameterTags");
            if (paramTagsElement != null)
            {
                var list = new List<string>();
                foreach (var tagEl in paramTagsElement.Elements("Tag"))
                {
                    list.Add(HmiUnifiedXmlFormat.GetElementText(tagEl));
                }

                SetEngineeringAttributeValue(alarm, "AlarmParameterTags", list);
            }

            var eventTextElement = alarmElement.Element("EventText");
            if (eventTextElement != null)
            {
                var eventText = TryGetAttributeValue(alarm, "EventText");
                if (IsMultilingualTextValue(eventText))
                {
                    ImportMultilingualTextXml(eventTextElement, eventText, new HmiUnifiedXmlImportContext { TolerantImport = true });
                }
            }

            var infoTextElement = alarmElement.Element("InfoText");
            if (infoTextElement != null)
            {
                var infoText = TryGetAttributeValue(alarm, "InfoText");
                if (IsMultilingualTextValue(infoText))
                {
                    ImportMultilingualTextXml(infoTextElement, infoText, new HmiUnifiedXmlImportContext { TolerantImport = true });
                }
            }
        }
    }
}
