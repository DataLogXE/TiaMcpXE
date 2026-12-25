// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Generic access to the nested parts and compositions below a WinCC Unified screen, screen item, HMI tag or
    /// connection (e.g. trend areas, value axes, help lines, selection items, polyline points, pressed state tags,
    /// faceplate and custom control interfaces, tag members and thresholds, connection driver properties), plus
    /// script dynamizations and screen resizing.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string ScriptDynamizationTypeName = "Siemens.Engineering.HmiUnified.UI.Dynamization.Script.ScriptDynamization";
        private const string ScriptTriggerTypeName = "Siemens.Engineering.HmiUnified.UI.Dynamization.Script.TriggerType";

        /// <summary>Root object of a part path: a screen (or one of its items), an HMI tag, or a connection.</summary>
        public static object ResolvePartRoot(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string screenName,
            string name,
            string tagTable,
            string method)
        {
            switch (objectKind)
            {
                case "screen":
                    RequireName(screenName, method);
                    return string.IsNullOrWhiteSpace(name)
                        ? ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, method)
                        : ResolveScreenItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, name, method);
                case "tag":
                    RequireName(name, method);
                    return ResolveTag(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, tagTable, method);
                case "connection":
                    return ResolveConnection(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, method);
                default:
                    throw new ArgumentException("Parts are available for objectKind screen, tag and connection, not '" + objectKind + "'.");
            }
        }

        /// <summary>
        /// Object or composition at <paramref name="partPath"/> below <paramref name="root"/>: segments are separated by
        /// '/'; on an object a segment names a property (e.g. TrendAreas, Interface, DriverProperties), on a composition
        /// it selects an element by name (Find or Name/PropertyName match) or by index (#0).
        /// </summary>
        internal static object WalkPartPath(object root, string partPath)
        {
            var current = root;
            var walked = new List<string>();
            foreach (var segment in SplitPartPath(partPath))
            {
                if (IsPartComposition(current))
                {
                    current = SelectCompositionElement(current, segment)
                        ?? throw new InvalidOperationException(
                            "No element '" + segment + "' in " + DescribePath(walked) + ". Use partGet on that path for the elements; an element without a unique name is addressed by its index as #0.");
                }
                else
                {
                    var property = FindPublicProperty(current.GetType(), segment, ignoreCase: true);
                    if (property == null || !property.CanRead)
                    {
                        throw new InvalidOperationException(
                            "'" + segment + "' is not a property of " + current.GetType().Name + " at " + DescribePath(walked)
                            + ". Compositions there: " + string.Join(", ", CompositionPropertiesOf(current).Select(p => p.Name)) + ".");
                    }

                    current = property.GetValue(current, null)
                        ?? throw new InvalidOperationException("'" + segment + "' is empty at " + DescribePath(walked) + ".");
                }

                walked.Add(segment);
            }

            return current;
        }

        internal static string[] SplitPartPath(string partPath)
        {
            return (partPath ?? string.Empty).Split('/').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        }

        /// <summary>Composition element by "#index", Find(name), or a case-insensitive Name/PropertyName match.</summary>
        internal static object SelectCompositionElement(object composition, string segment)
        {
            var elements = EnumerateComposition(composition).Cast<object>().ToList();
            if (segment.StartsWith("#", StringComparison.Ordinal))
            {
                if (!int.TryParse(segment.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    throw new ArgumentException("Index segment must look like #0: '" + segment + "'.");
                }

                return index >= 0 && index < elements.Count ? elements[index] : null;
            }

            object found = null;
            try
            {
                found = InvokeFind(composition, segment);
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is InvalidOperationException || ex is ArgumentException)
            {
                // Find with another signature (e.g. an event type enum); fall back to the name scan below.
                found = null;
            }

            return found ?? elements.FirstOrDefault(e => string.Equals(PartElementName(e), segment, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsPartComposition(object value)
        {
            if (value == null || value is string)
            {
                return false;
            }

            var name = value.GetType().Name;
            return name.EndsWith("Composition", StringComparison.Ordinal) || name.EndsWith("Association", StringComparison.Ordinal);
        }

        private static string PartElementName(object element)
        {
            var name = ObjectName(element);
            if (name.Length > 0)
            {
                return name;
            }

            return TiaOpennessProjectOperations.GetStringProperty(element, "PropertyName") ?? string.Empty;
        }

        private static string DescribePath(List<string> walked)
        {
            return walked.Count == 0 ? "the root object" : "'" + string.Join("/", walked) + "'";
        }

        private static IEnumerable<PropertyInfo> CompositionPropertiesOf(object obj)
        {
            return obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0
                    && (p.PropertyType.Name.EndsWith("Composition", StringComparison.Ordinal)
                        || p.PropertyType.Name.EndsWith("Association", StringComparison.Ordinal)));
        }

        /// <summary>
        /// Reads the object or composition at partPath: an object returns its attributes, its type and its compositions
        /// with element counts; a composition returns its elements (index, name, type) and the available Create overloads.
        /// </summary>
        public static object GetPart(object root, string partPath)
        {
            var target = WalkPartPath(root, partPath);
            var path = string.Join("/", SplitPartPath(partPath));
            if (IsPartComposition(target))
            {
                var elements = EnumerateComposition(target).Cast<object>()
                    .Select((e, i) => (object)new { index = i, name = PartElementName(e), type = e.GetType().Name })
                    .ToList();
                return new
                {
                    partPath = path,
                    kind = "composition",
                    type = target.GetType().Name,
                    count = elements.Count,
                    elements,
                    create = DescribeCreateOverloads(target)
                };
            }

            var result = ReadEngineeringObject(target, new HmiAttributeReader(), 0);
            result["partPath"] = path;
            result["type"] = target.GetType().Name;
            var compositions = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var property in CompositionPropertiesOf(target))
            {
                object value;
                try
                {
                    value = property.GetValue(target, null);
                }
                catch (TargetInvocationException)
                {
                    continue;
                }

                if (value != null)
                {
                    compositions[property.Name] = GetCompositionCount(value);
                }
            }

            if (compositions.Count > 0)
            {
                result["compositions"] = compositions;
            }

            return result;
        }

        private static List<string> DescribeCreateOverloads(object composition)
        {
            return composition.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == "Create")
                .Select(m => "Create" + (m.IsGenericMethodDefinition ? "<T>" : string.Empty) + "("
                    + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.IsEnum
                        ? p.ParameterType.Name + " {" + string.Join("|", Enum.GetNames(p.ParameterType)) + "}"
                        : p.ParameterType.Name)) + ")"
                    + (m.IsGenericMethodDefinition ? ", T (partType): " + string.Join(" | ", GenericCreateTypes(composition).Select(t => t.Name)) : string.Empty))
                .ToList();
        }

        /// <summary>
        /// Types a generic Create&lt;T&gt; of <paramref name="composition"/> accepts: the concrete public types in the
        /// loaded Siemens.Engineering assemblies that derive from the element type (the indexer Item type) and satisfy the
        /// constraints of T.
        /// </summary>
        internal static List<Type> GenericCreateTypes(object composition)
        {
            var generic = composition.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Create" && m.IsGenericMethodDefinition);
            if (generic == null)
            {
                return new List<Type>();
            }

            var elementType = composition.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(p => p.Name == "Item")?.PropertyType;
            if (elementType == null || elementType == typeof(object))
            {
                return new List<Type>();
            }

            var constraints = generic.GetGenericArguments()[0].GetGenericParameterConstraints();
            var types = new List<Type>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal) || a == elementType.Assembly))
            {
                Type[] exported;
                try
                {
                    exported = assembly.GetExportedTypes();
                }
                catch (Exception ex) when (ex is ReflectionTypeLoadException || ex is NotSupportedException || ex is FileNotFoundException)
                {
                    // A dynamic or partially loadable assembly contributes no candidate types.
                    continue;
                }

                types.AddRange(exported.Where(t => t.IsClass && !t.IsAbstract && t != elementType
                    && elementType.IsAssignableFrom(t) && constraints.All(c => c.IsAssignableFrom(t))));
            }

            return types.Distinct().OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Creates an element in the composition at partPath via Create, Create(name), Create(enum value),
        /// Create(x, y) (value "x,y", e.g. polyline points), or Create&lt;partType&gt;(name) for generic compositions
        /// such as Dynamizations (partType TagDynamization, ScriptDynamization, ...), whichever matches the arguments.
        /// </summary>
        public static object CreatePart(object root, string partPath, string partName, string value, string partType = null)
        {
            var target = WalkPartPath(root, partPath);
            if (!IsPartComposition(target))
            {
                throw new ArgumentException("partPath must lead to a composition (e.g. TrendAreas or Points) for partCreate.");
            }

            if (!string.IsNullOrWhiteSpace(partType))
            {
                return CreateGenericPart(target, partPath, partName, partType.Trim());
            }

            var creates = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == "Create" && !m.IsGenericMethodDefinition)
                .ToList();
            object created = null;
            var trimmedName = (partName ?? string.Empty).Trim();
            var trimmedValue = (value ?? string.Empty).Trim();

            var xy = trimmedValue.Split(',');
            var pointCreate = creates.FirstOrDefault(m => m.GetParameters().Length == 2 && m.GetParameters().All(p => p.ParameterType == typeof(int)));
            if (pointCreate != null && xy.Length == 2
                && int.TryParse(xy[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
                && int.TryParse(xy[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
            {
                created = pointCreate.Invoke(target, new object[] { x, y });
            }
            else if (trimmedName.Length > 0)
            {
                var byName = creates.FirstOrDefault(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
                var byEnum = creates.FirstOrDefault(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum);
                if (byName != null)
                {
                    created = byName.Invoke(target, new object[] { trimmedName });
                }
                else if (byEnum != null)
                {
                    var enumType = byEnum.GetParameters()[0].ParameterType;
                    RequireDefinedEnumName(enumType, "partName", trimmedName);
                    created = byEnum.Invoke(target, new[] { Enum.Parse(enumType, trimmedName, true) });
                }
            }

            if (created == null)
            {
                var parameterless = creates.FirstOrDefault(m => m.GetParameters().Length == 0);
                if (parameterless == null)
                {
                    var generic = GenericCreateTypes(target);
                    throw new ArgumentException(
                        "No matching Create overload on " + target.GetType().Name + ". Available: "
                        + string.Join("; ", DescribeCreateOverloads(target)) + "."
                        + (generic.Count > 0 ? " For Create<T> pass partType (one of " + string.Join(", ", generic.Select(t => t.Name)) + ") and partName." : string.Empty));
                }

                created = parameterless.Invoke(target, null);
            }

            return DescribeCreatedPart(target, partPath, created);
        }

        private static object DescribeCreatedPart(object composition, string partPath, object created)
        {
            var elements = EnumerateComposition(composition).Cast<object>().ToList();
            var index = elements.IndexOf(created);
            if (index < 0)
            {
                // Openness can hand out a new wrapper per enumeration (live: a new TagDynamization had index -1).
                var name = PartElementName(created);
                index = elements.FindLastIndex(e => e.GetType() == created.GetType() && string.Equals(PartElementName(e), name, StringComparison.Ordinal));
            }

            return new
            {
                created = true,
                partPath = string.Join("/", SplitPartPath(partPath)),
                name = PartElementName(created),
                index,
                type = created.GetType().Name
            };
        }

        /// <summary>
        /// Create&lt;T&gt;(partName) with T = <paramref name="partType"/> (short or full type name), checked against the
        /// types the composition accepts (bug report: Dynamizations offered only Create&lt;T&gt;(String), which
        /// partCreate could not call).
        /// </summary>
        private static object CreateGenericPart(object composition, string partPath, string partName, string partType)
        {
            var generic = composition.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Create" && m.IsGenericMethodDefinition
                    && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
            if (generic == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "partType is only used for a generic Create<T>(String); " + composition.GetType().Name + " offers "
                    + string.Join("; ", DescribeCreateOverloads(composition)) + ". Nothing was changed.",
                    "Leave partType out for this composition.");
            }

            var allowed = GenericCreateTypes(composition);
            var type = allowed.FirstOrDefault(t => string.Equals(t.Name, partType, StringComparison.OrdinalIgnoreCase)
                || string.Equals(t.FullName, partType, StringComparison.OrdinalIgnoreCase));
            if (type == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "partType '" + partType + "' cannot be created in " + composition.GetType().Name + ". Nothing was changed.",
                    allowed.Count == 0 ? "No creatable type was found in the loaded Openness assemblies." : "Valid partType values: " + string.Join(", ", allowed.Select(t => t.Name)) + ".",
                    details: new { validPartTypes = allowed.Select(t => t.Name).ToList() });
            }

            var name = (partName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                throw new ArgumentException("partName is required with partType: the name passed to Create<" + type.Name + ">(String), e.g. the property to dynamize.");
            }

            var created = generic.MakeGenericMethod(type).Invoke(composition, new object[] { name });
            return DescribeCreatedPart(composition, partPath, created);
        }

        /// <summary>Sets one attribute (dotted path allowed) or MultilingualText of the object at partPath.</summary>
        public static object SetPart(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object root,
            string partPath,
            string attribute,
            string value,
            string language)
        {
            var target = WalkPartPath(root, partPath);
            if (IsPartComposition(target))
            {
                throw new ArgumentException("partPath leads to a composition; select one element (name or #index) for partSet.");
            }

            var attr = attribute.Trim();
            if (IsMultilingualTextValue(GetRawEngineeringMember(target, attr)))
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
                SetMultilingualTextProperty(target, attr, value, ResolveProjectLanguage(project, language));
            }
            else
            {
                attr = SetAttributePath(target, attr, value);
            }

            return new { updated = true, partPath = string.Join("/", SplitPartPath(partPath)), attribute = attr, value };
        }

        public static object DeletePart(object root, string partPath)
        {
            var path = SplitPartPath(partPath);
            if (path.Length == 0)
            {
                throw new ArgumentException("partPath must name the element to delete; delete the root object with its own delete operation.");
            }

            var target = WalkPartPath(root, partPath);
            if (target != null && string.Equals(target.GetType().Name, "HmiThreshold", StringComparison.Ordinal))
            {
                // HMI tags always have exactly the Upper and Lower threshold; Openness V21 neither creates nor deletes
                // them ("New thresholds are not supported", Delete "not supported"). ValueType None switches one off.
                SetAttributePath(target, "ValueType", "None");
                return new
                {
                    deleted = false,
                    cleared = true,
                    partPath = string.Join("/", path),
                    note = "HMI tag thresholds cannot be deleted; ValueType was set to None, which switches the threshold off."
                };
            }

            if (IsInterfaceProperty(target))
            {
                return ClearInterfaceProperty(target, string.Join("/", path));
            }

            InvokeDelete(target, "Part '" + string.Join("/", path) + "' not found.");
            return new { deleted = true, partPath = string.Join("/", path) };
        }

        /// <summary>
        /// An interface property of a faceplate container (HmiFaceplateInterface): it belongs to the faceplate type, so
        /// Openness V21 has no Delete on it (bug report FaceplateInterface: "Delete not found on
        /// HmiFaceplateInterface").
        /// </summary>
        internal static bool IsInterfaceProperty(object target)
        {
            return target != null
                && target.GetType().Name.EndsWith("Interface", StringComparison.Ordinal)
                && FindPropertyInHierarchy(target.GetType(), "PropertyName") != null
                && FindPropertyInHierarchy(target.GetType(), "Value") != null;
        }

        /// <summary>
        /// Removes the binding of an interface property instead of deleting it: every dynamization is deleted and a
        /// string Value (a tag name or text) is emptied. Other static values (numbers, colors) stay as they are.
        /// </summary>
        private static object ClearInterfaceProperty(object target, string partPath)
        {
            var propertyName = TiaOpennessProjectOperations.GetStringProperty(target, "PropertyName");
            var cleared = UnbindInterfaceProperty(target, out var previous, out var removed);
            return new
            {
                deleted = false,
                cleared,
                partPath,
                propertyName,
                previousValue = HmiAttributeReader.ToJsonValue(previous, 0, null),
                removedDynamizations = removed.Count > 0 ? removed : null,
                note = "Interface properties belong to the faceplate type and cannot be deleted; partDelete removed their "
                    + "binding (dynamizations, and a tag name or text in Value)"
                    + (previous is string || previous == null ? "." : "; the static " + previous.GetType().Name + " value was kept.")
            };
        }

        /// <summary>
        /// Deletes every dynamization of an interface property and empties a string Value (the tag of a tag parameter, or
        /// a text). True when anything was removed; <paramref name="previous"/> is the Value before.
        /// </summary>
        internal static bool UnbindInterfaceProperty(object target, out object previous, out List<object> removedDynamizations)
        {
            removedDynamizations = new List<object>();
            foreach (var dynamization in EnumerateComposition(GetProperty(target, "Dynamizations")).Cast<object>().ToList())
            {
                removedDynamizations.Add(DescribeDynamization(dynamization));
                InvokeDelete(dynamization, "Dynamization not found.");
            }

            previous = GetRawEngineeringMember(target, "Value");
            var emptied = previous is string text && text.Length > 0;
            if (emptied)
            {
                SetObjectAttributeOrProperty(target, "Value", string.Empty);
            }

            return emptied || removedDynamizations.Count > 0;
        }

        // ------------------------------------------------------------------
        // Script dynamization, screen resize
        // ------------------------------------------------------------------

        /// <summary>itemBindScript: resolves the screen or screen item and the HMI software, then binds the script.</summary>
        public static object BindScreenItemScript(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string itemName,
            string propertyName,
            string script,
            string globalDefinition,
            string triggerType,
            string triggerTags,
            string customDuration)
        {
            const string method = "tia.project.hmi_unified.screen.item.bind_script";
            var target = ResolvePartRoot(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "screen", screenName, itemName, null, method);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            return BindScreenItemScript(target, propertyName, script, globalDefinition, hmi, triggerType, triggerTags, customDuration);
        }

        /// <summary>
        /// Replaces the dynamization of <paramref name="propertyName"/> on a screen or screen item with a script
        /// dynamization (Dynamizations.Create&lt;ScriptDynamization&gt;) and runs its SyntaxCheck. With
        /// <paramref name="triggerType"/>, <paramref name="triggerTags"/> or <paramref name="customDuration"/> the
        /// Trigger of the new dynamization is set (default of TIA: AutomaticTags); the trigger tags are checked against
        /// the tags of <paramref name="hmiSoftware"/> before anything changes.
        /// </summary>
        public static object BindScreenItemScript(
            object target,
            string propertyName,
            string script,
            string globalDefinition,
            object hmiSoftware = null,
            string triggerType = null,
            string triggerTags = null,
            string customDuration = null)
        {
            const string method = "tia.project.hmi_unified.screen.item.bind_script";
            RequireName(propertyName, method);
            if (string.IsNullOrWhiteSpace(script))
            {
                throw new ArgumentException("args.script is required for " + method + ".");
            }

            var dynamizations = GetProperty(target, "Dynamizations")
                ?? throw new InvalidOperationException(target.GetType().Name + " has no Dynamizations composition.");
            RequireItemProperty(target, propertyName.Trim(), "itemBindScript");
            propertyName = CanonicalPropertyName(target, propertyName.Trim());
            var scriptType = dynamizations.GetType().Assembly.GetType(ScriptDynamizationTypeName, false)
                ?? TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly()?.GetType(ScriptDynamizationTypeName, false)
                ?? throw new InvalidOperationException("Type " + ScriptDynamizationTypeName + " not found.");
            var triggerEnum = scriptType.Assembly.GetType(ScriptTriggerTypeName, false);
            var trigger = PlanScriptTrigger(triggerType, triggerTags, customDuration, triggerEnum == null ? null : Enum.GetNames(triggerEnum));
            if (trigger != null && hmiSoftware != null)
            {
                RequireTriggerTags(hmiSoftware, trigger.Tags);
            }

            var existing = InvokeFind(dynamizations, propertyName);
            if (existing != null)
            {
                InvokeDelete(existing, "Dynamization not found.");
            }

            var created = InvokeGenericCreate(dynamizations, scriptType, propertyName.Trim());
            SetObjectAttributeOrProperty(created, "ScriptCode", script);
            if (!string.IsNullOrWhiteSpace(globalDefinition))
            {
                SetObjectAttributeOrProperty(created, "GlobalDefinitionAreaScriptCode", globalDefinition);
            }

            if (trigger != null)
            {
                ApplyScriptTrigger(created, trigger);
            }

            var syntaxCheck = DescribeValidationResult(InvokeNoArg(created, "SyntaxCheck"));
            var stored = InvokeFind(dynamizations, propertyName.Trim());
            if (stored == null)
            {
                // Live V21 finding: on an IO field with a property event handler TIA accepts Create<ScriptDynamization>
                // but does not keep the dynamization.
                throw new InvalidOperationException(
                    "TIA did not keep the script dynamization of '" + propertyName.Trim() + "' on " + ObjectName(target)
                    + " (observed on items with property event handlers). Remove the property event handler or use another item.");
            }

            var dynamization = DescribeDynamization(stored);
            return new
            {
                updated = true,
                verified = true,
                summary = DescribeDynamizationText(ObjectName(target), dynamization)
                    + (GetProperty(syntaxCheck, "ok") is bool ok && !ok ? " The script has syntax errors (syntaxCheck.errors)." : string.Empty),
                propertyName = propertyName.Trim(),
                replacedExisting = existing != null,
                syntaxCheck,
                dynamization
            };
        }

        /// <summary>Trigger of a script dynamization as requested by itemBindScript.</summary>
        internal sealed class ScriptTriggerPlan
        {
            public string Type { get; set; }

            public List<string> Tags { get; set; } = new List<string>();

            public string CustomDuration { get; set; }
        }

        /// <summary>
        /// Checks the trigger arguments of itemBindScript and derives the type where it is left out: triggerTags imply
        /// Tags, customDuration implies CustomCycle. Null when no trigger argument is given (TIA keeps AutomaticTags).
        /// </summary>
        internal static ScriptTriggerPlan PlanScriptTrigger(string triggerType, string triggerTags, string customDuration, IReadOnlyCollection<string> validTypes)
        {
            var tags = HmiUnifiedXmlFormat.ParseStringList(triggerTags).Select(t => (t ?? string.Empty).Trim()).Where(t => t.Length > 0)
                .Distinct(StringComparer.Ordinal).ToList();
            var duration = (customDuration ?? string.Empty).Trim();
            var type = (triggerType ?? string.Empty).Trim();
            if (type.Length == 0 && tags.Count == 0 && duration.Length == 0)
            {
                return null;
            }

            if (type.Length == 0)
            {
                if (tags.Count > 0 && duration.Length > 0)
                {
                    throw TriggerArgumentError("triggerTags and customDuration exclude each other: a script runs on tag changes (triggerType Tags) or in a cycle (triggerType CustomCycle).");
                }

                type = tags.Count > 0 ? "Tags" : "CustomCycle";
            }

            if (validTypes != null && validTypes.Count > 0)
            {
                var match = validTypes.FirstOrDefault(v => string.Equals(v, type, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    var similar = SimilarNames(type, validTypes, 3);
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "triggerType '" + type + "' is not a trigger type." + (similar.Count > 0 ? " Did you mean " + string.Join(", ", similar) + "?" : string.Empty)
                        + " Nothing was changed.",
                        "Valid triggerType values: " + string.Join(", ", validTypes.OrderBy(v => v, StringComparer.Ordinal)) + ".",
                        details: new { didYouMean = similar.Count > 0 ? similar : null, validTriggerTypes = validTypes.OrderBy(v => v, StringComparer.Ordinal).ToList() });
                }

                type = match;
            }

            var isTags = string.Equals(type, "Tags", StringComparison.Ordinal);
            var isCustom = string.Equals(type, "CustomCycle", StringComparison.Ordinal);
            if (isTags && tags.Count == 0)
            {
                throw TriggerArgumentError("triggerType Tags needs triggerTags: the HMI tags whose change runs the script, e.g. [\"TagA\",\"TagB\"].");
            }

            if (!isTags && tags.Count > 0)
            {
                throw TriggerArgumentError("triggerTags belong to triggerType Tags, not to " + type + "; leave triggerType out or set it to Tags.");
            }

            if (isCustom && duration.Length == 0)
            {
                throw TriggerArgumentError("triggerType CustomCycle needs customDuration, e.g. PT3S.");
            }

            if (!isCustom && duration.Length > 0)
            {
                throw TriggerArgumentError("customDuration belongs to triggerType CustomCycle, not to " + type + "; leave triggerType out or set it to CustomCycle.");
            }

            return new ScriptTriggerPlan { Type = type, Tags = tags, CustomDuration = duration.Length > 0 ? duration : null };
        }

        private static TiaMcpException TriggerArgumentError(string message)
        {
            return new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "TiaHmiUnified(itemBindScript, screen): " + message + " Nothing was changed.",
                "Trigger arguments: TiaHmiUnified(help) with topic itemBindScript.");
        }

        /// <summary>
        /// Rejects trigger tags that are no HMI tag of the device. A member of a structured tag (Tag.member) is accepted
        /// when its tag exists, a system tag (@...) when SystemTags has it.
        /// </summary>
        private static void RequireTriggerTags(object hmiSoftware, IReadOnlyCollection<string> tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return;
            }

            var composition = GetProperty(hmiSoftware, "Tags");
            var systemTags = GetProperty(hmiSoftware, "SystemTags");
            bool Exists(string name)
            {
                if (InvokeFind(composition, name) != null || (systemTags != null && InvokeFind(systemTags, name) != null))
                {
                    return true;
                }

                var dot = name.IndexOf('.');
                return dot > 0 && InvokeFind(composition, name.Substring(0, dot)) != null;
            }

            var unknown = tags.Where(t => !Exists(t)).ToList();
            if (unknown.Count == 0)
            {
                return;
            }

            var known = EnumerateComposition(composition).Cast<object>().Select(ObjectName).Where(n => n.Length > 0).ToList();
            var suggestions = unknown.ToDictionary(u => u, u => SimilarNames(u, known, 5), StringComparer.Ordinal);
            throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "TiaHmiUnified(itemBindScript, screen): triggerTags names no HMI tag of this device: "
                + string.Join("; ", unknown.Select(u => "'" + u + "'" + (suggestions[u].Count > 0 ? " (did you mean " + string.Join(", ", suggestions[u]) + "?)" : string.Empty)))
                + ". Nothing was changed.",
                "HMI tag names: TiaHmiUnified(list, tag).",
                details: new { unknownTags = unknown, didYouMean = suggestions });
        }

        /// <summary>
        /// Sets Trigger.Type and then the tag list or the cycle on a new script dynamization. A failure removes nothing:
        /// the dynamization stays with the trigger TIA accepted so far, and the error says so.
        /// </summary>
        private static void ApplyScriptTrigger(object scriptDynamization, ScriptTriggerPlan plan)
        {
            var trigger = GetRawEngineeringMember(scriptDynamization, "Trigger")
                ?? throw new InvalidOperationException("The script dynamization has no Trigger in this Openness version; it was created with the default trigger.");
            try
            {
                SetObjectAttributeOrProperty(trigger, "Type", plan.Type);
                if (plan.Tags.Count > 0)
                {
                    SetObjectAttributeOrPropertyValue(trigger, "Tags", plan.Tags);
                }

                if (plan.CustomDuration != null)
                {
                    SetObjectAttributeOrProperty(trigger, "CustomDuration", plan.CustomDuration);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is TargetInvocationException)
            {
                var reason = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                throw new InvalidOperationException(
                    "The script dynamization was created, but its trigger (" + plan.Type + ") was not accepted: " + reason
                    + " Current trigger type: " + Convert.ToString(TryReadPropertyOrAttribute(trigger, "Type"), CultureInfo.InvariantCulture) + ".");
            }
        }

        /// <summary>HmiValidationResult (or a list of them) as errors[] and warnings[].</summary>
        internal static object DescribeValidationResult(object validation)
        {
            var errors = new List<string>();
            var warnings = new List<string>();

            void Collect(object result)
            {
                if (result == null)
                {
                    return;
                }

                if (result is IEnumerable sequence && !(result is string) && !IsPartComposition(result)
                    && GetProperty(result, "Errors") == null)
                {
                    foreach (var item in sequence)
                    {
                        Collect(item);
                    }

                    return;
                }

                var property = TiaOpennessProjectOperations.GetStringProperty(result, "PropertyName");
                var prefix = string.IsNullOrEmpty(property) ? string.Empty : property + ": ";
                var (itemErrors, itemWarnings) = ReadValidationLists(result);
                errors.AddRange(itemErrors.Select(t => prefix + t));
                warnings.AddRange(itemWarnings.Select(t => prefix + t));
            }

            Collect(validation);
            return new { ok = errors.Count == 0, errors, warnings };
        }

        /// <summary>
        /// Errors and Warnings (IEnumerable&lt;string&gt;) of one HmiValidationResult. A result that offers neither
        /// member is reported by its text as one error, so an unknown shape is not mistaken for a clean result.
        /// </summary>
        internal static (List<string> Errors, List<string> Warnings) ReadValidationLists(object result)
        {
            var errorsMember = GetProperty(result, "Errors");
            var warningsMember = GetProperty(result, "Warnings");
            var errors = EnumerateTexts(errorsMember).ToList();
            var warnings = EnumerateTexts(warningsMember).ToList();
            if (errorsMember == null && warningsMember == null
                && FindPropertyInHierarchy(result.GetType(), "Errors") == null
                && FindPropertyInHierarchy(result.GetType(), "Warnings") == null)
            {
                var fallback = Convert.ToString(result, CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(fallback))
                {
                    errors.Add(fallback.Trim());
                }
            }

            return (errors, warnings);
        }

        private static IEnumerable<string> EnumerateTexts(object list)
        {
            if (list is IEnumerable sequence && !(list is string))
            {
                foreach (var item in sequence)
                {
                    var text = Convert.ToString(item, CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        yield return text.Trim();
                    }
                }
            }
            else if (list != null)
            {
                var text = Convert.ToString(list, CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }

        private static object InvokeNoArg(object target, string methodName)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException(methodName + "() not found on " + target.GetType().Name + ".");
            return method.Invoke(target, null);
        }

        /// <summary>
        /// Creates an event handler on a screen item, or on the screen itself when <paramref name="itemName"/> is empty
        /// (Loaded, Unloaded, Tapped, ...). With <paramref name="propertyName"/> a property event handler is created
        /// instead (PropertyEventHandlers.Create(propertyName, Change|QualityCodeChange)).
        /// </summary>
        public static object CreateScreenEvent(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string itemName,
            string eventType,
            string script,
            string propertyName,
            string systemFunction = null,
            string systemFunctionArgs = null)
        {
            const string method = "tia.project.hmi_unified.screen.item.event_create";
            RequireName(screenName, method);
            RequireName(eventType, method);
            if (!string.IsNullOrWhiteSpace(systemFunction))
            {
                if (!string.IsNullOrWhiteSpace(script))
                {
                    throw new ArgumentException(
                        "Pass either args.script or args.systemFunction, not both; systemFunction writes the script itself.");
                }

                // Openness V21 event handlers carry only a script (IHmiScript), no function list: the call becomes the script.
                script = HmiUnifiedScriptCheck.BuildSystemFunctionScript(systemFunction, systemFunctionArgs);
            }

            var scriptWarnings = HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings(script);
            var target = ResolvePartRoot(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "screen", screenName, itemName, null, method);
            var dynamizationsBefore = EnumerateComposition(GetProperty(target, "Dynamizations")).Cast<object>().Select(PartElementName).ToList();
            object handler;
            if (!string.IsNullOrWhiteSpace(propertyName))
            {
                var handlers = GetProperty(target, "PropertyEventHandlers")
                    ?? throw new InvalidOperationException(target.GetType().Name + " has no PropertyEventHandlers composition.");
                var create = handlers.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .First(m => m.Name == "Create" && m.GetParameters().Length == 2);
                var enumType = create.GetParameters()[1].ParameterType;
                RequireDefinedEnumName(enumType, "eventType", eventType.Trim());
                handler = create.Invoke(handlers, new[] { propertyName.Trim(), Enum.Parse(enumType, eventType.Trim(), true) });
            }
            else
            {
                var handlers = GetProperty(target, "EventHandlers")
                    ?? throw new InvalidOperationException(target.GetType().Name + " has no EventHandlers composition.");
                handler = InvokeEventHandlerCreate(handlers, eventType.Trim());
            }

            if (!string.IsNullOrWhiteSpace(script))
            {
                TrySetEventHandlerScript(handler, script);
            }

            // Live V21 finding: a property event handler on an IO field removed all dynamizations of the item.
            var dynamizationsAfter = EnumerateComposition(GetProperty(target, "Dynamizations")).Cast<object>().Select(PartElementName).ToList();
            var removedDynamizations = dynamizationsBefore.Except(dynamizationsAfter, StringComparer.Ordinal).ToList();
            if (string.IsNullOrWhiteSpace(itemName))
            {
                // Live test: a button script sent without name became a Tapped event of the screen,
                // and nothing in the result said so.
                TiaMcpCallContext.AddNotice("No name was given, so the " + eventType.Trim() + " event was created on screen '"
                    + screenName.Trim() + "' itself, not on a screen item. For an item event pass name; to remove this one, "
                    + "TiaHmiUnified(scriptEdit) with handler event:" + eventType.Trim() + " and screen " + screenName.Trim() + ".");
            }

            return new
            {
                created = true,
                target = string.IsNullOrWhiteSpace(itemName) ? "screen" : "item",
                screenName = screenName.Trim(),
                name = string.IsNullOrWhiteSpace(itemName) ? null : itemName.Trim(),
                propertyName = string.IsNullOrWhiteSpace(propertyName) ? null : propertyName.Trim(),
                eventType = eventType.Trim(),
                scriptSet = !string.IsNullOrWhiteSpace(script),
                script = string.IsNullOrWhiteSpace(systemFunction) ? null : script,
                scriptWarnings = scriptWarnings.Count > 0 ? scriptWarnings : null,
                removedDynamizations = removedDynamizations.Count > 0 ? removedDynamizations : null,
                warning = removedDynamizations.Count > 0
                    ? "TIA removed the dynamizations of this item when the event handler was created; set them again only if TIA keeps them (check with partGet Dynamizations)."
                    : null
            };
        }

        /// <summary>
        /// Read-only download probe: every device item of the HMI station that returns a DownloadProvider via
        /// GetService, with the connection modes and PC interfaces of its Configuration. No download is started.
        /// </summary>
        public static object GetDownloadInfo(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            const string method = "tia.project.hmi_unified.software.download_info";
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device is required for " + method + ".");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey.Trim() + ". " + hint);
            }

            var providerType = tiaPortalType.Assembly.GetType("Siemens.Engineering.Download.DownloadProvider", false)
                ?? throw new InvalidOperationException("Siemens.Engineering.Download.DownloadProvider not found in the Openness assembly.");
            var targets = new List<object>();
            var modeCount = 0;

            void Visit(object item, string path, int depth)
            {
                foreach (var child in EnumerateComposition(GetProperty(item, "DeviceItems")))
                {
                    var childPath = path.Length == 0 ? ObjectName(child) : path + "/" + ObjectName(child);
                    var provider = TiaOpennessDeviceOperations.InvokeGetGenericService(child, providerType);
                    if (provider != null)
                    {
                        var configuration = GetProperty(provider, "Configuration");
                        var modes = EnumerateComposition(GetProperty(configuration, "Modes")).Cast<object>()
                            .Select(m => (object)new
                            {
                                mode = ObjectName(m),
                                pcInterfaces = EnumerateComposition(GetProperty(m, "PcInterfaces")).Cast<object>().Select(ObjectName).ToList()
                            })
                            .ToList();
                        modeCount += modes.Count;
                        targets.Add(new { deviceItem = childPath, modes });
                    }

                    if (depth + 1 < 8)
                    {
                        Visit(child, childPath, depth + 1);
                    }
                }
            }

            Visit(device, string.Empty, 0);
            var anyMode = modeCount > 0;
            return new
            {
                device = ObjectName(device),
                downloadable = anyMode,
                targets,
                note = anyMode
                    ? "Download itself needs a reachable target; this probe only reads the DownloadProvider configuration."
                    : targets.Count > 0 && IsPcStation(device)
                        ? PcStationDownloadLimit + " Download the PC station by hand in TIA Portal."
                        : targets.Count > 0
                            ? "The DownloadProvider offers no connection mode, so TIA Portal has no download path to this device."
                            : "No device item returns a DownloadProvider; Openness V21 documents download for PLCs and PC stations only."
            };
        }

        /// <summary>HmiScreen.ResizeScreen: adapts the screen size to the device; returns the size before and after.</summary>
        public static object ResizeScreen(object screen)
        {
            var before = new { width = GetProperty(screen, "Width"), height = GetProperty(screen, "Height") };
            InvokeNoArg(screen, "ResizeScreen");
            return new
            {
                resized = true,
                name = ObjectName(screen),
                before,
                after = new { width = GetProperty(screen, "Width"), height = GetProperty(screen, "Height") }
            };
        }
    }
}
