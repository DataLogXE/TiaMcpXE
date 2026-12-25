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
    /// Version Control Interface (VCI) of TIA Portal Openness: Project.GetService&lt;VersionControlInterface&gt;.
    /// V19 has another object model: Workspace.Mappings with WorkspaceMapping (LinkedProjectObject, RelativeWorkspacePath) and
    /// the service IndividualObjectSynchronizationStatus (GetStatus, Synchronize, InitializeStatus). From V20 on:
    /// WorkspaceGroup with Workspaces (Create, Find, Delete, Name, RootPath) and user Groups; per workspace the
    /// MappedObjects (FileFormat, FileNameWithoutExtension, DirectoryPath, EngineeringObject, GetStatus, Synchronize, Delete),
    /// GetSupportedFileFormats, ExportObject and ConnectObject. Objects are PLC blocks, types, tag tables, watch tables,
    /// technology objects, a whole PLC software or a device.
    /// </summary>
    public static class TiaOpennessVersionControlOperations
    {
        public const string MethodPrefix = "tia.project.vci.";

        private const string VciNamespace = "Siemens.Engineering.VersionControl.";

        public static object Dispatch(string method, StringLookupArgs args, object portal, Type portalType)
        {
            switch (method)
            {
                case "tia.project.vci.workspace.list":
                    return ListWorkspaces(portal, portalType, args.Get("path", null));
                case "tia.project.vci.workspace.create":
                    return CreateWorkspace(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        Required(args.Get("rootPath", null), "rootPath"), args.Get("language", null), args.Get("workspaceGroup", null));
                case "tia.project.vci.workspace.set":
                    return SetWorkspace(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        args.Get("newName", null), args.Get("rootPath", null), args.Get("globalLibraryPath", null));
                case "tia.project.vci.workspace.delete":
                    return DeleteWorkspace(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"));
                case "tia.project.vci.mapping.list":
                    return ListMappings(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        args.AsBool("withStatus", false));
                case "tia.project.vci.object.export":
                    return MapObject(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        ObjectSelector.From(args), args.Get("relativeDirectory", null), args.Get("fileName", null), args.Get("format", null),
                        args.AsBool("existingFiles", false) ? "ConnectObject" : "ExportObject");
                case "tia.project.vci.object.sync":
                    return Synchronize(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        ObjectSelector.FromOptional(args), Required(args.Get("direction", null), "direction"));
                case "tia.project.vci.mapping.delete":
                    return DeleteMapping(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        ObjectSelector.From(args));
                case "tia.project.vci.mapping.status_init":
                    return InitializeStatus(portal, portalType, args.Get("path", null), Required(args.Get("workspace", null), "workspace"),
                        ObjectSelector.From(args));
                case "tia.project.vci.group.set":
                    return SetUserGroup(portal, portalType, args.Get("path", null), Required(args.Get("workspaceGroup", null), "workspaceGroup"),
                        Required(args.Get("newName", null), "newName"));
                case "tia.project.vci.group.delete":
                    return DeleteUserGroup(portal, portalType, args.Get("path", null), Required(args.Get("workspaceGroup", null), "workspaceGroup"));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown VCI method: " + method + ".");
            }
        }

        // ----- workspaces -------------------------------------------------------------------------------------------

        private static object ListWorkspaces(object portal, Type portalType, string projectKey)
        {
            var root = WorkspaceSystemGroup(portal, portalType, projectKey, out var projectName);
            var items = new List<object>();
            foreach (var (workspace, groupPath) in EnumerateWorkspaces(root, string.Empty))
            {
                items.Add(DescribeWorkspace(workspace, groupPath));
            }

            return new { project = projectName, count = items.Count, workspaces = items };
        }

        private static object CreateWorkspace(
            object portal, Type portalType, string projectKey, string name, string rootPath, string language, string groupPath)
        {
            var root = WorkspaceSystemGroup(portal, portalType, projectKey, out _);
            if (FindWorkspace(root, name.Trim(), out _) != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "VCI workspace '" + name.Trim() + "' already exists.",
                    "TiaVersionControl(workspaceList) shows the workspaces; pick another name or delete the old one.");
            }

            var group = string.IsNullOrWhiteSpace(groupPath) ? root : ResolveOrCreateUserGroup(root, groupPath);
            var composition = Property(group, "Workspaces");
            var directory = new DirectoryInfo(Path.GetFullPath(rootPath.Trim()));
            directory.Create();
            object workspace;
            if (!string.IsNullOrWhiteSpace(language))
            {
                CultureInfo culture;
                try
                {
                    culture = CultureInfo.GetCultureInfo(language.Trim());
                }
                catch (CultureNotFoundException)
                {
                    throw new ArgumentException("language '" + language.Trim() + "' is not a culture name such as en-US.");
                }

                workspace = Invoke(composition, "Create", name.Trim(), directory, culture);
            }
            else
            {
                workspace = Invoke(composition, "Create", name.Trim(), directory);
            }

            return new { created = true, workspace = DescribeWorkspace(workspace, NormalizeGroupPath(groupPath)) };
        }

        private static object SetWorkspace(
            object portal, Type portalType, string projectKey, string name, string newName, string rootPath, string globalLibraryPath)
        {
            if (string.IsNullOrWhiteSpace(newName) && rootPath == null && globalLibraryPath == null)
            {
                throw new ArgumentException("Pass newName, rootPath or globalLibraryPath.");
            }

            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out var groupPath);
            if (rootPath != null)
            {
                SetProperty(workspace, "RootPath", string.IsNullOrWhiteSpace(rootPath) ? null : new DirectoryInfo(Path.GetFullPath(rootPath.Trim())));
            }

            if (globalLibraryPath != null)
            {
                SetProperty(workspace, "GlobalLibraryPath", string.IsNullOrWhiteSpace(globalLibraryPath) ? null : new FileInfo(Path.GetFullPath(globalLibraryPath.Trim())));
            }

            if (!string.IsNullOrWhiteSpace(newName))
            {
                SetProperty(workspace, "Name", newName.Trim());
            }

            return new { updated = true, workspace = DescribeWorkspace(workspace, groupPath) };
        }

        private static object DeleteWorkspace(object portal, Type portalType, string projectKey, string name)
        {
            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out _);
            var mappings = Enumerate(Mappings(workspace)).Count();
            Invoke(workspace, "Delete");
            return new { deleted = true, workspace = name.Trim(), mappingsRemoved = mappings, note = "The files in the workspace folder are kept." };
        }

        // ----- mappings ---------------------------------------------------------------------------------------------

        private static object ListMappings(object portal, Type portalType, string projectKey, string name, bool withStatus)
        {
            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out _);
            var items = Enumerate(Mappings(workspace)).Select(m => DescribeMapping(m, withStatus)).ToList();
            return new { workspace = name.Trim(), rootPath = (Property(workspace, "RootPath") as DirectoryInfo)?.FullName, count = items.Count, mappings = items };
        }

        private static object MapObject(
            object portal, Type portalType, string projectKey, string name, ObjectSelector selector, string relativeDirectory, string fileName,
            string format, string action)
        {
            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out _);
            if (!(Property(workspace, "RootPath") is DirectoryInfo rootPath))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "VCI workspace '" + name.Trim() + "' has no root path.",
                    "Set it with TiaVersionControl(workspaceSet) and rootPath.");
            }

            var target = selector.Resolve(portal, portalType, projectKey);
            if (IsV19Model(workspace))
            {
                return MapObjectV19(workspace, name, rootPath, target, selector, relativeDirectory, fileName, format, action);
            }

            var formats = Enumerate(Invoke(workspace, "GetSupportedFileFormats", target)).Select(f => f?.ToString()).Where(f => f != null).ToList();
            if (formats.Count == 0)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, selector.Describe() + " cannot be mapped to a VCI workspace.",
                    "VCI supports PLC blocks, types, tag tables, watch tables, technology objects, PLC software and devices; know-how "
                    + "protected and inconsistent objects are refused.");
            }

            var chosen = string.IsNullOrWhiteSpace(format)
                ? formats[0]
                : formats.FirstOrDefault(f => string.Equals(f, format.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Format '" + format.Trim() + "' is not supported for "
                        + selector.Describe() + ". Supported: " + string.Join(", ", formats) + ".");
            var relative = NormalizeRelativeDirectory(relativeDirectory);
            var file = string.IsNullOrWhiteSpace(fileName) ? selector.Name : fileName.Trim();
            if (string.IsNullOrWhiteSpace(file))
            {
                throw new ArgumentException("args.fileName is required when the object has no name.");
            }

            if (relative.Length > 1 && action == "ExportObject")
            {
                // TIA refuses a subfolder that does not exist yet ("Relative Directory Path is Invalid").
                Directory.CreateDirectory(Path.Combine(rootPath.FullName, relative.TrimStart('\\')));
            }

            var mapped = Invoke(workspace, action, target, new DirectoryInfo(relative), file, chosen);
            return new
            {
                mapped = true,
                action = action == "ExportObject" ? "exported" : "connected",
                workspace = name.Trim(),
                format = chosen,
                formats,
                mapping = DescribeMapping(mapped, withStatus: true),
                rootPath = rootPath.FullName
            };
        }

        // ----- V19 object model -------------------------------------------------------------------------------------

        private static bool IsV19Model(object workspace)
        {
            return workspace.GetType().GetProperty("MappedObjects") == null && workspace.GetType().GetProperty("Mappings") != null;
        }

        private static object Mappings(object workspace)
        {
            return Property(workspace, IsV19Model(workspace) ? "Mappings" : "MappedObjects");
        }

        private static object LinkedObject(object mapping)
        {
            return TryProperty(mapping, "EngineeringObject") ?? TryProperty(mapping, "LinkedProjectObject");
        }

        /// <summary>The object with GetStatus and Synchronize: the mapping itself, in V19 its service.</summary>
        private static object StatusOwner(object mapping)
        {
            return mapping.GetType().GetMethod("GetStatus", Type.EmptyTypes) != null
                ? mapping
                : MappingService(mapping, "IndividualObjectSynchronizationStatus") ?? mapping;
        }

        /// <summary>V19: WorkspaceMappingComposition.Create(relativePath, object), then Synchronize writes the SimaticML file.</summary>
        private static object MapObjectV19(
            object workspace, string name, DirectoryInfo rootPath, object target, ObjectSelector selector, string relativeDirectory,
            string fileName, string format, string action)
        {
            const string Format = "SimaticML";
            if (!string.IsNullOrWhiteSpace(format) && !string.Equals(format.Trim(), Format, StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "Format '" + format.Trim() + "' needs TIA Portal V20 or newer; V19 writes " + Format + ".");
            }

            var file = string.IsNullOrWhiteSpace(fileName) ? selector.Name : fileName.Trim();
            var relative = Path.Combine(NormalizeRelativeDirectory(relativeDirectory).TrimStart('\\'), file + ".xml");
            var full = Path.Combine(rootPath.FullName, relative);
            var export = action == "ExportObject";
            if (!export && !File.Exists(full))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "existingFiles is true, but the file does not exist: " + full + ".");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full));
            var mapping = Invoke(Mappings(workspace), "Create", relative, target);
            if (export)
            {
                try
                {
                    var modeType = FindType(VciNamespace + "SynchronizationMode");
                    Invoke(StatusOwner(mapping), "Synchronize", Enum.Parse(modeType, "ProjectToWorkspace"));
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    // A mapping without its file would only look like a success.
                    Invoke(mapping, "Delete");
                    throw;
                }
            }

            return new
            {
                mapped = true,
                action = export ? "exported" : "connected",
                workspace = name.Trim(),
                format = Format,
                formats = new[] { Format },
                mapping = DescribeMapping(mapping, withStatus: true),
                rootPath = rootPath.FullName
            };
        }

        private static object Synchronize(object portal, Type portalType, string projectKey, string name, ObjectSelector selector, string direction)
        {
            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out _);
            var modeName = ParseDirection(direction);
            var modeType = workspace.GetType().Assembly.GetType(VciNamespace + "SynchronizationMode", false)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "SynchronizationMode is not available in this Openness version.");
            var mode = Enum.Parse(modeType, modeName);
            var mappings = selector == null
                ? Enumerate(Mappings(workspace)).ToList()
                : new List<object> { RequireMapping(workspace, selector.Resolve(portal, portalType, projectKey), selector) };
            var results = new List<object>();
            var failed = 0;
            for (var i = 0; i < mappings.Count; i++)
            {
                var mapping = mappings[i];
                var label = DescribeEngineeringObject(LinkedObject(mapping));
                TiaMcpCallContext.ReportProgress(i, mappings.Count, label);
                if (TiaMcpCallContext.StopRequested())
                {
                    break;
                }

                if (string.Equals(CompareState(mapping), "Equal", StringComparison.Ordinal))
                {
                    // Openness refuses Synchronize on an equal mapping; nothing to do.
                    results.Add(new { @object = label, status = "unchanged", compare = "Equal" });
                    continue;
                }

                try
                {
                    Invoke(StatusOwner(mapping), "Synchronize", mode);
                    results.Add(new { @object = label, status = "ok", compare = CompareState(mapping) });
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    failed++;
                    results.Add(new { @object = label, status = "error", message = TiaOpennessPlcSoftwareOperations.DescribeError(ex) });
                }
            }

            TiaMcpCallContext.ReportProgress(mappings.Count, mappings.Count, null);
            return new
            {
                workspace = name.Trim(),
                direction = modeName,
                count = results.Count,
                failed,
                results,
                hint = modeName == "WorkspaceToProject"
                    ? "Compile the changed objects (TiaPlcSoftware(compile)) and save the project (TiaProject(save))."
                    : "Commit the workspace files with your version control tool."
            };
        }

        private static object DeleteMapping(object portal, Type portalType, string projectKey, string name, ObjectSelector selector)
        {
            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out _);
            var mapping = RequireMapping(workspace, selector.Resolve(portal, portalType, projectKey), selector);
            Invoke(mapping, "Delete");
            return new { deleted = true, workspace = name.Trim(), @object = selector.Describe(), note = "The workspace files are kept." };
        }

        /// <summary>
        /// Manual "Initializing VCI object status": IndividualObjectSynchronizationStatus.InitializeStatus sets a mapping
        /// whose state is unknown to Equal; only right when neither the file nor the object changed.
        /// </summary>
        private static object InitializeStatus(object portal, Type portalType, string projectKey, string name, ObjectSelector selector)
        {
            var workspace = RequireWorkspace(portal, portalType, projectKey, name, out _);
            var mapping = RequireMapping(workspace, selector.Resolve(portal, portalType, projectKey), selector);
            var before = CompareState(mapping);
            var service = MappingService(mapping, "IndividualObjectSynchronizationStatus")
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "Only the VCI of TIA Portal V19 can set the status of a mapping; V20 and newer have no such call.",
                    "From V20 on the state follows from the files: TiaVersionControl(sync) brings both sides together.");
            Invoke(service, "InitializeStatus");
            return new { initialized = true, workspace = name.Trim(), @object = selector.Describe(), statusBefore = before, status = CompareState(mapping) };
        }

        private static object MappingService(object mapping, string typeName)
        {
            var type = FindType(VciNamespace + typeName);
            return type == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(mapping, type);
        }

        /// <summary>
        /// State of the children of a hierarchical mapping (e.g. PLC software): MappedObject.GetChildStatus, else the
        /// ChildObjectsStateProvider service; null when the version offers neither.
        /// </summary>
        private static string ChildState(object mapping)
        {
            try
            {
                object result;
                if (mapping.GetType().GetMethod("GetChildStatus", Type.EmptyTypes) != null)
                {
                    result = Invoke(mapping, "GetChildStatus");
                }
                else
                {
                    var provider = MappingService(mapping, "ChildObjectsStateProvider");
                    result = provider == null ? null : Invoke(provider, "GetStatus");
                }

                return result == null ? null : (TryProperty(result, "MappingState") ?? TryProperty(result, "CompareState") ?? result).ToString();
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                return "unavailable: " + TiaOpennessPlcSoftwareOperations.DescribeError(ex);
            }
        }

        private static object RequireUserGroup(object portal, Type portalType, string projectKey, string groupPath)
        {
            var group = WorkspaceSystemGroup(portal, portalType, projectKey, out _);
            foreach (var segment in NormalizeGroupPath(groupPath).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                group = Enumerate(TryProperty(group, "Groups")).FirstOrDefault(g => string.Equals(TiaOpennessProjectOperations.GetStringProperty(g, "Name"), segment, StringComparison.OrdinalIgnoreCase))
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "VCI user group not found: " + groupPath.Trim() + ".",
                        "TiaVersionControl(workspaceList) shows groupPath of every workspace.");
            }

            return group;
        }

        private static object SetUserGroup(object portal, Type portalType, string projectKey, string groupPath, string newName)
        {
            var group = RequireUserGroup(portal, portalType, projectKey, groupPath);
            SetProperty(group, "Name", newName.Trim());
            return new { updated = true, workspaceGroup = NormalizeGroupPath(groupPath), name = TiaOpennessProjectOperations.GetStringProperty(group, "Name") };
        }

        private static object DeleteUserGroup(object portal, Type portalType, string projectKey, string groupPath)
        {
            var group = RequireUserGroup(portal, portalType, projectKey, groupPath);
            var workspaces = EnumerateWorkspaces(group, string.Empty).Count();
            Invoke(group, "Delete");
            return new { deleted = true, workspaceGroup = NormalizeGroupPath(groupPath), workspacesRemoved = workspaces, note = "The files in the workspace folders are kept." };
        }

        // ----- object selection -------------------------------------------------------------------------------------

        /// <summary>An engineering object chosen by objectType (block, type, tagTable, watchTable, technologyObject, plcSoftware, device).</summary>
        internal sealed class ObjectSelector
        {
            private static readonly string[] Kinds = { "block", "type", "tagTable", "watchTable", "technologyObject", "plcSoftware", "device" };

            public string Kind;
            public string Device;
            public string Name;
            public string GroupPath;

            public static ObjectSelector From(StringLookupArgs args)
            {
                return FromOptional(args) ?? throw new ArgumentException("args.objectType is required (" + string.Join(", ", Kinds) + ").");
            }

            public static ObjectSelector FromOptional(StringLookupArgs args)
            {
                var kind = args.Get("objectType", null);
                if (string.IsNullOrWhiteSpace(kind))
                {
                    return null;
                }

                var canonical = Kinds.FirstOrDefault(k => string.Equals(k, kind.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException("objectType must be one of " + string.Join(", ", Kinds) + ".");
                var selector = new ObjectSelector
                {
                    Kind = canonical,
                    Device = args.Get("device", null),
                    Name = args.Get("name", null)?.Trim(),
                    GroupPath = args.Get("groupPath", null)
                };
                if (canonical != "plcSoftware" && canonical != "device" && string.IsNullOrWhiteSpace(selector.Name))
                {
                    throw new ArgumentException("args.name is required for objectKind " + canonical + ".");
                }

                if (canonical == "device" && string.IsNullOrWhiteSpace(selector.Device))
                {
                    throw new ArgumentException("args.device is required for objectType device.");
                }

                return selector;
            }

            public object Resolve(object portal, Type portalType, string projectKey)
            {
                if (Kind == "device")
                {
                    var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
                    if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, Device.Trim(), out var device, out var hint))
                    {
                        throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + Device.Trim() + ". " + hint);
                    }

                    Name = Name ?? TiaOpennessProjectOperations.GetStringProperty(device, "Name");
                    return device;
                }

                var resolved = TiaOpennessPlcSoftwareOperations.ResolvePlcObjectForService(
                    portal, portalType, projectKey, Device, Kind, Name, GroupPath, MethodPrefix + "object", out var softwareName);
                Name = Name ?? softwareName;
                return resolved;
            }

            public string Describe()
            {
                return Kind + (string.IsNullOrWhiteSpace(Name) ? string.Empty : " " + Name) + (string.IsNullOrWhiteSpace(Device) ? string.Empty : " (" + Device.Trim() + ")");
            }
        }

        // ----- helpers ----------------------------------------------------------------------------------------------

        private static object WorkspaceSystemGroup(object portal, Type portalType, string projectKey, out string projectName)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            projectName = TiaOpennessProjectOperations.GetStringProperty(project, "Name");
            var serviceType = project.GetType().Assembly.GetType(VciNamespace + "VersionControlInterface", false)
                ?? FindType(VciNamespace + "VersionControlInterface")
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "VersionControlInterface is not available in this Openness version.");
            var vci = TiaOpennessDeviceOperations.InvokeGetServiceAny(project, serviceType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no VersionControlInterface service.",
                    "VCI works on single-user projects; a Multiuser local session or a project server project may not offer it.");
            return Property(vci, "WorkspaceGroup");
        }

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!(assembly.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                {
                    continue;
                }

                var t = assembly.GetType(fullName, false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        private static IEnumerable<(object Workspace, string GroupPath)> EnumerateWorkspaces(object group, string groupPath)
        {
            foreach (var workspace in Enumerate(Property(group, "Workspaces")))
            {
                yield return (workspace, groupPath);
            }

            foreach (var sub in Enumerate(TryProperty(group, "Groups")))
            {
                var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name") ?? "?";
                foreach (var nested in EnumerateWorkspaces(sub, groupPath.Length == 0 ? subName : groupPath + "/" + subName))
                {
                    yield return nested;
                }
            }
        }

        private static object FindWorkspace(object root, string name, out string groupPath)
        {
            foreach (var (workspace, path) in EnumerateWorkspaces(root, string.Empty))
            {
                if (string.Equals(TiaOpennessProjectOperations.GetStringProperty(workspace, "Name"), name, StringComparison.OrdinalIgnoreCase))
                {
                    groupPath = path;
                    return workspace;
                }
            }

            groupPath = null;
            return null;
        }

        private static object RequireWorkspace(object portal, Type portalType, string projectKey, string name, out string groupPath)
        {
            var root = WorkspaceSystemGroup(portal, portalType, projectKey, out _);
            var workspace = FindWorkspace(root, name.Trim(), out groupPath);
            if (workspace != null)
            {
                return workspace;
            }

            var available = EnumerateWorkspaces(root, string.Empty).Select(w => TiaOpennessProjectOperations.GetStringProperty(w.Workspace, "Name")).ToArray();
            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "VCI workspace not found: " + name.Trim() + ". Available: " + (available.Length == 0 ? "(none)" : string.Join(", ", available)) + ".",
                "Create one with TiaVersionControl(workspaceCreate).");
        }

        private static object ResolveOrCreateUserGroup(object root, string groupPath)
        {
            var group = root;
            foreach (var segment in NormalizeGroupPath(groupPath).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var groups = Property(group, "Groups");
                var next = Enumerate(groups).FirstOrDefault(g => string.Equals(TiaOpennessProjectOperations.GetStringProperty(g, "Name"), segment, StringComparison.OrdinalIgnoreCase));
                group = next ?? Invoke(groups, "Create", segment);
            }

            return group;
        }

        private static object RequireMapping(object workspace, object target, ObjectSelector selector)
        {
            return Invoke(Mappings(workspace), "Find", target)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, selector.Describe() + " is not mapped in this VCI workspace.",
                    "TiaVersionControl(mappingList) shows the mapped objects; map one with TiaVersionControl(objectExport).");
        }

        private static object DescribeWorkspace(object workspace, string groupPath)
        {
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(workspace, "Name"),
                groupPath = string.IsNullOrEmpty(groupPath) ? null : groupPath,
                rootPath = (TryProperty(workspace, "RootPath") as DirectoryInfo)?.FullName,
                language = (TryProperty(workspace, "WorkspaceLanguage") as CultureInfo)?.Name,
                globalLibraryPath = (TryProperty(workspace, "GlobalLibraryPath") as FileInfo)?.FullName,
                mappingCount = Enumerate(Mappings(workspace)).Count()
            };
        }

        private static object DescribeMapping(object mapping, bool withStatus)
        {
            var directory = TryProperty(mapping, "DirectoryPath") as DirectoryInfo;
            var relativeV19 = TryProperty(mapping, "RelativeWorkspacePath")?.ToString();
            return new
            {
                @object = DescribeEngineeringObject(LinkedObject(mapping)),
                fileName = relativeV19 != null ? Path.GetFileNameWithoutExtension(relativeV19) : TryProperty(mapping, "FileNameWithoutExtension")?.ToString(),
                fileFormat = relativeV19 != null ? "SimaticML" : TryProperty(mapping, "FileFormat")?.ToString(),
                directory = relativeV19 != null
                    ? Path.GetDirectoryName(Path.Combine((TryProperty(TryProperty(TryProperty(mapping, "Parent"), "Parent") ?? TryProperty(mapping, "Parent"), "RootPath") as DirectoryInfo)?.FullName ?? string.Empty, relativeV19.TrimStart('\\')))
                    : directory?.FullName,
                status = withStatus ? CompareState(mapping) : null,
                childStatus = withStatus ? ChildState(mapping) : null
            };
        }

        /// <summary>CompareState of MappedObject.GetStatus (e.g. Equal, ProjectNewer, WorkspaceNewer, Unknown), or the error text.</summary>
        private static string CompareState(object mapping)
        {
            try
            {
                var result = Invoke(StatusOwner(mapping), "GetStatus");
                return (TryProperty(result, "CompareState") ?? TryProperty(result, "State") ?? result)?.ToString();
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                return "unavailable: " + TiaOpennessPlcSoftwareOperations.DescribeError(ex);
            }
        }

        private static string DescribeEngineeringObject(object eo)
        {
            if (eo == null)
            {
                return null;
            }

            var parts = new List<string>();
            var current = eo;
            for (var depth = 0; current != null && depth < 8; depth++)
            {
                var name = TiaOpennessProjectOperations.GetStringProperty(current, "Name");
                var typeName = current.GetType().Name;
                if (typeName == "Project")
                {
                    break;
                }

                if (!string.IsNullOrEmpty(name) && !typeName.EndsWith("Group", StringComparison.Ordinal)
                    && (parts.Count == 0 || !string.Equals(parts[0], name, StringComparison.Ordinal)))
                {
                    parts.Insert(0, name);
                }

                current = TryProperty(current, "Parent");
            }

            return eo.GetType().Name + " " + string.Join("/", parts);
        }

        internal static string ParseDirection(string direction)
        {
            switch ((direction ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "projecttoworkspace":
                case "toworkspace":
                case "export":
                    return "ProjectToWorkspace";
                case "workspacetoproject":
                case "toproject":
                case "import":
                    return "WorkspaceToProject";
                default:
                    throw new ArgumentException("direction must be projectToWorkspace or workspaceToProject.");
            }
        }

        internal static string NormalizeRelativeDirectory(string relativeDirectory)
        {
            var text = (relativeDirectory ?? string.Empty).Trim().Replace('/', '\\').Trim('\\');
            if (text.Contains("..") || Path.IsPathRooted(text) || text.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                throw new ArgumentException("relativeDirectory must be a folder below the workspace root, e.g. PLC_1\\Program blocks.");
            }

            // "\" is the workspace root, a subfolder "\PLC_1\Program blocks" (V21 manual, Exporting individual object).
            return "\\" + text;
        }

        private static string NormalizeGroupPath(string groupPath)
        {
            return (groupPath ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        }

        private static string Required(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required.");
            }

            return value;
        }

        private static IEnumerable<object> Enumerate(object composition)
        {
            if (composition is IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item != null)
                    {
                        yield return item;
                    }
                }
            }
        }

        private static object Property(object target, string name)
        {
            var property = target?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    (target?.GetType().Name ?? "null") + " has no property " + name + " in this Openness version.");
            try
            {
                return property.GetValue(target);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static object TryProperty(object target, string name)
        {
            try
            {
                return target?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(target);
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        private static void SetProperty(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (property == null || !property.CanWrite)
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, target.GetType().Name + "." + name + " cannot be set in this Openness version.");
            }

            try
            {
                property.SetValue(target, value);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static object Invoke(object target, string name, params object[] arguments)
        {
            var candidates = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == name && m.GetParameters().Length == arguments.Length)
                .ToList();
            var method = candidates.FirstOrDefault(m => m.GetParameters().Select((p, i) => arguments[i] == null || p.ParameterType.IsInstanceOfType(arguments[i])).All(ok => ok))
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    target.GetType().Name + "." + name + " with " + arguments.Length + " arguments is not available in this Openness version.");
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }
    }
}
