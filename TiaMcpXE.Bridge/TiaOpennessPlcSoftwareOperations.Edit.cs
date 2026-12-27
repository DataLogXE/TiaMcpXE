// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Object level edits of PLC software without SimaticML: tag tables, PLC tags and user constants
    /// (PlcTagComposition / PlcUserConstantComposition), block creation (PlcBlockComposition.CreateFB / CreateInstanceDB),
    /// Openness attributes, know-how protection, offline/online compare, checksums, fingerprints and SIMATIC SD documents.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        // ------------------------------------------------------------------
        // Tag tables, tags, user constants
        // ------------------------------------------------------------------

        public static object CreatePlcTagTable(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath)
        {
            RequireArg(name, "name", TagTableKind.BridgeMethodPrefix + ".create");
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TagTableKind.BridgeMethodPrefix + ".create", out var deviceName);
            var group = ResolveGroupByPath(sw, groupPath, TagTableKind);
            var tables = GetProperty(group, "TagTables") ?? throw new InvalidOperationException("TagTables composition not found.");
            if (InvokeMethod(tables, "Find", new object[] { name.Trim() }) != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Tag table already exists: " + name.Trim() + ".");
            }

            var table = InvokeMethod(tables, "Create", new object[] { name.Trim() });
            return new { created = true, device = deviceName, name = TiaOpennessProjectOperations.GetStringProperty(table, "Name"), groupPath = NormalizeGroupPath(groupPath) };
        }

        /// <summary>Creates a PLC tag (member "tag") or user constant (member "constant") in a tag table.</summary>
        public static object CreatePlcTagMember(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string member,
            string tableName,
            string groupPath,
            string memberName,
            string dataType,
            string logicalAddressOrValue,
            string comment,
            string culture,
            string itemsJson = null)
        {
            var isTag = member == "tag";
            var method = TagTableKind.BridgeMethodPrefix + (isTag ? ".tag.create" : ".constant.create");
            if (!string.IsNullOrWhiteSpace(itemsJson))
            {
                if (!string.IsNullOrWhiteSpace(memberName))
                {
                    throw new ArgumentException("Pass either " + (isTag ? "tagName" : "constantName") + " or " + (isTag ? "tags" : "constants") + ", not both.");
                }

                return CreatePlcTagMembers(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, isTag, tableName, groupPath, itemsJson, culture, method);
            }

            RequireArg(memberName, isTag ? "tagName" : "constantName", method);
            RequireArg(dataType, "dataType", method);
            RequireArg(logicalAddressOrValue, isTag ? "logicalAddress" : "value", method);
            var table = ResolveTagTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tableName, groupPath, method, out var deviceName, out var project);
            var composition = GetProperty(table, isTag ? "Tags" : "UserConstants")
                ?? throw new InvalidOperationException((isTag ? "Tags" : "UserConstants") + " composition not found on tag table.");
            if (InvokeMethod(composition, "Find", new object[] { memberName.Trim() }) != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, (isTag ? "Tag" : "User constant") + " already exists in table: " + memberName.Trim() + ".");
            }

            var created = InvokeMethod(composition, "Create", new object[] { memberName.Trim(), dataType.Trim(), logicalAddressOrValue.Trim() });
            if (!string.IsNullOrEmpty(comment))
            {
                SetMemberComment(created, comment, culture, project);
            }

            if (isTag)
            {
                CheckTagAddresses(tiaPortalInstance, tiaPortalType, projectKey, deviceName,
                    new[] { new KeyValuePair<string, string>(memberName.Trim(), logicalAddressOrValue.Trim()) });
            }

            return new { created = true, device = deviceName, table = TiaOpennessProjectOperations.GetStringProperty(table, "Name"), item = ProjectTagMember(created, isTag) };
        }

        /// <summary>
        /// Creates many tags or user constants in one tag table (itemsJson: [{"tagName":"A","dataType":"Bool",
        /// "logicalAddress":"%I0.0","comment":"..."}]); every entry is reported on its own, created entries stay.
        /// </summary>
        private static object CreatePlcTagMembers(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            bool isTag,
            string tableName,
            string groupPath,
            string itemsJson,
            string culture,
            string method)
        {
            var listName = isTag ? "tags" : "constants";
            var nameKey = isTag ? "tagName" : "constantName";
            var valueKey = isTag ? "logicalAddress" : "value";
            var entries = McpBulkArguments.ParseObjectList(itemsJson, listName);
            for (var i = 0; i < entries.Count; i++)
            {
                // Results report each entry with "name"; accept it as input too.
                var alias = McpBulkArguments.Get(entries[i], "name");
                if (string.IsNullOrWhiteSpace(McpBulkArguments.Get(entries[i], nameKey)) && !string.IsNullOrWhiteSpace(alias))
                {
                    entries[i].Add(new KeyValuePair<string, string>(nameKey, alias));
                }

                foreach (var key in new[] { nameKey, "dataType", valueKey })
                {
                    if (string.IsNullOrWhiteSpace(McpBulkArguments.Get(entries[i], key)))
                    {
                        throw new ArgumentException(
                            listName + "[" + i + "] has no " + key + ". Each entry needs " + nameKey + " (or name), dataType and "
                            + valueKey + ", e.g. {\"" + nameKey + "\":\"" + (isTag ? "Start" : "MaxCount") + "\",\"dataType\":\""
                            + (isTag ? "Bool" : "Int") + "\",\"" + valueKey + "\":\"" + (isTag ? "%I0.0" : "10") + "\"}.");
                    }
                }
            }

            var table = ResolveTagTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tableName, groupPath, method, out var deviceName, out var project);
            var composition = GetProperty(table, isTag ? "Tags" : "UserConstants")
                ?? throw new InvalidOperationException((isTag ? "Tags" : "UserConstants") + " composition not found on tag table.");
            var created = new List<object>();
            var failed = new List<object>();
            foreach (var entry in entries)
            {
                var name = McpBulkArguments.Get(entry, nameKey).Trim();
                try
                {
                    if (InvokeMethod(composition, "Find", new object[] { name }) != null)
                    {
                        throw new TiaMcpException(McpErrorCodes.AlreadyExists, (isTag ? "Tag" : "User constant") + " already exists in table: " + name + ".");
                    }

                    var item = InvokeMethod(composition, "Create", new object[]
                    {
                        name,
                        McpBulkArguments.Get(entry, "dataType").Trim(),
                        McpBulkArguments.Get(entry, valueKey).Trim()
                    });
                    var comment = McpBulkArguments.Get(entry, "comment");
                    if (!string.IsNullOrEmpty(comment))
                    {
                        SetMemberComment(item, comment, McpBulkArguments.Get(entry, "culture") ?? culture, project);
                    }

                    created.Add(ProjectTagMember(item, isTag));
                }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    failed.Add(new { name, error = McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex) });
                }
            }

            if (isTag && created.Count > 0)
            {
                CheckTagAddresses(tiaPortalInstance, tiaPortalType, projectKey, deviceName, entries
                    .Select(e => new KeyValuePair<string, string>(McpBulkArguments.Get(e, nameKey).Trim(), McpBulkArguments.Get(e, valueKey).Trim()))
                    .ToList());
            }

            if (created.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "No " + (isTag ? "tag" : "user constant") + " was created in table " + TiaOpennessProjectOperations.GetStringProperty(table, "Name") + ".",
                    "Fix the entries in failed (names are unique across all tag tables of the PLC) and retry.",
                    details: new { failed });
            }

            return new
            {
                created = created.Count,
                partial = failed.Count > 0,
                device = deviceName,
                table = TiaOpennessProjectOperations.GetStringProperty(table, "Name"),
                items = created,
                failed = failed.Count > 0 ? failed : null,
                hint = failed.Count > 0 ? "Created entries stay; retry only the failed ones." : null
            };
        }

        /// <summary>
        /// Adds a notice for every tag whose I/O address no module of the CPU owns or that straddles two channels
        /// (<see cref="PlcTagAddressCheck"/>). Tags on other areas are not checked, and nothing is read for them.
        /// </summary>
        private static void CheckTagAddresses(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceName, IList<KeyValuePair<string, string>> tags)
        {
            var ioTags = tags.Where(t => PlcTagAddressCheck.Parse(t.Value) != null).ToList();
            if (ioTags.Count == 0 || string.IsNullOrWhiteSpace(deviceName))
            {
                return;
            }

            var entries = TiaOpennessDeviceOperations.TryReadCpuAddressEntries(tiaPortalInstance, tiaPortalType, projectKey, deviceName);
            foreach (var tag in ioTags)
            {
                var warning = PlcTagAddressCheck.Check(tag.Key, tag.Value, entries);
                if (warning != null)
                {
                    TiaMcpCallContext.AddNotice(warning + " Module addresses: TiaDeviceItem(addressList) (tagAddresses).");
                }
            }
        }

        /// <summary>Changes name, data type, address / value, comment or external access flags of a tag or user constant.</summary>
        public static object SetPlcTagMember(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string member,
            string tableName,
            string groupPath,
            string memberName,
            string newName,
            string dataType,
            string logicalAddressOrValue,
            string comment,
            string culture,
            string externalAccessible,
            string externalVisible,
            string externalWritable)
        {
            var isTag = member == "tag";
            var method = TagTableKind.BridgeMethodPrefix + (isTag ? ".tag.set" : ".constant.set");
            RequireArg(memberName, isTag ? "tagName" : "constantName", method);
            var table = ResolveTagTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tableName, groupPath, method, out var deviceName, out var project);
            var item = FindTagMember(table, isTag, memberName.Trim());
            var before = ProjectTagMember(item, isTag);
            var changes = new List<string>();
            if (!string.IsNullOrWhiteSpace(newName))
            {
                SetOpennessValue(item, "Name", newName.Trim());
                changes.Add("Name");
            }

            if (!string.IsNullOrWhiteSpace(dataType))
            {
                SetOpennessValue(item, "DataTypeName", dataType.Trim());
                changes.Add("DataTypeName");
            }

            if (!string.IsNullOrWhiteSpace(logicalAddressOrValue))
            {
                SetOpennessValue(item, isTag ? "LogicalAddress" : "Value", logicalAddressOrValue.Trim());
                changes.Add(isTag ? "LogicalAddress" : "Value");
                if (isTag)
                {
                    CheckTagAddresses(tiaPortalInstance, tiaPortalType, projectKey, deviceName, new[]
                    {
                        new KeyValuePair<string, string>(TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? memberName, logicalAddressOrValue.Trim())
                    });
                }
            }

            if (isTag)
            {
                foreach (var flag in new[] { ("ExternalAccessible", externalAccessible), ("ExternalVisible", externalVisible), ("ExternalWritable", externalWritable) })
                {
                    if (!string.IsNullOrWhiteSpace(flag.Item2))
                    {
                        SetOpennessValue(item, flag.Item1, ParseBoolArg(flag.Item2, flag.Item1));
                        changes.Add(flag.Item1);
                    }
                }
            }

            if (comment != null)
            {
                SetMemberComment(item, comment, culture, project);
                changes.Add("Comment");
            }

            if (changes.Count == 0)
            {
                throw new ArgumentException("Nothing to change: pass newName, dataType, " + (isTag ? "logicalAddress, externalAccessible, externalVisible, externalWritable" : "value") + " or comment.");
            }

            return new { changed = changes.ToArray(), device = deviceName, table = TiaOpennessProjectOperations.GetStringProperty(table, "Name"), before, after = ProjectTagMember(item, isTag) };
        }

        public static object DeletePlcTagMember(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string member, string tableName, string groupPath, string memberName)
        {
            var isTag = member == "tag";
            var method = TagTableKind.BridgeMethodPrefix + (isTag ? ".tag.delete" : ".constant.delete");
            RequireArg(memberName, isTag ? "tagName" : "constantName", method);
            var table = ResolveTagTable(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tableName, groupPath, method, out var deviceName, out _);
            var item = FindTagMember(table, isTag, memberName.Trim());
            var before = ProjectTagMember(item, isTag);
            InvokeMethod(item, "Delete", new object[0]);
            return new { deleted = true, device = deviceName, table = TiaOpennessProjectOperations.GetStringProperty(table, "Name"), item = before };
        }

        /// <summary>System constants (hardware identifiers, OB numbers) of every tag table; read only in Openness.</summary>
        public static object ListPlcSystemConstants(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string nameFilter)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TagTableKind.BridgeMethodPrefix + ".system_constant.list", out var deviceName);
            var root = ResolveGroupByPath(sw, null, TagTableKind);
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = new List<object>();
            foreach (var r in CollectObjectRefs(root, string.Empty, TagTableKind, true))
            {
                if (!(GetProperty(r.Item, "SystemConstants") is IEnumerable constants))
                {
                    continue;
                }

                foreach (var c in constants)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(c, "Name") ?? string.Empty;
                    if (filter.Length > 0 && n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    items.Add(new { name = n, dataType = TryGetProperty(c, "DataTypeName")?.ToString(), value = TryGetProperty(c, "Value")?.ToString(), table = r.Name });
                }
            }

            return new { device = deviceName, count = items.Count, items = items.ToArray() };
        }

        private static object ResolveTagTable(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string tableName, string groupPath, string method,
            out string deviceName, out object project)
        {
            project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out deviceName);
            var start = ResolveGroupByPath(sw, groupPath, TagTableKind);
            if (string.IsNullOrWhiteSpace(tableName))
            {
                // Default tag table when no table is named.
                var all = CollectObjectRefs(start, string.Empty, TagTableKind, true);
                return all.FirstOrDefault(r => TryGetNullableBool(r.Item, "IsDefault") == true)?.Item
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Default tag table not found; pass name.");
            }

            return FindItemRecursive(start, tableName.Trim(), TagTableKind, out _, NormalizeGroupPath(groupPath))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Tag table not found: " + tableName.Trim() + ". Available: " + DescribeAvailableItemNames(start, TagTableKind) + ".");
        }

        private static object FindTagMember(object table, bool isTag, string memberName)
        {
            var composition = GetProperty(table, isTag ? "Tags" : "UserConstants");
            var found = composition == null ? null : InvokeMethod(composition, "Find", new object[] { memberName });
            if (found != null)
            {
                return found;
            }

            var names = new List<string>();
            if (composition is IEnumerable seq)
            {
                foreach (var o in seq)
                {
                    names.Add(TiaOpennessProjectOperations.GetStringProperty(o, "Name"));
                }
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                (isTag ? "Tag" : "User constant") + " not found in table '" + TiaOpennessProjectOperations.GetStringProperty(table, "Name") + "': " + memberName + ".",
                "Available: " + (names.Count == 0 ? "(none)" : string.Join(", ", names.Take(30))) + ".");
        }

        private static object ProjectTagMember(object item, bool isTag)
        {
            var comment = GetProperty(item, "Comment");
            var texts = comment == null ? null : PlcMultilingualText.Read(comment);
            if (isTag)
            {
                return new
                {
                    name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                    dataType = TryGetProperty(item, "DataTypeName")?.ToString(),
                    logicalAddress = TryGetProperty(item, "LogicalAddress")?.ToString(),
                    externalAccessible = TryGetNullableBool(item, "ExternalAccessible"),
                    externalVisible = TryGetNullableBool(item, "ExternalVisible"),
                    externalWritable = TryGetNullableBool(item, "ExternalWritable"),
                    comment = texts != null && texts.Values.Any(t => !string.IsNullOrEmpty(t)) ? texts : null
                };
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                dataType = TryGetProperty(item, "DataTypeName")?.ToString(),
                value = TryGetProperty(item, "Value")?.ToString(),
                comment = texts != null && texts.Values.Any(t => !string.IsNullOrEmpty(t)) ? texts : null
            };
        }

        private static void SetMemberComment(object item, string comment, string culture, object project)
        {
            var mlt = GetProperty(item, "Comment") ?? throw new InvalidOperationException("Comment (MultilingualText) not found.");
            var cultureName = string.IsNullOrWhiteSpace(culture) ? PlcMultilingualText.EditingCulture(project) : culture.Trim();
            if (!PlcMultilingualText.TrySet(mlt, cultureName, comment, out _))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Comment could not be set for culture " + cultureName + " (not a project language?).",
                    "TiaProject(languageGet) lists the project languages; TiaProject(languageSet, add) adds one.");
            }
        }

        // ------------------------------------------------------------------
        // Blocks: create, attributes, protection
        // ------------------------------------------------------------------

        /// <summary>
        /// Creates an empty FB (PlcBlockComposition.CreateFB) or an instance DB of an existing FB (CreateInstanceDB). Openness
        /// V21 offers no direct create for FC, OB or global DB; those come from sourceImport or import.
        /// </summary>
        public static object CreatePlcBlock(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath,
            string blockType,
            string number,
            string programmingLanguage,
            string instanceOf)
        {
            var method = BlockKind.BridgeMethodPrefix + ".create";
            RequireArg(name, "name", method);
            RequireArg(blockType, "blockType", method);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var group = ResolveGroupByPath(sw, groupPath, BlockKind);
            var blocks = GetProperty(group, "Blocks") ?? throw new InvalidOperationException("Blocks composition not found.");
            var autoNumber = string.IsNullOrWhiteSpace(number);
            // With isAutoNumber TIA V21 keeps the given number as-is; 0 leaves an invalid DB0, so start the search at 1.
            var numberValue = autoNumber ? 1 : int.Parse(number.Trim(), CultureInfo.InvariantCulture);
            object created;
            switch (blockType.Trim().ToUpperInvariant())
            {
                case "FB":
                    var createFb = blocks.GetType().GetMethod("CreateFB")
                        ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcBlockComposition.CreateFB not found.");
                    var languageType = createFb.GetParameters()[3].ParameterType;
                    var language = Enum.Parse(languageType, string.IsNullOrWhiteSpace(programmingLanguage) ? "ProDiag" : programmingLanguage.Trim(), true);
                    if (!string.Equals(language.ToString(), "ProDiag", StringComparison.Ordinal))
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.OperationNotSupported,
                            "PlcBlockComposition.CreateFB accepts only programmingLanguage ProDiag in Openness V21.",
                            "Create SCL, LAD or FBD blocks with TiaPlcSoftware(documentWrite).");
                    }

                    created = InvokeUnwrapped(createFb, blocks, new object[] { name.Trim(), autoNumber, numberValue, language });
                    break;
                case "INSTANCEDB":
                    RequireArg(instanceOf, "instanceOf", method);
                    var systemType = SystemInstanceDataType(instanceOf);
                    if (systemType != null
                        && (!TiaOpennessProjectOperations.TryInvokeAnyCatching(blocks, "Find", out var userFb, out _, instanceOf.Trim()) || userFb == null))
                    {
                        // CreateInstanceDB knows only FBs of the program ("Block 'TON_TIME' does not exist"); the
                        // instance DB of an IEC timer or counter comes from a DB source with the system data type.
                        var generated = ImportPlcExternalSources(
                            tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, null, false,
                            sourceText: SystemInstanceDbSource(name.Trim(), systemType), fileName: "SystemInstanceDb.db");
                        if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(blocks, "Find", out created, out _, name.Trim()) || created == null)
                        {
                            throw new InvalidOperationException(
                                "The instance DB '" + name.Trim() + "' of " + systemType + " was not generated from its DB source: "
                                + System.Text.Json.JsonSerializer.Serialize(generated));
                        }

                        if (!autoNumber)
                        {
                            TiaOpennessProjectOperations.TryInvokeAnyCatching(created, "SetAttribute", out _, out _, "AutoNumber", false);
                            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(created, "SetAttribute", out _, out var numberError, "Number", numberValue))
                            {
                                TiaMcpCallContext.AddNotice("The block number " + numberValue + " could not be set: " + numberError);
                            }
                        }

                        TiaMcpCallContext.AddNotice(
                            "'" + instanceOf.Trim() + "' is a system instruction: the instance DB was generated from a DB source with data type "
                            + systemType + ".");
                        break;
                    }

                    created = InvokeMethodNamed(blocks, "CreateInstanceDB", new object[] { name.Trim(), autoNumber, numberValue, instanceOf.Trim() });
                    break;
                default:
                    throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "Openness V21 creates only instance DBs and ProDiag FBs directly (PlcBlockComposition.CreateInstanceDB / CreateFB).",
                        "Create FC, FB, OB or global DB in SCL, LAD or FBD with TiaPlcSoftware(documentWrite).");
            }

            // The object returned by Create still reports Number 0 for an automatically numbered block; the block found again
            // in the composition carries the number TIA assigned.
            var assignedNumber = TryGetProperty(created, "Number");
            if (autoNumber && Equals(assignedNumber, 0)
                && TiaOpennessProjectOperations.TryInvokeAnyCatching(blocks, "Find", out var reread, out _, name.Trim()) && reread != null)
            {
                assignedNumber = TryGetProperty(reread, "Number");
            }

            return new
            {
                created = true,
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name"),
                blockType = created.GetType().Name,
                number = Equals(assignedNumber, 0) ? null : assignedNumber,
                numberNote = Equals(assignedNumber, 0) ? "TIA assigns the number when the block is compiled; read it with TiaPlcSoftware(attributeGet, block)." : null,
                programmingLanguage = TryGetProperty(created, "ProgrammingLanguage")?.ToString(),
                groupPath = NormalizeGroupPath(groupPath)
            };
        }

        /// <summary>
        /// System data type of the instance DB of an IEC timer or counter instruction (S7-1200/1500), e.g. TON_TIME →
        /// IEC_TIMER, CTU_DINT → IEC_DCOUNTER; null for any other name.
        /// </summary>
        internal static string SystemInstanceDataType(string instanceOf)
        {
            var name = (instanceOf ?? string.Empty).Trim().Trim('"').ToUpperInvariant();
            var match = System.Text.RegularExpressions.Regex.Match(name, @"^(TON|TOF|TP|TONR)(_(TIME|LTIME))?$");
            if (match.Success)
            {
                return match.Groups[3].Value == "LTIME" ? "IEC_LTIMER" : "IEC_TIMER";
            }

            match = System.Text.RegularExpressions.Regex.Match(name, @"^(CTU|CTD|CTUD)(_(SINT|INT|DINT|LINT|USINT|UINT|UDINT|ULINT))?$");
            if (match.Success)
            {
                switch (match.Groups[3].Value)
                {
                    case "SINT": return "IEC_SCOUNTER";
                    case "DINT": return "IEC_DCOUNTER";
                    case "LINT": return "IEC_LCOUNTER";
                    case "USINT": return "IEC_USCOUNTER";
                    case "UINT": return "IEC_UCOUNTER";
                    case "UDINT": return "IEC_UDCOUNTER";
                    case "ULINT": return "IEC_ULCOUNTER";
                    default: return "IEC_COUNTER";
                }
            }

            return System.Text.RegularExpressions.Regex.IsMatch(name, @"^IEC_(L?TIMER|(S|D|L|US|U|UD|UL)?COUNTER)$") ? name : null;
        }

        /// <summary>DB source of an instance DB with a system data type (shape confirmed live with V21).</summary>
        internal static string SystemInstanceDbSource(string name, string systemType)
        {
            return "DATA_BLOCK \"" + name + "\"\r\n"
                + "{InstructionName := '" + systemType + "';\r\n LibVersion := '1.0';\r\n S7_Optimized_Access := 'TRUE' }\r\n"
                + "VERSION : 1.0\r\nNON_RETAIN\r\n" + systemType + "\r\n\r\nBEGIN\r\n\r\nEND_DATA_BLOCK\r\n";
        }

        /// <summary>Reads every Openness attribute (GetAttributeInfos + GetAttribute) of one block, type, tag table or watch table.</summary>
        public static object GetPlcAttributes(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string groupPath)
        {
            var kind = KindByName(objectKind);
            var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind, name, groupPath, kind.BridgeMethodPrefix + ".attribute.get", out var deviceName, out var foundGroupPath);
            var attributes = new SortedDictionary<string, object>(StringComparer.Ordinal);
            var writable = new List<string>();
            foreach (var info in GetAttributeInfoList(item))
            {
                var attrName = TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                if (string.IsNullOrEmpty(attrName))
                {
                    continue;
                }

                if (EngineeringAttributeAccess.IsWritable(info) == true)
                {
                    writable.Add(attrName);
                }

                try
                {
                    attributes[attrName] = ToJsonFriendly(InvokeMethod(item, "GetAttribute", new object[] { attrName }));
                }
                catch (Exception ex)
                {
                    attributes[attrName] = new { error = DescribeOpennessError(ex) };
                }
            }

            var contentHash = ReferenceEquals(kind, TechnologyObjectKind)
                ? null
                : TryContentHash(ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind.BridgeMethodPrefix + ".attribute.get", out _), item, kind);
            return new { kind = kind.Kind, device = deviceName, name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"), groupPath = foundGroupPath, objectType = item.GetType().Name, contentHash, attributes, writable = writable.ToArray() };
        }

        /// <summary>
        /// Sets Openness attributes from a JSON object, e.g. {"AutoNumber": false, "Number": 20, "HeaderAuthor": "x"}.
        /// AutoNumber is applied before Number (Openness checks dependent attributes against the current value). When every
        /// name is a writable Openness attribute and the object offers SetAttributes, all values go in one transaction
        /// (V21 manual: "If any attribute of input list cannot be set, the values of attributes are remaining unchanged");
        /// otherwise they are set one by one.
        /// </summary>
        public static object SetPlcAttributes(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string groupPath, string attributesJson)
        {
            var kind = KindByName(objectKind);
            var method = kind.BridgeMethodPrefix + ".attribute.set";
            RequireArg(attributesJson, "attributes", method);
            JsonObject values;
            try
            {
                values = JsonNode.Parse(attributesJson) as JsonObject ?? throw new ArgumentException("attributes must be a JSON object.");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("attributes must be a JSON object: " + ex.Message);
            }

            var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind, name, groupPath, method, out var deviceName, out var foundGroupPath);
            var inputs = OrderAttributeNames(values.Select(p => p.Key))
                .Select(key => new KeyValuePair<string, object>(key, JsonAttributeInput(values[key])))
                .ToList();
            var atomic = TrySetAttributesAtomically(item, inputs, out var atomicResults);
            var results = atomicResults ?? SetAttributesOneByOne(item, inputs);
            return new
            {
                kind = kind.Kind,
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                groupPath = foundGroupPath,
                atomic,
                setCount = results.Count(r => (string)r.GetType().GetProperty("status").GetValue(r) == "set"),
                results = results.ToArray()
            };
        }

        /// <summary>
        /// Input order with AutoNumber moved directly before Number: setting Number while AutoNumber is still true lets TIA
        /// renumber the block or reject the value (the manual sample sets AutoNumber false first).
        /// </summary>
        internal static List<string> OrderAttributeNames(IEnumerable<string> names)
        {
            var ordered = names.ToList();
            var auto = ordered.FindIndex(n => string.Equals(n, "AutoNumber", StringComparison.OrdinalIgnoreCase));
            var number = ordered.FindIndex(n => string.Equals(n, "Number", StringComparison.OrdinalIgnoreCase));
            if (auto > number && number >= 0)
            {
                var autoName = ordered[auto];
                ordered.RemoveAt(auto);
                ordered.Insert(number, autoName);
            }

            return ordered;
        }

        private static object JsonAttributeInput(JsonNode node)
        {
            return node == null ? null : (object)(node is JsonValue v && v.TryGetValue(out string s) ? s : node.ToJsonString().Trim('"'));
        }

        /// <summary>
        /// IEngineeringObject.SetAttributes in one transaction when every name is a writable Openness attribute. Returns
        /// false (results null) when the object offers no SetAttributes or a name is not a writable attribute (e.g. a
        /// property only); the caller then sets the values one by one.
        /// </summary>
        private static bool TrySetAttributesAtomically(object item, List<KeyValuePair<string, object>> inputs, out List<object> results)
        {
            results = null;
            var setAttributes = item.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "SetAttributes" && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType.IsAssignableFrom(typeof(List<KeyValuePair<string, object>>)));
            if (setAttributes == null || inputs.Count < 2)
            {
                return false;
            }

            var writable = new HashSet<string>(
                GetAttributeInfoList(item)
                    .Where(info => EngineeringAttributeAccess.IsWritable(info) == true)
                    .Select(info => TiaOpennessProjectOperations.GetStringProperty(info, "Name"))
                    .Where(n => !string.IsNullOrEmpty(n)),
                StringComparer.Ordinal);
            if (!inputs.All(p => writable.Contains(p.Key)))
            {
                return false;
            }

            var before = new Dictionary<string, object>(StringComparer.Ordinal);
            var converted = new List<KeyValuePair<string, object>>();
            foreach (var pair in inputs)
            {
                try
                {
                    var current = InvokeMethod(item, "GetAttribute", new object[] { pair.Key });
                    before[pair.Key] = ToJsonFriendly(current);
                    converted.Add(new KeyValuePair<string, object>(pair.Key, ConvertForOpenness(pair.Value, current?.GetType())));
                }
                catch (Exception ex)
                {
                    // Nothing was written yet: report the bad value, leave every attribute unchanged.
                    results = inputs.Select(p => p.Key == pair.Key
                        ? (object)new { attribute = p.Key, status = "error", before = before.TryGetValue(p.Key, out var b) ? b : null, message = DescribeOpennessError(ex) }
                        : new { attribute = p.Key, status = "notSet", before = before.TryGetValue(p.Key, out var b2) ? b2 : null, message = "Not written: another value of the call is invalid." })
                        .ToList();
                    return true;
                }
            }

            try
            {
                InvokeUnwrapped(setAttributes, item, new object[] { converted });
            }
            catch (Exception ex)
            {
                var message = DescribeOpennessError(ex);
                results = inputs.Select(p => (object)new
                {
                    attribute = p.Key,
                    status = "error",
                    before = before[p.Key],
                    message = "SetAttributes failed, no attribute was changed: " + message
                }).ToList();
                return true;
            }

            results = inputs.Select(p => (object)new
            {
                attribute = p.Key,
                status = "set",
                before = before[p.Key],
                after = ToJsonFriendly(InvokeMethod(item, "GetAttribute", new object[] { p.Key }))
            }).ToList();
            return true;
        }

        private static List<object> SetAttributesOneByOne(object item, List<KeyValuePair<string, object>> inputs)
        {
            var results = new List<object>();
            foreach (var pair in inputs)
            {
                object before = null;
                try
                {
                    before = ToJsonFriendly(InvokeMethod(item, "GetAttribute", new object[] { pair.Key }));
                    SetOpennessValue(item, pair.Key, pair.Value);
                    results.Add(new { attribute = pair.Key, status = "set", before, after = ToJsonFriendly(InvokeMethod(item, "GetAttribute", new object[] { pair.Key })) });
                }
                catch (Exception ex)
                {
                    results.Add(new { attribute = pair.Key, status = "error", before, message = DescribeOpennessError(ex) });
                }
            }

            return results;
        }

        /// <summary>Know-how protection (PlcBlockProtectionProvider) or write protection (PlcBlockWriteProtectionProvider) of one block.</summary>
        public static object ProtectPlcBlock(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string action, string password, string newPassword)
        {
            var method = BlockKind.BridgeMethodPrefix + ".protection";
            RequireArg(action, "action", method);
            RequireArg(password, "password", method);
            var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind, name, groupPath, method, out var deviceName, out _);
            var normalized = action.Trim();
            var writeProtection = normalized.StartsWith("write", StringComparison.OrdinalIgnoreCase);
            var providerTypeName = writeProtection
                ? "Siemens.Engineering.SW.Blocks.PlcBlockWriteProtectionProvider"
                : "Siemens.Engineering.SW.Blocks.PlcBlockProtectionProvider";
            var providerType = item.GetType().Assembly.GetType(providerTypeName, false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, providerTypeName + " not found.");
            var provider = GetGenericService(item, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, item.GetType().Name + " offers no " + providerType.Name + ".");
            string apiMethod;
            object[] args;
            switch (normalized.ToLowerInvariant())
            {
                case "protect":
                case "writeprotect":
                    apiMethod = "Protect";
                    args = new object[] { ToSecure(password) };
                    break;
                case "unprotect":
                case "writeunprotect":
                    apiMethod = "Unprotect";
                    args = new object[] { ToSecure(password) };
                    break;
                case "writedefine":
                    apiMethod = "Define";
                    args = new object[] { ToSecure(password) };
                    break;
                case "writechange":
                    // V21 manual (Setting up write protection of blocks): Change(password, null) removes the password protection.
                    apiMethod = "Change";
                    args = new object[] { ToSecure(password), string.IsNullOrEmpty(newPassword) ? null : ToSecure(newPassword) };
                    break;
                default:
                    throw new ArgumentException("action must be protect, unprotect, writeDefine, writeProtect, writeUnprotect or writeChange.");
            }

            InvokeMethodNamed(provider, apiMethod, args);
            return new
            {
                done = true,
                action = normalized,
                writeProtectionRemoved = apiMethod == "Change" && args[1] == null ? true : (bool?)null,
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                isKnowHowProtected = TryGetNullableBool(item, "IsKnowHowProtected"),
                writeProtectionDefined = writeProtection ? TryGetNullableBool(provider, "IsDefined") : null,
                writeProtected = writeProtection ? TryGetNullableBool(provider, "IsProtected") : null
            };
        }

        // ------------------------------------------------------------------
        // Compare, checksums, fingerprints
        // ------------------------------------------------------------------

        /// <summary>PlcSoftware.CompareTo(other PLC software) or CompareToOnline; returns the differing elements only.</summary>
        public static object ComparePlcSoftware(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string targetDevice, bool online, bool includeIdentical, int maxDepth)
        {
            var method = BlockKind.BridgeMethodPrefix + ".compare";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            object result;
            if (online)
            {
                RefuseNotAllowedCpu(sw, tiaPortalType, "Online compare", AllowedTargetAddresses.OnlineAccess.Read);
                result = InvokeMethodNamed(sw, "CompareToOnline", new object[0]);
            }
            else
            {
                RequireArg(targetDevice, "targetDevice", method + " (or online true)");
                var other = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, targetDevice, method, out _);
                result = InvokeMethodNamed(sw, "CompareTo", new[] { other });
            }

            var root = GetProperty(result, "RootElement");
            var rows = new List<object>();
            var depth = maxDepth <= 0 ? 8 : Math.Min(maxDepth, 30);
            FlattenCompare(root, string.Empty, 0, depth, includeIdentical, rows);
            return new
            {
                device = deviceName,
                target = online ? "online" : targetDevice.Trim(),
                rootState = TryGetProperty(root, "ComparisonResult")?.ToString(),
                differenceCount = rows.Count,
                truncated = rows.Count >= 2000,
                elements = rows.ToArray()
            };
        }

        private static void FlattenCompare(object element, string path, int depth, int maxDepth, bool includeIdentical, List<object> rows)
        {
            if (element == null || rows.Count >= 2000)
            {
                return;
            }

            var state = TryGetProperty(element, "ComparisonResult")?.ToString();
            var left = TiaOpennessProjectOperations.GetStringProperty(element, "LeftName");
            var right = TiaOpennessProjectOperations.GetStringProperty(element, "RightName");
            var label = CompareElementLabel(state, left, right);
            var current = depth == 0 ? string.Empty : (string.IsNullOrEmpty(path) ? label : path + "/" + label);
            var identical = state != null && (state.EndsWith("Identical", StringComparison.Ordinal) || state == "CompareIrrelevant");
            if (depth > 0 && (includeIdentical || !identical))
            {
                rows.Add(new { path = current, state, left, right, detail = TiaOpennessProjectOperations.GetStringProperty(element, "DetailedInformation") });
            }

            if (depth >= maxDepth || (identical && !includeIdentical) || !(GetProperty(element, "Elements") is IEnumerable children))
            {
                return;
            }

            foreach (var child in children)
            {
                FlattenCompare(child, current, depth + 1, maxDepth, includeIdentical, rows);
            }
        }

        /// <summary>
        /// Name of a CompareResultElement for its path: the side that exists. For LeftMissing/RightMissing TIA fills the
        /// missing side with a localized placeholder ("Does not exist"), which must not become the path segment.
        /// </summary>
        internal static string CompareElementLabel(string state, string left, string right)
        {
            if (state == "LeftMissing" && !string.IsNullOrEmpty(right))
            {
                return right;
            }

            return !string.IsNullOrEmpty(left) ? left : right;
        }

        /// <summary>PlcChecksumProvider (software and text list checksums) of the PLC software.</summary>
        public static object GetPlcChecksums(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind.BridgeMethodPrefix + ".checksum.get", out var deviceName);
            var providerType = sw.GetType().Assembly.GetType("Siemens.Engineering.SW.PlcChecksumProvider", false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcChecksumProvider not found.");
            var provider = GetGenericService(sw, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PLC software offers no PlcChecksumProvider (compile first?).");
            var software = TryGetProperty(provider, "Software")?.ToString();
            return new
            {
                device = deviceName,
                software,
                textLists = TryGetProperty(provider, "TextLists")?.ToString(),
                note = software == null
                    ? "No software checksum: the program changed since the last full compile; run TiaPlcSoftware(compile) first."
                    : null
            };
        }

        /// <summary>FingerprintProvider.GetFingerprints of one block or type (code, interface, comments, ... hashes).</summary>
        public static object GetPlcFingerprints(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string names, string groupPath)
        {
            var kind = KindByName(objectKind);
            var method = kind.BridgeMethodPrefix + ".fingerprint.get";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            var start = ResolveGroupByPath(sw, groupPath, kind);
            var requested = PlcObjectSelection.ParseList(names).ToList();
            if (!string.IsNullOrWhiteSpace(name))
            {
                requested.Insert(0, name.Trim());
            }

            if (requested.Count == 0)
            {
                throw new ArgumentException("args.name or args.names is required for " + method + ".");
            }

            var providerType = sw.GetType().Assembly.GetType("Siemens.Engineering.SW.FingerprintProvider", false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "FingerprintProvider not found.");
            var items = new List<object>();
            foreach (var n in requested.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var item = FindItemRecursive(start, n, kind, out var foundGroupPath, NormalizeGroupPath(groupPath));
                if (item == null)
                {
                    items.Add(new { name = n, status = "error", reason = McpErrorCodes.NotFound });
                    continue;
                }

                try
                {
                    var provider = GetGenericService(item, providerType)
                        ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, item.GetType().Name + " offers no FingerprintProvider.");
                    var prints = new SortedDictionary<string, string>(StringComparer.Ordinal);
                    if (InvokeMethodNamed(provider, "GetFingerprints", new object[0]) is IEnumerable seq)
                    {
                        foreach (var f in seq)
                        {
                            prints[TryGetProperty(f, "Id")?.ToString() ?? "?"] = TryGetProperty(f, "Value")?.ToString();
                        }
                    }

                    items.Add(new { name = n, status = "ok", groupPath = foundGroupPath, contentHash = TryContentHash(sw, item, kind), fingerprints = prints });
                }
                catch (Exception ex)
                {
                    items.Add(new { name = n, status = "error", message = DescribeOpennessError(ex) });
                }
            }

            return new { kind = kind.Kind, device = deviceName, items = items.ToArray() };
        }

        // ------------------------------------------------------------------
        // SIMATIC SD documents (ExportAsDocuments / ImportFromDocuments)
        // ------------------------------------------------------------------

        public static object ExportPlcDocuments(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            string targetPath)
        {
            var kind = KindByName(objectKind);
            var method = kind.BridgeMethodPrefix + ".document.export";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName, out var projectName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var start = ResolveGroupByPath(sw, groupPath, kind);
            var refs = CollectObjectRefs(start, NormalizeGroupPath(groupPath), kind, recursive);
            var requested = PlcObjectSelection.ParseList(names).ToList();
            if (!string.IsNullOrWhiteSpace(name))
            {
                requested.Insert(0, name.Trim());
            }

            var selected = SelectObjectRefs(refs, requested.Count == 0 ? null : string.Join(",", requested), nameFilter, out var missing);
            var directory = string.IsNullOrWhiteSpace(targetPath)
                ? PlcExportTargetResolver.DefaultDirectory(projectName, deviceName, "documents")
                : Path.GetFullPath(targetPath.Trim());
            Directory.CreateDirectory(directory);
            var items = missing.Select(m => (object)new { name = m, status = "error", reason = McpErrorCodes.NotFound }).ToList();
            var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in selected)
            {
                try
                {
                    var fileName = UniqueDocumentFileName(r.Name, usedFileNames);

                    // ExportAsDocuments refuses to overwrite; replace the previous documents of this object.
                    DeleteDocumentFiles(directory, fileName);
                    var result = InvokeMethodNamed(r.Item, "ExportAsDocuments", new object[] { new DirectoryInfo(directory), fileName });
                    var files = new List<string>();
                    if (GetProperty(result, "ExportedDocuments") is IEnumerable docs)
                    {
                        foreach (var d in docs)
                        {
                            files.Add((d as FileSystemInfo)?.FullName ?? d?.ToString());
                        }
                    }

                    var dclFile = files.FirstOrDefault(f => f != null && f.EndsWith(".s7dcl", StringComparison.OrdinalIgnoreCase));
                    var mlcIdsRenamed = MakeMlcIdsUniqueInFiles(dclFile, r.Name);
                    var textsAdded = ReferenceEquals(kind, BlockKind) && AddMissingBlockTextsToFiles(r.Item, dclFile);
                    if (textsAdded && !files.Any(f => f != null && f.EndsWith(".s7res", StringComparison.OrdinalIgnoreCase)))
                    {
                        files.Add(Path.ChangeExtension(dclFile, ".s7res"));
                    }

                    items.Add(new
                    {
                        name = r.Name,
                        status = "exported",
                        state = TryGetProperty(result, "State")?.ToString(),
                        files = files.ToArray(),
                        blockTextsAdded = textsAdded ? (bool?)true : null,
                        mlcIdsRenamed = mlcIdsRenamed.Count > 0 ? mlcIdsRenamed.Select(m => m.ToString()).ToArray() : null,
                        messages = ResultMessages(result)
                    });
                }
                catch (Exception ex)
                {
                    items.Add(new { name = r.Name, status = "error", message = DescribeOpennessError(ex) });
                }
            }

            return new { kind = kind.Kind, device = deviceName, targetDirectory = directory, items = items.ToArray() };
        }

        /// <summary>
        /// Document file name of an object: characters a file name cannot hold (a slash) become '_'; two objects that end up
        /// with the same file name get a number.
        /// </summary>
        internal static string UniqueDocumentFileName(string objectName, HashSet<string> usedFileNames)
        {
            var baseName = SanitizeFileName(objectName);
            var fileName = baseName;
            for (var i = 2; !usedFileNames.Add(fileName); i++)
            {
                fileName = baseName + "_" + i;
            }

            return fileName;
        }

        /// <summary>
        /// Name of the block or PLC data type as the program writes it. An instance of a library type is refused: a second type
        /// from it would take it away from its own type.
        /// </summary>
        internal static string RequireUntypedObject(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string method)
        {
            var item = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, KindByName(objectKind), name, null, method, out _, out _);
            var exactName = TiaOpennessProjectOperations.GetStringProperty(item, "Name");
            var typedInfo = tiaPortalType.Assembly.GetType(LibraryTypeInstanceInfoTypeName, false);
            var version = typedInfo == null
                ? null
                : GetProperty(TiaOpennessDeviceOperations.InvokeGetServiceAny(item, typedInfo), "LibraryTypeVersion");
            if (version != null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "'" + exactName + "' is already an instance of a library type, so no type was created. Nothing was changed.",
                    "Change its type with TiaProjectLibrary(typeVersionEdit); TiaProjectLibrary(typesList) lists the types.");
            }

            return exactName;
        }

        public static object ImportPlcDocuments(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string sourcePath,
            string documentName,
            string groupPath,
            string importMode)
        {
            var kind = KindByName(objectKind);
            var method = kind.BridgeMethodPrefix + ".document.import";
            RequireArg(sourcePath, "sourcePath", method);
            RequireArg(documentName, "name", method);
            var directory = new DirectoryInfo(Path.GetFullPath(sourcePath.Trim()));
            if (!directory.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Document directory not found: " + directory.FullName);
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var group = ResolveGroupByPath(sw, groupPath, kind);
            var composition = GetProperty(group, kind.ItemsProperty) ?? throw new InvalidOperationException(kind.ItemsProperty + " composition not found.");
            var importM = composition.GetType().GetMethods().FirstOrDefault(m => m.Name == "ImportFromDocuments" && m.GetParameters().Length == 3)
                ?? throw DocumentsNotSupported(composition);
            var option = ParseOpennessOptions(importM.GetParameters()[2].ParameterType, importMode, "importMode", "Override");
            var uniqueDirectory = CopyWithUniqueMlcIds(directory, documentName.Trim());
            object result;
            try
            {
                result = InvokeUnwrapped(importM, composition, new[] { uniqueDirectory ?? directory, documentName.Trim(), option });
            }
            finally
            {
                if (uniqueDirectory != null)
                {
                    TryDeleteDirectory(uniqueDirectory.FullName);
                }
            }

            return new
            {
                kind = kind.Kind,
                device = deviceName,
                state = TryGetProperty(result, "State")?.ToString(),
                imported = ImportedDocumentNames(result),
                messages = ResultMessages(result)
            };
        }

        /// <summary>Names in DocumentImportResultForBlocks.ImportedPlcBlocks / DocumentImportResultForTypes.ImportedPlcTypes.</summary>
        private static string[] ImportedDocumentNames(object result)
        {
            var imported = new List<string>();
            foreach (var prop in new[] { "ImportedPlcBlocks", "ImportedPlcTypes" })
            {
                if (GetProperty(result, prop) is IEnumerable seq)
                {
                    foreach (var o in seq)
                    {
                        imported.Add(TiaOpennessProjectOperations.GetStringProperty(o, "Name"));
                    }
                }
            }

            return imported.ToArray();
        }

        /// <summary>
        /// ImportFromDocuments needs one MLC id per use. When the user's documents repeat ids, copies them with unique ids
        /// to a temporary directory (the caller deletes it) and returns it; null when the documents can be imported as they are.
        /// </summary>
        private static DirectoryInfo CopyWithUniqueMlcIds(DirectoryInfo directory, string documentName)
        {
            var dclPath = Path.Combine(directory.FullName, documentName + ".s7dcl");
            var resPath = Path.ChangeExtension(dclPath, ".s7res");
            if (!File.Exists(dclPath) || !File.Exists(resPath))
            {
                return null;
            }

            var document = new ExportedDocument
            {
                Source = File.ReadAllText(dclPath, Encoding.UTF8).TrimStart('\ufeff'),
                Resources = File.ReadAllText(resPath, Encoding.UTF8).TrimStart('\ufeff')
            };
            if (MakeMlcIdsUnique(document, documentName).Count == 0)
            {
                return null;
            }

            var copy = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "TiaMcpXE", "documents", Guid.NewGuid().ToString("N")));
            File.WriteAllText(Path.Combine(copy.FullName, documentName + ".s7dcl"), document.Source, new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(copy.FullName, documentName + ".s7res"), document.Resources, new UTF8Encoding(true));
            return copy;
        }

        private static string[] ResultMessages(object result)
        {
            var messages = new List<string>();
            if (GetProperty(result, "Messages") is IEnumerable seq)
            {
                foreach (var m in seq)
                {
                    var text = TiaOpennessProjectOperations.GetStringProperty(m, "Message");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        messages.Add(text);
                    }
                }
            }

            return messages.ToArray();
        }

        // ------------------------------------------------------------------
        // Shared helpers
        // ------------------------------------------------------------------

        private static object ResolveKindItem(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, PlcObjectKindInfo kind, string name, string groupPath, string method,
            out string deviceName, out string foundGroupPath)
        {
            RequireArg(name, "name", method);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out deviceName);
            var start = ResolveGroupByPath(sw, groupPath, kind);
            return FindItemRecursive(start, name.Trim(), kind, out foundGroupPath, NormalizeGroupPath(groupPath))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, kind.Kind + " not found: " + name.Trim() + ". Available: " + DescribeAvailableItemNames(start, kind) + ".");
        }

        private static void RequireArg(string value, string key, string method)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required for " + method + ".");
            }
        }

        private static bool ParseBoolArg(string value, string key)
        {
            if (bool.TryParse(value.Trim(), out var b))
            {
                return b;
            }

            throw new ArgumentException(key + " must be true or false.");
        }

        private static IEnumerable<object> GetAttributeInfoList(object item)
        {
            return InvokeMethodNamed(item, "GetAttributeInfos", new object[0]) is IEnumerable seq ? seq.Cast<object>() : Enumerable.Empty<object>();
        }

        /// <summary>
        /// Writes one value through the public property when it has a setter, otherwise IEngineeringObject.SetAttribute. String
        /// input is converted to the target type (enum name, bool, integer, Version) taken from the property or current value.
        /// </summary>
        private static void SetOpennessValue(object item, string attribute, object value)
        {
            var property = item.GetType().GetProperty(attribute, BindingFlags.Instance | BindingFlags.Public);
            Type targetType = property?.PropertyType;
            if (targetType == null || targetType == typeof(object))
            {
                try
                {
                    targetType = InvokeMethod(item, "GetAttribute", new object[] { attribute })?.GetType();
                }
                catch (Exception)
                {
                    targetType = null; // unknown attribute type; SetAttribute below reports the real error
                }
            }

            var converted = ConvertForOpenness(value, targetType);
            if (property != null && property.CanWrite && property.GetSetMethod() != null)
            {
                try
                {
                    property.SetValue(item, converted, null);
                    return;
                }
                catch (TargetInvocationException tie) when (tie.InnerException != null)
                {
                    throw TiaOpennessExceptionClassifier.Unwrap(tie.InnerException);
                }
            }

            InvokeMethodNamed(item, "SetAttribute", new[] { attribute, converted });
        }

        private static object ConvertForOpenness(object value, Type targetType)
        {
            if (value == null || targetType == null || targetType.IsInstanceOfType(value))
            {
                return value;
            }

            var text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();
            var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (underlying.IsEnum)
            {
                return Enum.Parse(underlying, text, true);
            }

            if (underlying == typeof(Version))
            {
                return Version.Parse(text);
            }

            if (underlying == typeof(bool))
            {
                return bool.Parse(text);
            }

            if (underlying == typeof(string))
            {
                return text;
            }

            return Convert.ChangeType(text, underlying, CultureInfo.InvariantCulture);
        }

        private static object ToJsonFriendly(object value)
        {
            switch (value)
            {
                case null:
                    return null;
                case string _:
                case bool _:
                case int _:
                case long _:
                case uint _:
                case short _:
                case ushort _:
                case byte _:
                case double _:
                case float _:
                case decimal _:
                    return value;
                case Enum e:
                    return e.ToString();
                case DateTime dt:
                    return dt.ToString("o", CultureInfo.InvariantCulture);
                case Version v:
                    return v.ToString();
            }

            if (value.GetType().GetProperty("Items") != null && value.GetType().Name == "MultilingualText")
            {
                return PlcMultilingualText.Read(value);
            }

            return TiaOpennessProjectOperations.GetStringProperty(value, "Name") ?? value.ToString();
        }

        /// <summary>Invokes a public method by name with matching argument count; overloads are matched by argument types.</summary>
        private static object InvokeMethodNamed(object target, string methodName, object[] args)
        {
            var candidates = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == methodName && !m.IsGenericMethodDefinition && m.GetParameters().Length == args.Length)
                .ToArray();
            if (candidates.Length == 0 && target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).All(m => m.Name != methodName))
            {
                // E.g. ExportAsDocuments/ImportFromDocuments (SIMATIC SD), missing in the V19 Openness API.
                throw new TiaMcpException(
                    McpErrorCodes.NotSupportedInVersion,
                    "TIA Portal " + (TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel ?? "of this instance") + " Openness has no "
                    + target.GetType().Name + "." + methodName + ".",
                    "Use TiaPlcSoftware(export) / TiaPlcSoftware(sourceImport), or a newer TIA Portal version.");
            }

            var method = candidates.FirstOrDefault(m => m.GetParameters().Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i])).All(ok => ok))
                ?? candidates.FirstOrDefault()
                ?? throw new InvalidOperationException(target.GetType().Name + "." + methodName + "(" + args.Length + " args) not found.");
            return InvokeUnwrapped(method, target, args);
        }

        private static SecureString ToSecure(string text)
        {
            var secure = new SecureString();
            foreach (var c in text)
            {
                secure.AppendChar(c);
            }

            secure.MakeReadOnly();
            return secure;
        }
    }
}
