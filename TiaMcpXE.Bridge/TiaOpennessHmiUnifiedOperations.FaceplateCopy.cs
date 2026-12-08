// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string FaceplateInterfaceCopyMethod = "tia.project.hmi_unified.screen.faceplate_interface_copy";

        /// <summary>
        /// Copies the interface values and tag/script links of one faceplate instance to other instances of the same
        /// faceplate type on a screen (bug report: 29 faceplates had to be wired by hand). Per interface
        /// property the target's dynamizations are replaced by the source's (copied through the screen XML form, so tag
        /// mappings and scripts keep their settings); a property without dynamization copies its static Value. Targets
        /// with another ContainedType are skipped. <paramref name="tagReplace"/> ({"from":"_1","to":"_{n}"}) rewrites tag
        /// names per target, {n} being the trailing number of the target name.
        /// </summary>
        public static object CopyFaceplateInterface(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string source,
            string targets,
            string properties,
            string tagReplace,
            bool dryRun)
        {
            RequireName(screenName, FaceplateInterfaceCopyMethod);
            RequireName(source, FaceplateInterfaceCopyMethod);
            RequireName(targets, FaceplateInterfaceCopyMethod);
            var screen = ResolveScreen(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, screenName, FaceplateInterfaceCopyMethod);
            var items = EnumerateComposition(GetProperty(screen, "ScreenItems")).Cast<object>().ToList();
            var sourceItem = items.FirstOrDefault(i => string.Equals(ObjectName(i), source.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Screen item '" + source.Trim() + "' not found on screen '" + screenName.Trim() + "'.",
                    "List the items with TiaHmiUnified(itemList, screen).");
            var sourceInterfaces = GetProperty(sourceItem, "Interface");
            if (!IsPartComposition(sourceInterfaces))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "'" + ObjectName(sourceItem) + "' (" + sourceItem.GetType().Name + ") has no Interface; source must be a faceplate or custom control.",
                    null);
            }

            var sourceType = TiaOpennessProjectOperations.GetStringProperty(sourceItem, "ContainedType");
            var sourceElements = EnumerateComposition(sourceInterfaces).Cast<object>().ToList();
            var selected = SelectInterfaceProperties(sourceElements, properties);
            var replace = ParseTagReplace(tagReplace);
            var targetItems = SelectFaceplateTargets(items, sourceItem, targets);

            var planned = new List<object>();
            var skipped = new List<object>();
            var changes = 0;
            foreach (var target in targetItems)
            {
                var targetType = TiaOpennessProjectOperations.GetStringProperty(target, "ContainedType");
                var targetInterfaces = GetProperty(target, "Interface");
                if (!IsPartComposition(targetInterfaces) || !string.Equals(targetType, sourceType, StringComparison.Ordinal))
                {
                    skipped.Add(new
                    {
                        name = ObjectName(target),
                        reason = IsPartComposition(targetInterfaces)
                            ? "ContainedType '" + targetType + "' differs from the source '" + sourceType + "'"
                            : "no Interface (" + target.GetType().Name + ")"
                    });
                    continue;
                }

                var number = Regex.Match(ObjectName(target), @"(\d+)$").Groups[1].Value;
                var propertyResults = new List<object>();
                foreach (var sourceElement in selected)
                {
                    var propertyName = TiaOpennessProjectOperations.GetStringProperty(sourceElement, "PropertyName");
                    var targetElement = EnumerateComposition(targetInterfaces).Cast<object>().FirstOrDefault(e => string.Equals(
                        TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName"), propertyName, StringComparison.Ordinal));
                    if (targetElement == null)
                    {
                        propertyResults.Add(new { propertyName, skipped = "the target has no interface property " + propertyName });
                        continue;
                    }

                    var sourceDynamizations = new XElement("InterfaceProperty");
                    var dynamizationCount = ExportDynamizationsXml(GetProperty(sourceElement, "Dynamizations"), sourceDynamizations, new HmiUnifiedXmlExportContext());
                    var tags = new List<string>();
                    foreach (var tagElement in sourceDynamizations.Descendants("Tag"))
                    {
                        if (replace != null && tagElement.Value.Length > 0)
                        {
                            tagElement.Value = tagElement.Value.Replace(replace.Item1, replace.Item2.Replace("{n}", number));
                        }

                        if (tagElement.Value.Length > 0)
                        {
                            tags.Add(tagElement.Value);
                        }
                    }

                    var before = EnumerateComposition(GetProperty(targetElement, "Dynamizations")).Cast<object>()
                        .Select(d => Convert.ToString(TryReadPropertyOrAttribute(d, "DynamizationType"), System.Globalization.CultureInfo.InvariantCulture))
                        .ToList();
                    var value = dynamizationCount == 0 ? GetRawEngineeringMember(sourceElement, "Value") : null;
                    var warnings = new List<string>();
                    if (!dryRun)
                    {
                        foreach (var existing in EnumerateComposition(GetProperty(targetElement, "Dynamizations")).Cast<object>().ToList())
                        {
                            InvokeDelete(existing, "Dynamization not found.");
                        }

                        if (dynamizationCount > 0)
                        {
                            ImportDynamizationsXml(sourceDynamizations, targetElement, warnings);
                        }
                        else if (value != null)
                        {
                            SetObjectAttributeOrPropertyValue(targetElement, "Value", value);
                        }
                    }

                    changes++;
                    propertyResults.Add(new
                    {
                        propertyName,
                        replacedDynamizations = before.Count > 0 ? before : null,
                        dynamizations = dynamizationCount,
                        tags = tags.Count > 0 ? tags : null,
                        value = dynamizationCount == 0 ? HmiAttributeReader.ToJsonValue(value, 0, null) : null,
                        warnings = warnings.Count > 0 ? warnings : null
                    });
                }

                planned.Add(new { name = ObjectName(target), properties = propertyResults });
            }

            return new
            {
                dryRun,
                updated = !dryRun && changes > 0,
                summary = (dryRun ? "Plan: " : string.Empty) + changes + " interface propert" + (changes == 1 ? "y" : "ies") + " on "
                    + planned.Count + " instance(s) of " + sourceType + " " + (dryRun ? "would be" : "were") + " copied from '" + ObjectName(sourceItem) + "'"
                    + (skipped.Count > 0 ? "; " + skipped.Count + " skipped" : string.Empty) + "."
                    + (dryRun ? " Call again with dryRun false to apply." : string.Empty),
                screenName = screenName.Trim(),
                source = ObjectName(sourceItem),
                containedType = sourceType,
                properties = selected.Select(e => TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName")).ToList(),
                targets = planned,
                skipped = skipped.Count > 0 ? skipped : null
            };
        }

        private static List<object> SelectInterfaceProperties(List<object> sourceElements, string properties)
        {
            var names = SplitList(properties);
            if (names.Count == 0)
            {
                return sourceElements;
            }

            var available = sourceElements.Select(e => TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName")).ToList();
            var unknown = names.Where(n => !available.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            if (unknown.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Interface propert" + (unknown.Count == 1 ? "y" : "ies") + " not found on the source: " + string.Join(", ", unknown) + ". Nothing was changed.",
                    "Interface properties of the source: " + string.Join(", ", available) + ".");
            }

            return sourceElements.Where(e => names.Contains(TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName"), StringComparer.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Target items by name; an entry with * or ? is a wildcard over the screen item names. The source is left out.</summary>
        internal static List<T> SelectFaceplateTargets<T>(IList<T> items, T sourceItem, string targets)
        {
            var result = new List<T>();
            var missing = new List<string>();
            foreach (var entry in SplitList(targets))
            {
                if (entry.IndexOfAny(new[] { '*', '?' }) >= 0)
                {
                    var pattern = new Regex("^" + Regex.Escape(entry).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase);
                    result.AddRange(items.Where(i => pattern.IsMatch(ObjectName(i))));
                    continue;
                }

                var item = items.FirstOrDefault(i => string.Equals(ObjectName(i), entry, StringComparison.OrdinalIgnoreCase));
                if (item == null)
                {
                    missing.Add(entry);
                }
                else
                {
                    result.Add(item);
                }
            }

            if (missing.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Target item" + (missing.Count == 1 ? string.Empty : "s") + " not found on the screen: " + string.Join(", ", missing) + ". Nothing was changed.",
                    "Use exact item names or a wildcard such as instCommInfo_*.");
            }

            return result.Where(i => !ReferenceEquals(i, sourceItem)).Distinct().ToList();
        }

        /// <summary>{"from":"_1","to":"_{n}"} as (from, to); null when not given.</summary>
        internal static Tuple<string, string> ParseTagReplace(string tagReplace)
        {
            if (string.IsNullOrWhiteSpace(tagReplace))
            {
                return null;
            }

            var pairs = McpBulkArguments.ParseObject(tagReplace, "tagReplace").ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
            if (!pairs.TryGetValue("from", out var from) || string.IsNullOrEmpty(from) || !pairs.TryGetValue("to", out var to) || to == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "tagReplace needs from and to, e.g. {\"from\":\"_1\",\"to\":\"_{n}\"}. Nothing was changed.",
                    "{n} is the trailing number of each target name (instCommInfo_7 gives 7).");
            }

            return Tuple.Create(from, to);
        }

        private static List<string> SplitList(string value)
        {
            var text = (value ?? string.Empty).Trim();
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                text = text.Trim('[', ']');
            }

            return text.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim().Trim('"').Trim())
                .Where(s => s.Length > 0)
                .ToList();
        }
    }
}
