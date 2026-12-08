// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Direct changes of WinCC Unified screen items without a screen XML round trip (feature request "direct access before
    /// XML": 32 faceplate interface properties took an export of 2:24 min and an import of 9:24 min):
    /// interface properties through itemSet, and one call for many items (name wildcards, names list, type filters).
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string InterfacePrefix = "Interface/";

        private static readonly Regex TrailingNumber = new Regex(@"(\d+)$", RegexOptions.CultureInvariant);

        /// <summary>True for an itemSet attribute that names a faceplate or custom control interface property (Interface/&lt;name&gt;).</summary>
        internal static bool IsInterfaceAssignment(string attribute)
        {
            return attribute != null
                && attribute.Trim().StartsWith(InterfacePrefix, StringComparison.OrdinalIgnoreCase)
                && attribute.Trim().Length > InterfacePrefix.Length;
        }

        /// <summary>
        /// Writes the static Value of an interface property: a tag parameter (no value yet, or a string such as the tag
        /// name "True" of FP_Checkbox.Enable) takes the text as it is, other values are converted to the type the
        /// property holds now (Boolean, Int64, Color, ...). A dynamization of the property stays and overrides the value at
        /// runtime; the caller is told so.
        /// </summary>
        private static void SetInterfacePropertyValue(object item, string attribute, string value)
        {
            var element = ResolveBindingTarget(item, attribute.Trim(), "itemSet", out var property, out _);
            var current = GetRawEngineeringMember(element, "Value");
            if (current == null || current is string)
            {
                SetAttributePath(element, "Value", value ?? string.Empty);
            }
            else
            {
                SetObjectAttributeOrPropertyValue(element, "Value", CoerceStringToPropertyType(current.GetType(), value));
            }

            var dynamizations = EnumerateComposition(TryGetComposition(element, "Dynamizations")).Cast<object>().ToList();
            if (dynamizations.Count > 0)
            {
                TiaMcpCallContext.AddNotice(
                    "Interface property " + property + " of '" + ObjectName(item) + "' is dynamized; at runtime the dynamization "
                    + "overrides the static value written now. To use the value, remove it with TiaHmiUnified(itemUnbind, screen) "
                    + "and propertyName " + InterfacePrefix + property + ".");
            }
        }

        /// <summary>
        /// True when the call addresses several screen items: a names list, a wildcard (* or ?) in name, or a type filter.
        /// </summary>
        internal static bool IsBulkItemSelection(string name, string names, string itemType, string containedType)
        {
            return !string.IsNullOrWhiteSpace(names)
                || (name != null && name.IndexOfAny(new[] { '*', '?' }) >= 0)
                || !string.IsNullOrWhiteSpace(itemType)
                || !string.IsNullOrWhiteSpace(containedType);
        }

        /// <summary>
        /// Items selected by exact names and wildcards (* and ?, case-insensitive), in screen order, each once. A name
        /// without wildcard that matches nothing fails before anything is changed; no entries select every item (used with
        /// a type filter).
        /// </summary>
        internal static List<T> SelectItemsByName<T>(IList<T> items, IReadOnlyCollection<string> entries, Func<T, string> nameOf)
        {
            if (entries.Count == 0)
            {
                return items.ToList();
            }

            var selected = new HashSet<T>();
            var missing = new List<string>();
            foreach (var entry in entries)
            {
                if (entry.IndexOfAny(new[] { '*', '?' }) >= 0)
                {
                    var pattern = WildcardRegex(entry);
                    foreach (var item in items.Where(i => pattern.IsMatch(nameOf(i) ?? string.Empty)))
                    {
                        selected.Add(item);
                    }

                    continue;
                }

                var exact = items.FirstOrDefault(i => string.Equals(nameOf(i), entry, StringComparison.OrdinalIgnoreCase));
                if (exact == null)
                {
                    missing.Add(entry);
                }
                else
                {
                    selected.Add(exact);
                }
            }

            if (missing.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Screen item" + (missing.Count == 1 ? string.Empty : "s") + " not found: " + string.Join(", ", missing) + ". Nothing was changed.",
                    "Use exact item names (TiaHmiUnified(itemList, screen)) or a wildcard such as instCheckbox_*.");
            }

            return items.Where(selected.Contains).ToList();
        }

        /// <summary>
        /// Type filter of a bulk call: itemType compares with the item class (HmiFaceplateContainer, with or without the
        /// Hmi prefix), containedType with the ContainedType of a faceplate or custom control, either in full
        /// (V0.1.0\FP_Checkbox, other spellings normalized) or as the type name without version; both take wildcards.
        /// </summary>
        internal static bool MatchesItemTypeFilter(string itemClass, string itemContainedType, string itemType, string containedType)
        {
            if (!string.IsNullOrWhiteSpace(itemType))
            {
                var wanted = itemType.Trim();
                var pattern = WildcardRegex(wanted);
                var shortClass = itemClass != null && itemClass.StartsWith("Hmi", StringComparison.Ordinal) ? itemClass.Substring(3) : itemClass;
                if (!pattern.IsMatch(itemClass ?? string.Empty) && !pattern.IsMatch(shortClass ?? string.Empty))
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(containedType))
            {
                if (string.IsNullOrEmpty(itemContainedType))
                {
                    return false;
                }

                var wanted = containedType.Trim();
                var normalized = HmiFaceplateTypeName.Normalize(wanted);
                var typeName = itemContainedType.Substring(itemContainedType.LastIndexOf('\\') + 1);
                if (!WildcardRegex(normalized).IsMatch(itemContainedType) && !WildcardRegex(wanted).IsMatch(typeName))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>{name} becomes the item name and {n} its trailing number (instCheckbox_12 gives 12; empty without one).</summary>
        internal static string ExpandItemPlaceholders(string text, string itemName)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0)
            {
                return text;
            }

            var number = TrailingNumber.Match(itemName ?? string.Empty);
            return text.Replace("{name}", itemName ?? string.Empty).Replace("{n}", number.Success ? number.Groups[1].Value : string.Empty);
        }

        /// <summary>
        /// Runs <paramref name="single"/> for one screen item, or, when the call selects several (see
        /// <see cref="IsBulkItemSelection"/>), once per selected item with one result each. A first item that fails with an
        /// argument error stops the call (the same error would repeat for every item; nothing was changed); later failures
        /// are reported per item and the others go on. <paramref name="dryRun"/> only lists the selected items.
        /// TiaJob(cancel) stops between two items.
        /// </summary>
        public static object RunOnScreenItems(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string name,
            string names,
            string itemType,
            string containedType,
            string method,
            Func<string, object> single,
            bool dryRun = false)
        {
            if (!IsBulkItemSelection(name, names, itemType, containedType))
            {
                return single(name);
            }

            RequireName(screenName, method);
            var entries = new List<string>();
            if (!string.IsNullOrWhiteSpace(name))
            {
                entries.Add(name.Trim());
            }

            entries.AddRange(SplitList(names));
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, method);
            var all = EnumerateComposition(GetProperty(screen, "ScreenItems")).Cast<object>().ToList();
            var selected = SelectItemsByName(all, entries, ObjectName)
                .Where(i => MatchesItemTypeFilter(
                    i.GetType().Name,
                    string.IsNullOrWhiteSpace(containedType) ? null : TiaOpennessProjectOperations.GetStringProperty(i, "ContainedType"),
                    itemType,
                    containedType))
                .Select(ObjectName)
                .ToList();
            if (selected.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "No screen item on '" + screenName.Trim() + "' matches the selection. Nothing was changed.",
                    "Check name/names, itemType and containedType against TiaHmiUnified(itemList, screen).",
                    details: new { name, names, itemType, containedType });
            }

            if (dryRun)
            {
                return new
                {
                    dryRun = true,
                    screenName = screenName.Trim(),
                    count = selected.Count,
                    items = selected,
                    hint = "Nothing was changed; repeat the call with dryRun false to apply it to these items."
                };
            }

            var results = new List<object>();
            var succeeded = 0;
            var failed = 0;
            var skipped = 0;
            for (var i = 0; i < selected.Count; i++)
            {
                var itemName = selected[i];
                TiaMcpCallContext.ReportProgress(i, selected.Count, itemName);
                if (TiaMcpCallContext.StopRequested())
                {
                    foreach (var rest in selected.Skip(i))
                    {
                        results.Add(new { name = rest, status = "skipped", errorCode = McpErrorCodes.Cancelled });
                        skipped++;
                    }

                    break;
                }

                try
                {
                    results.Add(new { name = itemName, status = "ok", result = single(itemName) });
                    succeeded++;
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex);
                    if (error.Code == McpErrorCodes.SessionLost || (succeeded == 0 && failed == 0 && IsArgumentError(ex, error)))
                    {
                        throw;
                    }

                    results.Add(new { name = itemName, status = "error", errorCode = error.Code, message = error.Message });
                    failed++;
                }
            }

            TiaMcpCallContext.ReportProgress(selected.Count, selected.Count, null);
            if (succeeded == 0 && skipped == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "None of the " + selected.Count + " selected screen items was changed.",
                    "See details.results for the error of each item.",
                    details: new { results });
            }

            return new
            {
                screenName = screenName.Trim(),
                count = selected.Count,
                succeeded,
                failed,
                skipped,
                partial = failed > 0 || skipped > 0,
                summary = succeeded + " of " + selected.Count + " screen items changed"
                    + (failed > 0 ? ", " + failed + " failed (see results)" : string.Empty)
                    + (skipped > 0 ? ", " + skipped + " skipped after cancel" : string.Empty) + ".",
                results
            };
        }

        /// <summary>
        /// An HMI tag by name, or a member of a structured HMI tag (UDT or array) by its path in the HMI notation
        /// (Recipe.push[0].line[1].count): the root tag is looked up, then each step in its Members composition
        /// (V21 manual "Accessing tag member properties of user defined type"). A member is returned as
        /// <see cref="HmiTagMemberReference"/>, which dynamizations take by its path. A plain tag name that exists wins over
        /// the path reading.
        /// </summary>
        private static object ResolveTagOrMember(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string tagTable,
            string forMethod)
        {
            var path = HmiTagMemberPath.TryParse(name);
            if (path == null)
            {
                return ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, tagTable, forMethod);
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod);
            var whole = InvokeFind(GetProperty(hmi, "Tags"), path.Text);
            if (whole != null)
            {
                return whole;
            }

            var root = InvokeFind(GetProperty(hmi, "Tags"), path.Root);
            if (root == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "HMI tag '" + path.Root + "' (root of the member path '" + path.Text + "') not found. Nothing was changed.",
                    "List the HMI tags with TiaHmiUnified(list, tag); a member path starts with the name of a structured HMI tag.");
            }

            if (!string.IsNullOrWhiteSpace(tagTable))
            {
                var table = FindTagTable(hmi, tagTable);
                if (table == null || InvokeFind(GetProperty(table, "Tags"), path.Root) == null)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "HMI tag '" + path.Root + "' is not in tag table '" + tagTable.Trim() + "'. Nothing was changed.",
                        "Omit tagTable or pass the table that holds the tag.");
                }
            }

            var steps = new List<KeyValuePair<string, string>>();
            foreach (var index in path.RootIndices)
            {
                steps.Add(new KeyValuePair<string, string>(null, index));
            }

            foreach (var segment in path.Segments)
            {
                steps.Add(new KeyValuePair<string, string>(segment.Name, null));
                foreach (var index in segment.Indices)
                {
                    steps.Add(new KeyValuePair<string, string>(segment.Name, index));
                }
            }

            var node = root;
            var walked = path.Root;
            var verified = true;
            for (var s = 0; s < steps.Count; s++)
            {
                var step = steps[s];
                var members = TryGetComposition(node, "Members");
                var available = members == null ? new List<object>() : EnumerateComposition(members).Cast<object>().ToList();
                if (available.Count == 0)
                {
                    var dataType = Convert.ToString(TryReadPropertyOrAttribute(node, "HmiDataType") ?? TryReadPropertyOrAttribute(node, "DataType"));
                    if (HmiTagMemberPath.IsElementaryDataType(dataType))
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.NotFound,
                            "'" + walked + "' is an HMI tag of the elementary type " + dataType + " without members, so the member path '"
                            + path.Text + "' does not exist. Nothing was changed.",
                            "Bind '" + walked + "' itself, or a structured (UDT, Struct or array) HMI tag; TiaHmiUnified(get, tag) shows HmiDataType.");
                    }

                    // A structured tag linked to a PLC structure lists no members in Openness V21 (live: HmiDataType
                    // Struct, TagType Simple, Members empty): the path cannot be checked here, TIA checks it at compile.
                    verified = false;
                    break;
                }

                object match = null;
                if (step.Key != null && step.Value == null && s + 1 < steps.Count && steps[s + 1].Key == step.Key && steps[s + 1].Value != null)
                {
                    // Arrays may be listed flat (push[0]) instead of below the array member (push / [0]).
                    match = FindMemberByNames(available, HmiTagMemberPath.CandidateNames(step.Key, steps[s + 1].Value).Take(1));
                    if (match != null)
                    {
                        s++;
                        walked += "." + step.Key + "[" + steps[s].Value + "]";
                        node = match;
                        continue;
                    }
                }

                var candidates = step.Value == null
                    ? new[] { step.Key }
                    : HmiTagMemberPath.CandidateNames(step.Key, step.Value).Where(c => c != step.Key).ToArray();
                match = FindMemberByNames(available, candidates);
                if (match == null)
                {
                    var names = available.Select(m => TiaOpennessProjectOperations.GetStringProperty(m, "Name")).Where(n => !string.IsNullOrEmpty(n)).ToList();
                    var wanted = step.Value == null ? step.Key : "[" + step.Value + "]";
                    var similar = SimilarNames(wanted, names, 5);
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "Member '" + wanted + "' not found below '" + walked + "' in the member path '" + path.Text + "'. Nothing was changed.",
                        "Members there: " + string.Join(", ", names.Take(30)) + (names.Count > 30 ? ", ..." : string.Empty)
                        + ". Indices are those of the HMI tag (the HMI view starts at 0), not of the PLC.",
                        details: new { memberPath = path.Text, below = walked, members = names, didYouMean = similar.Count > 0 ? similar : null });
                }

                walked += step.Value == null ? "." + step.Key : "[" + step.Value + "]";
                node = match;
            }

            if (!verified)
            {
                TiaMcpCallContext.AddNotice(
                    "HMI tag '" + path.Root + "' lists no members in Openness, so the member path '" + path.Text + "' was not checked; "
                    + "TIA checks it when the HMI is compiled (TiaProject(compile)).");
            }

            return new HmiTagMemberReference(
                path.Text,
                root,
                verified ? TryReadPropertyOrAttribute(node, "DataType") : null,
                verified);
        }

        private static object FindMemberByNames(IEnumerable<object> members, IEnumerable<string> names)
        {
            var list = members as IList<object> ?? members.ToList();
            foreach (var name in names)
            {
                var match = list.FirstOrDefault(m => string.Equals(TiaOpennessProjectOperations.GetStringProperty(m, "Name"), name, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        /// <summary>
        /// A member of a structured HMI tag for tag bindings: Name is the full path (what TagDynamization.Tag and a tag
        /// parameter take), DataType the member's type when Openness listed it.
        /// </summary>
        public sealed class HmiTagMemberReference
        {
            public HmiTagMemberReference(string name, object rootTag, object dataType, bool verified)
            {
                Name = name;
                RootTag = rootTag;
                DataType = dataType;
                Verified = verified;
            }

            public string Name { get; }

            public object RootTag { get; }

            public object DataType { get; }

            public bool Verified { get; }
        }

        private static bool IsArgumentError(Exception ex, McpToolError error)
        {
            var inner = TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex;
            return inner is ArgumentException || error.Code == McpErrorCodes.InvalidArgument;
        }

        private static Regex WildcardRegex(string pattern)
        {
            return new Regex(
                "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }
}
