// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reading WinCC Unified objects in bulk: screens in nested screen groups (HmiScreenGroup.Groups / .Screens), and
    /// screens, tags and alarms as JSON from all their Openness attributes (GetAttributeInfos + one GetAttributes call
    /// per object).
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        public const string ScreenDetailSummary = "summary";
        public const string ScreenDetailItems = "items";
        public const string ScreenDetailFull = "full";

        /// <summary>Nested engineering objects (fonts, triggers, mapping tables) are expanded up to this depth.</summary>
        private const int MaxAttributeDepth = 3;

        /// <summary>Elements of list-valued attributes (points, parameter tags) returned per attribute.</summary>
        private const int MaxAttributeListItems = 100;

        private static readonly Regex FormattedTextTag = new Regex("<[^>]+>", RegexOptions.Compiled);

        /// <summary>One screen with the composition that holds it and its screen group path ("" at root level).</summary>
        private sealed class HmiScreenRef
        {
            public object Screen;
            public object Composition;
            public string Name;
            public string GroupPath;
        }

        // ------------------------------------------------------------------
        // Screen groups
        // ------------------------------------------------------------------

        /// <summary>
        /// Screens below <paramref name="groupPath"/> (root: HmiSoftware.Screens and every HmiSoftware.ScreenGroups
        /// subtree); <paramref name="recursive"/> false stops at the start level.
        /// </summary>
        private static List<HmiScreenRef> CollectScreens(object hmi, string groupPath, bool recursive)
        {
            var result = new List<HmiScreenRef>();
            var path = NormalizeScreenGroupPath(groupPath);
            if (path.Length == 0)
            {
                AddScreens(GetProperty(hmi, "Screens"), string.Empty, result);
                if (recursive)
                {
                    foreach (var group in EnumerateComposition(GetProperty(hmi, "ScreenGroups")))
                    {
                        CollectGroupScreens(group, GroupName(group), result);
                    }
                }

                return result;
            }

            var start = ResolveScreenGroup(hmi, path);
            if (recursive)
            {
                CollectGroupScreens(start, path, result);
            }
            else
            {
                AddScreens(GetProperty(start, "Screens"), path, result);
            }

            return result;
        }

        private static void CollectGroupScreens(object group, string path, List<HmiScreenRef> result)
        {
            AddScreens(GetProperty(group, "Screens"), path, result);
            foreach (var sub in EnumerateComposition(GetProperty(group, "Groups")))
            {
                CollectGroupScreens(sub, path + "/" + GroupName(sub), result);
            }
        }

        private static void AddScreens(object composition, string path, List<HmiScreenRef> result)
        {
            foreach (var screen in EnumerateComposition(composition))
            {
                result.Add(new HmiScreenRef
                {
                    Screen = screen,
                    Composition = composition,
                    Name = TiaOpennessProjectOperations.GetStringProperty(screen, "Name") ?? string.Empty,
                    GroupPath = path
                });
            }
        }

        /// <summary>Every screen group with its slash-separated path, depth first.</summary>
        private static List<KeyValuePair<string, object>> CollectScreenGroups(object hmi)
        {
            var result = new List<KeyValuePair<string, object>>();

            void Walk(object composition, string parentPath)
            {
                foreach (var group in EnumerateComposition(composition))
                {
                    var path = parentPath.Length == 0 ? GroupName(group) : parentPath + "/" + GroupName(group);
                    result.Add(new KeyValuePair<string, object>(path, group));
                    Walk(GetProperty(group, "Groups"), path);
                }
            }

            Walk(GetProperty(hmi, "ScreenGroups"), string.Empty);
            return result;
        }

        /// <summary>Screen group by slash-separated path below HmiSoftware.ScreenGroups (case-insensitive names).</summary>
        private static object ResolveScreenGroup(object hmi, string groupPath)
        {
            var path = NormalizeScreenGroupPath(groupPath);
            object current = null;
            var composition = GetProperty(hmi, "ScreenGroups");
            foreach (var segment in path.Split('/'))
            {
                current = InvokeFind(composition, segment)
                    ?? EnumerateComposition(composition).Cast<object>()
                        .FirstOrDefault(g => string.Equals(GroupName(g), segment, StringComparison.OrdinalIgnoreCase));
                if (current == null)
                {
                    throw new InvalidOperationException(
                        "Screen group not found: " + path + ". Use TiaHmiUnified(groupList, screen) for the available paths.");
                }

                composition = GetProperty(current, "Groups");
            }

            return current;
        }

        /// <summary>Screen by name at root level or in any screen group; null when it does not exist.</summary>
        private static HmiScreenRef FindScreen(object hmi, string name)
        {
            var trimmed = name.Trim();
            var rootScreens = GetProperty(hmi, "Screens");
            var root = InvokeFind(rootScreens, trimmed);
            if (root != null)
            {
                return new HmiScreenRef { Screen = root, Composition = rootScreens, Name = trimmed, GroupPath = string.Empty };
            }

            return CollectScreens(hmi, null, recursive: true)
                .FirstOrDefault(s => string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        private static string NormalizeScreenGroupPath(string groupPath)
        {
            return string.Join("/", (groupPath ?? string.Empty)
                .Replace('\\', '/')
                .Split('/')
                .Select(s => s.Trim())
                .Where(s => s.Length > 0));
        }

        private static string GroupName(object group)
        {
            return TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? "?";
        }

        // ------------------------------------------------------------------
        // Bulk get
        // ------------------------------------------------------------------

        /// <summary>
        /// One screen (<paramref name="name"/>, found in any screen group) or many (<paramref name="names"/>, or all below
        /// <paramref name="groupPath"/> filtered by <paramref name="nameFilter"/>) at summary, items, or full detail.
        /// </summary>
        public static object GetScreens(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            string detail)
        {
            const string method = "tia.project.hmi_unified.screen.get";
            var level = NormalizeScreenDetail(detail);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var reader = new HmiAttributeReader();
            if (!string.IsNullOrWhiteSpace(name))
            {
                var screen = FindScreen(hmi, name)
                    ?? throw new InvalidOperationException("Screen not found: " + name.Trim() + " (searched all screen groups).");
                return ReadScreen(screen, level, reader);
            }

            var all = CollectScreens(hmi, groupPath, recursive);
            var selected = SelectByName(all, s => s.Name, names, nameFilter, out var missing);
            return ReadMany(selected, s => s.Name, s => ReadScreen(s, level, reader), missing, new { detail = level });
        }

        /// <summary>One tag (<paramref name="name"/>) or many (<paramref name="names"/> / <paramref name="nameFilter"/>, optionally in one tag table).</summary>
        public static object GetTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string names,
            string tagTable,
            string nameFilter)
        {
            const string method = "tia.project.hmi_unified.tag.get";
            var reader = new HmiAttributeReader();
            if (!string.IsNullOrWhiteSpace(name))
            {
                var tag = ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, tagTable, method);
                return ReadTag(tag, reader);
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            object tags;
            if (!string.IsNullOrWhiteSpace(tagTable))
            {
                var table = FindTagTable(hmi, tagTable)
                    ?? throw new InvalidOperationException("Tag table not found: " + tagTable.Trim());
                tags = GetProperty(table, "Tags");
            }
            else
            {
                tags = GetProperty(hmi, "Tags");
            }

            var all = EnumerateComposition(tags).Cast<object>().ToList();
            var selected = SelectByName(all, ObjectName, names, nameFilter, out var missing);
            return ReadMany(selected, ObjectName, t => ReadTag(t, reader), missing, null);
        }

        /// <summary>
        /// One discrete or analog alarm (<paramref name="name"/>) or many (<paramref name="names"/> / <paramref name="nameFilter"/>).
        /// The texts (EventText, EventText1-9, InfoText) are typed MultilingualText properties that cost several Openness calls
        /// each, so they are read only with <paramref name="includeTexts"/>.
        /// </summary>
        public static object GetAlarms(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string compositionName,
            string name,
            string names,
            string nameFilter,
            bool includeTexts,
            string method,
            bool rawTexts = false)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var alarms = GetProperty(hmi, compositionName);
            var reader = new HmiAttributeReader { IncludeTextProperties = includeTexts, ReportEmptyTexts = includeTexts, RawTexts = rawTexts };
            if (!string.IsNullOrWhiteSpace(name))
            {
                var alarm = InvokeFind(alarms, name.Trim())
                    ?? throw new InvalidOperationException("Alarm not found in " + compositionName + ": " + name.Trim());
                return reader.Read(alarm);
            }

            var all = EnumerateComposition(alarms).Cast<object>().ToList();
            var selected = SelectByName(all, ObjectName, names, nameFilter, out var missing);
            return ReadMany(selected, ObjectName, a => reader.Read(a), missing, new { includeTexts });
        }

        private static string NormalizeScreenDetail(string detail)
        {
            if (string.IsNullOrWhiteSpace(detail))
            {
                return ScreenDetailItems;
            }

            var known = new[] { ScreenDetailSummary, ScreenDetailItems, ScreenDetailFull }
                .FirstOrDefault(d => string.Equals(d, detail.Trim(), StringComparison.OrdinalIgnoreCase));
            return known ?? throw new ArgumentException("detail must be summary, items, or full.");
        }

        private static string ObjectName(object o)
        {
            return TiaOpennessProjectOperations.GetStringProperty(o, "Name") ?? string.Empty;
        }

        /// <summary>Objects named in <paramref name="names"/> (reporting missing ones) or filtered by <paramref name="nameFilter"/>.</summary>
        private static List<T> SelectByName<T>(List<T> all, Func<T, string> nameOf, string names, string nameFilter, out List<string> missing)
        {
            missing = new List<string>();
            var requested = PlcObjectSelection.ParseList(names);
            if (requested.Count > 0)
            {
                var byName = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in all)
                {
                    var n = nameOf(o);
                    if (!byName.ContainsKey(n))
                    {
                        byName.Add(n, o);
                    }
                }

                var selected = new List<T>();
                foreach (var n in requested)
                {
                    if (byName.TryGetValue(n, out var found))
                    {
                        selected.Add(found);
                    }
                    else
                    {
                        missing.Add(n);
                    }
                }

                return selected;
            }

            var filter = (nameFilter ?? string.Empty).Trim();
            return all.Where(o => filter.Length == 0 || nameOf(o).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        /// <summary>Reads every selected object with progress and cancellation; objects that fail are listed in skipped.</summary>
        private static object ReadMany<T>(List<T> selected, Func<T, string> nameOf, Func<T, object> read, List<string> missing, object extra)
        {
            var skipped = missing.Select(n => (object)new { name = n, reason = McpErrorCodes.NotFound }).ToList();
            var objects = new List<object>();
            for (var i = 0; i < selected.Count; i++)
            {
                var name = nameOf(selected[i]);
                TiaMcpCallContext.ReportProgress(i, selected.Count, name);
                if (TiaMcpCallContext.StopRequested())
                {
                    skipped.AddRange(selected.Skip(i).Select(x => (object)new { name = nameOf(x), reason = McpErrorCodes.Cancelled }));
                    break;
                }

                try
                {
                    objects.Add(read(selected[i]));
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex);
                    if (error.Code == McpErrorCodes.SessionLost)
                    {
                        throw;
                    }

                    skipped.Add(new { name, reason = error.Code ?? "readFailed", message = error.Message });
                }
            }

            TiaMcpCallContext.ReportProgress(selected.Count, selected.Count, null);
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (extra != null)
            {
                foreach (var p in extra.GetType().GetProperties())
                {
                    result[p.Name] = p.GetValue(extra, null);
                }
            }

            result["count"] = objects.Count;
            result["skipped"] = skipped;
            result["objects"] = objects;
            return result;
        }

        private static Dictionary<string, object> ReadTag(object tag, HmiAttributeReader reader)
        {
            // HmiTag.TagTableName names the table; Parent is HmiSoftware for tags read from HmiSoftware.Tags.
            return reader.Read(tag);
        }

        /// <summary>
        /// summary: name, group path, item count. items: + screen attributes, screen dynamizations and events, and per
        /// item its type, dynamizations (tag or script), event scripts, and faceplate interface bindings. full: + all
        /// attributes of every item and faceplate interface property events.
        /// </summary>
        private static Dictionary<string, object> ReadScreen(HmiScreenRef screen, string detail, HmiAttributeReader reader)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["name"] = screen.Name,
                ["groupPath"] = screen.GroupPath
            };
            var items = EnumerateComposition(GetProperty(screen.Screen, "ScreenItems")).Cast<object>().ToList();
            result["itemCount"] = items.Count;
            if (detail == ScreenDetailSummary)
            {
                return result;
            }

            result["attributes"] = reader.Read(screen.Screen, "ScreenItems", "Dynamizations", "EventHandlers", "Name");
            AddDynamicBehavior(screen.Screen, result, reader);
            var itemList = new List<object>();
            foreach (var item in items)
            {
                var entry = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["name"] = ObjectName(item),
                    ["type"] = item.GetType().Name
                };
                if (detail == ScreenDetailFull)
                {
                    entry["attributes"] = reader.Read(item, "Dynamizations", "EventHandlers", "PropertyEventHandlers", "Interface", "Name");
                }

                AddDynamicBehavior(item, entry, reader);
                AddFaceplateInterface(item, entry, reader, withPropertyEvents: detail == ScreenDetailFull);
                itemList.Add(entry);
            }

            result["items"] = itemList;
            return result;
        }

        /// <summary>
        /// Dynamizations (tag, script, flashing, resource) and event handler scripts of a screen or screen item.
        /// <paramref name="withEventHandlers"/> false skips the EventHandlers composition (absent on faceplate interface
        /// properties, where the GetComposition fallback would fail once per property); <paramref name="withPropertyEvents"/>
        /// false skips PropertyEventHandlers.
        /// </summary>
        private static void AddDynamicBehavior(
            object obj,
            Dictionary<string, object> target,
            HmiAttributeReader reader,
            bool withEventHandlers = true,
            bool withPropertyEvents = true)
        {
            var dynamizations = EnumerateComposition(TryGetComposition(obj, "Dynamizations")).Cast<object>()
                .Select(d =>
                {
                    // The attribute reader shows only MappingTable.ConditionType; the bands and bit entries are a composition.
                    var read = reader.Read(d);
                    if (DescribeDynamization(d).TryGetValue("entries", out var entries))
                    {
                        read["mappingEntries"] = entries;
                    }

                    return (object)read;
                })
                .ToList();
            if (dynamizations.Count > 0)
            {
                target["dynamizations"] = dynamizations;
            }

            var events = withEventHandlers ? ReadEventHandlers(obj, "EventHandlers", "eventType", "EventType", reader) : new List<object>();
            if (events.Count > 0)
            {
                target["events"] = events;
            }

            var propertyEvents = withPropertyEvents
                ? ReadEventHandlers(obj, "PropertyEventHandlers", "propertyName", "PropertyName", reader)
                : new List<object>();
            if (propertyEvents.Count > 0)
            {
                target["propertyEvents"] = propertyEvents;
            }
        }

        /// <summary>
        /// Interface properties of a faceplate container (HmiFaceplateContainer.Interface, HmiFaceplateInterface) as
        /// {propertyName, value, dynamizations, propertyEvents}; tag bindings are tag names in value or tag dynamizations.
        /// Every member access is an Openness call (about 5-15 ms), so property events are read only with
        /// <paramref name="withPropertyEvents"/> (detail full).
        /// </summary>
        private static void AddFaceplateInterface(object item, IDictionary<string, object> target, HmiAttributeReader reader, bool withPropertyEvents)
        {
            var properties = new List<object>();
            foreach (var property in EnumerateComposition(GetProperty(item, "Interface")))
            {
                var entry = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["propertyName"] = TiaOpennessProjectOperations.GetStringProperty(property, "PropertyName")
                };
                try
                {
                    var value = HmiAttributeReader.ToJsonValue(GetProperty(property, "Value"), 0, reader);
                    if (value is string text && text.StartsWith("<", StringComparison.Ordinal))
                    {
                        // Text properties hold formatted text (<?xml ...?><ProjectText><body><p>...).
                        value = PlainText(text);
                    }

                    if (value != null)
                    {
                        entry["value"] = value;
                    }
                }
                catch (TargetInvocationException ex)
                {
                    entry["valueError"] = (ex.InnerException ?? ex).Message;
                }

                AddDynamicBehavior(property, entry, reader, withEventHandlers: false, withPropertyEvents: withPropertyEvents);
                properties.Add(entry);
            }

            if (properties.Count > 0)
            {
                target["interface"] = properties;
            }
        }

        /// <summary>Event handlers of one composition as {key: trigger, ScriptCode, GlobalDefinitionAreaScriptCode, Async, ...}.</summary>
        private static List<object> ReadEventHandlers(object obj, string compositionName, string key, string attribute, HmiAttributeReader reader)
        {
            var result = new List<object>();
            foreach (var handler in EnumerateComposition(TryGetComposition(obj, compositionName)))
            {
                var entry = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    [key] = HmiAttributeReader.ToJsonValue(TryReadPropertyOrAttribute(handler, attribute), 0, reader)
                };
                if (handler.GetType().Name == "HmiFaceplateContainerEventHandler" && Equals(entry[key], "None"))
                {
                    // Live V21 finding: an event defined in the faceplate type (e.g. MyClick) reads as EventType None.
                    entry["note"] = "Event defined in the faceplate type; Openness V21 exposes neither its name nor a way to create it.";
                }

                var script = TryGetOpennessAttributeObject(handler, "Script");
                if (IsNestedEngineeringObject(script))
                {
                    foreach (var pair in reader.Read(script))
                    {
                        entry[pair.Key] = pair.Value;
                    }
                }

                result.Add(entry);
            }

            return result;
        }

        /// <summary>Composition as CLR property, otherwise via IEngineeringObject.GetComposition; null when absent.</summary>
        private static object TryGetComposition(object obj, string compositionName)
        {
            var property = GetProperty(obj, compositionName);
            if (property != null)
            {
                return property;
            }

            try
            {
                return GetComposition(obj, compositionName);
            }
            catch (TargetInvocationException)
            {
                // The object type has no such composition.
                return null;
            }
        }

        /// <summary>
        /// Reads all Openness attributes of engineering objects as JSON values. Attribute names are looked up once per
        /// runtime type (GetAttributeInfos) and read with one GetAttributes call per object; null and empty values are
        /// left out.
        /// </summary>
        private sealed class HmiAttributeReader
        {
            private readonly Dictionary<Type, List<string>> _names = new Dictionary<Type, List<string>>();

            /// <summary>Also read typed MultilingualText properties outside GetAttributeInfos (e.g. alarm EventText); default true.</summary>
            public bool IncludeTextProperties { get; set; } = true;

            /// <summary>List text properties that were read but are empty as emptyTexts (alarm get with includeTexts).</summary>
            public bool ReportEmptyTexts { get; set; }

            /// <summary>Return text markup as stored (e.g. parameter fields) instead of plain text.</summary>
            public bool RawTexts { get; set; }
            private readonly Dictionary<Type, List<PropertyInfo>> _textProperties = new Dictionary<Type, List<PropertyInfo>>();

            public Dictionary<string, object> Read(object obj, params string[] skip)
            {
                return Read(obj, 0, skip);
            }

            public Dictionary<string, object> Read(object obj, int depth, params string[] skip)
            {
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                if (obj == null)
                {
                    return result;
                }

                var names = Filter(NamesOf(obj), skip);
                object[] values;
                try
                {
                    values = InvokeGetAttributes(obj, names);
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is InvalidOperationException || ex is NotSupportedException)
                {
                    // The names are cached per runtime type; an object with other attributes fails the batch. Retry with
                    // its own attribute list, then read one by one.
                    names = Filter(GetAttributeInfoEntries(obj).Select(e => e.Name).Distinct(StringComparer.Ordinal), skip);
                    try
                    {
                        values = InvokeGetAttributes(obj, names);
                    }
                    catch (Exception retry) when (retry is TargetInvocationException || retry is InvalidOperationException || retry is NotSupportedException)
                    {
                        values = names.Select(n => TryReadPropertyOrAttribute(obj, n)).ToArray();
                    }
                }

                if (!names.Contains("Name") && !skip.Contains("Name", StringComparer.Ordinal))
                {
                    var name = TiaOpennessProjectOperations.GetStringProperty(obj, "Name");
                    if (!string.IsNullOrEmpty(name))
                    {
                        result["Name"] = name;
                    }
                }

                for (var i = 0; i < names.Count && i < values.Length; i++)
                {
                    var value = ToJsonValue(values[i], depth, this);
                    if (!IsEmpty(value))
                    {
                        result[names[i]] = value;
                    }
                }

                // Texts such as HmiDiscreteAlarm.EventText are typed MultilingualText properties, not attributes. Texts read
                // but empty are listed in emptyTexts, so "empty" differs from "not read".
                var emptyTexts = new List<string>();
                foreach (var property in IncludeTextProperties ? TextPropertiesOf(obj) : Enumerable.Empty<PropertyInfo>())
                {
                    if (result.ContainsKey(property.Name) || skip.Contains(property.Name, StringComparer.Ordinal))
                    {
                        continue;
                    }

                    object text;
                    try
                    {
                        text = property.GetValue(obj, null);
                    }
                    catch (TargetInvocationException)
                    {
                        continue;
                    }

                    var value = ToJsonValue(text, depth, this);
                    if (!IsEmpty(value))
                    {
                        result[property.Name] = value;
                    }
                    else if (text != null && ReportEmptyTexts)
                    {
                        emptyTexts.Add(property.Name);
                    }
                }

                if (emptyTexts.Count > 0)
                {
                    result["emptyTexts"] = emptyTexts.ToArray();
                }

                return result;
            }

            private static List<string> Filter(IEnumerable<string> names, string[] skip)
            {
                return names.Where(n => !skip.Contains(n, StringComparer.Ordinal)).ToList();
            }

            /// <summary>Culture name → plain text; empty texts are left out.</summary>
            public Dictionary<string, object> ReadTexts(object multilingualText)
            {
                var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in EnumerateComposition(GetProperty(multilingualText, "Items")))
                {
                    var raw = TryReadMultilingualTextItemRawText(item);
                    var text = RawTexts ? raw : PlainText(raw);
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }

                    var culture = GetProperty(GetProperty(item, "Language"), "Culture") as CultureInfo;
                    result[culture?.Name ?? "item" + result.Count] = text;
                }

                return result;
            }

            private List<PropertyInfo> TextPropertiesOf(object obj)
            {
                var type = obj.GetType();
                if (!_textProperties.TryGetValue(type, out var properties))
                {
                    properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                        .Where(p => p.CanRead && p.GetIndexParameters().Length == 0
                            && string.Equals(p.PropertyType.Name, "MultilingualText", StringComparison.Ordinal))
                        .ToList();
                    _textProperties[type] = properties;
                }

                return properties;
            }

            private List<string> NamesOf(object obj)
            {
                var type = obj.GetType();
                if (!_names.TryGetValue(type, out var names))
                {
                    names = GetAttributeInfoEntries(obj).Select(e => e.Name).Distinct(StringComparer.Ordinal).ToList();
                    _names[type] = names;
                }

                return names;
            }

            /// <summary>
            /// JSON-safe value: texts per culture as plain text, tag references by name, colors as 0xAARRGGBB, enums
            /// by name, nested engineering objects as attribute maps (up to <see cref="MaxAttributeDepth"/>), lists
            /// element-wise.
            /// </summary>
            public static object ToJsonValue(object value, int depth, HmiAttributeReader reader)
            {
                if (value == null || value is string || value is bool || value is decimal || value.GetType().IsPrimitive)
                {
                    return value;
                }

                if (value is Enum e)
                {
                    return e.ToString();
                }

                if (value is DateTime dateTime)
                {
                    // ISO 8601 (e.g. 2026-10-18T06:00:00) is accepted again by set.
                    return dateTime.ToString("s", CultureInfo.InvariantCulture);
                }

                if (IsMultilingualTextValue(value))
                {
                    return reader == null ? ReadMultilingualTextAsDictionary(value) : reader.ReadTexts(value);
                }

                if (IsHmiTagReference(value))
                {
                    return TiaOpennessProjectOperations.GetStringProperty(value, "Name");
                }

                if (IsColorValue(value))
                {
                    return HmiUnifiedXmlFormat.ColorToHex(value);
                }

                if (IsNestedEngineeringObject(value))
                {
                    return depth + 1 >= MaxAttributeDepth || reader == null
                        ? (object)value.GetType().Name
                        : reader.Read(value, depth + 1);
                }

                if (value is IEnumerable sequence)
                {
                    return sequence.Cast<object>()
                        .Take(MaxAttributeListItems)
                        .Select(v => ToJsonValue(v, depth + 1, reader))
                        .ToList();
                }

                return Convert.ToString(value, CultureInfo.InvariantCulture);
            }

            private static bool IsEmpty(object value)
            {
                return value == null
                    || (value is string s && s.Length == 0)
                    || (value is ICollection c && c.Count == 0);
            }
        }

        /// <summary>Formatted HMI text (&lt;body&gt;&lt;p&gt;...&lt;/p&gt;&lt;/body&gt;) as plain text; paragraphs become new lines.</summary>
        internal static string PlainText(string formatted)
        {
            if (string.IsNullOrEmpty(formatted) || formatted.IndexOf('<') < 0)
            {
                return formatted;
            }

            var withBreaks = Regex.Replace(HmiAlarmTextFields.ToPlaceholders(formatted), "</p>\\s*<p[^>]*>|<br\\s*/?>", "\n", RegexOptions.IgnoreCase);
            return WebUtility.HtmlDecode(FormattedTextTag.Replace(withBreaks, string.Empty)).Trim();
        }
    }
}
