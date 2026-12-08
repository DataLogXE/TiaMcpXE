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
        private sealed class HmiUnifiedXmlExportContext
        {
            public HashSet<string> SkipAttributeNames { get; } = new HashSet<string>(StringComparer.Ordinal);
        }

        private sealed class HmiUnifiedXmlImportContext
        {
            public object TagTableForReferences;
            public HashSet<string> AllowedAttributeNames;
            public bool TolerantImport = true;
            public List<string> Warnings = new List<string>();
        }

        private static readonly HashSet<string> XmlExportSkipAttributeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "DynamizationType",
            "PropertyName"
        };

        private static string ResolveXmlFilePath(string directory, string objectName, string fileName)
        {
            var dir = directory.Trim();
            var file = string.IsNullOrWhiteSpace(fileName)
                ? objectName.Trim() + ".xml"
                : fileName.Trim();
            if (!file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                file += ".xml";
            }

            return Path.Combine(dir, file);
        }

        private static void WriteXmlDocument(XElement root, string filePath)
        {
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            root.Save(filePath);
        }

        private static XElement ReadXmlDocument(string filePath, string expectedRootName)
        {
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("XML file not found: " + filePath);
            }

            var root = XElement.Load(filePath);
            if (!string.Equals(root.Name.LocalName, expectedRootName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Expected root element '" + expectedRootName + "' but found '" + root.Name.LocalName + "'.");
            }

            HmiUnifiedXmlFormat.ValidateSchemaVersion(root);
            return root;
        }

        private static object RunWithExclusiveAccessIfAny(object tiaPortal, string description, Func<object> work)
        {
            if (work == null)
            {
                throw new ArgumentNullException(nameof(work));
            }

            return TiaOpennessExclusiveAccess.Run(tiaPortal, description ?? "TiaMcp HMI XML", _ => work());
        }

        private static object GetProjectFromEngineeringObject(object obj)
        {
            var current = obj;
            for (var i = 0; i < 24 && current != null; i++)
            {
                if (current.GetType().Name.IndexOf("Project", StringComparison.OrdinalIgnoreCase) >= 0
                    && current.GetType().Name.IndexOf("ProjectLibrary", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return current;
                }

                var parentProp = current.GetType().GetProperty("Parent", BindingFlags.Instance | BindingFlags.Public);
                current = parentProp?.GetValue(current, null);
            }

            return null;
        }

        private static object GetTiaPortalFromProject(object project)
        {
            var current = project;
            for (var i = 0; i < 24 && current != null; i++)
            {
                if (string.Equals(current.GetType().Name, "TiaPortal", StringComparison.Ordinal))
                {
                    return current;
                }

                var parentProp = current.GetType().GetProperty("Parent", BindingFlags.Instance | BindingFlags.Public);
                current = parentProp?.GetValue(current, null);
            }

            return null;
        }

        private static List<(string Name, bool ReadWrite)> GetAttributeInfoEntries(object obj)
        {
            var result = new List<(string Name, bool ReadWrite)>();
            var infosM = obj.GetType().GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (infosM == null)
            {
                return result;
            }

            var infosEnum = infosM.Invoke(obj, null) as IEnumerable;
            if (infosEnum == null)
            {
                return result;
            }

            foreach (var info in infosEnum)
            {
                if (info == null)
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var readWrite = IsAttributeInfoReadWrite(info);
                result.Add((name, readWrite));
            }

            return result;
        }

        private static bool IsAttributeInfoReadWrite(object info)
        {
            return IsAttributeInfoWritable(info) ?? true;
        }

        /// <summary>
        /// Value type of an EngineeringAttributeInfo: V21 lists it in SupportedTypes (IEnumerable&lt;Type&gt;; the first
        /// specific type, object only as fallback); a ValueType/Type property is honored for other info types. Null when
        /// unknown.
        /// </summary>
        internal static Type AttributeInfoValueType(object info)
        {
            if (info == null)
            {
                return null;
            }

            if (info.GetType().GetProperty("SupportedTypes", BindingFlags.Instance | BindingFlags.Public)?.GetValue(info, null) is IEnumerable supported)
            {
                var types = supported.OfType<Type>().ToList();
                var specific = types.FirstOrDefault(t => t != typeof(object));
                if (specific != null || types.Count > 0)
                {
                    return specific ?? types[0];
                }
            }

            var legacy = info.GetType().GetProperty("ValueType", BindingFlags.Instance | BindingFlags.Public)
                ?? info.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
            return legacy?.GetValue(info, null) as Type;
        }

        /// <summary>
        /// Writability of an EngineeringAttributeInfo: V21 has no Writable property, only AccessMode
        /// (EngineeringAttributeAccessMode None, Read, Write, ReadWrite); a Writable bool is honored for other info types.
        /// Null when neither is present.
        /// </summary>
        internal static bool? IsAttributeInfoWritable(object info)
        {
            if (info == null)
            {
                return null;
            }

            var writableProp = info.GetType().GetProperty("Writable", BindingFlags.Instance | BindingFlags.Public);
            if (writableProp?.GetValue(info, null) is bool wb)
            {
                return wb;
            }

            var access = info.GetType().GetProperty("AccessMode", BindingFlags.Instance | BindingFlags.Public)?.GetValue(info, null);
            if (access == null)
            {
                return null;
            }

            return access.ToString().IndexOf("Write", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static object[] CoerceAttributeValues(object raw)
        {
            if (raw == null)
            {
                return Array.Empty<object>();
            }

            if (raw is object[] array)
            {
                return array;
            }

            if (raw is IList list)
            {
                var values = new object[list.Count];
                for (var i = 0; i < list.Count; i++)
                {
                    values[i] = list[i];
                }

                return values;
            }

            if (raw is IEnumerable enumerable && !(raw is string))
            {
                var values = new List<object>();
                foreach (var item in enumerable)
                {
                    values.Add(item);
                }

                return values.ToArray();
            }

            return new[] { raw };
        }

        private static object[] InvokeGetAttributes(object obj, IList<string> names)
        {
            if (names == null || names.Count == 0)
            {
                return Array.Empty<object>();
            }

            var getAttrs = obj.GetType().GetMethod(
                "GetAttributes",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(IList<string>) },
                null);
            if (getAttrs != null)
            {
                return CoerceAttributeValues(getAttrs.Invoke(obj, new object[] { names }));
            }

            getAttrs = obj.GetType().GetMethod(
                "GetAttributes",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string[]) },
                null);
            if (getAttrs != null)
            {
                return CoerceAttributeValues(getAttrs.Invoke(obj, new object[] { names.ToArray() }));
            }

            var values = new object[names.Count];
            for (var i = 0; i < names.Count; i++)
            {
                values[i] = TryReadPropertyOrAttribute(obj, names[i]);
            }

            return values;
        }

        private static bool IsMultilingualTextValue(object value)
        {
            return value != null && string.Equals(value.GetType().Name, "MultilingualText", StringComparison.Ordinal);
        }

        private static bool IsHmiTagReference(object value)
        {
            if (value == null)
            {
                return false;
            }

            var name = value.GetType().Name;
            return string.Equals(name, "HmiTag", StringComparison.Ordinal)
                || name.EndsWith("HmiTag", StringComparison.Ordinal);
        }

        private static bool IsNestedEngineeringObject(object value)
        {
            if (value == null)
            {
                return false;
            }

            if (IsMultilingualTextValue(value) || IsHmiTagReference(value))
            {
                return false;
            }

            return value.GetType().GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null) != null;
        }

        private static bool IsColorValue(object value)
        {
            return value != null && string.Equals(value.GetType().Name, "Color", StringComparison.Ordinal);
        }

        private static void ExportMultilingualTextXml(XElement parent, string attributeName, object multilingualText)
        {
            var textElement = new XElement(attributeName);
            parent.Add(textElement);

            var items = GetProperty(multilingualText, "Items");
            if (items == null)
            {
                return;
            }

            foreach (var item in EnumerateComposition(items))
            {
                var entry = new XElement("Item");
                textElement.Add(entry);

                string culture = null;
                var lang = GetProperty(item, "Language");
                if (lang != null)
                {
                    var cultureObj = GetProperty(lang, "Culture") as CultureInfo;
                    culture = cultureObj?.Name;
                }

                HmiUnifiedXmlFormat.SetScalarElement(entry, "Language", culture ?? string.Empty);
                HmiUnifiedXmlFormat.SetScalarElement(entry, "Text", TryReadMultilingualTextItemRawText(item) ?? string.Empty);
            }
        }

        private static void ImportMultilingualTextXml(XElement element, object multilingualText, HmiUnifiedXmlImportContext ctx)
        {
            if (element == null || multilingualText == null)
            {
                return;
            }

            var items = GetProperty(multilingualText, "Items");
            if (items == null)
            {
                return;
            }

            foreach (var itemElement in element.Elements("Item"))
            {
                var culture = HmiUnifiedXmlFormat.GetElementText(itemElement.Element("Language"));
                var text = HmiUnifiedXmlFormat.GetElementText(itemElement.Element("Text"));
                if (text == "<body><p/></body>")
                {
                    continue;
                }

                object textItem = null;
                foreach (var candidate in EnumerateComposition(items))
                {
                    var lang = GetProperty(candidate, "Language");
                    var cultureObj = lang != null ? GetProperty(lang, "Culture") as CultureInfo : null;
                    if (cultureObj != null && string.Equals(cultureObj.Name, culture, StringComparison.OrdinalIgnoreCase))
                    {
                        textItem = candidate;
                        break;
                    }
                }

                if (textItem == null)
                {
                    continue;
                }

                try
                {
                    var existing = TryReadMultilingualTextItemRawText(textItem);
                    var formatted = EnsureFormattedHmiText(text, textItem, existing);
                    if (!TrySetMultilingualTextItemText(textItem, formatted, existing, text))
                    {
                        ctx?.Warnings.Add("Failed to set MultilingualText for culture " + culture);
                    }
                }
                catch (Exception ex)
                {
                    if (ctx == null || !ctx.TolerantImport)
                    {
                        throw;
                    }

                    ctx.Warnings.Add("MultilingualText import skipped for culture " + culture + ": " + ex.Message);
                }
            }
        }

        private static void ExportEngineeringObjectXml(object obj, XElement parent, HmiUnifiedXmlExportContext ctx)
        {
            if (obj == null || parent == null)
            {
                return;
            }

            var infos = GetAttributeInfoEntries(obj);
            var names = new List<string>();
            foreach (var info in infos)
            {
                if (ctx != null && ctx.SkipAttributeNames.Contains(info.Name))
                {
                    continue;
                }

                if (XmlExportSkipAttributeNames.Contains(info.Name))
                {
                    continue;
                }

                names.Add(info.Name);
            }

            var values = InvokeGetAttributes(obj, names);
            for (var i = 0; i < names.Count; i++)
            {
                ExportAttributeValue(parent, names[i], values[i], ctx);
            }
        }

        private static void ExportAttributeValue(XElement parent, string name, object value, HmiUnifiedXmlExportContext ctx)
        {
            if (value == null)
            {
                HmiUnifiedXmlFormat.SetScalarElement(parent, name, string.Empty);
                return;
            }

            if (IsMultilingualTextValue(value))
            {
                ExportMultilingualTextXml(parent, name, value);
                return;
            }

            if (IsHmiTagReference(value))
            {
                var refElement = new XElement(name);
                parent.Add(refElement);
                HmiUnifiedXmlFormat.SetScalarElement(refElement, "HmiTagReferenceName", TiaOpennessProjectOperations.GetStringProperty(value, "Name") ?? string.Empty);
                return;
            }

            if (IsColorValue(value))
            {
                HmiUnifiedXmlFormat.SetScalarElement(parent, name, HmiUnifiedXmlFormat.ColorToHex(value));
                return;
            }

            if (IsNestedEngineeringObject(value))
            {
                var nested = new XElement(name);
                parent.Add(nested);
                if (string.Equals(name, "MappingTable", StringComparison.Ordinal))
                {
                    ExportMappingTableXml(value, nested, ctx);
                    return;
                }

                ExportEngineeringObjectXml(value, nested, ctx);
                return;
            }

            if (value is Enum e)
            {
                HmiUnifiedXmlFormat.SetScalarElement(parent, name, e.ToString());
                return;
            }

            if (HmiUnifiedXmlFormat.IsStringList(value))
            {
                // Feature request ScriptTriggerTags: Trigger.Tags was written as the .NET type name.
                HmiUnifiedXmlFormat.SetStringListElement(parent, name, (IEnumerable<string>)value);
                return;
            }

            HmiUnifiedXmlFormat.SetScalarElement(parent, name, value);
        }

        /// <summary>
        /// Imports a string list attribute (e.g. Trigger.Tags): an unchanged list is not written again; the type name
        /// text of exports before the list format is reported as a warning instead of being set as an entry.
        /// </summary>
        private static void ImportStringListElement(XElement child, object obj, string attributeName, IEnumerable<string> current, HmiUnifiedXmlImportContext ctx)
        {
            if (!child.HasElements && HmiUnifiedXmlFormat.IsLegacyListTypeNameText(child.Value))
            {
                // Live V21: the import recreates the dynamizations, so the list of the project is gone as well.
                ctx?.Warnings.Add("'" + attributeName + "' of " + obj.GetType().Name + " holds no list in this file (written by an "
                    + "export before the list format), so its entries are missing after this import. Set them again, e.g. with "
                    + "TiaHmiUnified(partSet, screen) on Dynamizations/<property>/Trigger.");
                return;
            }

            var list = HmiUnifiedXmlFormat.ReadStringListElement(child);
            if (!list.SequenceEqual(current ?? Enumerable.Empty<string>(), StringComparer.Ordinal))
            {
                SetObjectAttributeOrPropertyValue(obj, attributeName, list);
            }
        }

        /// <summary>
        /// Attributes imported after all others: the text alignments, and Tags, the tag list of a script trigger, which
        /// follows Type (Tags) of that trigger.
        /// </summary>
        private static bool IsDeferredTextLayoutAttribute(string localName)
        {
            return string.Equals(localName, "HorizontalTextAlignment", StringComparison.Ordinal)
                || string.Equals(localName, "VerticalTextAlignment", StringComparison.Ordinal)
                || string.Equals(localName, "Tags", StringComparison.Ordinal);
        }

        private static bool IsHmiFontPartValue(object value)
        {
            return value != null && string.Equals(value.GetType().Name, "HmiFontPart", StringComparison.Ordinal);
        }

        private static void ImportEngineeringObjectXml(
            XElement element,
            object obj,
            HmiUnifiedXmlImportContext ctx,
            ISet<string> reservedChildNames)
        {
            if (element == null || obj == null)
            {
                return;
            }

            reservedChildNames = reservedChildNames ?? new HashSet<string>(StringComparer.Ordinal);
            var attrInfos = GetAttributeInfoEntries(obj);
            var infoByName = attrInfos.ToDictionary(x => x.Name, x => x, StringComparer.Ordinal);
            var childElements = element.Elements().ToList();

            foreach (var child in childElements)
            {
                if (IsDeferredTextLayoutAttribute(child.Name.LocalName))
                {
                    continue;
                }

                ImportEngineeringObjectChild(child, obj, ctx, reservedChildNames, infoByName);
            }

            foreach (var child in childElements)
            {
                if (!IsDeferredTextLayoutAttribute(child.Name.LocalName))
                {
                    continue;
                }

                ImportEngineeringObjectChild(child, obj, ctx, reservedChildNames, infoByName);
            }
        }

        private static void ImportEngineeringObjectChild(
            XElement child,
            object obj,
            HmiUnifiedXmlImportContext ctx,
            ISet<string> reservedChildNames,
            Dictionary<string, (string Name, bool ReadWrite)> infoByName)
        {
            var localName = child.Name.LocalName;
            if (reservedChildNames.Contains(localName))
            {
                return;
            }

            if (ctx?.AllowedAttributeNames != null && !ctx.AllowedAttributeNames.Contains(localName))
            {
                return;
            }

            if (TryImportSpecialEngineeringChild(child, obj, localName, ctx, infoByName))
            {
                return;
            }

            if (!infoByName.TryGetValue(localName, out var info) || !info.ReadWrite || IsUnchangedXmlScalar(obj, localName, child))
            {
                return;
            }

            try
            {
                ImportAttributeElement(child, obj, localName, ctx);
            }
            catch (Exception ex)
            {
                if (ctx == null || !ctx.TolerantImport)
                {
                    throw new InvalidOperationException(
                        "Failed to import attribute '" + localName + "' on " + obj.GetType().Name + ": " + ex.Message,
                        ex);
                }

                ctx.Warnings.Add("Skipped attribute '" + localName + "' on " + obj.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool TryImportSpecialEngineeringChild(
            XElement child,
            object obj,
            string localName,
            HmiUnifiedXmlImportContext ctx,
            Dictionary<string, (string Name, bool ReadWrite)> infoByName)
        {
            object attr;
            try
            {
                attr = TryGetOpennessAttributeObject(obj, localName);
            }
            catch
            {
                return false;
            }

            if (child.Element("Item") != null && IsMultilingualTextValue(attr))
            {
                ImportMultilingualTextXml(child, attr, ctx);
                return true;
            }

            if (string.Equals(localName, "ValueConverter", StringComparison.Ordinal))
            {
                if (attr == null || IsMissingEngineeringMember(attr))
                {
                    attr = GetRawEngineeringMember(obj, "ValueConverter");
                }

                if (attr != null && !IsMissingEngineeringMember(attr))
                {
                    ImportValueConverterXml(child, attr, ctx);
                    return true;
                }
            }

            if (string.Equals(localName, "Font", StringComparison.Ordinal) && IsHmiFontPartValue(attr))
            {
                ImportHmiFontPartXml(child, attr, ctx);
                return true;
            }

            if (IsNestedEngineeringObject(attr))
            {
                infoByName.TryGetValue(localName, out var info);
                if (!info.ReadWrite)
                {
                    ImportEngineeringObjectXml(child, attr, ctx, null);
                    return true;
                }
            }

            return false;
        }

        private static void ImportValueConverterXml(XElement element, object valueConverter, HmiUnifiedXmlImportContext ctx)
        {
            try
            {
                var isFormulaElement = element.Element("IsFormulaSelected");
                if (isFormulaElement != null)
                {
                    var formula = Convert.ToBoolean(
                        HmiUnifiedXmlFormat.GetElementText(isFormulaElement),
                        CultureInfo.InvariantCulture);
                    SetObjectAttributeOrPropertyValue(valueConverter, "IsFormulaSelected", formula);
                }
            }
            catch
            {
                // IsFormulaSelected may be read-only on some Openness builds.
            }

            var mappingTableElement = element.Element("MappingTable");
            if (mappingTableElement != null)
            {
                var mappingTable = GetRawEngineeringMember(valueConverter, "MappingTable");
                if (mappingTable != null)
                {
                    ImportMappingTableXml(mappingTableElement, mappingTable);
                }
            }

            var reserved = new HashSet<string>(StringComparer.Ordinal) { "MappingTable", "IsFormulaSelected" };
            try
            {
                var isFormulaSelected = TryReadPropertyOrAttribute(valueConverter, "IsFormulaSelected");
                if (isFormulaSelected is bool formulaEnabled && !formulaEnabled)
                {
                    reserved.Add("Formula");
                }
            }
            catch
            {
                reserved.Add("Formula");
            }

            ImportEngineeringObjectXml(
                element,
                valueConverter,
                ctx,
                reserved);
        }

        private static void ImportHmiFontPartXml(XElement element, object fontPart, HmiUnifiedXmlImportContext ctx)
        {
            var weightElement = element.Element("Weight");
            if (weightElement != null)
            {
                var weight = HmiUnifiedXmlFormat.GetElementText(weightElement);
                if (string.Equals(weight, "None", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(weight, "Light", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(weight, "SemiBold", StringComparison.OrdinalIgnoreCase))
                {
                    weightElement.Value = "Normal";
                }
            }

            ImportEngineeringObjectXml(element, fontPart, ctx, null);
        }

        private static void ImportAttributeElement(XElement child, object obj, string attributeName, HmiUnifiedXmlImportContext ctx)
        {
            var refNameEl = child.Element("HmiTagReferenceName");
            if (refNameEl != null)
            {
                ApplyHmiTagReferenceByName(child, obj, attributeName, ctx);
                return;
            }

            if (child.Element("Item") != null)
            {
                object attr;
                try
                {
                    attr = TryGetOpennessAttributeObject(obj, attributeName);
                }
                catch
                {
                    return;
                }

                if (IsMultilingualTextValue(attr))
                {
                    ImportMultilingualTextXml(child, attr, ctx);
                }

                return;
            }

            var currentList = GetRawEngineeringMember(obj, attributeName);
            if (HmiUnifiedXmlFormat.IsStringList(currentList))
            {
                ImportStringListElement(child, obj, attributeName, (IEnumerable<string>)currentList, ctx);
                return;
            }

            if (child.HasElements)
            {
                object attr;
                try
                {
                    attr = TryReadPropertyOrAttribute(obj, attributeName);
                }
                catch
                {
                    return;
                }

                if (IsNestedEngineeringObject(attr))
                {
                    if (string.Equals(attributeName, "ValueConverter", StringComparison.Ordinal)
                        && child.Element("MappingTable") != null)
                    {
                        var mappingTable = GetProperty(attr, "MappingTable");
                        if (mappingTable != null)
                        {
                            ImportMappingTableXml(child.Element("MappingTable"), mappingTable);
                        }

                        ImportEngineeringObjectXml(
                            child,
                            attr,
                            ctx,
                            new HashSet<string>(StringComparer.Ordinal) { "MappingTable" });
                        return;
                    }

                    ImportEngineeringObjectXml(child, attr, ctx, null);
                }

                return;
            }

            var text = HmiUnifiedXmlFormat.GetElementText(child);
            object current;
            try
            {
                current = TryReadPropertyOrAttribute(obj, attributeName);
            }
            catch
            {
                return;
            }

            if (IsColorValue(current))
            {
                var colorValue = HmiUnifiedXmlFormat.ParseColorHex(text, current.GetType());
                SetEngineeringAttributeValue(obj, attributeName, colorValue);
                return;
            }

            if (current is bool || string.Equals(current.GetType().Name, "Boolean", StringComparison.Ordinal))
            {
                if (bool.TryParse(text, out var boolValue))
                {
                    SetEngineeringAttributeValue(obj, attributeName, boolValue);
                }

                return;
            }

            SetObjectAttributeOrProperty(obj, attributeName, text);
        }

        private static void SetEngineeringAttributeValue(object obj, string attributeName, object value)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(obj, "SetAttribute", out _, out var err, attributeName, value))
            {
                throw new InvalidOperationException(string.IsNullOrEmpty(err) ? "SetAttribute failed" : err);
            }
        }

        private static void ApplyHmiTagReferenceByName(
            XElement child,
            object target,
            string attributeName,
            HmiUnifiedXmlImportContext ctx)
        {
            var refName = child.Element("HmiTagReferenceName")?.Value;
            if (string.IsNullOrWhiteSpace(refName) || ctx?.TagTableForReferences == null)
            {
                return;
            }

            var tags = GetProperty(ctx.TagTableForReferences, "Tags");
            var resolved = InvokeFind(tags, refName.Trim());
            if (resolved == null)
            {
                throw new InvalidOperationException("HmiTag reference not found in tag table: " + refName.Trim());
            }

            SetEngineeringAttributeValue(target, attributeName, resolved);
        }

        /// <summary>
        /// True when the attribute already holds the scalar of <paramref name="element"/> in the export's text form (enum
        /// name, 0xAARRGGBB color, invariant culture). Such values are not written again, so fields that TIA disables for
        /// the object (e.g. AcquisitionCycle of an internal tag) round-trip without "Set is not allowed" warnings.
        /// </summary>
        internal static bool IsUnchangedXmlScalar(object obj, string attributeName, XElement element)
        {
            if (obj == null || element == null || element.HasElements)
            {
                return false;
            }

            object current;
            try
            {
                current = GetRawEngineeringMember(obj, attributeName);
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is InvalidOperationException || ex is NotSupportedException)
            {
                return false;
            }

            if (current != null && !(current is string) && !(current is Enum) && !current.GetType().IsPrimitive
                && !(current is decimal) && !IsColorValue(current))
            {
                return false;
            }

            string text;
            if (current == null)
            {
                text = string.Empty;
            }
            else if (IsColorValue(current))
            {
                text = HmiUnifiedXmlFormat.ColorToHex(current);
            }
            else
            {
                text = current is Enum e ? e.ToString() : Convert.ToString(current, CultureInfo.InvariantCulture);
            }

            return string.Equals(text, HmiUnifiedXmlFormat.GetElementText(element), StringComparison.Ordinal);
        }

        private static object TryGetAttributeValue(object obj, string attributeName)
        {
            try
            {
                return TryReadPropertyOrAttribute(obj, attributeName);
            }
            catch
            {
                return null;
            }
        }

        private static bool TryInvokeDeleteWithBool(object target, bool includeSubObjects)
        {
            if (target == null)
            {
                return false;
            }

            var m = target.GetType().GetMethod(
                "Delete",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(bool) },
                null);
            if (m == null)
            {
                return false;
            }

            m.Invoke(target, new object[] { includeSubObjects });
            return true;
        }

        private static void ExportMappingTableXml(object mappingTable, XElement parent, HmiUnifiedXmlExportContext ctx)
        {
            if (mappingTable == null || parent == null)
            {
                return;
            }

            var conditionType = TryGetAttributeValue(mappingTable, "ConditionType");
            if (conditionType != null)
            {
                var conditionText = conditionType is Enum enumValue
                    ? enumValue.ToString()
                    : Convert.ToString(conditionType, CultureInfo.InvariantCulture);
                HmiUnifiedXmlFormat.SetScalarElement(parent, "ConditionType", conditionText);
            }

            var entries = GetRawEngineeringMember(mappingTable, "Entries");
            if (entries == null || GetCompositionCount(entries) == 0)
            {
                return;
            }

            var conditionKey = (conditionType?.ToString() ?? string.Empty)
                .Replace("-", string.Empty)
                .Replace("_", string.Empty);
            var isRange = string.Equals(conditionKey, "Range", StringComparison.OrdinalIgnoreCase);

            for (var i = 0; i < GetCompositionCount(entries); i++)
            {
                var entry = GetCompositionItem(entries, i);
                var entryTypeName = entry?.GetType().Name ?? string.Empty;
                var isSingleBit = string.Equals(conditionKey, "Singlebit", StringComparison.OrdinalIgnoreCase);
                if (isSingleBit && string.Equals(entryTypeName, "MappingTableEntryRange", StringComparison.Ordinal))
                {
                    continue;
                }

                var entryElement = new XElement("Entry");
                parent.Add(entryElement);

                if (isRange)
                {
                    ExportRangeMappingEntryXml(entry, entryElement);
                }
                else
                {
                    ExportSingleBitMappingEntryXml(entry, entryElement);
                }
            }
        }

        private static void ExportRangeMappingEntryXml(object entry, XElement entryElement)
        {
            if (TryReadRangeLimit(entry, "From", out var from))
            {
                HmiUnifiedXmlFormat.SetScalarElement(
                    entryElement,
                    "From",
                    from.ToString(CultureInfo.InvariantCulture));
            }

            if (TryReadRangeLimit(entry, "To", out var to))
            {
                HmiUnifiedXmlFormat.SetScalarElement(
                    entryElement,
                    "To",
                    to.ToString(CultureInfo.InvariantCulture));
            }

            ExportMappingEntryValueXml(entry, entryElement);
            ExportOptionalMappingEntryScalar(entry, entryElement, "Relevant");
        }

        private static void ExportSingleBitMappingEntryXml(object entry, XElement entryElement)
        {
            ExportOptionalMappingEntryScalar(entry, entryElement, "Condition");
            ExportOptionalMappingEntryScalar(entry, entryElement, "Relevant");
            ExportMappingEntryValueXml(entry, entryElement);
        }

        private static void ExportOptionalMappingEntryScalar(object entry, XElement parent, string attributeName)
        {
            var value = TryGetAttributeValue(entry, attributeName);
            if (value != null)
            {
                HmiUnifiedXmlFormat.SetScalarElement(parent, attributeName, value);
            }
        }

        private static void ExportMappingEntryValueXml(object entry, XElement entryElement)
        {
            object value;
            try
            {
                value = TryReadPropertyOrAttribute(entry, "Value");
            }
            catch
            {
                value = GetRawEngineeringMember(entry, "Value");
            }

            if (value == null || IsMissingEngineeringMember(value))
            {
                return;
            }

            var normalizedHex = HmiUnifiedXmlFormat.NormalizeColorToHex(value);
            if (!string.IsNullOrEmpty(normalizedHex)
                && normalizedHex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && normalizedHex.Length == 10)
            {
                HmiUnifiedXmlFormat.SetScalarElement(entryElement, "Value", normalizedHex);
                return;
            }

            if (IsColorValue(value))
            {
                HmiUnifiedXmlFormat.SetScalarElement(entryElement, "Value", HmiUnifiedXmlFormat.ColorToHex(value));
                return;
            }

            if (IsNestedEngineeringObject(value))
            {
                var valueElement = new XElement("Value");
                entryElement.Add(valueElement);
                ExportEngineeringObjectXml(value, valueElement, new HmiUnifiedXmlExportContext());
                if (!valueElement.HasElements && string.IsNullOrWhiteSpace(valueElement.Value))
                {
                    valueElement.Remove();
                }

                return;
            }

            HmiUnifiedXmlFormat.SetScalarElement(entryElement, "Value", value);
        }

        private static void ImportMappingTableXml(XElement mappingTableElement, object mappingTable)
        {
            if (mappingTableElement == null || mappingTable == null)
            {
                return;
            }

            var conditionTypeName = HmiUnifiedXmlFormat.GetElementText(mappingTableElement.Element("ConditionType"));
            if (string.IsNullOrWhiteSpace(conditionTypeName))
            {
                return;
            }

            var conditionType = ResolveOpennessEnumType("ConditionType");
            var conditionValue = Enum.Parse(conditionType, conditionTypeName.Trim(), true);
            SetObjectAttributeOrPropertyValue(mappingTable, "ConditionType", conditionValue);

            var entries = GetRawEngineeringMember(mappingTable, "Entries");
            if (entries == null)
            {
                throw new InvalidOperationException("MappingTable has no Entries.");
            }

            var conditionKey = conditionTypeName.Trim().Replace("-", string.Empty).Replace("_", string.Empty);
            if (string.Equals(conditionKey, "Singlebit", StringComparison.OrdinalIgnoreCase))
            {
                ImportSingleBitMappingEntries(mappingTableElement, entries);
                return;
            }

            if (string.Equals(conditionKey, "Range", StringComparison.OrdinalIgnoreCase))
            {
                ImportRangeMappingEntries(mappingTableElement, entries);
                return;
            }

            if (string.Equals(conditionKey, "Bitmask", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var entryElement in mappingTableElement.Elements("Entry"))
                {
                    var entry = InvokeMappingTableEntriesCreateMultiBit(entries);
                    if (entry == null)
                    {
                        continue;
                    }

                    var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                    ImportEngineeringObjectXml(entryElement, entry, ctx, null);
                }
            }
        }

        private static void ImportRangeMappingEntries(XElement mappingTableElement, object entries)
        {
            ClearMappingTableEntries(entries);

            foreach (var entryElement in mappingTableElement.Elements("Entry"))
            {
                var entry = InvokeMappingTableEntriesCreateRange(entries);
                if (entry == null)
                {
                    throw new InvalidOperationException(
                        "Failed to create MappingTableEntryRange; Openness Entries.Create<MappingTableEntryRange>() unavailable.");
                }

                SetRangeMappingEntryFromXml(entryElement, entry);
            }
        }

        private static void SetRangeMappingEntryFromXml(XElement entryElement, object entry)
        {
            var from = ReadXmlRangeLimit(entryElement, true);
            var to = ReadXmlRangeLimit(entryElement, false);
            var valueElement = entryElement.Element("Value");
            if (valueElement == null)
            {
                throw new FormatException("Range mapping Entry element requires a Value child element.");
            }

            var relevant = 1;
            var relevantElement = entryElement.Element("Relevant");
            if (relevantElement != null
                && int.TryParse(
                    HmiUnifiedXmlFormat.GetElementText(relevantElement),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var parsedRelevant))
            {
                relevant = parsedRelevant;
            }

            SetRangeMappingEntry(entry, from, to, HmiUnifiedXmlFormat.GetElementText(valueElement), relevant);
        }

        private static double ReadXmlRangeLimit(XElement entryElement, bool isFrom)
        {
            var names = isFrom
                ? new[] { "From", "LowerLimit", "Lower", "Minimum", "Min" }
                : new[] { "To", "UpperLimit", "Upper", "Maximum", "Max" };
            foreach (var name in names)
            {
                var element = entryElement.Element(name);
                if (element == null)
                {
                    continue;
                }

                if (double.TryParse(
                        HmiUnifiedXmlFormat.GetElementText(element),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var directLimit))
                {
                    return directLimit;
                }

                var nestedValue = element.Element("Value");
                if (nestedValue != null
                    && double.TryParse(
                        HmiUnifiedXmlFormat.GetElementText(nestedValue),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var nestedLimit))
                {
                    return nestedLimit;
                }
            }

            throw new FormatException(
                "Range mapping Entry element requires a numeric "
                + names[0] + " limit (or " + string.Join("/", names.Skip(1)) + ").");
        }

        private static void ImportSingleBitMappingEntries(XElement mappingTableElement, object entries)
        {
            var singleBitXml = mappingTableElement.Elements("Entry").ToList();
            if (singleBitXml.Count == 0)
            {
                return;
            }

            if (GetCompositionCount(entries) == 0)
            {
                InvokeMappingTableEntriesCreateSingleBit(entries);
            }

            var entryCount = GetCompositionCount(entries);
            for (var i = 0; i < singleBitXml.Count && i < entryCount; i++)
            {
                var entryElement = singleBitXml[i];
                var entry = GetCompositionItem(entries, i);
                if (entry == null)
                {
                    continue;
                }

                if (string.Equals(entry.GetType().Name, "MappingTableEntryRange", StringComparison.Ordinal))
                {
                    continue;
                }

                var conditionElement = entryElement.Element("Condition");
                var condition = conditionElement != null
                    && int.TryParse(
                        HmiUnifiedXmlFormat.GetElementText(conditionElement),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var parsedCondition)
                    ? parsedCondition
                    : i;

                var valueElement = entryElement.Element("Value");
                if (valueElement == null)
                {
                    continue;
                }

                var rawValue = HmiUnifiedXmlFormat.GetElementText(valueElement);
                try
                {
                    var coercedValue = CoerceMappingEntryValue(entry, rawValue);
                    SetMappingTableEntry(entry, condition, coercedValue);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        "Failed to import Singlebit mapping entry " + i + ": " + ex.Message,
                        ex);
                }
            }
        }

        private static object InvokeMappingTableEntriesCreateRange(object entries)
        {
            var rangeType = ResolveMappingTableEntryRangeType();
            if (rangeType == null)
            {
                return null;
            }

            foreach (var m in entries.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(m.Name, "Create", StringComparison.Ordinal) || !m.IsGenericMethodDefinition)
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length != 0)
                {
                    continue;
                }

                try
                {
                    var generic = m.MakeGenericMethod(rangeType);
                    return generic.Invoke(entries, null);
                }
                catch
                {
                    // try next overload
                }
            }

            return null;
        }

        private static Type ResolveMappingTableEntryRangeType()
        {
            try
            {
                return ResolveOpennessType("Siemens.Engineering.HmiUnified.UI.Dynamization.Tag.MappingTableEntryRange");
            }
            catch
            {
                var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
                return unifiedAsm?.GetTypes().FirstOrDefault(t => string.Equals(t.Name, "MappingTableEntryRange", StringComparison.Ordinal));
            }
        }

        private static object InvokeMappingTableEntriesCreateMultiBit(object entries)
        {
            var bitDynType = ResolveOpennessEnumType("BitDynamizationType");
            object multiBitValue;
            try
            {
                multiBitValue = Enum.Parse(bitDynType, "MultiBit", true);
            }
            catch
            {
                multiBitValue = Enum.Parse(bitDynType, "Multibit", true);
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

                var created = m.Invoke(entries, new[] { multiBitValue });
                if (created == null)
                {
                    return null;
                }

                if (created is IEnumerable en && !(created is string))
                {
                    foreach (var item in en)
                    {
                        if (item != null)
                        {
                            return item;
                        }
                    }
                }

                return created;
            }

            return null;
        }
    }
}
