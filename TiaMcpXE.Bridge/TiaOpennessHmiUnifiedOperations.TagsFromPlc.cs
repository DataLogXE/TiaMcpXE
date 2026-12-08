// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Batch creation of WinCC Unified HMI tags for the members of a PLC data block (TiaHmiUnified(tagCreateFromPlc, tag)):
    /// one HMI tag per elementary member, linked through an existing HMI connection with symbolic access, as TIA Portal
    /// does when a DB member is dragged onto the HMI tag table.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string TagCreateFromPlcMethod = "tia.project.hmi_unified.tag.create_from_plc";

        public static object CreateTagsFromPlc(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string plcDevice,
            string plcBlock,
            string connection,
            string tagTable,
            string namePrefix,
            string nameFilter)
        {
            RequireName(plcBlock, TagCreateFromPlcMethod);
            RequireName(connection, TagCreateFromPlcMethod);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TagCreateFromPlcMethod);
            var block = TiaOpennessPlcSoftwareOperations.GetPlcObject(
                tiaPortalInstance, tiaPortalType, projectKey, plcDevice, "block", plcBlock.Trim(), null, null, null,
                recursive: true, includeInstanceDbs: true, detail: "interface", culture: null, network: null, refresh: false)
                as IDictionary<string, object>;
            if (block == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "PLC block '" + plcBlock.Trim() + "' has no readable interface.", "Compile it with TiaPlcSoftware(compile, block) and retry.");
            }

            var blockName = block.TryGetValue("name", out var n) ? n as string ?? plcBlock.Trim() : plcBlock.Trim();
            var prefix = namePrefix ?? blockName + "_";
            var members = new List<KeyValuePair<string, string>>();
            var skipped = new List<object>();
            foreach (var section in AsDictionaries(block.TryGetValue("interface", out var sections) ? sections : null))
            {
                // Global DBs have Static only; instance DBs also Input, Output and InOut. Temp and Constant have no address.
                var sectionName = section.TryGetValue("section", out var s) ? s as string : null;
                if (string.Equals(sectionName, "Temp", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(sectionName, "Constant", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                CollectElementaryMembers(section.TryGetValue("members", out var m) ? m : null, string.Empty, members, skipped);
            }

            var filter = (nameFilter ?? string.Empty).Trim();
            var existing = new HashSet<string>(
                AsObjects(GetProperty(hmi, "Tags")).Select(t => TiaOpennessProjectOperations.GetStringProperty(t, "Name") ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);
            var created = new List<object>();
            var failed = new List<object>();
            var selected = members.Where(x => filter.Length == 0 || x.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            for (var i = 0; i < selected.Count; i++)
            {
                var member = selected[i];
                TiaMcpCallContext.ReportProgress(i, selected.Count, member.Key);
                var tagName = prefix + member.Key.Replace('.', '_');
                var operand = blockName + "." + member.Key;
                if (existing.Contains(tagName))
                {
                    skipped.Add(new { member = member.Key, tagName, reason = "exists" });
                    continue;
                }

                try
                {
                    var tag = CreateHmiTag(hmi, tagName, tagTable);
                    LinkHmiTagOrDelete(tag, tagName, connection, operand, null);
                    existing.Add(tagName);
                    created.Add(new { tagName, plcTag = operand, dataType = TryReadPropertyOrAttribute(tag, "DataType")?.ToString(), plcDataType = member.Value });
                }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    failed.Add(new { tagName, plcTag = operand, error = McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex) });
                }
            }

            return new
            {
                plcBlock = blockName,
                connection = connection.Trim(),
                tagTable = tagTable?.Trim(),
                createdCount = created.Count,
                created,
                skipped,
                failed,
                hint = failed.Count > 0
                    ? "Created tags stay; check failed[].error (connection name from TiaHmiUnified(list, connection))."
                    : null
            };
        }

        /// <summary>
        /// Elementary members as dotted path (struct members expanded) with their PLC data type; arrays and members of
        /// PLC data types without expanded members are reported in <paramref name="skipped"/>.
        /// </summary>
        private static void CollectElementaryMembers(object list, string parentPath, List<KeyValuePair<string, string>> members, List<object> skipped)
        {
            foreach (var member in AsDictionaries(list))
            {
                var name = member.TryGetValue("name", out var n) ? n as string : null;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var path = parentPath.Length == 0 ? name : parentPath + "." + name;
                var dataType = member.TryGetValue("datatype", out var d) ? d as string ?? string.Empty : string.Empty;
                var children = member.TryGetValue("members", out var c) ? AsDictionaries(c).ToList() : new List<IDictionary<string, object>>();
                if (dataType.StartsWith("Array", StringComparison.OrdinalIgnoreCase))
                {
                    skipped.Add(new { member = path, reason = "array (" + dataType + "); create its element tags with TiaHmiUnified(create, tag) and plcTag" });
                }
                else if (children.Count > 0)
                {
                    CollectElementaryMembers(children, path, members, skipped);
                }
                else if (dataType.StartsWith("\"", StringComparison.Ordinal) || dataType.Equals("Struct", StringComparison.OrdinalIgnoreCase))
                {
                    skipped.Add(new { member = path, reason = "structured type " + dataType + " without readable members" });
                }
                else
                {
                    members.Add(new KeyValuePair<string, string>(path, dataType));
                }
            }
        }

        private static IEnumerable<IDictionary<string, object>> AsDictionaries(object value)
        {
            return value is IEnumerable list && !(value is string)
                ? list.OfType<IDictionary<string, object>>()
                : Enumerable.Empty<IDictionary<string, object>>();
        }

        private static IEnumerable<object> AsObjects(object composition)
        {
            return composition is IEnumerable list ? list.Cast<object>().Where(o => o != null) : Enumerable.Empty<object>();
        }
    }
}
