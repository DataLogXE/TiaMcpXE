// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Security;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// WinCC Unified HMI software (screens, tags, tag tables, alarms) via
    /// <c>Siemens.Engineering.HmiUnified.HmiSoftware</c> in <c>Siemens.Engineering.WinCCUnified.dll</c>.
    /// Bridge methods: <c>tia.project.hmi_unified.*</c>.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string HmiSoftwareTypeName = "Siemens.Engineering.HmiUnified.HmiSoftware";

        private static readonly string[] ScreenItemTypePrefixCandidates =
        {
            "Siemens.Engineering.HmiUnified.UI.Shapes.",
            "Siemens.Engineering.HmiUnified.UI.Controls.",
            "Siemens.Engineering.HmiUnified.UI.Screens.",
            "Siemens.Engineering.HmiUnified.UI.Widgets.",
            // HmiCustomWebControlContainer and HmiCustomWidgetContainer live here.
            "Siemens.Engineering.HmiUnified.UI.Base.",
        };

        private static readonly string[] ScreenItemGetPropertyNames =
        {
            "Name", "Left", "Top", "Width", "Height", "CenterX", "CenterY", "Radius",
            "Text", "X1", "Y1", "X2", "Y2", "LineWidth",
            "Visible", "Enabled", "ProcessValue", "Content"
        };

        // ------------------------------------------------------------------
        // Screens
        // ------------------------------------------------------------------

        public static object ListScreens(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.list");
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = CollectScreens(hmi, groupPath, recursive: true)
                .Where(s => filter.Length == 0 || s.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(s => (object)new { name = s.Name, groupPath = s.GroupPath })
                .ToList();
            return new { count = items.Count, items };
        }

        public static object CreateScreen(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            RequireName(name, "tia.project.hmi_unified.screen.create");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.create");
            var parent = string.IsNullOrWhiteSpace(groupPath) ? hmi : ResolveScreenGroup(hmi, groupPath);
            var created = InvokeCreate(GetProperty(parent, "Screens"), name.Trim());
            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? name.Trim(),
                groupPath = NormalizeScreenGroupPath(groupPath)
            };
        }

        public static object DeleteScreen(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.screen.delete");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.delete");
            var screen = FindScreen(hmi, name)?.Screen;
            InvokeDelete(screen, "Screen '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        public static object ListScreenItems(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string nameFilter)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.item.list");
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, "tia.project.hmi_unified.screen.item.list");
            var items = GetProperty(screen, "ScreenItems");
            return ListNamedComposition(
                items,
                nameFilter,
                o => new { name = TiaOpennessProjectOperations.GetStringProperty(o, "Name"), type = o.GetType().Name });
        }

        public static object CreateScreenItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string name,
            string itemType,
            string attributesJson = null,
            string language = null,
            string containedType = null)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.item.create");
            RequireName(name, "tia.project.hmi_unified.screen.item.create");
            RequireName(itemType, "tia.project.hmi_unified.screen.item.create");
            // Parse before creating, so invalid JSON leaves no item behind.
            var assignments = string.IsNullOrWhiteSpace(attributesJson)
                ? null
                : McpBulkArguments.ParseObject(attributesJson, "attributes");
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, "tia.project.hmi_unified.screen.item.create");
            var items = GetProperty(screen, "ScreenItems");
            var creatableType = HmiScreenItemTypeNames.ReplaceNotCreatable(itemType.Trim(), out var replacedNotice);
            if (replacedNotice != null)
            {
                TiaMcpCallContext.AddNotice(replacedNotice);
            }

            var itemClrType = ResolveScreenItemType(creatableType);
            if (string.IsNullOrWhiteSpace(containedType)
                && (itemClrType.Name == "HmiCustomWidgetContainer" || itemClrType.Name == "HmiCustomWebControlContainer"))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    itemClrType.Name + " needs containedType, the custom control it shows (TIA: \"'ContainedTypeValue' parameter is missing\"). Nothing was changed.",
                    "Pass containedType as the control's type name with version, as ContainedType of an existing item shows it (TiaHmiUnified(itemGet, screen)).");
            }

            var isFaceplate = itemClrType.Name == "HmiFaceplateContainer";
            if (isFaceplate && !string.IsNullOrWhiteSpace(containedType))
            {
                var canonical = HmiFaceplateTypeName.Normalize(containedType);
                if (!string.Equals(canonical, containedType.Trim(), StringComparison.Ordinal))
                {
                    TiaMcpCallContext.AddNotice("containedType '" + containedType.Trim() + "' was passed to TIA as '" + canonical
                        + "' (form V<version>\\<type name>).");
                    containedType = canonical;
                }
            }

            // Faceplate containers and custom controls need their type at creation: Create<T>(name, containedTypeValue)
            // ("'ContainedTypeValue' parameter is missing").
            object created;
            try
            {
                created = string.IsNullOrWhiteSpace(containedType)
                    ? InvokeGenericCreate(items, itemClrType, name.Trim())
                    : InvokeGenericCreate(items, itemClrType, name.Trim(), containedType.Trim());
            }
            catch (TargetInvocationException ex) when (isFaceplate
                && (ex.InnerException?.Message ?? string.Empty).IndexOf("faceplate", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "TIA did not find faceplate type '" + containedType + "': " + ex.InnerException.Message.Trim() + " Nothing was changed.",
                    HmiFaceplateTypeName.FormHint);
            }
            var processValueNotice = ProcessValueTextNotice(assignments);
            if (processValueNotice != null)
            {
                TiaMcpCallContext.AddNotice(processValueNotice);
            }

            Dictionary<string, string> applied = null;
            List<object> failed = null;
            if (assignments != null)
            {
                applied = ApplyItemAssignments(tiaPortalInstance, tiaPortalType, projectKey, created, assignments, language, out failed);
            }

            var partial = failed != null && failed.Count > 0;
            return new
            {
                created = true,
                partial = assignments != null ? (bool?)partial : null,
                screenName = screenName.Trim(),
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? name.Trim(),
                itemType = itemClrType.Name,
                applied,
                failed = partial ? failed : null,
                hint = partial
                    ? "The item exists and applied is written; fix only the failed attributes with TiaHmiUnified(itemSet, screen) (valid names: itemGet with detail full)."
                    : null
            };
        }

        public static object DeleteScreenItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string name)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.item.delete");
            RequireName(name, "tia.project.hmi_unified.screen.item.delete");
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, "tia.project.hmi_unified.screen.item.delete");
            var item = InvokeFind(GetProperty(screen, "ScreenItems"), name.Trim());
            InvokeDelete(item, "Screen item '" + name.Trim() + "' not found on screen '" + screenName.Trim() + "'.");
            return new { deleted = true, screenName = screenName.Trim(), name = name.Trim() };
        }

        public static object GetScreenItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string name,
            string detail = null)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.item.get");
            RequireName(name, "tia.project.hmi_unified.screen.item.get");
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, "tia.project.hmi_unified.screen.item.get");
            var item = InvokeFind(GetProperty(screen, "ScreenItems"), name.Trim());
            if (item == null)
            {
                throw new InvalidOperationException(
                    "Screen item '" + name.Trim() + "' not found on screen '" + screenName.Trim() + "'.");
            }

            var mode = string.IsNullOrWhiteSpace(detail) ? "summary" : detail.Trim().ToLowerInvariant();
            if (mode == "full")
            {
                // Every attribute and nested part with its current value (as partGet on the item), so that set
                // operations can use the exact Openness names (e.g. IOFieldType, StraightScale.EndValue).
                var full = (IDictionary<string, object>)GetPart(item, string.Empty);
                full.Remove("partPath");
                full["screenName"] = screenName.Trim();
                full["itemType"] = item.GetType().Name;

                // Values left empty are omitted above; name them so that every settable property can be found
                // (e.g. OutputFormat of a new IO field, pump test run).
                var compositions = full.TryGetValue("compositions", out var c) && c is IDictionary<string, object> cd
                    ? new HashSet<string>(cd.Keys, StringComparer.Ordinal)
                    : new HashSet<string>(StringComparer.Ordinal);
                var unset = KnownMemberNames(item)
                    .Where(n => !full.ContainsKey(n) && !compositions.Contains(n) && !string.Equals(n, "Parent", StringComparison.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();
                if (unset.Length > 0)
                {
                    full["unsetProperties"] = unset;
                }

                AddItemBehavior(item, full);
                AddFaceplateInterface(item, full, new HmiAttributeReader(), withPropertyEvents: true);
                return full;
            }

            if (mode != "summary")
            {
                throw new ArgumentException("detail must be summary or full.");
            }

            var props = ReadObjectProperties(item, ScreenItemGetPropertyNames);
            props["screenName"] = screenName.Trim();
            props["itemType"] = item.GetType().Name;
            props["moreProperties"] = "detail full lists every attribute and nested part (e.g. IOFieldType, StraightScale).";
            AddItemBehavior(item, props);
            AddFaceplateInterface(item, props, new HmiAttributeReader(), withPropertyEvents: false);
            return props;
        }

        /// <summary>
        /// Dynamizations (property, type, tag, mapping entries, script) with one sentence each, and event handlers of a
        /// screen item. Live test: itemGet showed only "Dynamizations": 1, and the agent took the existing
        /// ProcessValue binding for the BackColor dynamization it had asked for.
        /// </summary>
        private static void AddItemBehavior(object item, IDictionary<string, object> target)
        {
            var itemName = ObjectName(item);
            var dynamizations = EnumerateComposition(GetProperty(item, "Dynamizations")).Cast<object>()
                .Select(DescribeDynamization)
                .ToList();
            target["dynamizations"] = dynamizations;
            target["dynamizationSummary"] = dynamizations.Count == 0
                ? (object)"No property of '" + itemName + "' is dynamized; every property keeps its static value."
                : dynamizations.Select(d => DescribeDynamizationText(itemName, d)).ToList();
            if (dynamizations.Count > 0)
            {
                target["staticValuesNote"] = "Property values in this result are the static values; at runtime each dynamized property takes its value from the dynamization.";
            }

            var reader = new HmiAttributeReader();
            var events = ReadEventHandlers(item, "EventHandlers", "eventType", "EventType", reader);
            if (events.Count > 0)
            {
                target["events"] = events;
            }

            var propertyEvents = ReadEventHandlers(item, "PropertyEventHandlers", "propertyName", "PropertyName", reader);
            if (propertyEvents.Count > 0)
            {
                target["propertyEvents"] = propertyEvents;
            }
        }

        public static object SetScreenItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string name,
            string attribute,
            string value,
            string language,
            string attributesJson = null)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.item.set");
            RequireName(name, "tia.project.hmi_unified.screen.item.set");
            var assignments = ParseItemAssignments(attribute, value, attributesJson);
            var item = ResolveScreenItem(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, name,
                "tia.project.hmi_unified.screen.item.set");
            var processValueNotice = ProcessValueTextNotice(assignments);
            if (processValueNotice != null)
            {
                TiaMcpCallContext.AddNotice(processValueNotice);
            }

            AddDynamizedPropertyNotices(item, assignments.Select(a => a.Key));
            if (assignments.Count == 1 && string.IsNullOrWhiteSpace(attributesJson))
            {
                ApplyItemAssignment(tiaPortalInstance, tiaPortalType, projectKey, item, assignments[0], language);
                return new
                {
                    updated = true,
                    screenName = screenName.Trim(),
                    name = name.Trim(),
                    attribute = assignments[0].Key,
                    value,
                    language = language?.Trim()
                };
            }

            var applied = ApplyItemAssignments(tiaPortalInstance, tiaPortalType, projectKey, item, assignments, language, out var failed);
            if (applied.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "No attribute of screen item '" + name.Trim() + "' was set.",
                    "Read the valid names with TiaHmiUnified(itemGet, screen) and detail full, then retry.",
                    details: new { failed });
            }

            return new
            {
                updated = true,
                partial = failed.Count > 0,
                screenName = screenName.Trim(),
                name = name.Trim(),
                applied,
                failed,
                hint = failed.Count == 0
                    ? null
                    : "applied is already written; fix only the failed attributes (valid names: TiaHmiUnified(itemGet, screen) with detail full).",
                language = language?.Trim()
            };
        }

        /// <summary>
        /// A static value written to a dynamized property is overridden at runtime; say so, and how to remove the
        /// dynamization, instead of letting the caller believe the new value will show.
        /// </summary>
        private static void AddDynamizedPropertyNotices(object item, IEnumerable<string> propertyNames)
        {
            var dynamizations = GetProperty(item, "Dynamizations");
            if (dynamizations == null)
            {
                return;
            }

            // Interface/<name> is checked on the interface property itself (SetInterfacePropertyValue).
            foreach (var propertyName in propertyNames.Where(n => !string.IsNullOrWhiteSpace(n) && n.IndexOf('.') < 0 && n.IndexOf('/') < 0))
            {
                var dynamization = InvokeFind(dynamizations, CanonicalPropertyName(item, propertyName.Trim()));
                if (dynamization == null)
                {
                    continue;
                }

                TiaMcpCallContext.AddNotice(
                    DescribeDynamizationText(ObjectName(item), DescribeDynamization(dynamization))
                    + " At runtime the dynamization overrides the static value written now; to use the static value, remove the "
                    + "dynamization with TiaHmiUnified(itemUnbind, screen).");
            }
        }

        /// <summary>
        /// Writes the assignments in order. Openness has no transaction for single property writes: failures are
        /// reported per property instead of stopping at the first one, so the caller sees exactly what is already set.
        /// </summary>
        private static Dictionary<string, string> ApplyItemAssignments(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object item,
            IEnumerable<KeyValuePair<string, string>> assignments,
            string language,
            out List<object> failed)
        {
            var applied = new Dictionary<string, string>(StringComparer.Ordinal);
            failed = new List<object>();
            foreach (var assignment in assignments)
            {
                try
                {
                    ApplyItemAssignment(tiaPortalInstance, tiaPortalType, projectKey, item, assignment, language);
                    applied[assignment.Key] = assignment.Value;
                }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    failed.Add(new
                    {
                        attribute = assignment.Key,
                        value = assignment.Value,
                        error = McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex)
                    });
                }
            }

            return applied;
        }

        private static void ApplyItemAssignment(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object item,
            KeyValuePair<string, string> assignment,
            string language)
        {
            if (IsInterfaceAssignment(assignment.Key))
            {
                SetInterfacePropertyValue(item, assignment.Key, assignment.Value);
            }
            else if (IsMultilingualTextAttribute(assignment.Key))
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(
                    tiaPortalInstance, tiaPortalType, projectKey, out _);
                SetMultilingualTextProperty(item, assignment.Key, assignment.Value, ResolveProjectLanguage(project, language));
            }
            else
            {
                // Dotted paths reach nested parts, e.g. StraightScale.EndValue on a bar.
                SetAttributePath(item, assignment.Key, assignment.Value);
            }
        }

        /// <summary>
        /// Attribute assignments of itemSet in write order: either attribute + value or the JSON object
        /// <paramref name="attributesJson"/> (name to value; numbers and booleans are passed as their JSON text).
        /// </summary>
        /// <summary>
        /// Notice for a non-numeric ProcessValue: it is stored as static text, so a tag name written there never shows the
        /// tag value. Null when no such assignment exists.
        /// </summary>
        internal static string ProcessValueTextNotice(IEnumerable<KeyValuePair<string, string>> assignments)
        {
            var text = (assignments ?? Enumerable.Empty<KeyValuePair<string, string>>())
                .Where(a => string.Equals(a.Key?.Trim(), "ProcessValue", StringComparison.OrdinalIgnoreCase))
                .Select(a => a.Value?.Trim())
                .FirstOrDefault(v => !string.IsNullOrEmpty(v)
                    && !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _));
            return text == null
                ? null
                : "ProcessValue '" + text + "' is a static value, not a tag link: the runtime shows this text. To display an HMI "
                + "tag, call TiaHmiUnified(itemBindTag, screen) with binding processValue and tagName '" + text + "'.";
        }

        internal static List<KeyValuePair<string, string>> ParseItemAssignments(string attribute, string value, string attributesJson)
        {
            var assignments = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(attributesJson))
            {
                RequireName(attribute, "tia.project.hmi_unified.screen.item.set");
                assignments.Add(new KeyValuePair<string, string>(attribute.Trim(), value));
                return assignments;
            }

            if (!string.IsNullOrWhiteSpace(attribute))
            {
                throw new ArgumentException("Pass either attribute + value or attributes, not both.");
            }

            return McpBulkArguments.ParseObject(attributesJson, "attributes");
        }

        public static object BindScreenItemTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string name,
            string binding,
            string tagName,
            string tagTable,
            string propertyName,
            string evaluationType,
            string colorFalse,
            string colorTrue,
            string bitPosition,
            string rangeEntries,
            string threshold = null,
            string valueAbove = null,
            string valueBelow = null)
        {
            RequireName(screenName, BindTagMethod);
            RequireName(name, BindTagMethod);
            RequireName(tagName, BindTagMethod);
            var plan = PlanTagBinding(new HmiTagBindingArgs
            {
                Device = deviceKey,
                ScreenName = screenName,
                Name = name,
                TagName = tagName,
                TagTable = tagTable,
                Binding = binding,
                PropertyName = propertyName,
                EvaluationType = evaluationType,
                ColorFalse = colorFalse,
                ColorTrue = colorTrue,
                BitPosition = bitPosition,
                RangeEntries = rangeEntries,
                Threshold = threshold,
                ValueAbove = valueAbove,
                ValueBelow = valueBelow
            });

            var bitPos = 0;
            if (!string.IsNullOrWhiteSpace(bitPosition)
                && (!int.TryParse(bitPosition.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out bitPos) || bitPos < 0 || bitPos > 63))
            {
                throw BindingError("bitPosition must be an integer from 0 to 63, got '" + bitPosition.Trim() + "'.", null, null);
            }

            var item = ResolveScreenItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, name, BindTagMethod);
            var tag = ResolveTagOrMember(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tagName, tagTable, BindTagMethod);
            var resolvedTagName = TiaOpennessProjectOperations.GetStringProperty(tag, "Name") ?? tagName.Trim();
            var notices = new List<string>();
            string appliedAs = null;
            Dictionary<string, object> dynamization = null;
            string summary;

            if (plan.Binding == HmiTagBindingPlan.ProcessValueBinding)
            {
                var hasProcessValue = FindPropertyInHierarchy(item.GetType(), "ProcessValue") != null;
                if (hasProcessValue && GetProperty(item, "Dynamizations") != null)
                {
                    // ProcessValue only holds a static value: a tag name written there is shown as text and never updated
                    // (live test, IO field), and bars/gauges reject it ("Enter a numerical value"). The runtime
                    // value comes from a direct tag dynamization of ProcessValue, as TIA Portal creates it.
                    var cleared = ClearStaticProcessValueTagName(item, tagName.Trim());
                    BindTagDynamization(item, "ProcessValue", tag, HmiTagBindingPlan.Direct, null, null, 0, null);
                    appliedAs = "dynamization (ProcessValue, direct)" + (cleared ? "; static ProcessValue text removed" : string.Empty);
                    dynamization = VerifyTagDynamization(item, "ProcessValue", resolvedTagName, HmiTagBindingPlan.Direct, 0);
                    summary = DescribeDynamizationText(name.Trim(), dynamization);
                }
                else if (hasProcessValue || KnownMemberNames(item).Contains("ProcessValue", StringComparer.OrdinalIgnoreCase))
                {
                    if (!TryBindProcessValueTag(item, tag))
                    {
                        SetObjectAttributeOrProperty(item, "ProcessValue", tagName.Trim());
                    }

                    appliedAs = "ProcessValue tag reference";
                    summary = "ProcessValue of '" + name.Trim() + "' is linked to tag '" + resolvedTagName + "'.";
                }
                else
                {
                    throw BindingError(
                        item.GetType().Name + " '" + name.Trim() + "' has no ProcessValue, so it cannot show a tag value.",
                        "To change a property of this item depending on the tag, pass propertyName (e.g. BackColor, Visible).",
                        null);
                }
            }
            else if (plan.Binding == HmiTagBindingPlan.PressedStateBinding)
            {
                BindPressedStateTag(item, tag);
                appliedAs = "pressedState";
                summary = "Pressing '" + name.Trim() + "' sets tag '" + resolvedTagName + "' (PressedStateTags).";
            }
            else
            {
                if (GetProperty(item, "Dynamizations") == null)
                {
                    throw BindingError(item.GetType().Name + " '" + name.Trim() + "' has no dynamizations.", null, null);
                }

                // Faceplate and custom control interface properties are dynamized on their Interface element, not on
                // the container (bug report: "has no property 'InHouseOrOnSite'" on a faceplate container).
                var target = ResolveBindingTarget(item, plan.PropertyName, "itemBindTag", out var property, out var isInterface);
                var staticValueMember = isInterface ? "Value" : property;
                var isColor = isInterface
                    ? string.Equals(GetRawEngineeringMember(target, "Value")?.GetType().Name, "Color", StringComparison.Ordinal)
                    : IsColorProperty(item, property);
                var dataType = Convert.ToString(TryReadPropertyOrAttribute(tag, "DataType"), CultureInfo.InvariantCulture);
                var range = NumericRangeOf(dataType);
                IReadOnlyList<HmiRangeMappingEntry> entries = null;
                string falseColor = null;
                string trueColor = null;
                if (plan.EvaluationType == HmiTagBindingPlan.SingleBit)
                {
                    if (!isColor)
                    {
                        throw BindingError(
                            "singleBit (colorFalse/colorTrue) maps a bit to two colors, but " + property + " is no color property.",
                            string.Equals(dataType, "Bool", StringComparison.OrdinalIgnoreCase)
                                ? BoolRangeEntriesHint(property)
                                : "For other properties use threshold + valueAbove + valueBelow or rangeEntries (e.g. Visible: valueAbove true, valueBelow false).",
                            null);
                    }

                    falseColor = NormalizeColorValue(colorFalse, "colorFalse");
                    trueColor = NormalizeColorValue(colorTrue, "colorTrue");
                    if (falseColor == null || trueColor == null)
                    {
                        throw BindingError("singleBit needs both colorFalse (bit 0) and colorTrue (bit 1).", null, null);
                    }

                    var bits = string.Equals(dataType, "Bool", StringComparison.OrdinalIgnoreCase) ? 1 : range?.BitCount ?? 64;
                    if (bitPos >= bits)
                    {
                        throw BindingError(
                            "bitPosition " + bitPos + " does not exist in tag '" + resolvedTagName + "' (" + dataType + ", bits 0.." + (bits - 1) + ").",
                            null,
                            null);
                    }
                }
                else if (plan.EvaluationType == HmiTagBindingPlan.Range)
                {
                    if (plan.UsesThreshold)
                    {
                        if (range == null)
                        {
                            throw BindingError(
                                "threshold needs a numeric tag, but tag '" + resolvedTagName + "' is " + (string.IsNullOrEmpty(dataType) ? "of unknown type" : dataType) + ".",
                                string.Equals(dataType, "Bool", StringComparison.OrdinalIgnoreCase)
                                    ? (isColor ? "For a Bool tag use colorFalse + colorTrue (singleBit)." : BoolRangeEntriesHint(property))
                                    : "Use rangeEntries with explicit bands.",
                                null);
                        }

                        var above = MappingValue(valueAbove, isColor, "valueAbove");
                        var below = MappingValue(valueBelow, isColor, "valueBelow");
                        if (below == null)
                        {
                            below = Convert.ToString(HmiAttributeReader.ToJsonValue(GetRawEngineeringMember(target, staticValueMember), 0, null), CultureInfo.InvariantCulture);
                            if (string.IsNullOrEmpty(below))
                            {
                                below = null;
                                notices.Add("valueBelow was not given and " + property + " has no static value: values up to the threshold get no band.");
                            }
                            else
                            {
                                plan.Derived.Add("valueBelow " + below + " (the current static " + property + ")");
                            }
                        }

                        entries = ThresholdEntries(double.Parse(threshold.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture), above, below, range);
                    }
                    else
                    {
                        var parsed = HmiUnifiedRangeMapping.ParseRangeEntriesJson(rangeEntries);
                        foreach (var entry in parsed)
                        {
                            entry.Value = MappingValue(entry.Value, isColor, "rangeEntries value");
                        }

                        entries = range == null ? parsed : FitRangeEntriesToType(parsed, range, resolvedTagName, property, notices);
                    }
                }

                var boundAsTagParameter = false;
                try
                {
                    BindTagDynamization(target, property, tag, plan.EvaluationType, falseColor, trueColor, bitPos, entries);
                }
                catch (Exception ex) when (isInterface && plan.EvaluationType == HmiTagBindingPlan.Direct
                    && (ex.InnerException ?? ex).Message.IndexOf("Dynamization type not supported", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // A tag parameter of a faceplate interface takes the tag itself as its value; TIA refuses a
                    // TagDynamization there ("Dynamization type not supported", live).
                    SetAttributePath(target, "Value", resolvedTagName);
                    boundAsTagParameter = true;
                }

                if (boundAsTagParameter)
                {
                    plan.PropertyName = "Interface/" + property;
                    appliedAs = "interface tag parameter (Interface/" + property + ".Value)";
                    summary = "Interface property " + property + " of '" + name.Trim() + "' uses tag '"
                        + Convert.ToString(GetRawEngineeringMember(target, "Value"), CultureInfo.InvariantCulture) + "' (tag parameter).";
                }
                else
                {
                    dynamization = VerifyTagDynamization(target, property, resolvedTagName, plan.EvaluationType, entries?.Count ?? 0);
                    summary = DescribeDynamizationText(name.Trim(), dynamization);
                    if (isInterface)
                    {
                        plan.PropertyName = "Interface/" + property;
                        appliedAs = "interface dynamization (Interface/" + property + ")";
                        summary = "Interface property " + summary;
                    }
                }
            }

            foreach (var notice in notices)
            {
                TiaMcpCallContext.AddNotice(notice);
            }

            return new
            {
                updated = true,
                verified = dynamization != null ? (bool?)true : null,
                summary,
                screenName = screenName.Trim(),
                name = name.Trim(),
                binding = plan.Binding,
                propertyName = plan.PropertyName,
                evaluationType = plan.EvaluationType,
                tagName = resolvedTagName,
                tagTable = tagTable?.Trim(),
                derived = plan.Derived.Count > 0 ? plan.Derived : null,
                dynamization,
                appliedAs
            };
        }

        /// <summary>A range or threshold value: colors normalized to 0xAARRGGBB for color properties, other values as given.</summary>
        private static string MappingValue(string value, bool isColor, string argument)
        {
            var text = Clean(value);
            return text == null || !isColor ? text : NormalizeColorValue(text, argument);
        }

        /// <summary>
        /// Reads the dynamization of <paramref name="propertyName"/> back from TIA and checks tag and mapping, so the result
        /// reports what TIA keeps instead of what was requested.
        /// </summary>
        private static Dictionary<string, object> VerifyTagDynamization(object item, string propertyName, string tagName, string evaluationType, int entryCount)
        {
            var stored = InvokeFind(GetProperty(item, "Dynamizations"), propertyName);
            var described = stored == null ? null : DescribeDynamization(stored);
            var problems = new List<string>();
            if (described == null)
            {
                problems.Add("no dynamization of " + propertyName + " exists after the write");
            }
            else
            {
                var storedTag = described.TryGetValue("tag", out var t) ? Convert.ToString(t, CultureInfo.InvariantCulture) : null;
                if (!string.Equals(storedTag, tagName, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add("the dynamization links tag '" + (storedTag ?? "(none)") + "' instead of '" + tagName + "'");
                }

                var condition = described.TryGetValue("conditionType", out var c) ? Convert.ToString(c, CultureInfo.InvariantCulture) : null;
                var storedEntries = described.TryGetValue("entries", out var e) && e is List<object> list ? list.Count : 0;
                if (evaluationType == HmiTagBindingPlan.Range
                    && (!string.Equals(condition, "Range", StringComparison.OrdinalIgnoreCase) || storedEntries != entryCount))
                {
                    problems.Add("the mapping is " + (condition ?? "empty") + " with " + storedEntries + " entries instead of Range with " + entryCount);
                }

                if (evaluationType == HmiTagBindingPlan.SingleBit
                    && (condition == null || condition.IndexOf("bit", StringComparison.OrdinalIgnoreCase) < 0))
                {
                    problems.Add("the mapping is " + (condition ?? "empty") + " instead of Singlebit");
                }
            }

            if (problems.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "TIA did not keep the requested dynamization of " + propertyName + " on '" + ObjectName(item) + "': " + string.Join("; ", problems) + ".",
                    "Read the current state with TiaHmiUnified(itemGet, screen) (dynamizations) before you retry.",
                    details: new { stored = described });
            }

            return described;
        }

        /// <summary>
        /// Removes a tag name an earlier binding wrote into ProcessValue as static text (it would show as the initial value);
        /// true when something was cleared. Other static values stay.
        /// </summary>
        private static bool ClearStaticProcessValueTagName(object item, string tagName)
        {
            var prop = FindPropertyInHierarchy(item.GetType(), "ProcessValue");
            if (prop == null || !prop.CanWrite || !prop.CanRead || prop.PropertyType != typeof(string))
            {
                return false;
            }

            var current = prop.GetValue(item, null) as string;
            if (!string.Equals(current?.Trim(), tagName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            prop.SetValue(item, string.Empty, null);
            return true;
        }

        public static object ListScreenGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.group.list");
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = CollectScreenGroups(hmi)
                .Select(g => new { name = GroupName(g.Value), path = g.Key })
                .Where(g => filter.Length == 0 || g.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(g => (object)g)
                .ToList();
            return new { count = items.Count, items };
        }

        public static object CreateScreenGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            RequireName(name, "tia.project.hmi_unified.screen.group.create");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.group.create");
            var parent = string.IsNullOrWhiteSpace(groupPath)
                ? GetProperty(hmi, "ScreenGroups")
                : GetProperty(ResolveScreenGroup(hmi, groupPath), "Groups");
            var created = InvokeCreate(parent, name.Trim());
            var createdName = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? name.Trim();
            var parentPath = NormalizeScreenGroupPath(groupPath);
            return new { created = true, name = createdName, path = parentPath.Length == 0 ? createdName : parentPath + "/" + createdName };
        }

        public static object DeleteScreenGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.screen.group.delete");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.group.delete");
            var group = ResolveScreenGroup(hmi, name);
            InvokeDelete(group, "Screen group '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        // ------------------------------------------------------------------
        // Tags
        // ------------------------------------------------------------------

        public static object ListTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string tagTable,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag.list");
            object tags;
            if (!string.IsNullOrWhiteSpace(tagTable))
            {
                var table = FindTagTable(hmi, tagTable);
                if (table == null)
                {
                    throw new InvalidOperationException("Tag table not found: " + tagTable.Trim());
                }

                tags = GetProperty(table, "Tags");
            }
            else
            {
                tags = GetProperty(hmi, "Tags");
            }

            return ListNamedComposition(
                tags,
                nameFilter,
                o => new
                {
                    name = TiaOpennessProjectOperations.GetStringProperty(o, "Name"),
                    tagTable = TryGetTagTableName(hmi, o)
                });
        }

        public static object CreateTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string tagTable,
            string connection = null,
            string plcTag = null,
            string dataType = null)
        {
            RequireName(name, "tia.project.hmi_unified.tag.create");
            if (!string.IsNullOrWhiteSpace(plcTag) && string.IsNullOrWhiteSpace(connection))
            {
                throw new ArgumentException("plcTag needs connection (the HMI connection to the PLC, TiaHmiUnified(list, connection)).");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag.create");
            var created = CreateHmiTag(hmi, name.Trim(), tagTable);
            LinkHmiTagOrDelete(created, name.Trim(), connection, plcTag, dataType);
            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? name.Trim(),
                tagTable = tagTable?.Trim(),
                connection = connection?.Trim(),
                plcTag = plcTag?.Trim(),
                dataType = string.IsNullOrWhiteSpace(connection) && string.IsNullOrWhiteSpace(dataType)
                    ? null
                    : TryReadPropertyOrAttribute(created, "DataType")?.ToString()
            };
        }

        private static object CreateHmiTag(object hmi, string name, string tagTable)
        {
            var tags = GetProperty(hmi, "Tags");
            return string.IsNullOrWhiteSpace(tagTable)
                ? InvokeCreate(tags, name)
                : InvokeCreateTwoArg(tags, name, tagTable.Trim());
        }

        /// <summary>
        /// Sets Connection, PlcTag and DataType (each optional, in this order) on a new tag; deletes the tag again when one
        /// of them fails, so a failed create leaves nothing behind.
        /// </summary>
        private static void LinkHmiTagOrDelete(object tag, string name, string connection, string plcTag, string dataType)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(connection))
                {
                    SetObjectAttributeOrProperty(tag, "Connection", connection.Trim());
                }

                if (!string.IsNullOrWhiteSpace(plcTag))
                {
                    SetObjectAttributeOrProperty(tag, "PlcTag", plcTag.Trim());
                }

                if (!string.IsNullOrWhiteSpace(dataType)
                    && !string.Equals(TryReadPropertyOrAttribute(tag, "DataType")?.ToString(), dataType.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    SetObjectAttributeOrProperty(tag, "DataType", dataType.Trim());
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                InvokeDelete(tag, "Tag '" + name + "' not found.");
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "HMI tag '" + name + "' was not created: " + McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex),
                    "Check connection with TiaHmiUnified(list, connection) and the PLC operand (e.g. PumpHmi.levelPct) with "
                    + "TiaPlcSoftware(get, block) and detail interface.",
                    ex);
            }
        }

        public static object DeleteTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string tagTable)
        {
            RequireName(name, "tia.project.hmi_unified.tag.delete");
            var tag = ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, tagTable, "tia.project.hmi_unified.tag.delete");
            InvokeDelete(tag, "Tag '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim(), tagTable = tagTable?.Trim() };
        }

        public static object SetTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string tagTable,
            string attribute,
            string value,
            string language = null,
            string attributesJson = null)
        {
            RequireName(name, "tia.project.hmi_unified.tag.set");
            var assignments = HmiTagAssignmentPlanner.Order(ParseItemAssignments(attribute, value, attributesJson));
            var tag = ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, tagTable, "tia.project.hmi_unified.tag.set");
            if (assignments.Count == 1 && string.IsNullOrWhiteSpace(attributesJson))
            {
                return ApplyTagAssignment(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tag, name.Trim(), tagTable, assignments[0], language);
            }

            // Several attributes: written in order (Connection before PlcTag); the first failure stops, so a PlcTag is
            // never written against the old connection.
            var applied = new List<string>();
            foreach (var assignment in assignments)
            {
                try
                {
                    ApplyTagAssignment(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tag, name.Trim(), tagTable, assignment, language);
                    applied.Add(assignment.Key);
                }
                catch (TiaMcpException ex) when (applied.Count > 0)
                {
                    throw new TiaMcpException(ex.Code, ex.Message + " Already written: " + string.Join(", ", applied) + ".", ex.Hint, ex, ex.Details);
                }
                catch (InvalidOperationException ex) when (applied.Count > 0 && !(ex is TiaMcpException))
                {
                    throw new InvalidOperationException(ex.Message + " Already written: " + string.Join(", ", applied) + ".", ex);
                }
            }

            return new { updated = true, name = name.Trim(), applied };
        }

        private static object ApplyTagAssignment(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            object tag,
            string name,
            string tagTable,
            KeyValuePair<string, string> assignment,
            string language)
        {
            var attribute = assignment.Key.Trim();
            var value = assignment.Value;
            if (string.Equals(attribute, "StartValue", StringComparison.OrdinalIgnoreCase))
            {
                return SetTagStartValueAlias(tag, name, value);
            }

            // Comment (and other texts) are MultilingualText: written per project language like partSet does
            // (set rejected Comment as "not supported").
            if (IsMultilingualTextValue(GetRawEngineeringMember(tag, attribute)))
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
                var resolvedLanguage = ResolveProjectLanguage(project, language);
                SetMultilingualTextProperty(tag, attribute, value, resolvedLanguage);
                return new { updated = true, name, attribute, value, language = DescribeLanguage(resolvedLanguage) };
            }

            try
            {
                SetObjectAttributeOrProperty(tag, attribute, value);
            }
            catch (InvalidOperationException ex) when (HmiTagAssignmentPlanner.IsPlcTag(attribute)
                && HmiTagAssignmentPlanner.IsControllerTagNotFound(ex.Message))
            {
                throw PlcTagNotFound(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, tag, name, tagTable, value, ex);
            }

            return new { updated = true, name, attribute, value };
        }

        /// <summary>
        /// TIA resolves a PlcTag in the PLC of the HMI tag's Connection; name that connection and its PLC and offer the
        /// other connections, instead of the generic "check the key" hint.
        /// </summary>
        private static TiaMcpException PlcTagNotFound(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            object tag,
            string name,
            string tagTable,
            string plcTag,
            Exception cause)
        {
            var rawConnection = GetRawEngineeringMember(tag, "Connection");
            var currentConnection = rawConnection as string ?? (rawConnection == null ? null : ObjectName(rawConnection));
            var connections = new List<KeyValuePair<string, string>>();
            foreach (var connectionName in ConnectionNames(tiaPortalInstance, tiaPortalType, projectKey, deviceKey))
            {
                string partner;
                try
                {
                    partner = GetConnection(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, connectionName) is Dictionary<string, object> dict
                        && dict.TryGetValue("partner", out var p)
                        ? p as string
                        : null;
                }
                catch (InvalidOperationException ex)
                {
                    partner = null;
                    TiaMcpCallContext.AddNotice("Connection '" + connectionName + "' not readable: " + ex.Message);
                }

                connections.Add(new KeyValuePair<string, string>(connectionName, partner));
            }

            var currentPartner = connections
                .FirstOrDefault(c => string.Equals(c.Key, currentConnection, StringComparison.OrdinalIgnoreCase)).Value;
            var (missing, options) = HmiTagAssignmentPlanner.PlcTagNotFound(
                deviceKey, name, tagTable, plcTag, currentConnection, currentPartner, connections);
            return new TiaMcpException(
                McpErrorCodes.NotFound,
                cause.Message,
                missing[0] + " " + McpGuidance.Summarize(options),
                cause,
                McpGuidance.Build(
                    missing,
                    options,
                    new
                    {
                        device = deviceKey,
                        tag = name,
                        tagTable,
                        connection = currentConnection,
                        connectionPartner = currentPartner,
                        connections = connections.Select(c => new { name = c.Key, partner = c.Value }).ToList()
                    }));
        }

        /// <summary>
        /// "StartValue" (the TIA UI's "Start value") is the Openness attribute <c>InitialValue</c> (typed Object).
        /// HmiStartValue/PlcStartValue are the linear-scaling range ends and stay reachable only under their own names.
        /// The value is written as a number when it parses as one, otherwise (or when TIA rejects the number) as text.
        /// </summary>
        private static object SetTagStartValueAlias(object tag, string tagName, string value)
        {
            const string attribute = "InitialValue";
            if (!TagSupportsAttribute(tag, attribute))
            {
                throw new InvalidOperationException(
                    "StartValue is not supported on this HMI tag (no InitialValue attribute).");
            }

            var coercedValue = CoerceTagAttributeValue(tag, attribute, value);
            try
            {
                SetObjectAttributeOrPropertyValue(tag, attribute, coercedValue);
            }
            catch (Exception ex) when (!(coercedValue is string) && !(ex is TiaMcpException))
            {
                try
                {
                    SetObjectAttributeOrPropertyValue(tag, attribute, value);
                }
                catch (Exception retry) when (!(retry is TiaMcpException))
                {
                    throw new InvalidOperationException(
                        "Failed to set StartValue (InitialValue) as number (" + ex.Message + ") and as text: " + retry.Message,
                        retry);
                }
            }

            return new { updated = true, name = tagName, attribute, value };
        }

        // ------------------------------------------------------------------
        // Tag tables
        // ------------------------------------------------------------------

        public static object ListTagTables(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag_table.list");
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = EnumerateTagTables(hmi)
                .Where(t => filter.Length == 0 || ObjectName(t.Table).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(t => t.GroupPath.Length == 0
                    ? (object)new { name = ObjectName(t.Table) }
                    : new { name = ObjectName(t.Table), groupPath = t.GroupPath })
                .ToList();
            return new { count = items.Count, items };
        }

        public static object CreateTagTable(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            RequireName(name, "tia.project.hmi_unified.tag_table.create");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag_table.create");
            var inGroup = !string.IsNullOrWhiteSpace(groupPath);
            var composition = inGroup ? GetProperty(ResolveTagTableGroup(hmi, groupPath), "TagTables") : GetProperty(hmi, "TagTables");
            var created = InvokeCreate(composition, name.Trim());
            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? name.Trim(),
                groupPath = inGroup ? NormalizeScreenGroupPath(groupPath) : null
            };
        }

        public static object DeleteTagTable(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.tag_table.delete");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag_table.delete");
            var table = FindTagTable(hmi, name);
            InvokeDelete(table, "Tag table '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        public static object ExportTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string exportDir,
            string name)
        {
            RequireDirectory(exportDir, "exportDir", "tia.project.hmi_unified.tag_table.export");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag_table.export");
            // A tag table name exports that table's HmiTagComposition; TIA V21 rejects the device-level HmiSoftware.Tags.
            var table = string.IsNullOrWhiteSpace(name) ? null : FindTagTable(hmi, name);
            var tags = GetProperty(table ?? hmi, "Tags");
            var dir = new DirectoryInfo(exportDir.Trim());
            if (!dir.Exists)
            {
                dir.Create();
            }

            object result;
            try
            {
                if (table != null)
                {
                    result = InvokeExportOneArg(tags, dir);
                }
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    result = InvokeExportTwoArg(tags, dir, name.Trim());
                }
                else
                {
                    result = InvokeExportOneArg(tags, dir);
                }
            }
            catch (TargetInvocationException ex)
            {
                throw WrapHmiYamlTagTransferException(ex, export: true);
            }

            // Export returns the base names; the files on disk carry the .hmi.yml suffix.
            var files = DescribeExportFiles(result)
                .Select(f => !File.Exists(f) && File.Exists(f + ".hmi.yml") ? f + ".hmi.yml" : f)
                .ToArray();
            return new { exported = true, exportDir = dir.FullName, files };
        }

        public static object ImportTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string importDir,
            string name)
        {
            RequireDirectory(importDir, "importDir", "tia.project.hmi_unified.tag_table.import");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.tag_table.import");
            var table = string.IsNullOrWhiteSpace(name) ? null : FindTagTable(hmi, name);
            var tags = GetProperty(table ?? hmi, "Tags");
            var dir = new DirectoryInfo(importDir.Trim());
            bool ok;
            try
            {
                if (table != null)
                {
                    ok = InvokeImportOneArg(tags, dir);
                }
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    ok = InvokeImportTwoArg(tags, dir, name.Trim());
                }
                else
                {
                    ok = InvokeImportOneArg(tags, dir);
                }
            }
            catch (TargetInvocationException ex)
            {
                throw WrapHmiYamlTagTransferException(ex, export: false);
            }

            return new { imported = ok, importDir = dir.FullName, name = name?.Trim() };
        }

        // ------------------------------------------------------------------
        // Alarm classes
        // ------------------------------------------------------------------

        public static object ListAlarmClasses(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.alarm_class.list");
            return ListNamedComposition(GetProperty(hmi, "AlarmClasses"), nameFilter, o => new { name = TiaOpennessProjectOperations.GetStringProperty(o, "Name") });
        }

        public static object CreateAlarmClass(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.alarm_class.create");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.alarm_class.create");
            var created = InvokeCreate(GetProperty(hmi, "AlarmClasses"), name.Trim());
            return new { created = true, name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? name.Trim() };
        }

        public static object DeleteAlarmClass(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.alarm_class.delete");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.alarm_class.delete");
            var alarmClass = InvokeFind(GetProperty(hmi, "AlarmClasses"), name.Trim());
            InvokeDelete(alarmClass, "Alarm class '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        public static object GetAlarmClass(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.alarm_class.get");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.alarm_class.get");
            var alarmClass = InvokeFind(GetProperty(hmi, "AlarmClasses"), name.Trim());
            if (alarmClass == null)
            {
                throw new InvalidOperationException("Alarm class not found: " + name.Trim());
            }

            return ReadEngineeringObject(alarmClass, new HmiAttributeReader(), 0);
        }

        /// <summary>
        /// Sets one alarm class attribute, e.g. Log (alarm log name), Priority, StateMachine; a dotted path such as
        /// RaisedState.BackColor writes the nested state objects.
        /// </summary>
        public static object SetAlarmClass(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string attribute,
            string value)
        {
            const string method = "tia.project.hmi_unified.alarm_class.set";
            RequireName(name, method);
            RequireName(attribute, method);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var alarmClass = InvokeFind(GetProperty(hmi, "AlarmClasses"), name.Trim())
                ?? throw new InvalidOperationException("Alarm class not found: " + name.Trim());
            var attr = SetAttributePath(alarmClass, attribute, value);
            return new { updated = true, name = ObjectName(alarmClass), attribute = attr, value };
        }

        // ------------------------------------------------------------------
        // Discrete alarms
        // ------------------------------------------------------------------

        public static object ListDiscreteAlarms(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.discrete_alarm.list");
            return ListNamedComposition(GetProperty(hmi, "DiscreteAlarms"), nameFilter, o => new { name = TiaOpennessProjectOperations.GetStringProperty(o, "Name") });
        }

        public static object CreateDiscreteAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string attributesJson = null,
            string alarmsJson = null,
            string language = null)
        {
            return CreateAlarms(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "DiscreteAlarms",
                "tia.project.hmi_unified.discrete_alarm.create", name, attributesJson, alarmsJson, language);
        }

        public static object DeleteDiscreteAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.discrete_alarm.delete");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.discrete_alarm.delete");
            var alarm = InvokeFind(GetProperty(hmi, "DiscreteAlarms"), name.Trim());
            InvokeDelete(alarm, "Discrete alarm '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        public static object SetDiscreteAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string attribute,
            string value,
            string language,
            string attributesJson = null)
        {
            return SetAlarm(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "DiscreteAlarms", "Discrete alarm",
                "tia.project.hmi_unified.discrete_alarm.set", name, attribute, value, language, attributesJson);
        }

        public static object SetAnalogAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string attribute,
            string value,
            string language,
            string attributesJson = null)
        {
            return SetAlarm(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "AnalogAlarms", "Analog alarm",
                "tia.project.hmi_unified.analog_alarm.set", name, attribute, value, language, attributesJson);
        }

        /// <summary>
        /// Sets one property or MultilingualText (EventText, InfoText, ...) of a discrete or analog alarm, or several with
        /// <paramref name="attributesJson"/> (parameter tags first, so text placeholders see them).
        /// </summary>
        private static object SetAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string composition,
            string label,
            string method,
            string name,
            string attribute,
            string value,
            string language,
            string attributesJson = null)
        {
            RequireName(name, method);
            List<KeyValuePair<string, string>> assignments = null;
            if (!string.IsNullOrWhiteSpace(attributesJson))
            {
                if (!string.IsNullOrWhiteSpace(attribute))
                {
                    throw new ArgumentException("Pass either attribute + value or attributes, not both.");
                }

                assignments = McpBulkArguments.ParseObject(attributesJson, "attributes");
            }
            else
            {
                RequireName(attribute, method);
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var alarm = InvokeFind(GetProperty(hmi, composition), name.Trim());
            if (alarm == null)
            {
                throw new InvalidOperationException(label + " not found: " + name.Trim());
            }

            if (assignments != null)
            {
                var result = ApplyAlarmAssignments(tiaPortalInstance, tiaPortalType, projectKey, hmi, alarm, composition, name.Trim(), assignments, language);
                if (result.Applied.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "No attribute of " + label.ToLowerInvariant() + " '" + name.Trim() + "' was set.",
                        "Read the valid names with TiaHmiUnified(get) on the alarm, then retry.",
                        details: new { failed = result.Failed });
                }

                return new
                {
                    updated = true,
                    partial = result.Failed.Count > 0,
                    name = name.Trim(),
                    applied = result.Applied,
                    failed = result.Failed,
                    warnings = result.Warnings.Count > 0 ? result.Warnings : null,
                    language = language?.Trim()
                };
            }

            var attr = attribute.Trim();
            var parameterTags = ApplyAlarmAttribute(
                tiaPortalInstance, tiaPortalType, projectKey, hmi, alarm, composition, name.Trim(), attr, value, language, out var warnings);
            return new
            {
                updated = true,
                name = name.Trim(),
                attribute = attr,
                value,
                language = language?.Trim(),
                alarmParameterTags = parameterTags,
                warnings = warnings != null && warnings.Length > 0 ? warnings : null,
                hint = parameterTags == null
                    ? null
                    : "Parameter 1 is index 0. Show it in the alarm text with the placeholder {param1} (or {param1:5.1} for "
                        + "length 5, 1 decimal place) in TiaHmiUnified(set, attribute EventText). See "
                        + McpServerInstructions.HmiUnifiedResourceUri + " (Alarms)."
            };
        }

        private sealed class AlarmAssignmentResult
        {
            public Dictionary<string, string> Applied { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

            public List<object> Failed { get; } = new List<object>();

            public List<string> Warnings { get; } = new List<string>();
        }

        /// <summary>
        /// Writes several alarm attributes, parameter tags first; failures are reported per attribute (Openness has no
        /// transaction), so the caller sees exactly what is already set.
        /// </summary>
        private static AlarmAssignmentResult ApplyAlarmAssignments(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object hmi,
            object alarm,
            string composition,
            string alarmName,
            IEnumerable<KeyValuePair<string, string>> assignments,
            string language)
        {
            var result = new AlarmAssignmentResult();
            var ordered = assignments
                .Select((a, i) => new { a, i, first = TryParseAlarmParameterAttribute(a.Key, out _) ? 0 : 1 })
                .OrderBy(x => x.first).ThenBy(x => x.i)
                .Select(x => x.a);
            foreach (var assignment in ordered)
            {
                try
                {
                    ApplyAlarmAttribute(
                        tiaPortalInstance, tiaPortalType, projectKey, hmi, alarm, composition, alarmName,
                        assignment.Key, assignment.Value, language, out var warnings);
                    result.Applied[assignment.Key] = assignment.Value;
                    if (warnings != null)
                    {
                        result.Warnings.AddRange(warnings);
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    result.Failed.Add(new
                    {
                        attribute = assignment.Key,
                        value = assignment.Value,
                        error = McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex)
                    });
                }
            }

            return result;
        }

        /// <summary>Writes one alarm attribute; returns the parameter tags when a parameter tag was set.</summary>
        private static string[] ApplyAlarmAttribute(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object hmi,
            object alarm,
            string composition,
            string alarmName,
            string attribute,
            string value,
            string language,
            out string[] warnings)
        {
            var attr = attribute.Trim();
            warnings = null;
            if (TryParseAlarmParameterAttribute(attr, out var parameterIndex))
            {
                return SetAlarmParameterTags(hmi, alarm, parameterIndex, value, out warnings);
            }

            if (IsMultilingualTextAttribute(attr))
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(
                    tiaPortalInstance, tiaPortalType, projectKey, out _);
                var text = value;
                if (HmiAlarmTextFields.HasPlaceholders(value))
                {
                    HmiAlarmTextFields.ThrowIfFieldsNotWritable();

                    // {param1} placeholders become parameter output fields; warn about parameters without a tag.
                    var configured = ReadAlarmParameterTags(alarm) ?? Array.Empty<string>();
                    warnings = HmiAlarmTextFields.PlaceholderParameters(value)
                        .Where(n => n > configured.Length || string.IsNullOrEmpty(configured[n - 1]))
                        .Select(n => "Parameter " + n + " has no tag yet; set AlarmParameterTag" + n + " (otherwise the HMI compile reports \"The field is invalid\").")
                        .ToArray();
                    text = HmiAlarmTextFields.BuildMarkup(
                        value,
                        string.Equals(composition, "AnalogAlarms", StringComparison.Ordinal) ? "HmiAnalogAlarm" : "HmiDiscreteAlarm",
                        TiaOpennessProjectOperations.GetStringProperty(alarm, "Name") ?? alarmName);
                }

                SetMultilingualTextProperty(alarm, attr, text, ResolveProjectLanguage(project, language));
                return null;
            }

            if (string.Equals(attr, "AlarmClass", StringComparison.OrdinalIgnoreCase))
            {
                value = ResolveAlarmClassName(
                    value,
                    EnumerateComposition(GetProperty(hmi, "AlarmClasses"))
                        .Cast<object>()
                        .Select(c => TiaOpennessProjectOperations.GetStringProperty(c, "Name"))
                        .Where(n => !string.IsNullOrEmpty(n))
                        .ToArray());
            }

            SetObjectAttributeOrProperty(alarm, attr, value);
            return null;
        }

        /// <summary>
        /// The alarm class in the spelling of the device. Openness stores any class name on an alarm and only the HMI
        /// compile reports "The alarm class property of alarm ... is invalid", so an unknown name is rejected
        /// here with the classes of the device. No check when the device lists no classes.
        /// </summary>
        internal static string ResolveAlarmClassName(string value, IReadOnlyCollection<string> knownClasses)
        {
            if (string.IsNullOrWhiteSpace(value) || knownClasses == null || knownClasses.Count == 0)
            {
                return value;
            }

            var wanted = value.Trim();
            var match = knownClasses.FirstOrDefault(c => string.Equals(c, wanted, StringComparison.Ordinal))
                ?? knownClasses.FirstOrDefault(c => string.Equals(c, wanted, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                return match;
            }

            throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "Alarm class '" + wanted + "' does not exist on this device. Valid alarm classes: "
                + string.Join(", ", knownClasses.OrderBy(c => c, StringComparer.OrdinalIgnoreCase)) + ".",
                "Use one of the listed classes or create the class first with TiaHmiUnified(create, alarmClass).",
                details: new { alarmClass = wanted, validAlarmClasses = knownClasses.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToArray() });
        }

        /// <summary>
        /// Creates one alarm (name, optional attributes) or many (alarmsJson: [{"name":"A1","RaisedStateTag":"T1",...}]);
        /// attributes are written as in set. Every alarm is reported on its own.
        /// </summary>
        private static object CreateAlarms(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string composition,
            string method,
            string name,
            string attributesJson,
            string alarmsJson,
            string language)
        {
            var requests = new List<KeyValuePair<string, List<KeyValuePair<string, string>>>>();
            if (!string.IsNullOrWhiteSpace(alarmsJson))
            {
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(attributesJson))
                {
                    throw new ArgumentException("Pass either name (+ attributes) or alarms, not both.");
                }

                var list = McpBulkArguments.ParseObjectList(alarmsJson, "alarms");
                for (var i = 0; i < list.Count; i++)
                {
                    var alarmName = McpBulkArguments.Get(list[i], "name");
                    if (string.IsNullOrWhiteSpace(alarmName))
                    {
                        throw new ArgumentException("alarms[" + i + "] has no name.");
                    }

                    // Both shapes are accepted: flat {"name":..,"EventText":..} and nested {"name":..,"attributes":{..}}
                    // (test run 2 sent the nested one and got empty alarms).
                    var assignments = new List<KeyValuePair<string, string>>();
                    foreach (var pair in list[i].Where(p => !string.Equals(p.Key, "name", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (string.Equals(pair.Key, "attributes", StringComparison.OrdinalIgnoreCase))
                        {
                            assignments.AddRange(McpBulkArguments.ParseObject(pair.Value, "alarms[" + i + "].attributes"));
                        }
                        else
                        {
                            assignments.Add(pair);
                        }
                    }

                    requests.Add(new KeyValuePair<string, List<KeyValuePair<string, string>>>(alarmName.Trim(), assignments));
                }
            }
            else
            {
                RequireName(name, method);
                requests.Add(new KeyValuePair<string, List<KeyValuePair<string, string>>>(
                    name.Trim(),
                    string.IsNullOrWhiteSpace(attributesJson) ? null : McpBulkArguments.ParseObject(attributesJson, "attributes")));
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var alarms = GetProperty(hmi, composition);
            if (string.IsNullOrWhiteSpace(alarmsJson))
            {
                var single = requests[0];
                var created = InvokeCreate(alarms, single.Key);
                var createdName = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? single.Key;
                if (single.Value == null || single.Value.Count == 0)
                {
                    return new { created = true, name = createdName };
                }

                var r = ApplyAlarmAssignments(tiaPortalInstance, tiaPortalType, projectKey, hmi, created, composition, createdName, single.Value, language);
                return new
                {
                    created = true,
                    partial = r.Failed.Count > 0,
                    name = createdName,
                    applied = r.Applied,
                    failed = r.Failed.Count > 0 ? r.Failed : null,
                    warnings = r.Warnings.Count > 0 ? r.Warnings : null,
                    hint = r.Failed.Count > 0 ? "The alarm exists and applied is written; fix only the failed attributes with set." : null
                };
            }

            var items = new List<object>();
            var failedAlarms = new List<object>();
            var incomplete = 0;
            foreach (var request in requests)
            {
                object created;
                try
                {
                    created = InvokeCreate(alarms, request.Key);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    failedAlarms.Add(new { name = request.Key, error = McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex) });
                    continue;
                }

                var createdName = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? request.Key;
                if (request.Value.Count == 0)
                {
                    items.Add(new { name = createdName });
                    continue;
                }

                var r = ApplyAlarmAssignments(tiaPortalInstance, tiaPortalType, projectKey, hmi, created, composition, createdName, request.Value, language);
                if (r.Failed.Count > 0)
                {
                    incomplete++;
                }

                items.Add(new
                {
                    name = createdName,
                    applied = r.Applied.Count,
                    failed = r.Failed.Count > 0 ? r.Failed : null,
                    warnings = r.Warnings.Count > 0 ? r.Warnings : null
                });
            }

            if (items.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "No alarm was created.",
                    "Check the names (unique on the HMI device; TiaHmiUnified(list)) and retry.",
                    details: new { failedAlarms });
            }

            return new
            {
                created = items.Count,
                partial = failedAlarms.Count > 0 || incomplete > 0,
                items,
                failedAlarms = failedAlarms.Count > 0 ? failedAlarms : null,
                hint = failedAlarms.Count > 0 || incomplete > 0
                    ? "Created alarms stay; retry only failedAlarms with create and fix items[].failed attributes with set."
                    : null
            };
        }

        private static readonly Regex AlarmParameterAttributePattern = new Regex(
            @"^AlarmParameterTags?(?:\[(?<i>\d+)\]|(?<n>\d+))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// True for AlarmParameterTags (whole list), AlarmParameterTags[i] (zero-based entry) and AlarmParameterTag1..10
        /// (one-based entry, as the TIA UI numbers the parameters); <paramref name="index"/> is zero-based or -1 for the list.
        /// </summary>
        internal static bool TryParseAlarmParameterAttribute(string attribute, out int index)
        {
            index = -1;
            var m = AlarmParameterAttributePattern.Match(attribute ?? string.Empty);
            if (!m.Success)
            {
                return false;
            }

            if (m.Groups["i"].Success)
            {
                index = int.Parse(m.Groups["i"].Value, CultureInfo.InvariantCulture);
            }
            else if (m.Groups["n"].Success)
            {
                index = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) - 1;
                if (index < 0)
                {
                    throw new ArgumentException("AlarmParameterTag numbers start at 1 (AlarmParameterTag1 = first parameter).");
                }
            }

            return true;
        }

        /// <summary>
        /// Builds the new AlarmParameterTags list: one entry (<paramref name="index"/> ≥ 0) or the whole list from a JSON array
        /// or comma separated tag names (positions kept, empty = no tag, unspecified trailing entries cleared).
        /// </summary>
        internal static string[] MergeAlarmParameterTags(string[] current, int index, string value)
        {
            var result = (string[])current.Clone();
            if (index >= 0)
            {
                if (index >= result.Length)
                {
                    throw new ArgumentException(
                        "Alarm parameter index " + index + " is outside 0.." + (result.Length - 1)
                        + " (an alarm has " + result.Length + " parameter tags).");
                }

                result[index] = (value ?? string.Empty).Trim();
                return result;
            }

            var raw = (value ?? string.Empty).Trim();
            string[] values;
            if (raw.StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    values = System.Text.Json.JsonSerializer.Deserialize<string[]>(raw) ?? Array.Empty<string>();
                }
                catch (System.Text.Json.JsonException ex)
                {
                    throw new ArgumentException("AlarmParameterTags must be a JSON array of HMI tag names or a comma separated list: " + ex.Message);
                }
            }
            else
            {
                values = raw.Length == 0 ? Array.Empty<string>() : raw.Split(',');
            }

            if (values.Length > result.Length)
            {
                throw new ArgumentException(
                    "An alarm has " + result.Length + " parameter tags; " + values.Length + " were given.");
            }

            for (var i = 0; i < result.Length; i++)
            {
                result[i] = i < values.Length ? (values[i] ?? string.Empty).Trim() : string.Empty;
            }

            return result;
        }

        private static string[] SetAlarmParameterTags(object hmi, object alarm, int index, string value, out string[] warnings)
        {
            // Openness V21: SupportedType IList<string>, ten entries, each an HMI tag name.
            var current = ReadAlarmParameterTags(alarm)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "AlarmParameterTags is not readable as a list of tag names on " + alarm.GetType().Name + ".");
            var merged = MergeAlarmParameterTags(current, index, value);
            var tags = GetProperty(hmi, "Tags");
            warnings = merged
                .Where(t => t.Length > 0 && tags != null && InvokeFind(tags, t) == null)
                .Select(t => "HMI tag '" + t + "' not found among the HMI tags; TIA stored the name anyway, check it with TiaHmiUnified(list, tag).")
                .ToArray();

            var prop = FindPropertyInHierarchy(alarm.GetType(), "AlarmParameterTags");
            Exception propertyError = null;
            if (prop != null && prop.CanWrite)
            {
                try
                {
                    prop.SetValue(alarm, new List<string>(merged), null);
                    return ReadAlarmParameterTags(alarm) ?? merged;
                }
                catch (Exception ex)
                {
                    propertyError = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                }
            }

            try
            {
                SetEngineeringAttributeValue(alarm, "AlarmParameterTags", new List<string>(merged));
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException(
                    "Failed to set AlarmParameterTags: " + (propertyError?.Message ?? ex.Message), ex);
            }

            return ReadAlarmParameterTags(alarm) ?? merged;
        }

        private static string[] ReadAlarmParameterTags(object alarm)
        {
            // Raw value: TryGetAttributeValue coerces lists for JSON output.
            object raw = null;
            var prop = FindPropertyInHierarchy(alarm.GetType(), "AlarmParameterTags");
            if (prop != null && prop.CanRead)
            {
                raw = prop.GetValue(alarm, null);
            }

            if (raw == null)
            {
                raw = InvokeGetAttributes(alarm, new[] { "AlarmParameterTags" })?.FirstOrDefault();
            }

            if (!(raw is IEnumerable values) || raw is string)
            {
                return null;
            }

            var list = new List<string>();
            foreach (var v in values)
            {
                list.Add(v as string ?? (v == null ? string.Empty : TiaOpennessProjectOperations.GetStringProperty(v, "Name") ?? v.ToString()));
            }

            return list.ToArray();
        }

        // ------------------------------------------------------------------
        // Analog alarms
        // ------------------------------------------------------------------

        public static object ListAnalogAlarms(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.analog_alarm.list");
            return ListNamedComposition(GetProperty(hmi, "AnalogAlarms"), nameFilter, o => new { name = TiaOpennessProjectOperations.GetStringProperty(o, "Name") });
        }

        public static object CreateAnalogAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string attributesJson = null,
            string alarmsJson = null,
            string language = null)
        {
            return CreateAlarms(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "AnalogAlarms",
                "tia.project.hmi_unified.analog_alarm.create", name, attributesJson, alarmsJson, language);
        }

        public static object DeleteAnalogAlarm(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.analog_alarm.delete");
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.analog_alarm.delete");
            var alarm = InvokeFind(GetProperty(hmi, "AnalogAlarms"), name.Trim());
            InvokeDelete(alarm, "Analog alarm '" + name.Trim() + "' not found.");
            return new { deleted = true, name = name.Trim() };
        }

        // ------------------------------------------------------------------
        // HmiSoftware resolution
        // ------------------------------------------------------------------

        private static object ResolveHmiSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device is required for " + forMethod + ".");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey.Trim(), out var dev, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey.Trim() + ". " + hint);
            }

            var hmiSwType = ResolveHmiSoftwareType(tiaPortalType.Assembly, dev);
            if (hmiSwType == null)
            {
                throw new InvalidOperationException(
                    "Type Siemens.Engineering.HmiUnified.HmiSoftware not found. Install WinCC Unified Openness "
                    + "(Siemens.Engineering.WinCCUnified.dll) or upgrade TIA Portal.");
            }

            var sw = TiaOpennessDeviceOperations.InvokeGetGenericService(dev, hmiSwType)
                ?? WalkDeviceItemTree(dev, o => TiaOpennessDeviceOperations.InvokeGetGenericService(o, hmiSwType))
                ?? TiaOpennessDeviceOperations.TryResolveSoftwareFromDeviceViaSoftwareContainer(dev, hmiSwType, tiaPortalType.Assembly);
            if (sw == null)
            {
                throw new InvalidOperationException(
                    "HmiSoftware not found on device '" + deviceKey.Trim()
                    + "'. The device must be a WinCC Unified HMI station (not classic HmiTarget).");
            }

            return sw;
        }

        private static object ResolveScreen(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string forMethod)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod);
            var screen = FindScreen(hmi, screenName);
            if (screen == null)
            {
                throw new InvalidOperationException("Screen not found: " + screenName.Trim() + " (searched all screen groups).");
            }

            return screen.Screen;
        }

        private static object ResolveScreenItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string itemName,
            string forMethod)
        {
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, forMethod);
            var item = InvokeFind(GetProperty(screen, "ScreenItems"), itemName.Trim());
            if (item == null)
            {
                throw new InvalidOperationException(
                    "Screen item '" + itemName.Trim() + "' not found on screen '" + screenName.Trim() + "'.");
            }

            return item;
        }

        private static bool IsMultilingualTextAttribute(string attribute)
        {
            return string.Equals(attribute, "Text", StringComparison.OrdinalIgnoreCase)
                || string.Equals(attribute, "AlternateText", StringComparison.OrdinalIgnoreCase)
                || string.Equals(attribute, "ToolTipText", StringComparison.OrdinalIgnoreCase)
                || string.Equals(attribute, "AlarmText", StringComparison.OrdinalIgnoreCase)
                || string.Equals(attribute, "InfoText", StringComparison.OrdinalIgnoreCase)
                || attribute.StartsWith("EventText", StringComparison.OrdinalIgnoreCase);
        }

        private static object ResolveProjectLanguage(object project, string cultureName)
        {
            var langSettings = GetProperty(project, "LanguageSettings");
            if (langSettings == null)
            {
                throw new InvalidOperationException("Project LanguageSettings not found.");
            }

            if (string.IsNullOrWhiteSpace(cultureName))
            {
                var editing = GetProperty(langSettings, "EditingLanguage");
                if (editing != null)
                {
                    return editing;
                }

                var reference = GetProperty(langSettings, "ReferenceLanguage");
                if (reference != null)
                {
                    return reference;
                }
            }
            else
            {
                var languages = GetProperty(langSettings, "Languages");
                if (languages != null)
                {
                    var findM = languages.GetType().GetMethod(
                        "Find",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { typeof(CultureInfo) },
                        null);
                    if (findM != null)
                    {
                        var lang = findM.Invoke(languages, new object[] { CultureInfo.GetCultureInfo(cultureName.Trim()) });
                        if (lang != null)
                        {
                            return lang;
                        }
                    }
                }
            }

            throw new InvalidOperationException(
                "Project language not found"
                + (string.IsNullOrWhiteSpace(cultureName) ? " (EditingLanguage/ReferenceLanguage)." : ": " + cultureName.Trim()));
        }

        private static string DescribeLanguage(object language)
        {
            var culture = language as CultureInfo ?? GetProperty(language, "Culture") as CultureInfo;
            return culture != null ? culture.Name : Convert.ToString(language, CultureInfo.InvariantCulture);
        }

        private static void SetMultilingualTextProperty(object owner, string propertyName, string text, object language)
        {
            var prop = FindPropertyInHierarchy(owner.GetType(), propertyName);
            if (prop == null || !prop.CanRead)
            {
                throw new InvalidOperationException("Multilingual property '" + propertyName + "' not readable on " + owner.GetType().Name + ".");
            }

            var mlt = prop.GetValue(owner, null);
            if (mlt == null)
            {
                throw new InvalidOperationException("Multilingual property '" + propertyName + "' is null on " + owner.GetType().Name + ".");
            }

            var items = GetProperty(mlt, "Items");
            if (items == null)
            {
                throw new InvalidOperationException("MultilingualText.Items not found for property '" + propertyName + "'.");
            }

            object textItem = null;
            var findM = items.GetType().GetMethod("Find", BindingFlags.Instance | BindingFlags.Public);
            if (findM != null && findM.GetParameters().Length == 1)
            {
                var pType = findM.GetParameters()[0].ParameterType;
                if (pType.IsInstanceOfType(language) || pType == typeof(object))
                {
                    textItem = findM.Invoke(items, new[] { language });
                }
                else if (pType == typeof(CultureInfo) && language != null)
                {
                    var cultureProp = language.GetType().GetProperty("Culture", BindingFlags.Instance | BindingFlags.Public);
                    var culture = cultureProp?.GetValue(language, null) as CultureInfo;
                    if (culture != null)
                    {
                        textItem = findM.Invoke(items, new object[] { culture });
                    }
                }
            }

            if (textItem == null && language != null)
            {
                // The text of another language must not be overwritten (de-DE in an en-US project
                // replaced the en-US text and answered updated).
                var available = EnumerateComposition(items).Cast<object>()
                    .Select(i => (GetProperty(GetProperty(i, "Language"), "Culture") as CultureInfo)?.Name)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .ToList();
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Language " + DescribeLanguage(language) + " is not a project language of '" + propertyName + "'. Nothing was changed.",
                    (available.Count == 0
                        ? "Pass language with one of the project languages."
                        : "Project languages of this text: " + string.Join(", ", available) + ".")
                    + " A missing language is added with TiaProject(languageSet, add).");
            }

            if (textItem == null)
            {
                foreach (var candidate in EnumerateComposition(items))
                {
                    textItem = candidate;
                    break;
                }
            }

            if (textItem == null)
            {
                throw new InvalidOperationException("No MultilingualTextItem found for property '" + propertyName + "'.");
            }

            var existingText = TryReadMultilingualTextItemRawText(textItem);
            var formattedText = EnsureFormattedHmiText(text, textItem, existingText);

            if (!TrySetMultilingualTextItemText(textItem, formattedText, existingText, text))
            {
                throw new InvalidOperationException(
                    "Failed to set multilingual Text. language="
                    + (language?.ToString() ?? "default")
                    + ", existing="
                    + TruncateForError(existingText)
                    + ", attempted="
                    + TruncateForError(formattedText));
            }
        }

        private static bool TrySetMultilingualTextItemText(
            object textItem,
            string formattedText,
            string existingText,
            string plainText)
        {
            if (TrySetAttributeWithInfos(textItem, "Text", formattedText, out _))
            {
                return true;
            }

            try
            {
                SetObjectAttributeOrProperty(textItem, "Text", formattedText);
                return true;
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(existingText)
                    && !string.Equals(existingText, formattedText, StringComparison.Ordinal)
                    && !string.Equals(existingText, plainText, StringComparison.Ordinal))
                {
                    try
                    {
                        SetObjectAttributeOrProperty(textItem, "Text", existingText);
                    }
                    catch
                    {
                        // ignore restore failure
                    }
                }

                throw new InvalidOperationException(ex.Message, ex);
            }
        }

        private static string TruncateForError(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "<empty>";
            }

            return value.Length <= 240 ? value : value.Substring(0, 240) + "...";
        }

        /// <summary>
        /// WinCC Unified screen editor texts are "formatted" since V18: the raw MultilingualTextItem.Text
        /// value is XHTML-like markup such as <c>&lt;body&gt;&lt;p&gt;Text box&lt;/p&gt;&lt;/body&gt;</c>
        /// (verified by reading a freshly created HmiTextBox). Plain strings are rejected with
        /// "has an invalid format".
        /// </summary>
        private static bool IsFormattedHmiText(string text)
        {
            return !string.IsNullOrEmpty(text)
                && text.IndexOf("<body", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string EnsureFormattedHmiText(string plainOrFormattedText, object textItem, string existingText)
        {
            if (string.IsNullOrEmpty(plainOrFormattedText))
            {
                return plainOrFormattedText;
            }

            if (IsFormattedHmiText(plainOrFormattedText))
            {
                return plainOrFormattedText;
            }

            if (!string.IsNullOrEmpty(existingText) && IsFormattedHmiText(existingText))
            {
                return ReplaceFormattedBodyParagraphText(existingText, plainOrFormattedText);
            }

            var fallbackExisting = TryReadMultilingualTextItemRawText(textItem);
            if (!string.IsNullOrEmpty(fallbackExisting) && IsFormattedHmiText(fallbackExisting))
            {
                return ReplaceFormattedBodyParagraphText(fallbackExisting, plainOrFormattedText);
            }

            return BuildFormattedHmiText(plainOrFormattedText);
        }

        private static string TryReadMultilingualTextItemRawText(object textItem)
        {
            try
            {
                var getAttr = textItem.GetType().GetMethod(
                    "GetAttribute",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                if (getAttr != null)
                {
                    var attrValue = getAttr.Invoke(textItem, new object[] { "Text" });
                    if (attrValue is string attrText)
                    {
                        return attrText;
                    }
                }
            }
            catch
            {
                // fall through to property read
            }

            var value = TryReadPropertyOrAttribute(textItem, "Text");
            return value as string ?? (value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : null);
        }

        internal static string BuildFormattedHmiText(string plainText)
        {
            return "<body>" + BuildFormattedParagraphs(plainText, "<p>") + "</body>";
        }

        /// <summary>One paragraph per input line (like HmiAlarmTextFields.BuildMarkup), each opened with <paramref name="paragraphOpenTag"/>.</summary>
        private static string BuildFormattedParagraphs(string plainText, string paragraphOpenTag)
        {
            var paragraphs = new System.Text.StringBuilder();
            foreach (var line in (plainText ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                paragraphs.Append(paragraphOpenTag).Append(XmlEscape(line)).Append("</p>");
            }

            return paragraphs.ToString();
        }

        /// <summary>
        /// Writes a plain text into an existing formatted text: the whole body becomes one paragraph per input line
        /// with the attributes of the first existing paragraph (alignment); run markup and parameter fields inside
        /// the old paragraphs go away, and so do the then orphaned <c>&lt;fieldinfos&gt;</c>. Markup outside the body is kept.
        /// </summary>
        internal static string ReplaceFormattedBodyParagraphText(string formattedXml, string plainText)
        {
            var options = RegexOptions.IgnoreCase | RegexOptions.Singleline;
            var body = Regex.Match(formattedXml, "(<body\\b[^>]*?)(/?)>(.*?)(</body>|$)", options, TimeSpan.FromSeconds(1));
            if (!body.Success)
            {
                return BuildFormattedHmiText(plainText);
            }

            var firstParagraph = Regex.Match(body.Groups[3].Value, "<p\\b([^>]*?)\\s*/?>", options, TimeSpan.FromSeconds(1));
            var paragraphOpenTag = firstParagraph.Success ? "<p" + firstParagraph.Groups[1].Value + ">" : "<p>";
            var before = formattedXml.Substring(0, body.Index);
            var after = formattedXml.Substring(body.Index + body.Length);
            after = Regex.Replace(after, "<fieldinfos\\s*/>|<fieldinfos\\b[^>]*>.*?</fieldinfos>", string.Empty, options, TimeSpan.FromSeconds(1));
            return before + body.Groups[1].Value + ">" + BuildFormattedParagraphs(plainText, paragraphOpenTag) + "</body>" + after;
        }

        private static string XmlEscape(string value)
        {
            return SecurityElement.Escape(value) ?? string.Empty;
        }

        private static bool TryBindProcessValueTag(object screenItem, object hmiTag)
        {
            var processValueProp = FindPropertyInHierarchy(screenItem.GetType(), "ProcessValue");
            if (processValueProp != null && processValueProp.CanWrite)
            {
                try
                {
                    if (processValueProp.PropertyType.IsInstanceOfType(hmiTag))
                    {
                        processValueProp.SetValue(screenItem, hmiTag, null);
                        return true;
                    }

                    if (processValueProp.PropertyType == typeof(string))
                    {
                        var tagName = TiaOpennessProjectOperations.GetStringProperty(hmiTag, "Name");
                        if (!string.IsNullOrWhiteSpace(tagName))
                        {
                            processValueProp.SetValue(screenItem, tagName.Trim(), null);
                            return true;
                        }
                    }
                }
                catch
                {
                    // fall through
                }
            }

            var tagProp = FindPropertyInHierarchy(screenItem.GetType(), "Tag");
            if (tagProp != null && tagProp.CanWrite)
            {
                try
                {
                    tagProp.SetValue(screenItem, hmiTag, null);
                    return true;
                }
                catch
                {
                    // fall through
                }
            }

            return TrySetAttributeWithInfos(
                screenItem,
                "Tag",
                TiaOpennessProjectOperations.GetStringProperty(hmiTag, "Name"),
                out _);
        }

        /// <summary>
        /// Creates or replaces the tag dynamization of <paramref name="propertyName"/>. <paramref name="evaluationType"/> is
        /// already decided by <see cref="PlanTagBinding"/> (direct, singleBit or range); range takes the checked
        /// <paramref name="rangeEntries"/>.
        /// </summary>
        private static void BindTagDynamization(
            object screenItem,
            string propertyName,
            object hmiTag,
            string evaluationType,
            string colorFalse,
            string colorTrue,
            int bitPosition,
            IReadOnlyList<HmiRangeMappingEntry> rangeEntries)
        {
            var dynamizations = GetProperty(screenItem, "Dynamizations");
            if (dynamizations == null)
            {
                throw new InvalidOperationException("Screen item has no Dynamizations composition.");
            }

            var tagDynType = ResolveOpennessType("Siemens.Engineering.HmiUnified.UI.Dynamization.TagDynamization");
            object dyn = null;
            var useRange = evaluationType == HmiTagBindingPlan.Range;
            var useSingleBit = evaluationType == HmiTagBindingPlan.SingleBit;

            var findM = dynamizations.GetType().GetMethod(
                "Find",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (findM != null)
            {
                dyn = findM.Invoke(dynamizations, new object[] { propertyName });
            }

            if (dyn != null)
            {
                // Re-binding replaces the dynamization: an old mapping or a script dynamization must not survive it.
                TryRemoveScreenItemDynamization(dynamizations, propertyName);
            }

            dyn = InvokeGenericCreate(dynamizations, tagDynType, propertyName);
            SetTagReferenceOnObject(dyn, hmiTag);
            if (useRange)
            {
                ConfigureRangeMapping(dyn, rangeEntries);
            }
            else if (useSingleBit)
            {
                ConfigureSingleBitMapping(dyn, colorFalse, colorTrue, bitPosition);
            }
        }

        private static void ConfigureSingleBitMapping(object tagDynamization, string colorFalseHex, string colorTrueHex, int bitPosition)
        {
            var valueConverter = GetRawEngineeringMember(tagDynamization, "ValueConverter");
            if (valueConverter == null)
            {
                throw new InvalidOperationException("TagDynamization has no ValueConverter.");
            }

            TrySetOptionalBoolProperty(valueConverter, "IsFormulaSelected", false);

            var mappingTable = GetRawEngineeringMember(valueConverter, "MappingTable");
            if (mappingTable == null)
            {
                throw new InvalidOperationException("ValueConverter has no MappingTable.");
            }

            var conditionType = ResolveOpennessEnumType("ConditionType");
            object singlebitValue;
            try
            {
                singlebitValue = Enum.Parse(conditionType, "Singlebit", true);
            }
            catch
            {
                singlebitValue = Enum.Parse(conditionType, "SingleBit", true);
            }

            SetObjectAttributeOrPropertyValue(mappingTable, "ConditionType", singlebitValue);

            var entries = GetRawEngineeringMember(mappingTable, "Entries");
            if (entries == null)
            {
                throw new InvalidOperationException("MappingTable has no Entries.");
            }

            if (GetCompositionCount(entries) == 0)
            {
                InvokeMappingTableEntriesCreateSingleBit(entries);
            }

            var entryCount = GetCompositionCount(entries);
            if (entryCount < 2)
            {
                throw new InvalidOperationException(
                    "Singlebit mapping table expected at least 2 entries, got " + entryCount + ".");
            }

            var entry0 = GetCompositionItem(entries, 0);
            var entry1 = GetCompositionItem(entries, 1);
            var colorType = ResolveColorTypeFromMappingEntry(entry0);
            if (colorType == null
                || colorType == typeof(object)
                || !string.Equals(colorType.Name, "Color", StringComparison.Ordinal))
            {
                colorType = ResolveColorType();
            }
            var valueFalse = HmiUnifiedXmlFormat.ParseColorHex(colorFalseHex, colorType);
            var valueTrue = HmiUnifiedXmlFormat.ParseColorHex(colorTrueHex, colorType);
            // Single-bit entries are bitmask entries: Condition holds the bit value (0 or 1 << bit). Relevant (the
            // evaluated bit mask, UInt64) has no public setter in V21; the manual's single-bit example expects 1 << bit
            // on both entries. A Condition of 0 cannot carry the bit number, so the "bit set" entry is written first
            // and Relevant is read back on both entries.
            SetMappingTableEntry(entry1, SingleBitCondition(bitPosition), valueTrue);
            SetMappingTableEntry(entry0, 0, valueFalse);
            ReportSingleBitRelevantMismatch(entry0, entry1, bitPosition);
        }

        /// <summary>
        /// Adds a notice when TIA reports a Relevant mask other than 1 &lt;&lt; bit on a single-bit entry: the "bit off"
        /// value would then follow another bit (not live verified for bitPosition &gt; 0).
        /// </summary>
        private static void ReportSingleBitRelevantMismatch(object entryOff, object entryOn, int bitPosition)
        {
            var expected = unchecked((ulong)SingleBitCondition(bitPosition));
            foreach (var (entry, label) in new[] { (entryOff, "bit off"), (entryOn, "bit on") })
            {
                var raw = TryReadPropertyOrAttribute(entry, "Relevant");
                if (raw == null)
                {
                    continue;
                }

                var bit = SingleBitNumber(raw);
                if (bit != bitPosition)
                {
                    TiaMcpCallContext.AddNotice(
                        "Single-bit mapping: TIA reports Relevant=" + Convert.ToString(raw, CultureInfo.InvariantCulture)
                        + " on the '" + label + "' entry, expected " + expected.ToString(CultureInfo.InvariantCulture)
                        + " (bit " + bitPosition + "); Relevant is read-only in Openness. Check the mapping in TIA "
                        + "(partGet Dynamizations shows entries[].relevant).");
                }
            }
        }

        /// <summary>Condition value of the "bit set" entry of a single-bit mapping: 1 shifted to <paramref name="bitPosition"/>.</summary>
        internal static long SingleBitCondition(int bitPosition)
        {
            if (bitPosition < 0 || bitPosition > 63)
            {
                throw new ArgumentOutOfRangeException(nameof(bitPosition), "bitPosition must be from 0 to 63.");
            }

            return unchecked((long)(1UL << bitPosition));
        }

        private static void ConfigureRangeMapping(object tagDynamization, IReadOnlyList<HmiRangeMappingEntry> rangeEntries)
        {
            var valueConverter = GetRawEngineeringMember(tagDynamization, "ValueConverter");
            if (valueConverter == null)
            {
                throw new InvalidOperationException("TagDynamization has no ValueConverter.");
            }

            TrySetOptionalBoolProperty(valueConverter, "IsFormulaSelected", false);

            var mappingTable = GetRawEngineeringMember(valueConverter, "MappingTable");
            if (mappingTable == null)
            {
                throw new InvalidOperationException("ValueConverter has no MappingTable.");
            }

            var conditionType = ResolveOpennessEnumType("ConditionType");
            object rangeValue;
            try
            {
                rangeValue = Enum.Parse(conditionType, "Range", true);
            }
            catch
            {
                throw new InvalidOperationException("Openness enum ConditionType has no Range value.");
            }

            SetObjectAttributeOrPropertyValue(mappingTable, "ConditionType", rangeValue);

            var entries = GetRawEngineeringMember(mappingTable, "Entries");
            if (entries == null)
            {
                throw new InvalidOperationException("MappingTable has no Entries.");
            }

            ClearMappingTableEntries(entries);

            foreach (var rangeEntry in rangeEntries)
            {
                var entry = InvokeMappingTableEntriesCreateRange(entries);
                if (entry == null)
                {
                    throw new InvalidOperationException(
                        "Failed to create MappingTableEntryRange; Openness Entries.Create<MappingTableEntryRange>() unavailable.");
                }

                SetRangeMappingEntry(entry, rangeEntry.From, rangeEntry.To, rangeEntry.Value, rangeEntry.Relevant);
            }
        }

        private static void ClearMappingTableEntries(object entries)
        {
            while (GetCompositionCount(entries) > 0)
            {
                var lastIndex = GetCompositionCount(entries) - 1;
                InvokeDelete(GetCompositionItem(entries, lastIndex), "MappingTable entry delete failed.");
            }
        }

        private static void SetRangeMappingEntry(object entry, double from, double to, string rawValue, int relevant)
        {
            SetRangeLimit(entry, from, true);
            SetRangeLimit(entry, to, false);
            SetRangeMappingValue(entry, rawValue);
            TrySetOptionalEntryScalar(entry, "Relevant", relevant);
        }

        private static void SetRangeMappingValue(object entry, string rawValue)
        {
            if (TrySetRangeMappingValueDirect(entry, rawValue))
            {
                return;
            }

            var valueObj = GetRawEngineeringMember(entry, "Value");
            if (valueObj != null && !IsMissingEngineeringMember(valueObj))
            {
                if (LooksLikeColorHex(rawValue))
                {
                    var colorType = ResolveEffectiveColorType(entry);
                    var color = HmiUnifiedXmlFormat.ParseColorHex(rawValue.Trim(), colorType);

                    foreach (var name in new[] { "Value", "Color", "BackColor", "Constant" })
                    {
                        try
                        {
                            SetObjectAttributeOrPropertyValue(valueObj, name, color);
                            return;
                        }
                        catch
                        {
                            // try next
                        }
                    }
                }

                try
                {
                    var xml = new XElement("Value", rawValue.Trim());
                    ImportEngineeringObjectXml(
                        xml,
                        valueObj,
                        new HmiUnifiedXmlImportContext { TolerantImport = true },
                        null);
                    return;
                }
                catch
                {
                    // fall through
                }
            }

            try
            {
                var entryXml = new XElement("Entry", new XElement("Value", rawValue.Trim()));
                ImportEngineeringObjectXml(
                    entryXml,
                    entry,
                    new HmiUnifiedXmlImportContext { TolerantImport = true },
                    null);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Failed to set range mapping Value '" + rawValue + "': " + ex.Message, ex);
            }
        }

        private static bool TrySetRangeMappingValueDirect(object entry, string rawValue)
        {
            try
            {
                var coercedValue = CoerceMappingEntryValue(entry, rawValue);
                SetObjectAttributeOrPropertyValue(entry, "Value", coercedValue);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool LooksLikeColorHex(string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return false;
            }

            var s = rawValue.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(2);
            }

            if (s.Length != 8)
            {
                return false;
            }

            foreach (var c in s)
            {
                if (!Uri.IsHexDigit(c))
                {
                    return false;
                }
            }

            return true;
        }

        private static void SetRangeLimit(object entry, double limit, bool isFrom)
        {
            var primaryName = isFrom ? "From" : "To";
            var names = isFrom
                ? new[] { "From", "LowerLimit", "Lower", "Minimum", "Min" }
                : new[] { "To", "UpperLimit", "Upper", "Maximum", "Max" };

            // Openness v21: rangeEntry.From = 0; rangeEntry.To = 50; (direct scalar on entry)
            foreach (var name in names)
            {
                if (TrySetRangeLimitAttribute(entry, name, limit))
                {
                    return;
                }
            }

            var limitObj = GetRawEngineeringMember(entry, primaryName);
            if (limitObj != null && !IsMissingEngineeringMember(limitObj) && TrySetNestedRangeScalar(limitObj, limit))
            {
                return;
            }

            if (TrySetRangeLimitViaAttributeDiscovery(entry, limit, isFrom))
            {
                return;
            }

            var discovered = string.Join(
                ", ",
                GetWritableEngineeringAttributeInfos(entry)
                    .Select(i => i.Name + (i.Type != null ? ":" + i.Type.Name : string.Empty)));

            throw new InvalidOperationException(
                "Range mapping entry has no writable limit attribute (expected "
                + string.Join("/", names) + ")."
                + (string.IsNullOrEmpty(discovered) ? string.Empty : " Writable: " + discovered + "."));
        }

        private static bool TrySetNestedRangeScalar(object limitObj, double limit)
        {
            foreach (var name in new[] { "Value", "NumericValue", "Constant", "Number", "DoubleValue" })
            {
                if (TrySetRangeLimitAttribute(limitObj, name, limit))
                {
                    return VerifyNestedRangeScalar(limitObj, name, limit);
                }
            }

            foreach (var info in GetWritableEngineeringAttributeInfos(limitObj))
            {
                if (info.Type == null || !IsNumericAttributeType(info.Type))
                {
                    continue;
                }

                try
                {
                    var coerced = Convert.ChangeType(limit, info.Type, CultureInfo.InvariantCulture);
                    SetObjectAttributeOrPropertyValue(limitObj, info.Name, coerced);
                    if (VerifyNestedRangeScalar(limitObj, info.Name, limit))
                    {
                        return true;
                    }
                }
                catch
                {
                    // try next candidate
                }
            }

            return false;
        }

        private static bool VerifyNestedRangeScalar(object limitObj, string attributeName, double expected)
        {
            try
            {
                var actual = GetRawEngineeringMember(limitObj, attributeName);
                if (actual == null)
                {
                    return false;
                }

                return RangeLimitMatches(Convert.ToDouble(actual, CultureInfo.InvariantCulture), expected);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Read-back check of a band limit with a relative tolerance: a Real limit such as 3.402823e38 is stored as float
        /// and reads back as 3.4028230607e38 (live, threshold on a Real tag).
        /// </summary>
        internal static bool RangeLimitMatches(double actual, double expected)
        {
            return Math.Abs(actual - expected) <= Math.Max(0.0001, Math.Abs(expected) * 1e-6);
        }

        private static bool TrySetRangeLimitAttribute(object entry, string attributeName, double limit)
        {
            foreach (var coerced in BuildRangeLimitCoercionCandidates(entry, attributeName, limit))
            {
                try
                {
                    SetObjectAttributeOrPropertyValue(entry, attributeName, coerced);
                    if (TryReadRangeLimit(entry, attributeName, out var actual)
                        && RangeLimitMatches(actual, limit))
                    {
                        return true;
                    }
                }
                catch
                {
                    // try next candidate type
                }
            }

            return false;
        }

        private static IEnumerable<object> BuildRangeLimitCoercionCandidates(object entry, string attributeName, double limit)
        {
            var targetType = ResolveEngineeringAttributeType(entry, attributeName);
            if (targetType != null && targetType != typeof(object) && IsNumericAttributeType(targetType))
            {
                object typed = null;
                try
                {
                    typed = Convert.ChangeType(limit, targetType, CultureInfo.InvariantCulture);
                }
                catch (OverflowException)
                {
                    // The limit (e.g. the Real maximum of a band) does not fit the attribute type; try the others below.
                    typed = null;
                }

                if (typed != null)
                {
                    yield return typed;
                }
            }

            if (limit >= int.MinValue && limit <= int.MaxValue && limit == Math.Truncate(limit))
            {
                yield return (int)limit;
            }

            if (limit >= long.MinValue && limit <= long.MaxValue && limit == Math.Truncate(limit))
            {
                yield return (long)limit;
            }

            yield return limit;
            yield return (float)limit;
            if (Math.Abs(limit) < (double)decimal.MaxValue)
            {
                // (decimal) of the Real band limit 3.4e38 throws OverflowException (smoke test with a Real tag).
                yield return (decimal)limit;
            }
        }

        private static bool TryReadRangeLimit(object entry, string attributeName, out double limit)
        {
            limit = 0;
            if (entry == null)
            {
                return false;
            }

            object raw;
            try
            {
                raw = GetRawEngineeringMember(entry, attributeName);
            }
            catch
            {
                return false;
            }

            if (raw == null || IsMissingEngineeringMember(raw))
            {
                return false;
            }

            if (IsNumericAttributeType(raw.GetType()))
            {
                limit = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                return true;
            }

            foreach (var nestedName in new[] { "Value", "Constant", "NumericValue", "Number" })
            {
                try
                {
                    var nested = GetRawEngineeringMember(raw, nestedName);
                    if (nested != null && !IsMissingEngineeringMember(nested))
                    {
                        limit = Convert.ToDouble(nested, CultureInfo.InvariantCulture);
                        return true;
                    }
                }
                catch
                {
                    // try next nested attribute
                }
            }

            return false;
        }

        private static bool TrySetRangeLimitViaAttributeDiscovery(object entry, double limit, bool isFrom)
        {
            var patterns = isFrom
                ? new[] { "From", "Lower", "Min" }
                : new[] { "To", "Upper", "Max" };

            foreach (var info in GetWritableEngineeringAttributeInfos(entry))
            {
                if (info.Type == null || !IsNumericAttributeType(info.Type))
                {
                    continue;
                }

                var matched = false;
                foreach (var pattern in patterns)
                {
                    if (info.Name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matched = true;
                        break;
                    }
                }

                if (!matched)
                {
                    continue;
                }

                try
                {
                    var coerced = Convert.ChangeType(limit, info.Type, CultureInfo.InvariantCulture);
                    SetObjectAttributeOrPropertyValue(entry, info.Name, coerced);
                    return true;
                }
                catch
                {
                    // try next candidate
                }
            }

            return false;
        }

        private static bool IsNumericAttributeType(Type type)
        {
            if (type == null)
            {
                return false;
            }

            if (type.IsEnum)
            {
                return false;
            }

            return type == typeof(double) || type == typeof(float) || type == typeof(decimal)
                || type == typeof(int) || type == typeof(long) || type == typeof(short)
                || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort)
                || type == typeof(byte) || type == typeof(sbyte);
        }

        private sealed class WritableEngineeringAttributeInfo
        {
            public string Name;
            public Type Type;
        }

        private static IEnumerable<WritableEngineeringAttributeInfo> GetWritableEngineeringAttributeInfos(object entry)
        {
            var results = new List<WritableEngineeringAttributeInfo>();
            if (entry == null)
            {
                return results;
            }

            foreach (var prop in entry.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!prop.CanWrite || prop.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                results.Add(new WritableEngineeringAttributeInfo { Name = prop.Name, Type = prop.PropertyType });
            }

            try
            {
                var getInfos = entry.GetType().GetMethod(
                    "GetAttributeInfos",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    Type.EmptyTypes,
                    null);
                if (getInfos == null)
                {
                    return results;
                }

                foreach (var info in (IEnumerable)getInfos.Invoke(entry, null))
                {
                    if (info == null)
                    {
                        continue;
                    }

                    var nameProp = info.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                    var rwProp = info.GetType().GetProperty("ReadWrite", BindingFlags.Instance | BindingFlags.Public)
                        ?? info.GetType().GetProperty("IsWritable", BindingFlags.Instance | BindingFlags.Public);
                    if (nameProp == null)
                    {
                        continue;
                    }

                    if (rwProp != null)
                    {
                        var rw = rwProp.GetValue(info, null);
                        if (rw is bool b && !b)
                        {
                            continue;
                        }
                    }

                    results.Add(new WritableEngineeringAttributeInfo
                    {
                        Name = nameProp.GetValue(info, null) as string,
                        Type = AttributeInfoValueType(info)
                    });
                }
            }
            catch
            {
                // return properties collected so far
            }

            return results;
        }

        private static object CoerceMappingEntryValue(object entry, string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                throw new ArgumentException("Range mapping entry value must not be empty.");
            }

            var trimmed = rawValue.Trim();
            var targetType = ResolveEngineeringAttributeType(entry, "Value");
            if (targetType == null || targetType == typeof(object))
            {
                if (LooksLikeColorHex(trimmed))
                {
                    var colorType = ResolveEffectiveColorType(entry);
                    return HmiUnifiedXmlFormat.ParseColorHex(trimmed, colorType);
                }

                if (HmiUnifiedXmlFormat.TryParseOpennessColorString(trimmed, out var a, out var r, out var g, out var b))
                {
                    var colorType = ResolveEffectiveColorType(entry);
                    return HmiUnifiedXmlFormat.ParseColorHex(
                        "0x"
                        + a.ToString("X2", CultureInfo.InvariantCulture)
                        + r.ToString("X2", CultureInfo.InvariantCulture)
                        + g.ToString("X2", CultureInfo.InvariantCulture)
                        + b.ToString("X2", CultureInfo.InvariantCulture),
                        colorType);
                }

                return trimmed;
            }

            if (string.Equals(targetType.Name, "Color", StringComparison.Ordinal))
            {
                var colorType = targetType;
                if (colorType == typeof(object))
                {
                    colorType = ResolveEffectiveColorType(entry);
                }

                if (LooksLikeColorHex(trimmed))
                {
                    return HmiUnifiedXmlFormat.ParseColorHex(trimmed, colorType);
                }

                if (HmiUnifiedXmlFormat.TryParseOpennessColorString(trimmed, out var a, out var r, out var g, out var b))
                {
                    return HmiUnifiedXmlFormat.ParseColorHex(
                        "0x"
                        + a.ToString("X2", CultureInfo.InvariantCulture)
                        + r.ToString("X2", CultureInfo.InvariantCulture)
                        + g.ToString("X2", CultureInfo.InvariantCulture)
                        + b.ToString("X2", CultureInfo.InvariantCulture),
                        colorType);
                }
            }

            return CoerceStringToPropertyType(targetType, trimmed);
        }

        private static Type ResolveEffectiveColorType(object entry)
        {
            var fromEntry = ResolveColorTypeFromMappingEntry(entry);
            if (fromEntry != null && fromEntry != typeof(object))
            {
                return fromEntry;
            }

            return ResolveColorType();
        }

        private static Type ResolveColorTypeFromMappingEntry(object entry)
        {
            if (entry == null)
            {
                return null;
            }

            var valueProp = FindPropertyInHierarchy(entry.GetType(), "Value");
            if (valueProp != null)
            {
                return valueProp.PropertyType;
            }

            try
            {
                var getInfos = entry.GetType().GetMethod(
                    "GetAttributeInfos",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    Type.EmptyTypes,
                    null);
                if (getInfos == null)
                {
                    return null;
                }

                foreach (var info in (IEnumerable)getInfos.Invoke(entry, null))
                {
                    if (info == null)
                    {
                        continue;
                    }

                    var nameProp = info.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                    if (nameProp == null || !string.Equals(nameProp.GetValue(info, null) as string, "Value", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var valueType = AttributeInfoValueType(info);
                    if (valueType != null)
                    {
                        return valueType;
                    }
                }
            }
            catch
            {
                // fall through
            }

            return null;
        }

        private static void SetMappingTableEntry(object entry, long condition, object value)
        {
            SetObjectAttributeOrPropertyValue(entry, "Condition", CoerceEntryScalar(entry, "Condition", condition));
            SetObjectAttributeOrPropertyValue(entry, "Value", value);
        }

        private static void TrySetOptionalEntryScalar(object entry, string attributeName, int value)
        {
            try
            {
                SetObjectAttributeOrPropertyValue(entry, attributeName, CoerceEntryScalar(entry, attributeName, value));
            }
            catch
            {
                // Relevant may be read-only or unsupported on some entry types.
            }
        }

        private static object CoerceEntryScalar(object entry, string attributeName, long value)
        {
            var targetType = ResolveEngineeringAttributeType(entry, attributeName);
            if (targetType == null)
            {
                return value;
            }

            if (targetType.IsEnum)
            {
                return Enum.ToObject(targetType, value);
            }

            // Bitmask conditions are UInt64; bit 63 arrives as a negative long.
            if (targetType == typeof(ulong))
            {
                return unchecked((ulong)value);
            }

            return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }

        private static Type ResolveEngineeringAttributeType(object entry, string attributeName)
        {
            if (entry == null)
            {
                return null;
            }

            var prop = FindPropertyInHierarchy(entry.GetType(), attributeName);
            if (prop != null)
            {
                return prop.PropertyType;
            }

            try
            {
                var getInfos = entry.GetType().GetMethod(
                    "GetAttributeInfos",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    Type.EmptyTypes,
                    null);
                if (getInfos == null)
                {
                    return null;
                }

                foreach (var info in (IEnumerable)getInfos.Invoke(entry, null))
                {
                    if (info == null)
                    {
                        continue;
                    }

                    var nameProp = info.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                    if (nameProp == null || !string.Equals(nameProp.GetValue(info, null) as string, attributeName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    return AttributeInfoValueType(info);
                }
            }
            catch
            {
                // fall through
            }

            return null;
        }

        private static void TryRemoveScreenItemDynamization(object dynamizations, string propertyName)
        {
            if (dynamizations == null || string.IsNullOrWhiteSpace(propertyName))
            {
                return;
            }

            var findM = dynamizations.GetType().GetMethod(
                "Find",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (findM == null)
            {
                return;
            }

            var dyn = findM.Invoke(dynamizations, new object[] { propertyName });
            if (dyn == null)
            {
                return;
            }

            foreach (var m in dyn.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(m.Name, "Delete", StringComparison.Ordinal))
                {
                    continue;
                }

                if (m.GetParameters().Length == 0)
                {
                    m.Invoke(dyn, null);
                    return;
                }
            }
        }

        private static void InvokeMappingTableEntriesCreateSingleBit(object entries)
        {
            var bitDynType = ResolveOpennessEnumType("BitDynamizationType");
            object singleBitValue;
            try
            {
                singleBitValue = Enum.Parse(bitDynType, "SingleBit", true);
            }
            catch
            {
                singleBitValue = Enum.Parse(bitDynType, "Singlebit", true);
            }

            foreach (var m in entries.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(m.Name, "Create", StringComparison.Ordinal))
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length != 1 || !ps[0].ParameterType.IsEnum)
                {
                    continue;
                }

                m.Invoke(entries, new[] { singleBitValue });
                return;
            }

            throw new InvalidOperationException("MappingTable.Entries.Create(SingleBit) not found.");
        }

        private static Type ResolveColorType()
        {
            var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
            if (unifiedAsm == null)
            {
                throw new InvalidOperationException("Siemens.Engineering.WinCCUnified.dll not found.");
            }

            var preferredNames = new[]
            {
                "Siemens.Engineering.HmiUnified.UI.Color",
                "Siemens.Engineering.HmiUnified.UI.Base.Color",
                "Siemens.Engineering.HmiUnified.UI.Shapes.Color"
            };

            foreach (var fullName in preferredNames)
            {
                var t = unifiedAsm.GetType(fullName, false, false);
                if (t != null)
                {
                    return t;
                }
            }

            foreach (var t in unifiedAsm.GetExportedTypes())
            {
                if (string.Equals(t.Name, "Color", StringComparison.Ordinal)
                    && t.Namespace != null
                    && t.Namespace.IndexOf("HmiUnified", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return t;
                }
            }

            return typeof(System.Drawing.Color);
        }

        private static Type ResolveOpennessEnumType(string enumName)
        {
            var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
            if (unifiedAsm == null)
            {
                throw new InvalidOperationException("Siemens.Engineering.WinCCUnified.dll not found.");
            }

            var candidates = new[]
            {
                "Siemens.Engineering.HmiUnified.UI.Dynamization.Tag." + enumName,
                "Siemens.Engineering.HmiUnified.UI.Dynamization." + enumName
            };

            foreach (var fullName in candidates)
            {
                var t = unifiedAsm.GetType(fullName, false, false);
                if (t != null && t.IsEnum)
                {
                    return t;
                }
            }

            foreach (var t in unifiedAsm.GetTypes())
            {
                if (t.IsEnum && string.Equals(t.Name, enumName, StringComparison.Ordinal))
                {
                    return t;
                }
            }

            throw new InvalidOperationException("Openness enum not found: " + enumName);
        }

        private static int GetCompositionCount(object composition)
        {
            if (composition == null)
            {
                return 0;
            }

            var countProp = composition.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
            if (countProp != null)
            {
                return Convert.ToInt32(countProp.GetValue(composition, null), System.Globalization.CultureInfo.InvariantCulture);
            }

            var n = 0;
            foreach (var _ in EnumerateComposition(composition))
            {
                n++;
            }

            return n;
        }

        private static object GetCompositionItem(object composition, int index)
        {
            var indexer = composition.GetType().GetProperty("Item", BindingFlags.Instance | BindingFlags.Public);
            if (indexer != null)
            {
                return indexer.GetValue(composition, new object[] { index });
            }

            var i = 0;
            foreach (var item in EnumerateComposition(composition))
            {
                if (i == index)
                {
                    return item;
                }

                i++;
            }

            throw new InvalidOperationException("Composition index " + index + " out of range.");
        }

        private static void SetObjectAttributeOrPropertyValue(object o, string name, object value)
        {
            var prop = FindPropertyInHierarchy(o.GetType(), name);
            if (prop != null && prop.CanWrite)
            {
                try
                {
                    prop.SetValue(o, value, null);
                    return;
                }
                catch
                {
                    // fall through to SetAttribute
                }
            }

            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(o, "SetAttribute", out _, out var err, name, value))
            {
                throw new InvalidOperationException(
                    string.IsNullOrEmpty(err)
                        ? "Property or attribute '" + name + "' is not writable on " + o.GetType().Name + "."
                        : "Failed to set '" + name + "': " + err);
            }
        }

        private static object GetRawEngineeringMember(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            var prop = FindPropertyInHierarchy(o.GetType(), name);
            if (prop != null && prop.CanRead)
            {
                try
                {
                    return prop.GetValue(o, null);
                }
                catch
                {
                    // fall through to GetAttribute
                }
            }

            try
            {
                var getAttr = o.GetType().GetMethod(
                    "GetAttribute",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                if (getAttr != null)
                {
                    return getAttr.Invoke(o, new object[] { name });
                }
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is AmbiguousMatchException)
            {
                // The object has no such attribute; the caller treats null as missing.
            }

            return null;
        }

        private static object GetEngineeringMember(object o, string name)
        {
            var direct = TryReadPropertyOrAttribute(o, name);
            if (direct != null && !IsMissingEngineeringMember(direct))
            {
                return direct;
            }

            try
            {
                var getAttr = o.GetType().GetMethod(
                    "GetAttribute",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                if (getAttr != null)
                {
                    var attr = getAttr.Invoke(o, new object[] { name });
                    if (!IsMissingEngineeringMember(attr))
                    {
                        return attr;
                    }
                }
            }
            catch
            {
                // fall through
            }

            return GetProperty(o, name);
        }

        private static bool IsMissingEngineeringMember(object value)
        {
            if (value == null)
            {
                return true;
            }

            if (value is string s)
            {
                return string.IsNullOrWhiteSpace(s);
            }

            return false;
        }

        private static void TrySetOptionalBoolProperty(object o, string name, bool value)
        {
            var prop = FindPropertyInHierarchy(o.GetType(), name);
            if (prop != null && prop.CanWrite && prop.PropertyType == typeof(bool))
            {
                try
                {
                    prop.SetValue(o, value, null);
                    return;
                }
                catch
                {
                    // fall through
                }
            }

            try
            {
                TiaOpennessProjectOperations.TryInvokeAnyCatching(o, "SetAttribute", out _, out _, name, value);
            }
            catch
            {
                // optional
            }
        }

        private static void BindPressedStateTag(object screenItem, object hmiTag)
        {
            var parts = GetProperty(screenItem, "PressedStateTags");
            if (parts == null)
            {
                throw new InvalidOperationException("Screen item has no PressedStateTags composition.");
            }

            object part = null;
            foreach (var existing in EnumerateComposition(parts))
            {
                part = existing;
                break;
            }

            if (part == null)
            {
                var createM = parts.GetType().GetMethod("Create", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (createM == null)
                {
                    throw new InvalidOperationException("PressedStateTags.Create() not found.");
                }

                part = createM.Invoke(parts, null);
            }

            SetTagReferenceOnObject(part, hmiTag);
        }

        private static void SetTagReferenceOnObject(object target, object hmiTag)
        {
            var tagProp = FindPropertyInHierarchy(target.GetType(), "Tag");
            if (hmiTag is HmiTagMemberReference member)
            {
                // A member of a structured tag is referenced by its path text.
                if (tagProp != null && tagProp.CanWrite && tagProp.PropertyType == typeof(string))
                {
                    tagProp.SetValue(target, member.Name, null);
                    return;
                }

                if (!TrySetAttributeWithInfos(target, "Tag", member.Name, out var error))
                {
                    throw new InvalidOperationException("Failed to set Tag '" + member.Name + "' on " + target.GetType().Name + ": " + error);
                }

                return;
            }

            if (tagProp != null && tagProp.CanWrite)
            {
                try
                {
                    tagProp.SetValue(target, hmiTag, null);
                    return;
                }
                catch
                {
                    // fall through
                }
            }

            if (!TrySetAttributeWithInfos(
                target,
                "Tag",
                TiaOpennessProjectOperations.GetStringProperty(hmiTag, "Name"),
                out _))
            {
                throw new InvalidOperationException("Failed to set Tag reference on " + target.GetType().Name + ".");
            }
        }

        private static object InvokeEventHandlerCreate(object eventHandlers, string eventTypeName)
        {
            var normalizedEventType = NormalizeEventTypeName(eventTypeName);
            foreach (var m in eventHandlers.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(m.Name, "Create", StringComparison.Ordinal))
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length != 1 || !ps[0].ParameterType.IsEnum)
                {
                    continue;
                }

                object enumValue;
                try
                {
                    enumValue = Enum.Parse(ps[0].ParameterType, normalizedEventType, true);
                }
                catch
                {
                    var valid = string.Join(", ", Enum.GetNames(ps[0].ParameterType));
                    throw new ArgumentException(
                        "Unknown eventType '" + eventTypeName + "' for " + eventHandlers.GetType().Name
                        + ". Valid values: " + valid
                        + ". Common aliases: Click->Tapped, Press->Down, Release->Up."
                        + (eventHandlers.GetType().Name.StartsWith("HmiFaceplateContainer", StringComparison.Ordinal)
                            ? " Events defined in the faceplate type cannot be created through Openness V21 (live-tested: the "
                              + "typed Create accepts only Activated and Deactivated, and IEngineeringComposition.Create rejects "
                              + "EventType as string and CustomEventType); configure them in the TIA Portal editor."
                            : string.Empty));
                }

                return m.Invoke(eventHandlers, new[] { enumValue });
            }

            // Custom widget and custom web control containers (HmiCustomWidgetContainerEventHandlerComposition,
            // HmiCustomWebControlContainerEventHandlerComposition) take the event name as string; the valid names
            // come from GetValidEnumValues of the composition.
            var createByName = eventHandlers.GetType().GetMethod(
                "Create", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            if (createByName != null)
            {
                var validNames = (eventHandlers.GetType()
                        .GetMethod("GetValidEnumValues", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)
                        ?.Invoke(eventHandlers, null) as System.Collections.IEnumerable)
                    ?.Cast<object>()
                    .Select(v => v?.ToString())
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .ToList();
                var resolved = ResolveEventTypeName(eventTypeName, validNames);
                if (resolved == null)
                {
                    throw new ArgumentException(
                        "Unknown eventType '" + eventTypeName + "' for " + eventHandlers.GetType().Name
                        + ". Valid values: " + string.Join(", ", validNames) + ".");
                }

                return createByName.Invoke(eventHandlers, new object[] { resolved });
            }

            throw new InvalidOperationException(
                "EventHandlers.Create(enum) or Create(string) not found on " + eventHandlers.GetType().Name + ".");
        }

        /// <summary>
        /// Matches a requested event name against the names a string-keyed handler composition accepts
        /// (GetValidEnumValues): exact name first, then the Click/Press/Release aliases. Returns the valid name as TIA
        /// spells it, the trimmed request when no list is available, or null when the list does not contain it.
        /// </summary>
        internal static string ResolveEventTypeName(string eventTypeName, IList<string> validNames)
        {
            var trimmed = (eventTypeName ?? string.Empty).Trim();
            if (validNames == null || validNames.Count == 0)
            {
                return trimmed.Length == 0 ? null : trimmed;
            }

            foreach (var candidate in new[] { trimmed, NormalizeEventTypeName(trimmed) })
            {
                var match = validNames.FirstOrDefault(v => string.Equals(v, candidate, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static string NormalizeEventTypeName(string eventTypeName)
        {
            if (string.IsNullOrWhiteSpace(eventTypeName))
            {
                return eventTypeName;
            }

            var trimmed = eventTypeName.Trim();
            switch (trimmed.ToLowerInvariant())
            {
                case "click":
                    return "Tapped";
                case "press":
                    return "Down";
                case "release":
                    return "Up";
                default:
                    return trimmed;
            }
        }

        private static bool TagSupportsAttribute(object tag, string attributeName)
        {
            return GetAttributeInfoEntries(tag)
                .Any(x => string.Equals(x.Name, attributeName, StringComparison.OrdinalIgnoreCase));
        }

        private static Exception WrapHmiYamlTagTransferException(TargetInvocationException ex, bool export)
        {
            var inner = ex.InnerException?.Message ?? ex.Message;
            if (inner.IndexOf("future versions", StringComparison.OrdinalIgnoreCase) >= 0
                || inner.IndexOf("YAML", StringComparison.OrdinalIgnoreCase) >= 0
                || inner.IndexOf("Yaml", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var operation = export ? "exportXml" : "importXml";
                return new InvalidOperationException(
                    "Openness YAML tag "
                    + (export ? "export" : "import")
                    + " is not available for Unified HMI in this TIA version. Use TiaHmiUnified("
                    + operation
                    + ", tagTable) with exportDir/importDir instead. Original: "
                    + inner,
                    ex);
            }

            return ex;
        }

        private static object CoerceTagAttributeValue(object tag, string attributeName, string value)
        {
            if (attributeName.IndexOf("StartValue", StringComparison.OrdinalIgnoreCase) >= 0
                || attributeName.IndexOf("EndValue", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(attributeName, "InitialValue", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                {
                    return intVal;
                }

                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal))
                {
                    return doubleVal;
                }
            }

            var targetType = ResolveEngineeringAttributeType(tag, attributeName);
            if (targetType != null && targetType != typeof(string))
            {
                try
                {
                    return CoerceStringToPropertyType(targetType, value);
                }
                catch
                {
                    // fall through
                }
            }

            return value;
        }

        private static void TrySetEventHandlerScript(object handler, string script)
        {
            if (handler == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(script))
            {
                return;
            }

            object scriptObj = GetEngineeringAttributeObject(handler, "Script");
            if (scriptObj == null || IsMissingEngineeringMember(scriptObj))
            {
                scriptObj = GetRawEngineeringMember(handler, "Script");
            }

            if (scriptObj != null && !IsMissingEngineeringMember(scriptObj) && IsNestedEngineeringObject(scriptObj))
            {
                foreach (var attrName in new[] { ScriptFieldCode, "SourceCode", "Code", "Text", "Content", "Script" })
                {
                    if (TrySetAttributeWithInfos(scriptObj, attrName, script, out _))
                    {
                        return;
                    }
                }

                try
                {
                    var scriptXml = new XElement(
                        "Script",
                        new XElement("SourceCode", script));
                    ImportEngineeringObjectXml(
                        scriptXml,
                        scriptObj,
                        new HmiUnifiedXmlImportContext { TolerantImport = true },
                        null);
                    return;
                }
                catch
                {
                    // fall through to legacy paths
                }
            }

            var scriptProp = FindPropertyInHierarchy(handler.GetType(), "Script");
            if (scriptProp != null && scriptProp.CanWrite && scriptProp.PropertyType == typeof(string))
            {
                scriptProp.SetValue(handler, script, null);
                return;
            }

            if (TrySetAttributeWithInfos(handler, "Script", script, out _))
            {
                return;
            }

            if (scriptProp != null && scriptProp.CanRead)
            {
                var scriptFromProp = scriptProp.GetValue(handler, null);
                if (scriptFromProp != null)
                {
                    if (TrySetAttributeWithInfos(scriptFromProp, "SourceCode", script, out _)
                        || TrySetAttributeWithInfos(scriptFromProp, "Code", script, out _)
                        || TrySetAttributeWithInfos(scriptFromProp, "Text", script, out _))
                    {
                        return;
                    }
                }
            }

            throw new InvalidOperationException(
                "Could not assign event script on " + handler.GetType().Name + " (try configuring Script in TIA if this persists).");
        }

        private static Type ResolveOpennessType(string fullName)
        {
            var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
            var t = unifiedAsm?.GetType(fullName, false, false);
            if (t == null)
            {
                throw new InvalidOperationException("Openness type not found: " + fullName);
            }

            return t;
        }

        private static IEnumerable EnumerateComposition(object composition)
        {
            if (composition is IEnumerable en)
            {
                foreach (var item in en)
                {
                    if (item != null)
                    {
                        yield return item;
                    }
                }
            }
        }

        private static object ResolveTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string tagTable,
            string forMethod)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod);
            object tag;
            if (!string.IsNullOrWhiteSpace(tagTable))
            {
                var table = FindTagTable(hmi, tagTable);
                if (table == null)
                {
                    throw new InvalidOperationException("Tag table not found: " + tagTable.Trim());
                }

                tag = InvokeFind(GetProperty(table, "Tags"), name.Trim());
            }
            else
            {
                tag = InvokeFind(GetProperty(hmi, "Tags"), name.Trim());
            }

            if (tag == null)
            {
                throw new InvalidOperationException("Tag not found: " + name.Trim());
            }

            return tag;
        }

        private static Type ResolveHmiSoftwareType(Assembly primaryAssembly, object contextObject)
        {
            var t = TiaOpennessDeviceOperations.ResolveHmiSoftwareOpennessType(primaryAssembly);
            if (t != null)
            {
                return t;
            }

            if (contextObject != null)
            {
                var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
                t = unifiedAsm?.GetType(HmiSoftwareTypeName, false, false);
            }

            return t;
        }

        private static Type ResolveScreenItemType(string itemType)
        {
            if (string.IsNullOrWhiteSpace(itemType))
            {
                throw new ArgumentException("itemType is required.");
            }

            var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
            if (unifiedAsm == null)
            {
                throw new InvalidOperationException("Siemens.Engineering.WinCCUnified.dll not found.");
            }

            if (itemType.Contains("."))
            {
                var full = unifiedAsm.GetType(itemType.Trim(), false, false);
                if (full != null)
                {
                    return full;
                }
            }

            var shortName = itemType.Trim();
            foreach (var prefix in ScreenItemTypePrefixCandidates)
            {
                var t = unifiedAsm.GetType(prefix + shortName, false, false);
                if (t != null && !t.IsAbstract)
                {
                    return t;
                }
            }

            throw HmiScreenItemTypeNames.UnknownType(shortName, HmiScreenItemTypeNames.FromAssembly(unifiedAsm));
        }

        // ------------------------------------------------------------------
        // Reflection helpers
        // ------------------------------------------------------------------

        private static object ListNamedComposition(object composition, string nameFilter, Func<object, object> map)
        {
            var items = new List<object>();
            if (composition is IEnumerable seq)
            {
                foreach (var o in seq)
                {
                    if (o == null)
                    {
                        continue;
                    }

                    var n = TiaOpennessProjectOperations.GetStringProperty(o, "Name");
                    if (!string.IsNullOrWhiteSpace(nameFilter)
                        && (n == null || n.IndexOf(nameFilter.Trim(), StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        continue;
                    }

                    items.Add(map(o));
                }
            }

            return new { count = items.Count, items };
        }

        private static Dictionary<string, object> ReadObjectProperties(object o, IEnumerable<string> names)
        {
            var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names)
            {
                dict[name] = TryReadPropertyOrAttribute(o, name);
            }

            return dict;
        }

        private static object TryReadPropertyOrAttribute(object o, string name)
        {
            try
            {
                var p = FindPublicProperty(o.GetType(), name);
                if (p != null && p.CanRead)
                {
                    var v = p.GetValue(o, null);
                    return CoerceValue(v);
                }
            }
            catch
            {
                // fall through to GetAttribute
            }

            try
            {
                var getAttr = o.GetType().GetMethod(
                    "GetAttribute",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                if (getAttr != null)
                {
                    return CoerceValue(getAttr.Invoke(o, new object[] { name }));
                }
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is AmbiguousMatchException)
            {
                // The object has no such attribute; the caller treats null as missing.
            }

            return null;
        }

        private static object TryGetOpennessAttributeObject(object obj, string name)
        {
            var attr = GetEngineeringAttributeObject(obj, name);
            if (attr != null && !IsMissingEngineeringMember(attr))
            {
                return attr;
            }

            try
            {
                var property = FindPublicProperty(obj.GetType(), name);
                if (property != null && property.CanRead)
                {
                    var value = property.GetValue(obj, null);
                    if (value != null && !IsMissingEngineeringMember(value))
                    {
                        return value;
                    }
                }
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is AmbiguousMatchException)
            {
                // The property cannot be read on this object; fall back below.
            }

            if (string.Equals(name, "ValueConverter", StringComparison.Ordinal))
            {
                var valueConverter = GetRawEngineeringMember(obj, "ValueConverter");
                if (valueConverter != null && !IsMissingEngineeringMember(valueConverter))
                {
                    return valueConverter;
                }
            }

            return null;
        }

        private static object GetEngineeringAttributeObject(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            try
            {
                var getAttr = o.GetType().GetMethod(
                    "GetAttribute",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                if (getAttr != null)
                {
                    return getAttr.Invoke(o, new object[] { name });
                }
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is AmbiguousMatchException)
            {
                // The object has no such attribute; the caller treats null as missing.
            }

            return null;
        }

        private static void SetObjectAttributeOrProperty(object o, string name, string value)
        {
            var prop = FindPropertyInHierarchy(o.GetType(), name);
            string propertyError = null;
            if (prop != null && prop.CanWrite)
            {
                RequireDefinedEnumName(prop.PropertyType, name, value);
                try
                {
                    var targetType = prop.PropertyType == typeof(object) ? RuntimeTypeOfCurrentValue(o, prop) : prop.PropertyType;
                    prop.SetValue(o, CoerceStringToPropertyType(targetType, value), null);
                    return;
                }
                catch (Exception ex)
                {
                    // Fall through to SetAttribute; keep the property error, it is the meaningful one when the
                    // attribute route fails as well (SetAttribute then only reports the string argument type).
                    propertyError = (ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex).Message;
                }
            }

            if (TrySetAttributeWithInfos(o, name, value, out var attrError))
            {
                return;
            }

            if (prop == null)
            {
                var known = KnownMemberNames(o);
                if (known.Count > 0 && !known.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    var similar = SimilarNames(name, known, 5);
                    throw new ArgumentException(
                        "Unknown property '" + name + "' on " + o.GetType().Name + "."
                        + (similar.Count > 0 ? " Similar: " + string.Join(", ", similar) + "." : string.Empty)
                        + CenterPlacementHint(o, name, known)
                        + UnknownPropertyGuidance(o));
                }
            }

            var error = propertyError ?? attrError;
            if (error != null && error.TrimEnd().EndsWith("'.", StringComparison.Ordinal) && error.StartsWith("Error when calling method", StringComparison.Ordinal))
            {
                // TIA sometimes rejects a set without a reason, typically a field that another setting disables.
                error += " TIA gave no reason; the field is probably disabled until a related setting is enabled "
                    + "(e.g. EnableLockAfterNumberOfAttempts before MaxLoginErrors).";
            }

            throw new InvalidOperationException(
                string.IsNullOrEmpty(error)
                    ? "Property or attribute '" + name + "' is not writable on this object."
                    : "Failed to set '" + name + "': " + error);
        }

        /// <summary>
        /// Circles, ellipses and their segments and arcs have no Left/Top/Width/Height: they are placed by their center
        /// (live: Left and Top failed on HmiCircleSegment with "Unknown property").
        /// </summary>
        internal static string CenterPlacementHint(object o, string name, ICollection<string> known)
        {
            var layout = new[] { "Left", "Top", "Width", "Height" };
            if (!layout.Contains(name, StringComparer.OrdinalIgnoreCase) || !known.Contains("CenterX", StringComparer.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var size = new[] { "Radius", "RadiusX", "RadiusY" }.Where(r => known.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
            return " " + o.GetType().Name + " is placed by its center: CenterX, CenterY"
                + (size.Count > 0 ? "; size: " + string.Join(", ", size) : string.Empty) + ".";
        }

        /// <summary>Where the valid names of <paramref name="o"/> are listed: screen items have itemGet / partGet, alarms and
        /// other objects the get operation of their objectKind.</summary>
        internal static string UnknownPropertyGuidance(object o)
        {
            var ns = o?.GetType().Namespace ?? string.Empty;
            if (ns.IndexOf(".HmiUnified.UI", StringComparison.Ordinal) >= 0)
            {
                return " Nested parts use a dotted path (e.g. StraightScale.EndValue); all names: itemGet with detail full, or partGet.";
            }

            if (ns.IndexOf(".HmiUnified.HmiAlarm", StringComparison.Ordinal) >= 0)
            {
                return " All names: TiaHmiUnified(get) with this objectKind (includeTexts true adds EventText, EventText1-9, InfoText); "
                    + "parameters: AlarmParameterTags, AlarmParameterTags[0..9] or AlarmParameterTag1..10.";
            }

            return " All names: TiaHmiUnified(get) with this objectKind; nested parts (tags, connections): partGet.";
        }

        /// <summary>Names agents guessed in live sessions mapped to the Openness member they meant.</summary>
        private static readonly Dictionary<string, string> MemberNameAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Mode"] = "IOFieldType",
            ["FieldType"] = "IOFieldType",
            ["Value"] = "ProcessValue",
            ["Tag"] = "ProcessValue",
            ["Color"] = "BackColor",
            ["BackgroundColor"] = "BackColor",
            ["Caption"] = "Text"
        };

        /// <summary>Public property names (type hierarchy) and Openness attribute names of an object.</summary>
        internal static List<string> KnownMemberNames(object o)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    if (p.GetIndexParameters().Length == 0 && p.Name != "Parent")
                    {
                        names.Add(p.Name);
                    }
                }
            }

            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(o, "GetAttributeInfos", out var infos, out _) && infos is IEnumerable list)
            {
                foreach (var info in list)
                {
                    var infoName = info == null ? null : TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                    if (!string.IsNullOrEmpty(infoName))
                    {
                        names.Add(infoName);
                    }
                }
            }

            return names.OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Candidates for a mistyped or guessed member name: substring matches first, then the smallest edit distance
        /// relative to the length; known guesses (<see cref="MemberNameAliases"/>) are listed first.
        /// </summary>
        internal static List<string> SimilarNames(string name, IEnumerable<string> candidates, int max)
        {
            var key = (name ?? string.Empty).Trim();
            if (key.Length == 0)
            {
                return new List<string>();
            }

            return candidates
                .Select(c => new
                {
                    Name = c,
                    Score = c.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 || key.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0
                        ? 0.0
                        : (double)EditDistance(key.ToUpperInvariant(), c.ToUpperInvariant()) / Math.Max(key.Length, c.Length)
                })
                .Where(x => x.Score <= 0.5
                    || (MemberNameAliases.TryGetValue(key, out var alias) && string.Equals(alias, x.Name, StringComparison.OrdinalIgnoreCase)))
                .Select(x => MemberNameAliases.TryGetValue(key, out var preferred) && string.Equals(preferred, x.Name, StringComparison.OrdinalIgnoreCase)
                    ? new { x.Name, Score = -1.0 }
                    : x)
                .OrderBy(x => x.Score)
                .ThenBy(x => x.Name.Length)
                .Take(max)
                .Select(x => x.Name)
                .ToList();
        }

        private static int EditDistance(string a, string b)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++)
            {
                previous[j] = j;
            }

            for (var i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                }

                var swap = previous;
                previous = current;
                current = swap;
            }

            return previous[b.Length];
        }

        /// <summary>
        /// Properties typed object (e.g. HmiAnalogAlarm.ConditionValue) reject a string; use the runtime type of the
        /// current scalar value instead (string when there is none). A string list (Trigger.Tags is declared object and
        /// holds a List&lt;string&gt;) is set as a list.
        /// </summary>
        private static Type RuntimeTypeOfCurrentValue(object o, PropertyInfo prop)
        {
            object current;
            try
            {
                current = prop.GetValue(o, null);
            }
            catch (TargetInvocationException)
            {
                return typeof(string);
            }

            if (HmiUnifiedXmlFormat.IsStringList(current))
            {
                return typeof(List<string>);
            }

            return current != null && (current.GetType().IsPrimitive || current is decimal || current is DateTime || current is TimeSpan)
                ? current.GetType()
                : typeof(string);
        }

        /// <summary>
        /// Rejects a value that names no member of an enum property (e.g. HmiBackupMode) with the valid names;
        /// otherwise the SetAttribute fallback would only report an invalid argument type.
        /// </summary>
        internal static void RequireDefinedEnumName(Type propertyType, string name, string value)
        {
            var enumType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (!enumType.IsEnum)
            {
                return;
            }

            var trimmed = (value ?? string.Empty).Trim();
            var isKnown = trimmed.Split(',')
                .Select(part => part.Trim())
                .All(part => part.Length > 0
                    && (Enum.GetNames(enumType).Any(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase))
                        || long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)));
            if (!isKnown)
            {
                throw new ArgumentException(
                    "Invalid value '" + value + "' for " + name + " (" + enumType.Name + "). Valid values: "
                    + string.Join(", ", Enum.GetNames(enumType)) + ".");
            }
        }

        private static PropertyInfo FindPropertyInHierarchy(Type type, string name)
        {
            return FindPublicProperty(type, name);
        }

        /// <summary>
        /// Public instance property by name, taken from the most derived type that declares it. Type.GetProperty throws
        /// AmbiguousMatchException when a type redeclares an inherited property (HmiSlider, HmiToggleSwitch,
        /// HmiCircleSegment and HmiEllipseSegment redeclare EventHandlers in V21).
        /// </summary>
        internal static PropertyInfo FindPublicProperty(Type type, string name, bool ignoreCase = false)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (var t = type; t != null; t = t.BaseType)
            {
                var declared = t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(p => string.Equals(p.Name, name, comparison) && p.GetIndexParameters().Length == 0);
                if (declared != null)
                {
                    return declared;
                }
            }

            return null;
        }

        private static bool TrySetAttributeWithInfos(object o, string name, string value, out string error)
        {
            error = null;
            var setAttr = o.GetType().GetMethod(
                "SetAttribute",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(object) },
                null);
            if (setAttr == null)
            {
                return false;
            }

            object attrValue = value;
            var infosM = o.GetType().GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (infosM != null)
            {
                try
                {
                    var infosEnum = infosM.Invoke(o, null) as IEnumerable;
                    if (infosEnum != null)
                    {
                        foreach (var info in infosEnum)
                        {
                            if (info == null)
                            {
                                continue;
                            }

                            var infoName = TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                            if (!string.Equals(infoName, name, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            if (IsAttributeInfoWritable(info) == false)
                            {
                                error = "attribute '" + name + "' is read-only (GetAttributeInfos AccessMode has no Write)";
                                return false;
                            }

                            var t = AttributeInfoValueType(info);
                            if (t != null && t != typeof(object))
                            {
                                attrValue = CoerceStringToPropertyType(t, value);
                            }

                            break;
                        }
                    }
                }
                catch
                {
                    // use raw string value
                }
            }

            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(o, "SetAttribute", out _, out var invokeErr, name, attrValue))
            {
                return true;
            }

            error = string.IsNullOrEmpty(invokeErr) ? "SetAttribute failed" : invokeErr;
            return false;
        }

        internal static object CoerceStringToPropertyType(Type targetType, string value)
        {
            if (targetType == typeof(string))
            {
                return value;
            }

            if (targetType == typeof(bool) || targetType == typeof(bool?))
            {
                return bool.Parse(value);
            }

            if (targetType.IsEnum)
            {
                return Enum.Parse(targetType, value, true);
            }

            if (targetType == typeof(int) || targetType == typeof(int?))
            {
                return int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(long) || targetType == typeof(long?))
            {
                return long.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(double) || targetType == typeof(double?))
            {
                return double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(float) || targetType == typeof(float?))
            {
                return float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(decimal) || targetType == typeof(decimal?))
            {
                return decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(uint) || targetType == typeof(uint?))
            {
                return uint.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(short) || targetType == typeof(short?))
            {
                return short.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(ushort) || targetType == typeof(ushort?))
            {
                return ushort.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(byte) || targetType == typeof(byte?))
            {
                return byte.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(TimeSpan) || targetType == typeof(TimeSpan?))
            {
                return TimeSpan.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (targetType == typeof(DateTime) || targetType == typeof(DateTime?))
            {
                return DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            }

            if (string.Equals(targetType.Name, "Color", StringComparison.Ordinal))
            {
                return HmiUnifiedXmlFormat.ParseColorHex(value, targetType);
            }

            if (typeof(IEnumerable<string>).IsAssignableFrom(targetType))
            {
                // E.g. Trigger.Tags of a script dynamization (feature request ScriptTriggerTags).
                var list = HmiUnifiedXmlFormat.ParseStringList(value);
                return targetType.IsArray ? (object)list.ToArray() : list;
            }

            return value;
        }

        private static object CoerceValue(object v)
        {
            if (v == null)
            {
                return null;
            }

            if (v is Enum e)
            {
                return e.ToString();
            }

            if (v is string || v.GetType().IsPrimitive || v is decimal)
            {
                return v;
            }

            // Openness proxy objects (MultilingualText, parts, tag refs) must be resolved on the STA
            // thread; returning them raw makes JSON serialization fail with a cross-thread error.
            if (string.Equals(v.GetType().Name, "MultilingualText", StringComparison.Ordinal))
            {
                return ReadMultilingualTextAsDictionary(v);
            }

            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Reads all language items of a MultilingualText as culture → raw text (formatted XML included).</summary>
        private static Dictionary<string, object> ReadMultilingualTextAsDictionary(object multilingualText)
        {
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var items = GetProperty(multilingualText, "Items");
            if (items == null)
            {
                return result;
            }

            foreach (var item in EnumerateComposition(items))
            {
                string cultureName = null;
                var lang = GetProperty(item, "Language");
                if (lang != null)
                {
                    var culture = GetProperty(lang, "Culture") as CultureInfo;
                    cultureName = culture?.Name;
                }

                var text = TryReadMultilingualTextItemRawText(item);
                result[cultureName ?? ("item" + result.Count)] = text;
            }

            return result;
        }

        private static string TryGetTagTableName(object hmi, object tag)
        {
            // HmiTag.TagTableName; Parent is HmiSoftware for tags enumerated from HmiSoftware.Tags.
            if (TryReadPropertyOrAttribute(tag, "TagTableName") is string tableName && tableName.Length > 0)
            {
                return tableName;
            }

            try
            {
                var parent = GetProperty(tag, "Parent");
                return TiaOpennessProjectOperations.GetStringProperty(parent, "Name");
            }
            catch
            {
                return null;
            }
        }

        private static object InvokeCreate(object composition, string name)
        {
            if (composition == null)
            {
                throw new InvalidOperationException("Composition not found on HmiSoftware.");
            }

            var m = composition.GetType().GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Create(string) not found on " + composition.GetType().Name);
            }

            return m.Invoke(composition, new object[] { name });
        }

        private static object InvokeCreateTwoArg(object composition, string name, string second)
        {
            var m = composition.GetType().GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(string) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Create(string,string) not found on " + composition.GetType().Name);
            }

            return m.Invoke(composition, new object[] { name, second });
        }

        /// <summary>Create&lt;T&gt;(name, containedTypeValue): faceplate containers and custom controls with their type.</summary>
        private static object InvokeGenericCreate(object composition, Type itemType, string name, string containedType)
        {
            var m = composition.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "Create"
                        && x.IsGenericMethodDefinition
                        && x.GetParameters().Length == 2
                        && x.GetParameters().All(p => p.ParameterType == typeof(string)));
            if (m == null)
            {
                throw new InvalidOperationException("Create<T>(string, string) not found on " + composition.GetType().Name + ".");
            }

            return m.MakeGenericMethod(itemType).Invoke(composition, new object[] { name, containedType });
        }

        private static object InvokeGenericCreate(object composition, Type itemType, string name)
        {
            var m = composition.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "Create"
                        && x.IsGenericMethodDefinition
                        && x.GetParameters().Length == 1
                        && x.GetParameters()[0].ParameterType == typeof(string));
            if (m == null)
            {
                throw new InvalidOperationException("Create<T>(string) not found on screen items composition.");
            }

            return m.MakeGenericMethod(itemType).Invoke(composition, new object[] { name });
        }

        private static object InvokeFind(object composition, string name)
        {
            if (composition == null)
            {
                return null;
            }

            var m = composition.GetType().GetMethod(
                "Find",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            return m?.Invoke(composition, new object[] { name });
        }

        private static void InvokeDelete(object target, string notFoundMessage)
        {
            if (target == null)
            {
                throw new InvalidOperationException(notFoundMessage);
            }

            var m = target.GetType().GetMethod("Delete", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null)
            {
                throw new InvalidOperationException("Delete() not found on " + target.GetType().Name);
            }

            m.Invoke(target, null);
        }

        private static object InvokeExportOneArg(object composition, DirectoryInfo dir)
        {
            var m = composition.GetType().GetMethod(
                "Export",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(DirectoryInfo) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Export(DirectoryInfo) not found on tags composition.");
            }

            return m.Invoke(composition, new object[] { dir });
        }

        private static object InvokeExportTwoArg(object composition, DirectoryInfo dir, string name)
        {
            var m = composition.GetType().GetMethod(
                "Export",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(DirectoryInfo), typeof(string) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Export(DirectoryInfo,string) not found on tags composition.");
            }

            return m.Invoke(composition, new object[] { dir, name });
        }

        private static bool InvokeImportOneArg(object composition, DirectoryInfo dir)
        {
            var m = composition.GetType().GetMethod(
                "Import",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(DirectoryInfo) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Import(DirectoryInfo) not found on tags composition.");
            }

            return (bool)m.Invoke(composition, new object[] { dir });
        }

        private static bool InvokeImportTwoArg(object composition, DirectoryInfo dir, string name)
        {
            var m = composition.GetType().GetMethod(
                "Import",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(DirectoryInfo), typeof(string) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Import(DirectoryInfo,string) not found on tags composition.");
            }

            return (bool)m.Invoke(composition, new object[] { dir, name });
        }

        private static string[] DescribeExportFiles(object exportResult)
        {
            if (exportResult is IEnumerable files)
            {
                return files.Cast<object>()
                    .Select(
                        f =>
                        {
                            if (f is FileInfo fi)
                            {
                                return fi.FullName;
                            }

                            return f?.ToString();
                        })
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToArray();
            }

            return Array.Empty<string>();
        }

        private static object GetProperty(object o, string name)
        {
            return o == null ? null : FindPublicProperty(o.GetType(), name)?.GetValue(o, null);
        }

        private static object WalkDeviceItemTree(object root, Func<object, object> tryGet)
        {
            if (root == null)
            {
                return null;
            }

            var direct = tryGet(root);
            if (direct != null)
            {
                return direct;
            }

            if (!(GetProperty(root, "DeviceItems") is IEnumerable items))
            {
                return null;
            }

            foreach (var item in items)
            {
                if (item == null)
                {
                    continue;
                }

                var found = WalkDeviceItemTree(item, tryGet);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static void RequireName(string name, string forMethod)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for " + forMethod + ".");
            }
        }

        private static void RequireDirectory(string dir, string argName, string forMethod)
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                throw new ArgumentException("args." + argName + " is required for " + forMethod + ".");
            }
        }
    }
}
