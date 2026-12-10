// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Project library type versions (LibraryTypeVersion): list types with their versions and states, release an in-work
    /// version (Release), discard it (Discard), open a released version for editing (Edit) and set the default version
    /// (SetAsDefault). A version is InWork while it is being edited or after CreateFromDocuments, and Committed once
    /// released; only committed versions can be exported, instantiated as default or used by other projects.
    /// </summary>
    internal static partial class TiaOpennessProjectLibraryOperations
    {
        private const string InWorkState = "InWork";

        public static object ListProjectLibraryTypes(object tiaPortalInstance, Type tiaPortalType, string projectKey, string nameFilter)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var filter = (nameFilter ?? string.Empty).Trim();
            var items = new List<object>();

            void Walk(object folder, string path)
            {
                if (folder == null)
                {
                    return;
                }

                if (GetProperty(folder, "Types") is IEnumerable types)
                {
                    foreach (var type in types)
                    {
                        var name = TiaOpennessProjectOperations.GetStringProperty(type, "Name") ?? string.Empty;
                        if (filter.Length > 0 && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        items.Add(new
                        {
                            name,
                            folderPath = path,
                            guid = GetProperty(type, "Guid")?.ToString(),
                            kind = type.GetType().Name,
                            doNotUse = GetProperty(type, "DoNotUse") as bool?,
                            setForUpdate = GetProperty(type, "SetForUpdate") as bool?,
                            versions = DescribeVersions(type)
                        });
                    }
                }

                if (GetProperty(folder, "Folders") is IEnumerable folders)
                {
                    foreach (var sub in folders)
                    {
                        var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name") ?? "?";
                        Walk(sub, path.Length == 0 ? subName : path + "/" + subName);
                    }
                }
            }

            Walk(GetProperty(pl, "TypeFolder"), string.Empty);
            var generic = items.Count(i => string.Equals((string)i.GetType().GetProperty("kind")?.GetValue(i), "LibraryType", StringComparison.Ordinal));
            return new
            {
                count = items.Count,
                items,
                note = generic == 0
                    ? null
                    : generic + " types have kind LibraryType: Openness does not tell Unified faceplates, graphics, text lists and "
                        + "script modules apart. TiaProjectFile(list, objectKind=libraryType, fields=typeKind,folder) names the kind "
                        + "of each; TiaProjectFile(get, objectKind=faceplate) reads a faceplate's content."
            };
        }

        public static object ReleaseProjectLibraryTypeVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string typeName,
            string typeGuid,
            string versionNumber,
            string author,
            string comment,
            string dependencies)
        {
            var version = RequireInWorkVersion(tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, "release");
            var release = version.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Release" && m.GetParameters().Length == 4)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "LibraryTypeVersion.Release(...) is not available.");
            var modeType = release.GetParameters()[0].ParameterType;
            var mode = Enum.Parse(
                modeType,
                string.IsNullOrWhiteSpace(dependencies) ? "AutomaticallyCreateOrReleaseDependenciesIfRequired" : dependencies.Trim(),
                true);
            Version number = null;
            if (!string.IsNullOrWhiteSpace(versionNumber) && !Version.TryParse(versionNumber.Trim(), out number))
            {
                throw new ArgumentException("versionNumber must look like 1.0.1, got '" + versionNumber.Trim() + "'.");
            }

            InvokeUnwrapped(release, version, new object[] { mode, number, author, comment });
            return new
            {
                released = true,
                typeName = TypeNameOf(version),
                version = GetProperty(version, "VersionNumber")?.ToString(),
                state = GetProperty(version, "State")?.ToString()
            };
        }

        public static object DiscardProjectLibraryTypeVersion(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string typeName, string typeGuid)
        {
            var version = RequireInWorkVersion(tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, "discard");
            var discarded = GetProperty(version, "VersionNumber")?.ToString();
            var name = TypeNameOf(version);
            InvokeUnwrapped(RequirePublicMethod(version, "Discard", 0), version, new object[0]);
            return new { discarded = true, typeName = name, version = discarded };
        }

        /// <summary>
        /// Deletes one version of a type (LibraryTypeVersion.Delete) or, without version, the whole type
        /// (LibraryType.Delete); TIA refuses versions that are still used or the only released one.
        /// </summary>
        public static object DeleteProjectLibraryTypeVersion(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string typeName, string typeGuid, string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                throw new ArgumentException("args.version is required, e.g. 0.0.1 (see TiaProjectLibrary(typesList)); TiaProjectLibrary(typeDelete) deletes the whole type.");
            }

            var v = GetProjectLibraryTypeVersion(tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, version)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type version " + version.Trim() + " not found.", "Versions: TiaProjectLibrary(typesList).");
            var name = TypeNameOf(v);
            var number = GetProperty(v, "VersionNumber")?.ToString();
            InvokeUnwrapped(RequirePublicMethod(v, "Delete", 0), v, new object[0]);
            return new { deleted = true, typeName = name, version = number };
        }

        /// <summary>
        /// Sets the type flag DoNotUse (the V21 name of "obsolete") through LibraryType.SetAttribute.
        /// </summary>
        public static object SetProjectLibraryTypeFlags(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string typeName, string typeGuid, string doNotUse)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var type = ResolveProjectLibraryType(tiaPortalType, pl, typeName, typeGuid)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type not in project library: " + (typeName ?? typeGuid) + ".", "Types: TiaProjectLibrary(typesList).");
            // SetForUpdate is read-only in V21 ("The property 'SetForUpdate' is read-only", live); typesList reports it.
            var changes = new List<(string Name, string Raw)> { ("DoNotUse", doNotUse) }
                .Where(c => !string.IsNullOrWhiteSpace(c.Raw))
                .ToList();
            if (changes.Count == 0)
            {
                throw new ArgumentException("Pass doNotUse (true or false).");
            }

            foreach (var (name, raw) in changes)
            {
                if (!bool.TryParse(raw.Trim(), out var flag))
                {
                    throw new ArgumentException(name + " must be true or false, got '" + raw.Trim() + "'.");
                }

                if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(type, "SetAttribute", out _, out var error, name, flag))
                {
                    throw new TiaMcpException(McpErrorCodes.OpennessError, name + " could not be set on type '" + TiaOpennessProjectOperations.GetStringProperty(type, "Name") + "': " + error);
                }
            }

            return new
            {
                updated = true,
                typeName = TiaOpennessProjectOperations.GetStringProperty(type, "Name"),
                doNotUse = GetProperty(type, "DoNotUse") as bool?,
                setForUpdate = GetProperty(type, "SetForUpdate") as bool?
            };
        }

        public static object DeleteProjectLibraryType(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string typeName, string typeGuid)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var type = ResolveProjectLibraryType(tiaPortalType, pl, typeName, typeGuid)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type not in project library: " + (typeName ?? typeGuid) + ".", "Types: TiaProjectLibrary(typesList).");
            var name = TiaOpennessProjectOperations.GetStringProperty(type, "Name");
            var versions = DescribeVersions(type).Count;
            InvokeUnwrapped(RequirePublicMethod(type, "Delete", 0), type, new object[0]);
            return new { deleted = true, typeName = name, versions };
        }

        /// <summary>
        /// Brings the instances of the selected types in the given devices to the default version of each type
        /// (ProjectLibrary.UpdateProject(selection, scopes, DeleteUnusedVersionsMode)). Scopes are the PLC
        /// software or HMI software of each device; without devices every device with such software is updated.
        /// </summary>
        public static object UpdateProjectFromLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string allTypesInLibrary,
            string typeNameList,
            string devices,
            string deleteUnusedVersions,
            object globalLibrary = null)
        {
            // A global library offers UpdateProject(selection, scopes) without a DeleteUnusedVersionsMode.
            var pl = globalLibrary ?? GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var parameterCount = globalLibrary == null ? 3 : 2;
            var update = pl.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "UpdateProject" && m.GetParameters().Length == parameterCount)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, pl.GetType().Name + ".UpdateProject with " + parameterCount + " parameters is not available.");
            var parameters = update.GetParameters();
            var selectionType = parameters[0].ParameterType.GetGenericArguments()[0];
            var scopeType = parameters[1].ParameterType.GetGenericArguments()[0];
            var modeType = globalLibrary == null ? parameters[2].ParameterType : null;
            if (globalLibrary != null && !string.IsNullOrWhiteSpace(deleteUnusedVersions))
            {
                throw new ArgumentException("deleteUnusedVersions applies to the project library only; GlobalLibrary.UpdateProject(selection, scopes) has no such mode.");
            }

            if (string.IsNullOrWhiteSpace(typeNameList) && !string.Equals(allTypesInLibrary?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Pass typeNameList (comma-separated type names) or allTypesInLibrary=true.");
            }

            var selection = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(selectionType));
            foreach (var item in BuildLibraryTypeFolderSelection(pl, allTypesInLibrary, typeNameList))
            {
                selection.Add(item);
            }

            var modeName = string.IsNullOrWhiteSpace(deleteUnusedVersions) ? "DoNotDelete" : deleteUnusedVersions.Trim();
            if (modeType != null && !Enum.GetNames(modeType).Any(n => string.Equals(n, modeName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "deleteUnusedVersions '" + modeName + "' is unknown. Nothing was changed.",
                    "Valid values: " + string.Join(", ", Enum.GetNames(modeType)) + ".");
            }

            var scopes = BuildUpdateProjectScopes(tiaPortalInstance, tiaPortalType, projectKey, devices, scopeType, "update", out var scopeNames);
            var result = InvokeUnwrapped(update, pl, modeType == null ? new object[] { selection, scopes } : new[] { selection, scopes, Enum.Parse(modeType, modeName, true) });
            return new
            {
                updated = true,
                devices = scopeNames,
                selectedTypes = selection.Count,
                deleteUnusedVersions = modeType == null ? null : modeName,
                messages = DescribeUpdateResult(result)
            };
        }

        /// <summary>
        /// Typed <c>List&lt;IUpdateProjectScope&gt;</c> for UpdateProject and HarmonizeProject: the software of each device
        /// (<c>DeviceItem.GetService&lt;SoftwareContainer&gt;.Software</c>, i.e. PlcSoftware, HmiTarget or HmiSoftware) that
        /// implements <paramref name="scopeType"/>. Without devices every device with such software is taken.
        /// </summary>
        internal static IList BuildUpdateProjectScopes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string devices,
            Type scopeType,
            string action,
            out List<string> scopeNames)
        {
            var prj = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var scopes = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(scopeType));
            scopeNames = new List<string>();
            var wanted = (devices ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(d => d.Trim()).Where(d => d.Length > 0).ToList();
            var candidates = new List<object>();
            if (wanted.Count > 0)
            {
                foreach (var name in wanted)
                {
                    if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, name, out var dev, out var hint))
                    {
                        throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + name + ". Nothing was changed.", hint);
                    }

                    candidates.Add(dev);
                }
            }
            else
            {
                candidates.AddRange(TiaOpennessDeviceOperations.EnumerateAllProjectDevices(prj).Select(d => d.Device));
            }

            foreach (var dev in candidates)
            {
                var software = TiaOpennessDeviceOperations.TryResolveSoftwareFromDeviceViaSoftwareContainer(dev, scopeType, tiaPortalType.Assembly)
                    ?? TiaOpennessDeviceOperations.TryResolveSoftwareFromDeviceViaSoftwareContainer(dev, scopeType, scopeType.Assembly);
                if (software != null)
                {
                    scopes.Add(software);
                    scopeNames.Add(TiaOpennessProjectOperations.GetStringProperty(dev, "Name"));
                }
                else if (wanted.Count > 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "Device '" + TiaOpennessProjectOperations.GetStringProperty(dev, "Name") + "' has no PLC or HMI software to " + action + ". Nothing was changed.",
                        null);
                }
            }

            if (scopes.Count == 0)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "The project has no PLC or HMI software to " + action + ".");
            }

            return scopes;
        }

        /// <summary>Message texts of an UpdateProjectResult (Messages tree); empty when Openness returns none.</summary>
        private static List<string> DescribeUpdateResult(object result)
        {
            var texts = new List<string>();

            void Walk(object node, int depth)
            {
                if (node == null || depth > 6)
                {
                    return;
                }

                var message = TiaOpennessProjectOperations.GetStringProperty(node, "Message");
                if (!string.IsNullOrWhiteSpace(message))
                {
                    texts.Add(message.Trim());
                }

                if (GetProperty(node, "Messages") is IEnumerable children)
                {
                    foreach (var child in children)
                    {
                        Walk(child, depth + 1);
                    }
                }
            }

            Walk(result, 0);
            return texts;
        }

        public static object SetDefaultProjectLibraryTypeVersion(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string typeName, string typeGuid, string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                throw new ArgumentException("args.version is required, e.g. 1.0.1 (see TiaProjectLibrary(typesList)).");
            }

            var v = GetProjectLibraryTypeVersion(tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, version)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type version " + version.Trim() + " not found.");
            InvokeUnwrapped(RequirePublicMethod(v, "SetAsDefault", 0), v, new object[0]);
            return new { isDefault = true, typeName = TypeNameOf(v), version = GetProperty(v, "VersionNumber")?.ToString() };
        }

        public static object EditProjectLibraryTypeVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string typeName,
            string typeGuid,
            string version,
            string device,
            string scopeKind)
        {
            var v = GetProjectLibraryTypeVersion(tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, version)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type version not found (check typeName/typeGuid and version).");
            object edited;
            object instanceName = null;
            if (string.IsNullOrWhiteSpace(device))
            {
                // HMI types are edited without an instance.
                edited = InvokeUnwrapped(RequirePublicMethod(v, "Edit", 0), v, new object[0]);
            }
            else
            {
                // STEP 7 types are edited through one of their instances in the PLC program.
                var scope = ResolveInstanceSearchScope(tiaPortalInstance, tiaPortalType, projectKey, device, scopeKind, out _);
                var instance = ((InvokeFindInstances(v, scope, tiaPortalType.Assembly) as IEnumerable) ?? new object[0])
                    .Cast<object>()
                    .FirstOrDefault(o => o != null)
                    ?? throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "Type version has no instance on device '" + device.Trim() + "'.",
                        "STEP 7 types are edited through an instance: use the type in the PLC program first (TiaProjectLibrary(instancesList)).");
                instanceName = TiaOpennessProjectOperations.GetStringProperty(GetProperty(instance, "LibraryTypeInstance"), "Name");
                var edit = v.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .First(m => m.Name == "Edit" && m.GetParameters().Length == 1);
                edited = InvokeUnwrapped(edit, v, new[] { instance });
            }

            return new
            {
                edited = true,
                typeName = TypeNameOf(v),
                fromVersion = GetProperty(v, "VersionNumber")?.ToString(),
                inWorkVersion = GetProperty(edited, "VersionNumber")?.ToString(),
                state = GetProperty(edited, "State")?.ToString(),
                instance = instanceName,
                // What Openness exposes on the in-work version: for WinCC Unified faceplate types this shows
                // whether screen items or the interface are reachable.
                contentAccess = string.IsNullOrWhiteSpace(device) ? DescribeOpennessSurface(edited) : null,
                typeObjectAccess = string.IsNullOrWhiteSpace(device) ? DescribeOpennessSurface(ReadTypeObject(edited)) : null
            };
        }

        /// <summary>LibraryTypeVersion.TypeObject (the edited object of the version), or a note when Openness refuses it.</summary>
        private static object ReadTypeObject(object version)
        {
            try
            {
                return GetProperty(version, "TypeObject");
            }
            catch (TargetInvocationException ex)
            {
                return "TypeObject not readable: " + (ex.InnerException ?? ex).Message;
            }
        }

        /// <summary>Runtime type, compositions, services and attribute names of an Openness object (IEngineeringObject).</summary>
        internal static object DescribeOpennessSurface(object target)
        {
            if (target == null)
            {
                return null;
            }

            var engineeringObject = target.GetType().GetInterfaces().FirstOrDefault(i => i.Name == "IEngineeringObject");
            List<string> Names(string infosMethod, params object[] args)
            {
                var method = engineeringObject?.GetMethod(infosMethod) ?? target.GetType().GetMethod(infosMethod, Type.EmptyTypes);
                if (method == null)
                {
                    return new List<string>();
                }

                try
                {
                    return ((method.Invoke(target, args) as IEnumerable) ?? new object[0])
                        .Cast<object>()
                        .Select(info => TiaOpennessProjectOperations.GetStringProperty(info, "Name"))
                        .Where(n => !string.IsNullOrEmpty(n))
                        .ToList();
                }
                catch (TargetInvocationException ex)
                {
                    return new List<string> { "(" + infosMethod + " failed: " + (ex.InnerException ?? ex).Message + ")" };
                }
            }

            return new
            {
                objectType = target.GetType().FullName,
                compositions = Names("GetCompositionInfos"),
                attributes = Names("GetAttributeInfos"),
                services = TiaOpennessEngineeringServiceInfos.FormatRegisteredServiceTypes(target, 30),
                publicProperties = target.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(p => p.Name).ToArray()
            };
        }

        /// <summary>IInstanceSearchScope of a station: its PLC software (default) or HMI target.</summary>
        private static object ResolveInstanceSearchScope(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string device, string scopeKind, out string deviceName)
        {
            var prj = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            object dev;
            if (!string.IsNullOrWhiteSpace(device))
            {
                if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, device.Trim(), out dev, out var hint))
                {
                    throw new InvalidOperationException("Device not found: " + device + ". " + hint);
                }
            }
            else if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, "PLC_1", out dev, out _)
                && !TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, "Plc_1", out dev, out _))
            {
                throw new ArgumentException("args.device is required (or a device named PLC_1/Plc_1).");
            }

            deviceName = TiaOpennessProjectOperations.GetStringProperty(dev, "Name");
            var asm = tiaPortalType.Assembly;
            var k = (scopeKind ?? "PlcSoftware").Trim();
            object scope;
            // WinCC Unified HmiSoftware implements IUpdateProjectScope but not IInstanceSearchScope in V21 (checked against
            // the installed Siemens.Engineering.WinCCUnified.dll), so there is no instance search on a Unified device.
            const string unifiedLimit = "Openness V21 offers no instance search in WinCC Unified software (HmiSoftware is no "
                + "IInstanceSearchScope). Nothing was searched.";
            const string unifiedHint = "TiaProjectLibrary(updateProject) updates Unified instances; the screens and faceplate "
                + "containers of a Unified device show their types in ContainedType (TiaHmiUnified(itemGet, screen)).";
            if (k.Equals("HmiSoftware", StringComparison.OrdinalIgnoreCase) || k.Equals("Unified", StringComparison.OrdinalIgnoreCase)
                || k.Equals("HmiUnified", StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, unifiedLimit, unifiedHint);
            }

            if (k.Equals("HmiTarget", StringComparison.OrdinalIgnoreCase) || k.Equals("Hmi", StringComparison.OrdinalIgnoreCase))
            {
                // Classic HMI software is Siemens.Engineering.Hmi.HmiTarget (Siemens.Engineering.WinCC.dll), reached like every
                // software via DeviceItem.GetService<SoftwareContainer>.Software (manual: "Querying PLC and HMI targets").
                scope = FindSoftwareByTypeName(dev, asm, ClassicHmiTargetTypeName, out var firstSoftware);
                if (scope == null && firstSoftware?.GetType().FullName == "Siemens.Engineering.HmiUnified.HmiSoftware")
                {
                    throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "'" + deviceName + "' is a WinCC Unified device. " + unifiedLimit, unifiedHint);
                }
            }
            else
            {
                scope = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareOnStation(
                    dev, TiaOpennessProjectOperations.GetStringProperty(dev, "Name"), tiaPortalType);
            }

            return scope ?? throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "Device '" + deviceName + "' has no " + (k.StartsWith("Hmi", StringComparison.OrdinalIgnoreCase) ? "classic HMI software (HmiTarget)" : "PLC software")
                + " to search for instances. Nothing was searched.",
                "scopeKind PlcSoftware searches a PLC, scopeKind HmiTarget a Comfort/Advanced panel; TiaDevice(list) shows the devices.");
        }

        private const string ClassicHmiTargetTypeName = "Siemens.Engineering.Hmi.HmiTarget";

        /// <summary>
        /// Software of a device whose runtime type is <paramref name="typeFullName"/>, found via
        /// <c>DeviceItem.GetService&lt;SoftwareContainer&gt;.Software</c> on any DeviceItem (a PC station may carry PLC and HMI software).
        /// <paramref name="firstSoftware"/> is the first software found at all, for a precise error.
        /// </summary>
        internal static object FindSoftwareByTypeName(object device, Assembly engineeringAssembly, string typeFullName, out object firstSoftware)
        {
            firstSoftware = null;
            var containerType = engineeringAssembly.GetType("Siemens.Engineering.HW.Features.SoftwareContainer", false, false)
                ?? device?.GetType().Assembly.GetType("Siemens.Engineering.HW.Features.SoftwareContainer", false, false);
            if (device == null || containerType == null)
            {
                return null;
            }

            var pending = new Stack<object>();
            pending.Push(device);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node == null)
                {
                    continue;
                }

                var container = node == device ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(node, containerType);
                var software = container == null ? null : GetProperty(container, "Software");
                if (software != null)
                {
                    firstSoftware = firstSoftware ?? software;
                    if (string.Equals(software.GetType().FullName, typeFullName, StringComparison.Ordinal))
                    {
                        return software;
                    }
                }

                if (GetProperty(node, "DeviceItems") is IEnumerable children)
                {
                    foreach (var child in children.Cast<object>().Reverse())
                    {
                        pending.Push(child);
                    }
                }
            }

            return null;
        }

        private static object InvokeFindInstances(object version, object scope, Assembly engineeringAssembly)
        {
            var findM = version.GetType().GetMethod(
                "FindInstances", BindingFlags.Instance | BindingFlags.Public, null, new[] { scope.GetType() }, null);
            if (findM == null)
            {
                var iface = engineeringAssembly.GetType("Siemens.Engineering.Library.Types.IInstanceSearchScope", false, false);
                if (iface != null)
                {
                    findM = version.GetType().GetMethod(
                        "FindInstances", BindingFlags.Instance | BindingFlags.Public, null, new[] { iface }, null);
                }
            }

            if (findM == null)
            {
                findM = version.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(m => m.Name == "FindInstances" && m.GetParameters().Length == 1
                        && m.GetParameters()[0].ParameterType.IsInstanceOfType(scope));
            }

            if (findM == null)
            {
                throw new InvalidOperationException("FindInstances(…) on LibraryTypeVersion not found for scope type " + scope.GetType().Name);
            }

            return findM.Invoke(version, new[] { scope });
        }

        private static object RequireInWorkVersion(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string typeName, string typeGuid, string action)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var type = ResolveProjectLibraryType(tiaPortalType, pl, typeName, typeGuid)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type not in project library: " + (typeName ?? typeGuid) + ".");
            var inWork = (GetProperty(type, "Versions") as IEnumerable ?? new object[0]).Cast<object>()
                .FirstOrDefault(v => string.Equals(GetProperty(v, "State")?.ToString(), InWorkState, StringComparison.Ordinal));
            return inWork ?? throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                "Type '" + TiaOpennessProjectOperations.GetStringProperty(type, "Name") + "' has no in-work version to " + action + ".",
                "Only an in-work version (state InWork, see TiaProjectLibrary(typesList)) can be released or discarded; "
                + "TiaProjectLibrary(typeVersionEdit) creates one from a released version.");
        }

        private static List<object> DescribeVersions(object type)
        {
            return (GetProperty(type, "Versions") as IEnumerable ?? new object[0]).Cast<object>()
                .Select(v => (object)new
                {
                    version = GetProperty(v, "VersionNumber")?.ToString(),
                    state = GetProperty(v, "State")?.ToString(),
                    isDefault = GetBoolProperty(v, "IsDefault"),
                    author = TiaOpennessProjectOperations.GetStringProperty(v, "Author"),
                    // In-work versions report DateTime.MinValue until they are released.
                    modified = GetProperty(v, "ModifiedDate") is DateTime d && d > DateTime.MinValue
                        ? d.ToString("o", CultureInfo.InvariantCulture)
                        : null
                })
                .ToList();
        }

        private static string TypeNameOf(object version)
        {
            return TiaOpennessProjectOperations.GetStringProperty(GetProperty(version, "TypeObject"), "Name");
        }

        private static MethodInfo RequirePublicMethod(object target, string name, int parameterCount)
        {
            return target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameterCount)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, target.GetType().Name + "." + name + "() is not available.");
        }

        private static object InvokeUnwrapped(MethodInfo method, object target, object[] args)
        {
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }
}
