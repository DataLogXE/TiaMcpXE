// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// The WinCC Unified plant model of the project:
    /// plant views (<c>Project.GetService&lt;PlantViewsProvider&gt;.PlantViews</c>), plant view nodes and CPM object
    /// instances (<c>PlantViewNode.PlantObject</c>), and plant object interface tags with their member and logging tags
    /// (<c>PlantObject.PlantObjectInterfaces</c>, <c>HmiSoftware.PlantObjectTags</c>).
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string PlantViewsProviderTypeName = "Siemens.Engineering.HmiUnified.Cpm.PlantViewsProvider";

        /// <summary>Nesting limit for plant view nodes and interface member tags in get results.</summary>
        private const int MaxPlantDepth = 16;

        // ------------------------------------------------------------------
        // Plant views (project service PlantViewsProvider)
        // ------------------------------------------------------------------

        public static object ListPlantViews(object tiaPortalInstance, Type tiaPortalType, string projectKey, string nameFilter)
        {
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, "tia.project.hmi_unified.plant_view.list");
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = EnumerateComposition(views).Cast<object>()
                .Where(v => filter.Length == 0 || ObjectName(v).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(v => (object)new
                {
                    name = ObjectName(v),
                    assignedHmiDevice = TiaOpennessProjectOperations.GetStringProperty(v, "AssignedHmiDevice"),
                    nodeCount = GetCompositionCount(GetProperty(v, "PlantViewNodes"))
                })
                .ToList();
            return new { count = items.Count, items };
        }

        /// <summary>One plant view with its attributes and the node tree (name, path, plantObjectType, nodes).</summary>
        public static object GetPlantView(object tiaPortalInstance, Type tiaPortalType, string projectKey, string name)
        {
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, "tia.project.hmi_unified.plant_view.get");
            var view = ResolvePlantView(views, name);
            var result = ReadEngineeringObject(view, new HmiAttributeReader(), 0);
            result["nodes"] = DescribePlantViewNodes(GetProperty(view, "PlantViewNodes"), string.Empty, 0);
            return result;
        }

        /// <summary>Creates the plant view (one per project) and assigns it to an HMI software when given.</summary>
        public static object CreatePlantView(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string name,
            string assignedHmiDevice)
        {
            const string method = "tia.project.hmi_unified.plant_view.create";
            RequireName(name, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var created = InvokeCreate(views, name.Trim());
            string assignmentError = null;
            if (!string.IsNullOrWhiteSpace(assignedHmiDevice))
            {
                try
                {
                    SetObjectAttributeOrProperty(created, "AssignedHmiDevice", assignedHmiDevice.Trim());
                }
                catch (InvalidOperationException ex)
                {
                    // The plant view exists already; report the failed assignment instead of hiding the created view.
                    assignmentError = ex.Message
                        + " Assign later with TiaHmiUnified(set, plantView) (attribute AssignedHmiDevice); Unified Comfort panels cannot be assigned.";
                }
            }

            return new
            {
                created = true,
                name = ObjectName(created),
                assignedHmiDevice = TiaOpennessProjectOperations.GetStringProperty(created, "AssignedHmiDevice"),
                assignmentError
            };
        }

        public static object DeletePlantView(object tiaPortalInstance, Type tiaPortalType, string projectKey, string name)
        {
            const string method = "tia.project.hmi_unified.plant_view.delete";
            RequireName(name, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var view = ResolvePlantView(views, name);
            var deletedName = ObjectName(view);
            InvokeDelete(view, "Plant view '" + name.Trim() + "' not found.");
            return new { deleted = true, name = deletedName };
        }

        /// <summary>Sets Name or AssignedHmiDevice; an empty value removes the HMI assignment.</summary>
        public static object SetPlantView(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string name,
            string attribute,
            string value)
        {
            const string method = "tia.project.hmi_unified.plant_view.set";
            RequireName(attribute, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var view = ResolvePlantView(views, name);
            var attr = SetAttributePath(view, attribute, value ?? string.Empty);
            return new { updated = true, name = ObjectName(view), attribute = attr, value };
        }

        // ------------------------------------------------------------------
        // Plant view nodes and CPM object instances
        // ------------------------------------------------------------------

        public static object ListPlantViewNodes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string plantView,
            string nameFilter)
        {
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, "tia.project.hmi_unified.plant_view_node.list");
            var view = ResolvePlantView(views, plantView);
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = new List<object>();

            void Walk(object nodes, string parentPath, int depth)
            {
                foreach (var node in EnumerateComposition(nodes))
                {
                    var path = parentPath.Length == 0 ? ObjectName(node) : parentPath + "/" + ObjectName(node);
                    if (filter.Length == 0 || ObjectName(node).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        items.Add(new { name = ObjectName(node), path, plantObjectType = PlantObjectTypeOf(node) });
                    }

                    if (depth + 1 < MaxPlantDepth)
                    {
                        Walk(GetProperty(node, "PlantViewNodes"), path, depth + 1);
                    }
                }
            }

            Walk(GetProperty(view, "PlantViewNodes"), string.Empty, 0);
            return new { plantView = ObjectName(view), count = items.Count, items };
        }

        /// <summary>
        /// One node with its attributes, child node names and, for a CPM object instance, the plant object type and its
        /// interface tags with member and logging tags.
        /// </summary>
        public static object GetPlantViewNode(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string plantView,
            string nodePath)
        {
            const string method = "tia.project.hmi_unified.plant_view_node.get";
            RequireName(nodePath, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var view = ResolvePlantView(views, plantView);
            var node = ResolvePlantViewNode(view, nodePath);
            var reader = new HmiAttributeReader();
            var result = ReadEngineeringObject(node, reader, 0);
            result.Remove("PlantObject");
            result["path"] = NormalizeScreenGroupPath(nodePath);
            result["nodes"] = EnumerateComposition(GetProperty(node, "PlantViewNodes")).Cast<object>().Select(ObjectName).ToList();
            var plantObject = GetProperty(node, "PlantObject");
            if (plantObject != null)
            {
                result["plantObjectType"] = TiaOpennessProjectOperations.GetStringProperty(plantObject, "Type");
                result["interfaceTags"] = EnumerateComposition(GetProperty(plantObject, "PlantObjectInterfaces")).Cast<object>()
                    .Select(i => (object)ReadPlantObjectInterface(i, reader))
                    .ToList();
            }

            return result;
        }

        /// <summary>
        /// Creates a node below the plant view or below <paramref name="parentPath"/>; with <paramref name="plantObjectType"/>
        /// the node is a CPM object instance of that plant object type (PlantViewNodeComposition.Create(name, type)).
        /// </summary>
        public static object CreatePlantViewNode(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string plantView,
            string parentPath,
            string name,
            string plantObjectType)
        {
            const string method = "tia.project.hmi_unified.plant_view_node.create";
            RequireName(name, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var view = ResolvePlantView(views, plantView);
            var parent = string.IsNullOrWhiteSpace(parentPath) ? view : ResolvePlantViewNode(view, parentPath);
            var nodes = GetProperty(parent, "PlantViewNodes");
            var created = string.IsNullOrWhiteSpace(plantObjectType)
                ? InvokeCreate(nodes, name.Trim())
                : InvokeCreateTwoArg(nodes, name.Trim(), plantObjectType.Trim());
            var parentNormalized = NormalizeScreenGroupPath(parentPath);
            var createdName = ObjectName(created).Length > 0 ? ObjectName(created) : name.Trim();
            return new
            {
                created = true,
                name = createdName,
                path = parentNormalized.Length == 0 ? createdName : parentNormalized + "/" + createdName,
                plantObjectType = PlantObjectTypeOf(created)
            };
        }

        public static object DeletePlantViewNode(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string plantView,
            string nodePath)
        {
            const string method = "tia.project.hmi_unified.plant_view_node.delete";
            RequireName(nodePath, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var node = ResolvePlantViewNode(ResolvePlantView(views, plantView), nodePath);
            InvokeDelete(node, "Plant view node '" + nodePath.Trim() + "' not found.");
            return new { deleted = true, path = NormalizeScreenGroupPath(nodePath) };
        }

        public static object SetPlantViewNode(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string plantView,
            string nodePath,
            string attribute,
            string value)
        {
            const string method = "tia.project.hmi_unified.plant_view_node.set";
            RequireName(nodePath, method);
            RequireName(attribute, method);
            var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
            var node = ResolvePlantViewNode(ResolvePlantView(views, plantView), nodePath);
            var attr = SetAttributePath(node, attribute, value);
            return new { updated = true, name = ObjectName(node), attribute = attr, value };
        }

        // ------------------------------------------------------------------
        // Plant object tags (interface tags, member tags, logging tags)
        // ------------------------------------------------------------------

        public static object ListPlantObjectTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string plantView,
            string nodePath,
            string nameFilter)
        {
            var composition = ResolvePlantObjectTagComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, plantView, nodePath, "tia.project.hmi_unified.plant_object_tag.list");
            return ListNamedComposition(
                composition,
                nameFilter,
                t => new
                {
                    name = ObjectName(t),
                    dataType = TiaOpennessProjectOperations.GetStringProperty(t, "DataType"),
                    plcTag = TiaOpennessProjectOperations.GetStringProperty(t, "PlcTag"),
                    connection = TiaOpennessProjectOperations.GetStringProperty(t, "Connection")
                });
        }

        public static object GetPlantObjectTags(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string plantView,
            string nodePath,
            string name,
            string names,
            string nameFilter)
        {
            var composition = ResolvePlantObjectTagComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, plantView, nodePath, "tia.project.hmi_unified.plant_object_tag.get");
            var reader = new HmiAttributeReader();
            if (!string.IsNullOrWhiteSpace(name))
            {
                return ReadPlantObjectInterface(FindPlantObjectTag(composition, name), reader);
            }

            var all = EnumerateComposition(composition).Cast<object>().ToList();
            var selected = SelectByName(all, ObjectName, names, nameFilter, out var missing);
            return ReadMany(selected, ObjectName, t => ReadPlantObjectInterface(t, reader), missing, null);
        }

        /// <summary>
        /// Sets one attribute of an interface tag (PlcTag, Connection, AcquisitionMode, AcquisitionCycle, Name, Comment) or,
        /// with <paramref name="member"/>, of a member tag (InitialValue, InitialMinValue.Value, InitialMaxValue.ValueType,
        /// Comment). PlcTag and Connection need a plant view assigned to an HMI device.
        /// </summary>
        public static object SetPlantObjectTag(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string plantView,
            string nodePath,
            string name,
            string member,
            string attribute,
            string value,
            string language)
        {
            const string method = "tia.project.hmi_unified.plant_object_tag.set";
            RequireName(name, method);
            RequireName(attribute, method);
            var composition = ResolvePlantObjectTagComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, plantView, nodePath, method);
            var target = FindPlantObjectTag(composition, name);
            if (!string.IsNullOrWhiteSpace(member))
            {
                foreach (var segment in NormalizeScreenGroupPath(member).Split('/'))
                {
                    var members = GetProperty(target, "Members");
                    target = InvokeFind(members, segment)
                        ?? EnumerateComposition(members).Cast<object>()
                            .FirstOrDefault(m => string.Equals(ObjectName(m), segment, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException(
                            "Member tag not found: " + member.Trim() + " on " + name.Trim() + ". Use TiaHmiUnified(get, plantObjectTag) for the members.");
                }
            }

            var attr = attribute.Trim();
            if (string.Equals(attr, "Comment", StringComparison.OrdinalIgnoreCase))
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
                SetMultilingualTextProperty(target, "Comment", value, ResolveProjectLanguage(project, language));
            }
            else
            {
                attr = SetAttributePath(target, attr, value);
            }

            return new { updated = true, name = name.Trim(), member = member?.Trim(), attribute = attr, value };
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private static object ResolvePlantViews(object tiaPortalInstance, Type tiaPortalType, string projectKey, string method)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var providerType = tiaPortalType.Assembly.GetType(PlantViewsProviderTypeName, false, false)
                ?? TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly()?.GetType(PlantViewsProviderTypeName, false, false);
            if (providerType == null)
            {
                // Openness V19 and V20 have no PlantViewsProvider; the plant views are Project.PlantViews there (DLLs compared
                //). V21 has only the provider.
                return GetProperty(project, "PlantViews")
                    ?? throw new TiaMcpException(
                        McpErrorCodes.NotSupportedInVersion,
                        "TIA Portal " + (TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel ?? "of this instance")
                        + " Openness offers neither " + PlantViewsProviderTypeName + " nor Project.PlantViews (" + method + ").");
            }

            var provider = TiaOpennessDeviceOperations.InvokeGetGenericService(project, providerType)
                ?? throw new InvalidOperationException("Project.GetService<PlantViewsProvider>() returned null (" + method + ").");
            return GetProperty(provider, "PlantViews")
                ?? throw new InvalidOperationException("PlantViewsProvider.PlantViews is not available (" + method + ").");
        }

        /// <summary>Plant view by name; without a name the only plant view of the project (Openness allows one).</summary>
        internal static object ResolvePlantView(object views, string name)
        {
            var all = EnumerateComposition(views).Cast<object>().ToList();
            if (string.IsNullOrWhiteSpace(name))
            {
                if (all.Count == 1)
                {
                    return all[0];
                }

                throw new InvalidOperationException(all.Count == 0
                    ? "The project has no plant view. Create one with TiaHmiUnified(create, plantView)."
                    : "Several plant views (" + string.Join(", ", all.Select(ObjectName)) + "); pass plantView.");
            }

            var trimmed = name.Trim();
            return InvokeFind(views, trimmed)
                ?? all.FirstOrDefault(v => string.Equals(ObjectName(v), trimmed, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Plant view not found: " + trimmed + ". Use TiaHmiUnified(list, plantView).");
        }

        /// <summary>Plant view node by slash-separated path below the plant view (case-insensitive names).</summary>
        internal static object ResolvePlantViewNode(object view, string nodePath)
        {
            var path = NormalizeScreenGroupPath(nodePath);
            if (path.Length == 0)
            {
                throw new ArgumentException("nodePath must name a plant view node, e.g. Mixing/Motor.");
            }

            object current = view;
            foreach (var segment in path.Split('/'))
            {
                var nodes = GetProperty(current, "PlantViewNodes");
                current = InvokeFind(nodes, segment)
                    ?? EnumerateComposition(nodes).Cast<object>()
                        .FirstOrDefault(n => string.Equals(ObjectName(n), segment, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        "Plant view node not found: " + path + ". Use TiaHmiUnified(list, plantViewNode) for the available paths.");
            }

            return current;
        }

        /// <summary>Interface tags of one CPM object instance (nodePath) or of the HMI software (HmiSoftware.PlantObjectTags).</summary>
        private static object ResolvePlantObjectTagComposition(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string plantView,
            string nodePath,
            string method)
        {
            if (!string.IsNullOrWhiteSpace(nodePath))
            {
                var views = ResolvePlantViews(tiaPortalInstance, tiaPortalType, projectKey, method);
                var node = ResolvePlantViewNode(ResolvePlantView(views, plantView), nodePath);
                var plantObject = GetProperty(node, "PlantObject")
                    ?? throw new ArgumentException(
                        "Plant view node " + nodePath.Trim() + " is no CPM object instance (no PlantObject); create it with plantObjectType.");
                return GetProperty(plantObject, "PlantObjectInterfaces");
            }

            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("Pass device (HmiSoftware.PlantObjectTags) or nodePath (one CPM object instance) for " + method + ".");
            }

            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            return GetProperty(hmi, "PlantObjectTags")
                ?? throw new InvalidOperationException("HmiSoftware.PlantObjectTags is not available in this Openness version.");
        }

        private static object FindPlantObjectTag(object composition, string name)
        {
            var trimmed = name.Trim();
            return InvokeFind(composition, trimmed)
                ?? EnumerateComposition(composition).Cast<object>()
                    .FirstOrDefault(t => string.Equals(ObjectName(t), trimmed, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Plant object tag not found: " + trimmed + ". Use TiaHmiUnified(list, plantObjectTag).");
        }

        private static string PlantObjectTypeOf(object node)
        {
            var plantObject = GetProperty(node, "PlantObject");
            return plantObject == null ? null : TiaOpennessProjectOperations.GetStringProperty(plantObject, "Type");
        }

        private static List<object> DescribePlantViewNodes(object nodes, string parentPath, int depth)
        {
            return EnumerateComposition(nodes).Cast<object>()
                .Select(node =>
                {
                    var path = parentPath.Length == 0 ? ObjectName(node) : parentPath + "/" + ObjectName(node);
                    var entry = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["name"] = ObjectName(node),
                        ["path"] = path
                    };
                    var type = PlantObjectTypeOf(node);
                    if (type != null)
                    {
                        entry["plantObjectType"] = type;
                    }

                    if (depth + 1 < MaxPlantDepth)
                    {
                        var children = DescribePlantViewNodes(GetProperty(node, "PlantViewNodes"), path, depth + 1);
                        if (children.Count > 0)
                        {
                            entry["nodes"] = children;
                        }
                    }

                    return (object)entry;
                })
                .ToList();
        }

        /// <summary>Interface tag attributes (PlcTag, Connection, DataType, AcquisitionMode, Comment, ...) with its member tags.</summary>
        private static Dictionary<string, object> ReadPlantObjectInterface(object interfaceTag, HmiAttributeReader reader)
        {
            var result = ReadEngineeringObject(interfaceTag, reader, 0);
            var members = ReadPlantObjectMembers(GetProperty(interfaceTag, "Members"), reader, 0);
            if (members.Count > 0)
            {
                result["members"] = members;
            }

            return result;
        }

        /// <summary>Member tags (InitialValue, ranges, substitute value, Comment) with nested members and logging tags.</summary>
        private static List<object> ReadPlantObjectMembers(object members, HmiAttributeReader reader, int depth)
        {
            var result = new List<object>();
            foreach (var member in EnumerateComposition(members))
            {
                var entry = ReadEngineeringObject(member, reader, 0);
                if (depth + 1 < MaxPlantDepth)
                {
                    var nested = ReadPlantObjectMembers(GetProperty(member, "Members"), reader, depth + 1);
                    if (nested.Count > 0)
                    {
                        entry["members"] = nested;
                    }
                }

                var loggingTags = EnumerateComposition(GetProperty(member, "LoggingTags")).Cast<object>()
                    .Select(l => (object)ReadEngineeringObject(l, reader, 0))
                    .ToList();
                if (loggingTags.Count > 0)
                {
                    entry["loggingTags"] = loggingTags;
                }

                result.Add(entry);
            }

            return result;
        }
    }
}
