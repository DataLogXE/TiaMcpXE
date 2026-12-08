// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private static readonly HashSet<string> ScreenXmlReservedElements = new HashSet<string>(StringComparer.Ordinal)
        {
            "ScreenItems", "Dynamizations", "EventHandlers", "PropertyEventHandlers"
        };

        public static object ExportScreenXml(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string exportDir,
            string fileName)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.export_xml");
            RequireDirectory(exportDir, "exportDir", "tia.project.hmi_unified.screen.export_xml");

            var screen = ResolveScreen(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                screenName,
                "tia.project.hmi_unified.screen.export_xml");

            var root = BuildScreenXml(screen, out var itemCount, out var dynamizationCount);
            var filePath = ResolveXmlFilePath(exportDir, screenName.Trim(), fileName);
            WriteXmlDocument(root, filePath);
            HmiXmlImportPolicy.RecordExport("screen", deviceKey, screenName, DateTime.UtcNow);

            return new
            {
                exported = true,
                exportDir = Path.GetFullPath(exportDir.Trim()),
                file = filePath,
                itemCount,
                dynamizationCount,
                estimatedImportDurationS = HmiXmlImportPolicy.EstimateScreenImportSeconds(itemCount),
                hint = "To read items use TiaHmiUnified(get, screen) or itemGet with detail full (properties, dynamizations, "
                    + "interface values) without a file; to change them use itemSet, itemBindTag, itemUnbind, "
                    + "faceplateInterfaceCopy (several items per call). A re-import replaces the whole screen (about "
                    + HmiXmlImportPolicy.EstimateScreenImportSeconds(itemCount) + " s here); see TiaHmiUnified(help, topic="
                    + HmiXmlImportPolicy.HelpTopic + ")."
            };
        }

        /// <summary>The custom XML of a screen (schemaVersion 1) as exportXml writes it; also the base of the import plan.</summary>
        private static XElement BuildScreenXml(object screen, out int itemCount, out int dynamizationCount)
        {
            var root = HmiUnifiedXmlFormat.CreateDocumentRoot(HmiUnifiedXmlFormat.ScreenRootName);
            var ctx = new HmiUnifiedXmlExportContext();
            ExportEngineeringObjectXml(screen, root, ctx);

            // The screen's own scripts (Loaded, Unloaded, property events) and dynamizations; the export left them out
            // before and still answered exported true.
            dynamizationCount = ExportScreenItemExtensionsXml(screen, root, ctx);

            var itemsElement = new XElement("ScreenItems");
            root.Add(itemsElement);
            itemCount = 0;

            foreach (var item in EnumerateComposition(GetProperty(screen, "ScreenItems")))
            {
                var itemElement = new XElement("ScreenItem");
                itemsElement.Add(itemElement);
                HmiUnifiedXmlFormat.SetScalarElement(itemElement, "Type", item.GetType().Name);
                ExportEngineeringObjectXml(item, itemElement, ctx);
                dynamizationCount += ExportScreenItemExtensionsXml(item, itemElement, ctx);
                itemCount++;
            }

            return root;
        }

        public static object ImportScreenXml(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string screenName,
            string importDir,
            string fileName,
            string justification = null,
            string missingOperation = null,
            bool confirmReplace = false,
            bool applyAsDirect = false,
            bool saveFirst = false)
        {
            RequireName(screenName, "tia.project.hmi_unified.screen.import_xml");
            RequireDirectory(importDir, "importDir", "tia.project.hmi_unified.screen.import_xml");
            var reason = HmiXmlImportPolicy.RequireJustification(justification, missingOperation, "screen '" + screenName.Trim() + "'");

            var filePath = ResolveXmlFilePath(importDir, screenName.Trim(), fileName);
            var root = ReadXmlDocument(filePath, HmiUnifiedXmlFormat.ScreenRootName);

            var xmlScreenName = root.Element("Name")?.Value;
            if (!string.IsNullOrWhiteSpace(xmlScreenName)
                && !string.Equals(xmlScreenName, screenName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "XML Name '" + xmlScreenName + "' does not match requested screen name '" + screenName.Trim() + "'.");
            }

            var hmi = ResolveHmiSoftware(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                "tia.project.hmi_unified.screen.import_xml");
            // Re-import a screen in the screen group that holds it; new screens go to the root level.
            var screens = FindScreen(hmi, screenName)?.Composition ?? GetProperty(hmi, "Screens");
            var roundTripHint = HmiXmlImportPolicy.RoundTripHint("screen", deviceKey, screenName, DateTime.UtcNow);
            var current = InvokeFind(screens, screenName.Trim());
            var existingItemCount = current == null ? 0 : EnumerateComposition(GetProperty(current, "ScreenItems")).Cast<object>().Count();
            if (current != null && existingItemCount > 0 && !confirmReplace)
            {
                // Never replace a screen with content without showing what changes and the direct way.
                return PlanScreenImport(tiaPortalInstance, tiaPortalType, projectKey, current, root, screenName.Trim(), deviceKey, existingItemCount, applyAsDirect, roundTripHint);
            }

            if (applyAsDirect)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "applyAsDirect applies the differences of a file to an existing screen with items; screen '" + screenName.Trim()
                    + "' " + (current == null ? "does not exist" : "has no items") + ". Nothing was imported.",
                    "Import it without applyAsDirect.");
            }

            var saved = EnsureSavedBeforeImport(tiaPortalInstance, tiaPortalType, projectKey, saveFirst, "screen '" + screenName.Trim() + "'");
            var warnings = new List<string>();
            var itemCount = 0;
            var dynamizationCount = 0;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            // No project transaction around the import: screen items created inside one get no layer
            // (IReferenceExpandoAttributes without the layer reference), and opening the screen in the TIA editor then ends
            // TIA Portal with an ArgumentNullException in ScreenZOrderService (checked in the project file).
            // A failed import still removes the half-built screen in the catch below.
            try
            {
                var existing = InvokeFind(screens, screenName.Trim());
                if (existing != null)
                {
                    InvokeDelete(existing, "Screen '" + screenName.Trim() + "' not found.");
                }

                var screen = InvokeCreate(screens, screenName.Trim());
                var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                ImportEngineeringObjectXml(root, screen, ctx, ScreenXmlReservedElements);
                warnings.AddRange(ctx.Warnings);
                ImportPropertyEventHandlersXml(root, screen, warnings);
                dynamizationCount += ImportDynamizationsXml(root, screen, warnings);
                ImportEventHandlersXml(root, screen, warnings);

                var itemsElement = root.Element("ScreenItems");
                if (itemsElement != null)
                {
                    var counts = ImportScreenItemsXml(itemsElement, screen, warnings);
                    itemCount = counts.ItemCount;
                    dynamizationCount += counts.DynamizationCount;
                }
            }
            catch
            {
                var failed = InvokeFind(screens, screenName.Trim());
                if (failed != null)
                {
                    try
                    {
                        InvokeDelete(failed, "rollback screen");
                    }
                    catch
                    {
                        // best-effort rollback
                    }
                }

                throw;
            }

            return new
            {
                imported = true,
                importDir = Path.GetFullPath(importDir.Trim()),
                file = filePath,
                name = screenName.Trim(),
                justification = reason,
                replaced = current != null,
                saved,
                itemCount,
                dynamizationCount,
                durationS = (int)Math.Round(stopwatch.Elapsed.TotalSeconds),
                warnings = warnings.ToArray(),
                hint = roundTripHint
            };
        }

        private static int ExportScreenItemExtensionsXml(object item, XElement itemElement, HmiUnifiedXmlExportContext ctx)
        {
            var count = 0;
            count += ExportPointsXml(item, itemElement);

            var dynamizations = GetProperty(item, "Dynamizations");
            if (dynamizations != null)
            {
                count += ExportDynamizationsXml(dynamizations, itemElement, ctx);
            }

            ExportEventHandlersXml(item, itemElement, ctx);
            ExportPropertyEventHandlersXml(item, itemElement, ctx);
            count += ExportInterfaceXml(item, itemElement, ctx);
            return count;
        }

        /// <summary>
        /// Property event handlers (PropertyName, EventType Change or QualityCodeChange, script); written only when the
        /// object has some, so files of screens without them stay unchanged.
        /// </summary>
        private static void ExportPropertyEventHandlersXml(object owner, XElement ownerElement, HmiUnifiedXmlExportContext ctx)
        {
            var handlers = EnumerateComposition(GetProperty(owner, "PropertyEventHandlers")).Cast<object>().ToList();
            if (handlers.Count == 0)
            {
                return;
            }

            var handlersElement = new XElement("PropertyEventHandlers");
            ownerElement.Add(handlersElement);
            foreach (var handler in handlers)
            {
                var handlerElement = new XElement("PropertyEventHandler");
                handlersElement.Add(handlerElement);
                HmiUnifiedXmlFormat.SetScalarElement(handlerElement, "PropertyName", TryReadPropertyOrAttribute(handler, "PropertyName"));
                HmiUnifiedXmlFormat.SetScalarElement(handlerElement, "EventType", TryReadPropertyOrAttribute(handler, "EventType"));
                var script = TryGetOpennessAttributeObject(handler, "Script");
                if (IsNestedEngineeringObject(script))
                {
                    ExportEngineeringObjectXml(script, handlerElement, ctx);
                }
            }
        }

        private static void ImportPropertyEventHandlersXml(XElement ownerElement, object owner, List<string> warnings)
        {
            var handlersElement = ownerElement.Element("PropertyEventHandlers");
            if (handlersElement == null)
            {
                return;
            }

            var handlers = GetProperty(owner, "PropertyEventHandlers");
            var create = handlers?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Length == 2);
            if (create == null)
            {
                warnings.Add("'" + ObjectName(owner) + "' has no PropertyEventHandlers composition; its property event scripts were not imported.");
                return;
            }

            var enumType = create.GetParameters()[1].ParameterType;
            foreach (var handlerElement in handlersElement.Elements("PropertyEventHandler"))
            {
                var propertyName = handlerElement.Element("PropertyName")?.Value?.Trim();
                var eventType = handlerElement.Element("EventType")?.Value?.Trim();
                try
                {
                    RequireDefinedEnumName(enumType, "EventType", eventType);
                    var handler = create.Invoke(handlers, new[] { propertyName, Enum.Parse(enumType, eventType, true) });
                    var script = TryGetOpennessAttributeObject(handler, "Script");
                    if (IsNestedEngineeringObject(script))
                    {
                        var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                        ImportEngineeringObjectXml(
                            handlerElement,
                            script,
                            ctx,
                            new HashSet<string>(StringComparer.Ordinal) { "PropertyName", "EventType" });
                        warnings.AddRange(ctx.Warnings);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add("Property event handler " + propertyName + "/" + eventType + " on '" + ObjectName(owner)
                        + "' import failed: " + (ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException.Message : ex.Message));
                }
            }
        }

        /// <summary>
        /// Interface of a faceplate container or custom control: per element PropertyName, the static Value and its own
        /// Dynamizations (bug report: the export left the interface out and still answered exported true).
        /// </summary>
        private static int ExportInterfaceXml(object item, XElement itemElement, HmiUnifiedXmlExportContext ctx)
        {
            var interfaces = GetProperty(item, "Interface");
            if (!IsPartComposition(interfaces))
            {
                return 0;
            }

            var interfaceElement = new XElement("Interface");
            itemElement.Add(interfaceElement);
            var count = 0;
            foreach (var element in EnumerateComposition(interfaces))
            {
                var propertyElement = new XElement("InterfaceProperty");
                interfaceElement.Add(propertyElement);
                HmiUnifiedXmlFormat.SetScalarElement(propertyElement, "PropertyName", TryReadPropertyOrAttribute(element, "PropertyName"));
                var value = GetRawEngineeringMember(element, "Value");
                if (value != null && !IsNestedEngineeringObject(value))
                {
                    var valueElement = new XElement(
                        "Value",
                        string.Equals(value.GetType().Name, "Color", StringComparison.Ordinal)
                            ? HmiUnifiedXmlFormat.ColorToHex(value)
                            : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                    valueElement.SetAttributeValue("type", value.GetType().Name);
                    propertyElement.Add(valueElement);
                }

                var dynamizations = GetProperty(element, "Dynamizations");
                if (dynamizations != null)
                {
                    count += ExportDynamizationsXml(dynamizations, propertyElement, ctx);
                }
            }

            return count;
        }

        /// <summary>Sets Value and recreates the Dynamizations of each exported interface property on the new item.</summary>
        private static int ImportInterfaceXml(XElement itemElement, object item, List<string> warnings)
        {
            var interfaceElement = itemElement.Element("Interface");
            if (interfaceElement == null)
            {
                return 0;
            }

            var interfaces = GetProperty(item, "Interface");
            if (!IsPartComposition(interfaces))
            {
                warnings.Add("Screen item '" + ObjectName(item) + "' has no Interface; the exported interface properties were not imported.");
                return 0;
            }

            var count = 0;
            foreach (var propertyElement in interfaceElement.Elements("InterfaceProperty"))
            {
                var propertyName = propertyElement.Element("PropertyName")?.Value;
                var element = EnumerateComposition(interfaces).Cast<object>().FirstOrDefault(e => string.Equals(
                    TiaOpennessProjectOperations.GetStringProperty(e, "PropertyName"), propertyName, StringComparison.OrdinalIgnoreCase));
                if (element == null)
                {
                    warnings.Add("Interface property '" + propertyName + "' does not exist on '" + ObjectName(item) + "' (other faceplate type or version).");
                    continue;
                }

                var valueElement = propertyElement.Element("Value");
                var current = GetRawEngineeringMember(element, "Value");
                if (valueElement != null)
                {
                    try
                    {
                        // A tag parameter starts without a value (null); it takes the tag name as text.
                        if (current == null)
                        {
                            SetAttributePath(element, "Value", valueElement.Value);
                        }
                        else
                        {
                            SetObjectAttributeOrPropertyValue(element, "Value", CoerceStringToPropertyType(current.GetType(), valueElement.Value));
                        }
                    }
                    catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is TargetInvocationException || ex is OverflowException)
                    {
                        warnings.Add("Interface property '" + propertyName + "' value '" + valueElement.Value + "' was not set: " + ex.Message);
                    }
                }

                count += ImportDynamizationsXml(propertyElement, element, warnings);
            }

            return count;
        }

        private static int ExportPointsXml(object item, XElement itemElement)
        {
            var points = GetProperty(item, "Points");
            if (points == null)
            {
                return 0;
            }

            var pointsElement = new XElement("Points");
            itemElement.Add(pointsElement);
            foreach (var point in EnumerateComposition(points))
            {
                var pointElement = new XElement("Point");
                pointsElement.Add(pointElement);
                HmiUnifiedXmlFormat.SetScalarElement(pointElement, "X", TryReadPropertyOrAttribute(point, "X"));
                HmiUnifiedXmlFormat.SetScalarElement(pointElement, "Y", TryReadPropertyOrAttribute(point, "Y"));
            }

            return 0;
        }

        private static int ExportDynamizationsXml(object dynamizations, XElement itemElement, HmiUnifiedXmlExportContext ctx)
        {
            var dynsElement = new XElement("Dynamizations");
            itemElement.Add(dynsElement);
            var count = 0;

            foreach (var dyn in EnumerateComposition(dynamizations))
            {
                var dynElement = new XElement("Dynamization");
                dynsElement.Add(dynElement);
                HmiUnifiedXmlFormat.SetScalarElement(
                    dynElement,
                    "DynamizationType",
                    TryReadPropertyOrAttribute(dyn, "DynamizationType"));
                HmiUnifiedXmlFormat.SetScalarElement(
                    dynElement,
                    "PropertyName",
                    TryReadPropertyOrAttribute(dyn, "PropertyName"));

                var exportCtx = new HmiUnifiedXmlExportContext();
                exportCtx.SkipAttributeNames.Add("DynamizationType");
                exportCtx.SkipAttributeNames.Add("PropertyName");
                ExportEngineeringObjectXml(dyn, dynElement, exportCtx);
                count++;
            }

            return count;
        }

        private static void ExportEventHandlersXml(object item, XElement itemElement, HmiUnifiedXmlExportContext ctx)
        {
            // Property first: Openness screen items expose EventHandlers as a property, not through GetComposition.
            var handlers = TryGetComposition(item, "EventHandlers");
            if (handlers == null)
            {
                return;
            }

            var eventsElement = new XElement("EventHandlers");
            itemElement.Add(eventsElement);

            foreach (var handler in EnumerateComposition(handlers))
            {
                var handlerElement = new XElement("EventHandler");
                eventsElement.Add(handlerElement);
                HmiUnifiedXmlFormat.SetScalarElement(
                    handlerElement,
                    "EventType",
                    TryReadPropertyOrAttribute(handler, "EventType"));

                // Raw object: TryGetAttributeValue coerces non-scalar values to their type name.
                var script = TryGetOpennessAttributeObject(handler, "Script");
                if (IsNestedEngineeringObject(script))
                {
                    ExportEngineeringObjectXml(script, handlerElement, ctx);
                }
            }
        }

        private static object GetComposition(object obj, string compositionName)
        {
            var getComposition = obj.GetType().GetMethod(
                "GetComposition",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            return getComposition?.Invoke(obj, new object[] { compositionName });
        }

        private static (int ItemCount, int DynamizationCount) ImportScreenItemsXml(
            XElement itemsElement,
            object screen,
            List<string> warnings)
        {
            var itemCount = 0;
            var dynamizationCount = 0;
            var screenItems = GetProperty(screen, "ScreenItems");

            foreach (var itemElement in itemsElement.Elements("ScreenItem"))
            {
                var itemType = itemElement.Element("Type")?.Value;
                var itemName = itemElement.Element("Name")?.Value;
                if (string.IsNullOrWhiteSpace(itemType) || string.IsNullOrWhiteSpace(itemName))
                {
                    warnings.Add("Skipped ScreenItem without Type or Name.");
                    continue;
                }

                try
                {
                    var type = ResolveScreenItemType(itemType.Trim());
                    // Faceplate containers and custom controls get their type at creation; without it the Interface
                    // stays empty and the exported interface properties cannot be set again.
                    var containedType = itemElement.Element("ContainedType")?.Value;
                    var item = string.IsNullOrWhiteSpace(containedType)
                        ? InvokeGenericCreate(screenItems, type, itemName.Trim())
                        : InvokeGenericCreate(screenItems, type, itemName.Trim(), containedType.Trim());

                    ImportPointsXml(itemElement, item, warnings);

                    var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                    ImportEngineeringObjectXml(
                        itemElement,
                        item,
                        ctx,
                        new HashSet<string>(StringComparer.Ordinal)
                        {
                            "Type", "ScreenItems", "Dynamizations", "EventHandlers", "PropertyEventHandlers", "Points", "Interface",
                            "ContainedType"
                        });
                    warnings.AddRange(ctx.Warnings);

                    // Before the dynamizations: creating a property event handler removed the item's dynamizations in
                    // V21 (live finding, see CreateScreenEvent).
                    ImportPropertyEventHandlersXml(itemElement, item, warnings);
                    dynamizationCount += ImportDynamizationsXml(itemElement, item, warnings);
                    ImportEventHandlersXml(itemElement, item, warnings);
                    dynamizationCount += ImportInterfaceXml(itemElement, item, warnings);
                    itemCount++;
                }
                catch (Exception ex)
                {
                    warnings.Add("ScreenItem '" + itemName + "' (" + itemType + ") import failed: " + ex.Message);
                }
            }

            return (itemCount, dynamizationCount);
        }

        private static void ImportPointsXml(XElement itemElement, object item, List<string> warnings)
        {
            var pointsElement = itemElement.Element("Points");
            if (pointsElement == null)
            {
                return;
            }

            var points = GetProperty(item, "Points");
            if (points == null)
            {
                return;
            }

            var index = 0;
            foreach (var pointElement in pointsElement.Elements("Point"))
            {
                var xText = pointElement.Element("X")?.Value ?? "0";
                var yText = pointElement.Element("Y")?.Value ?? "0";

                try
                {
                    object point = null;
                    var countProp = points.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
                    var count = countProp != null ? (int)countProp.GetValue(points, null) : 0;
                    if (index >= count)
                    {
                        var createM = points.GetType().GetMethod(
                            "Create",
                            BindingFlags.Instance | BindingFlags.Public,
                            null,
                            new[] { typeof(int), typeof(int) },
                            null);
                        if (createM == null)
                        {
                            warnings.Add("Points.Create(int,int) not found on " + points.GetType().Name);
                            return;
                        }

                        point = createM.Invoke(points, new object[] { int.Parse(xText), int.Parse(yText) });
                    }
                    else
                    {
                        var indexer = points.GetType().GetProperty("Item", BindingFlags.Instance | BindingFlags.Public);
                        point = indexer?.GetValue(points, new object[] { index });
                    }

                    if (point != null)
                    {
                        var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                        ImportEngineeringObjectXml(pointElement, point, ctx, null);
                        warnings.AddRange(ctx.Warnings);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add("Point import failed at index " + index + ": " + ex.Message);
                }

                index++;
            }
        }

        /// <summary>
        /// DynamizationType values of the XML form and their Openness types; Expression, ResourceList and TagParameter
        /// were reported as unknown before (live: an Expression dynamization was dropped on import).
        /// </summary>
        private static readonly Dictionary<string, string> DynamizationTypeNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Tag"] = "Siemens.Engineering.HmiUnified.UI.Dynamization.TagDynamization",
            ["Script"] = "Siemens.Engineering.HmiUnified.UI.Dynamization.Script.ScriptDynamization",
            ["Flashing"] = "Siemens.Engineering.HmiUnified.UI.Dynamization.Flashing.FlashingDynamization",
            ["Expression"] = "Siemens.Engineering.HmiUnified.UI.Dynamization.ExpressionDynamization",
            ["ResourceList"] = "Siemens.Engineering.HmiUnified.UI.Dynamization.ResourceListDynamization",
            ["TagParameter"] = "Siemens.Engineering.HmiUnified.UI.Dynamization.TagParameterDynamization"
        };

        private static int ImportDynamizationsXml(XElement itemElement, object item, List<string> warnings)
        {
            var dynsElement = itemElement.Element("Dynamizations");
            if (dynsElement == null)
            {
                return 0;
            }

            var dynamizations = GetProperty(item, "Dynamizations");
            if (dynamizations == null)
            {
                warnings.Add("Screen item has no Dynamizations composition.");
                return 0;
            }

            var count = 0;
            foreach (var dynElement in dynsElement.Elements("Dynamization"))
            {
                try
                {
                    var dynTypeName = dynElement.Element("DynamizationType")?.Value ?? string.Empty;
                    var propertyName = dynElement.Element("PropertyName")?.Value ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(propertyName))
                    {
                        continue;
                    }

                    if (!DynamizationTypeNames.TryGetValue(dynTypeName, out var dynType))
                    {
                        warnings.Add("Unknown DynamizationType '" + dynTypeName + "' on property " + propertyName);
                        continue;
                    }

                    var dyn = InvokeGenericCreate(dynamizations, ResolveOpennessType(dynType), propertyName.Trim());

                    var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                    ImportEngineeringObjectXml(
                        dynElement,
                        dyn,
                        ctx,
                        new HashSet<string>(StringComparer.Ordinal) { "DynamizationType", "PropertyName" });
                    warnings.AddRange(ctx.Warnings);
                    count++;
                }
                catch (Exception ex)
                {
                    warnings.Add("Dynamization import failed: " + ex.Message);
                }
            }

            return count;
        }

        private static void ImportEventHandlersXml(XElement itemElement, object item, List<string> warnings)
        {
            var eventsElement = itemElement.Element("EventHandlers");
            if (eventsElement == null)
            {
                return;
            }

            var eventHandlers = TryGetComposition(item, "EventHandlers");
            if (eventHandlers == null)
            {
                warnings.Add("Screen item has no EventHandlers composition.");
                return;
            }

            foreach (var handlerElement in eventsElement.Elements("EventHandler"))
            {
                var eventType = handlerElement.Element("EventType")?.Value ?? string.Empty;
                if (string.IsNullOrWhiteSpace(eventType) || string.Equals(eventType, "None", StringComparison.OrdinalIgnoreCase))
                {
                    // Openness refuses EventType None ("EventType is Not supported", live on a faceplate
                    // container), so a handler with a script under None cannot come back; say so instead of dropping it.
                    var droppedScript = FindScriptSourceInXml(handlerElement);
                    if (!string.IsNullOrWhiteSpace(droppedScript))
                    {
                        warnings.Add("Event handler with EventType None on '" + ObjectName(item) + "' was not imported (Openness cannot "
                            + "create it); its script was: " + droppedScript.Trim());
                    }

                    continue;
                }

                try
                {
                    var handler = InvokeEventHandlerCreate(eventHandlers, eventType.Trim());
                    // Raw object: TryGetAttributeValue coerces non-scalar values to their type name.
                    var script = TryGetOpennessAttributeObject(handler, "Script");
                    if (IsNestedEngineeringObject(script))
                    {
                        var ctx = new HmiUnifiedXmlImportContext { TolerantImport = true };
                        ImportEngineeringObjectXml(handlerElement, script, ctx, new HashSet<string>(StringComparer.Ordinal) { "EventType" });
                        warnings.AddRange(ctx.Warnings);
                    }

                    var scriptText = FindScriptSourceInXml(handlerElement);
                    if (!string.IsNullOrEmpty(scriptText))
                    {
                        TrySetEventHandlerScript(handler, scriptText);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add("EventHandler '" + eventType + "' import failed: " + ex.Message);
                }
            }
        }

        private static string FindScriptSourceInXml(XElement handlerElement)
        {
            foreach (var name in new[] { "SourceCode", "Code", "Text", "Script" })
            {
                var el = handlerElement.Element(name);
                if (el != null && !string.IsNullOrEmpty(el.Value))
                {
                    return el.Value;
                }
            }

            return null;
        }
    }
}
