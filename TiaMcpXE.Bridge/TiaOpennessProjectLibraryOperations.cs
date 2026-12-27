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
    /// TIA Openness: <c>Project.ProjectLibrary</c> (Siemens.Engineering) via reflection.
    /// </summary>
    internal static partial class TiaOpennessProjectLibraryOperations
    {
        public static object GetProjectLibrarySummary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var pl = GetProperty(project, "ProjectLibrary");
            if (pl == null)
            {
                throw new InvalidOperationException("Project has no ProjectLibrary.");
            }

            var typeFolder = GetProperty(pl, "TypeFolder");
            var masterFolder = GetProperty(pl, "MasterCopyFolder");
            var typeCount = CountTypeTree(typeFolder);
            var masterCopyCount = CountMasterCopyTree(masterFolder);
            var pathStr = GetProjectPathString(project) ?? projectKey;

            return new
            {
                projectPath = pathStr,
                projectName = TiaOpennessProjectOperations.GetStringProperty(project, "Name"),
                kind = pl.GetType().Name,
                typeFolder = SummarizeFolderName(typeFolder, "Types"),
                masterCopyFolder = SummarizeFolderName(masterFolder, "Master copies"),
                approxTypeObjectCount = typeCount.types,
                approxTypeFolderCount = typeCount.folders,
                approxMasterCopyObjectCount = masterCopyCount.copies,
                approxMasterCopyFolderCount = masterCopyCount.folders,
                summary = "Project library: " + pl.GetType().Name
            };
        }

        /// <summary>
        /// Lists all <c>MasterCopy</c> entries under <see cref="Siemens.Engineering.ProjectLibrary.MasterCopyFolder"/> (recursive).
        /// </summary>
        public static object ListProjectLibraryMasterCopies(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string filter)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var pl = GetProperty(project, "ProjectLibrary");
            if (pl == null)
            {
                throw new InvalidOperationException("Project has no ProjectLibrary.");
            }

            var mcf = GetProperty(pl, "MasterCopyFolder");
            if (mcf == null)
            {
                return new
                {
                    count = 0,
                    items = Array.Empty<object>(),
                    filter = (filter ?? string.Empty).Trim(),
                    note = "Project library has no MasterCopyFolder.",
                    summary = "Master copies: 0"
                };
            }

            var flt = (filter ?? string.Empty).Trim();
            var items = new List<object>();
            foreach (var row in EnumerateProjectLibraryMasterCopySummaries(mcf, flt))
            {
                items.Add(row);
            }

            return new
            {
                count = items.Count,
                items,
                filter = flt,
                note = "All project-library master copies under the Master copy folder (recursive), optional name filter (filter).",
                summary = "Master copies: " + items.Count
            };
        }

        /// <summary>Deletes one project-library master copy by name (see <c>args.targetFolder</c> if same name in multiple folders).</summary>
        public static object DeleteProjectLibraryMasterCopy(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string masterCopyName,
            string masterCopyFolderPath)
        {
            if (string.IsNullOrWhiteSpace(masterCopyName))
            {
                throw new ArgumentException("args.masterCopyName (or name) is required for tia.project.library.master_copy.delete.");
            }

            var prj = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var pl = GetProperty(prj, "ProjectLibrary");
            if (pl == null)
            {
                throw new InvalidOperationException("Project has no ProjectLibrary.");
            }

            var mcRoot = GetProperty(pl, "MasterCopyFolder");
            if (mcRoot == null)
            {
                throw new InvalidOperationException("ProjectLibrary has no MasterCopyFolder.");
            }

            var tfp = (masterCopyFolderPath ?? string.Empty).Trim();
            var searchRoot = mcRoot;
            if (!string.IsNullOrEmpty(tfp) && tfp != "." && tfp != "/")
            {
                var r = ResolveFolderByPathNameSegments(mcRoot, tfp, "Folders", "Name");
                if (r == null)
                {
                    throw new InvalidOperationException("Master copy folder not found: " + tfp);
                }

                searchRoot = r;
            }

            var copy = FindMasterCopyInTree(searchRoot, masterCopyName.Trim());
            if (copy == null)
            {
                throw new InvalidOperationException("Master copy not in project library: " + masterCopyName);
            }

            if (!TryDeleteOpennessObject(copy, out var hint))
            {
                throw new InvalidOperationException("Delete not supported for " + copy.GetType().Name + ".");
            }

            return new
            {
                deleted = true,
                masterCopyName = masterCopyName.Trim(),
                masterCopyFolderPath = tfp,
                hint
            };
        }

        /// <summary>
        /// Best-effort content summary of a master copy via <c>MasterCopy.ContentDescriptions</c>
        /// (name and type per contained object, e.g. a DeviceUserFolder for '8x ...' folder master
        /// copies) so agents can pick the correct instantiate targetKind without probing.
        /// </summary>
        internal static object[] DescribeMasterCopyContents(object masterCopy)
        {
            var items = new List<object>();
            try
            {
                if (GetProperty(masterCopy, "ContentDescriptions") is IEnumerable descriptions)
                {
                    foreach (var d in descriptions)
                    {
                        if (d == null)
                        {
                            continue;
                        }

                        items.Add(new
                        {
                            name = TiaOpennessProjectOperations.GetStringProperty(d, "ContentName"),
                            type = (GetProperty(d, "ContentType") as Type)?.Name
                        });
                    }
                }
            }
            catch (Exception)
            {
                // ContentDescriptions is informational only; a TIA version without it must not
                // break master copy listing.
            }

            return items.ToArray();
        }

        private static IEnumerable<object> EnumerateProjectLibraryMasterCopySummaries(object root, string filter)
        {
            if (root == null)
            {
                yield break;
            }

            var flt = (filter ?? string.Empty).Trim();
            var rootSegment = TiaOpennessProjectOperations.GetStringProperty(
                root,
                "Name");
            if (string.IsNullOrEmpty(rootSegment))
            {
                rootSegment = "Master copies";
            }

            var q = new Queue<(object folder, string folderPath)>();
            q.Enqueue(
                (root, rootSegment));
            while (q.Count > 0)
            {
                var (f, currentPath) = q.Dequeue();
                if (GetProperty(f, "MasterCopies") is IEnumerable e1)
                {
                    foreach (var c in e1)
                    {
                        if (c == null)
                        {
                            continue;
                        }

                        var n = TiaOpennessProjectOperations.GetStringProperty(
                            c, "Name");
                        if (string.IsNullOrEmpty(n))
                        {
                            continue;
                        }

                        if (!string.IsNullOrEmpty(flt) && n.IndexOf(
                                flt, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        yield return new
                        {
                            name = n,
                            kind = c.GetType().Name,
                            folderPath = currentPath,
                            // Author and creation date of the master copy.
                            author = TiaOpennessProjectOperations.GetStringProperty(c, "Author"),
                            creationDate = GetProperty(c, "CreationDate") is DateTime created && created > DateTime.MinValue
                                ? created.ToString("o", CultureInfo.InvariantCulture)
                                : null,
                            contents = DescribeMasterCopyContents(c)
                        };
                    }
                }

                if (GetProperty(f, "Folders") is IEnumerable e2)
                {
                    foreach (var sub in e2)
                    {
                        if (sub == null)
                        {
                            continue;
                        }

                        var subName = TiaOpennessProjectOperations.GetStringProperty(
                            sub, "Name");
                        var subPath = string.IsNullOrEmpty(
                                subName)
                            ? currentPath
                            : currentPath + "/" + subName;
                        q.Enqueue(
                            (sub, subPath));
                    }
                }
            }
        }

        internal static bool TryDeleteOpennessObject(object o, out string hint)
        {
            hint = null;
            if (o == null)
            {
                return false;
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(o, "Delete", out _, Array.Empty<object>()))
            {
                hint = "Delete()";
                return true;
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(o, "Delete", out _, true))
            {
                hint = "Delete(true)";
                return true;
            }

            return false;
        }

        public static object ExportProjectLibraryTypeVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string targetPath,
            string typeName,
            string typeGuid,
            string version,
            string exportMode)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("args.targetPath (or exportPath) is required for tia.project.library.type.export.");
            }

            var ver = GetProjectLibraryTypeVersion(
                tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, version);
            if (ver == null)
            {
                throw new InvalidOperationException("Type version not found (check typeName/typeGuid, version/ versionIndex).");
            }

            if (string.Equals(GetProperty(ver, "State")?.ToString(), InWorkState, StringComparison.Ordinal))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Type version " + GetProperty(ver, "VersionNumber") + " is in work and cannot be exported.",
                    "Release it first with TiaProjectLibrary(typeVersionRelease), or pass version with a released one "
                    + "(TiaProjectLibrary(typesList) shows the states).");
            }

            var file = new FileInfo(Path.GetFullPath(targetPath.Trim()));
            if (file.Directory != null && !file.Directory.Exists)
            {
                file.Directory.Create();
            }

            var exEnum = ResolveEngineeringType(tiaPortalType, ver, "Siemens.Engineering.ExportOptions");
            object exVal;
            if (exEnum != null && exEnum.IsEnum)
            {
                try
                {
                    exVal = !string.IsNullOrWhiteSpace(exportMode)
                        ? Enum.Parse(exEnum, exportMode, true)
                        : Enum.Parse(exEnum, "WithDefaults", true);
                }
                catch
                {
                    exVal = Enum.Parse(exEnum, "WithDefaults", true);
                }
            }
            else
            {
                exVal = 1;
            }

            var exportM = ver.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    m => m.Name == "Export" && m.GetParameters().Length >= 2
                        && m.GetParameters()[0].ParameterType == typeof(FileInfo));
            if (exportM == null || exportM.GetParameters().Length != 2)
            {
                throw new InvalidOperationException("LibraryTypeVersion.Export(FileInfo, …) not found.");
            }

            exportM.Invoke(ver, new object[] { file, exVal });

            // Unified faceplates, graphics, text lists and script modules are a generic LibraryType in Openness: the export
            // holds only author, version and comment. Their content comes from the project file.
            var typeKind = GetProperty(ver, "Parent")?.GetType().Name;
            file.Refresh();
            var headerOnly = string.Equals(typeKind, "LibraryType", StringComparison.Ordinal) && file.Exists && file.Length < 8 * 1024;
            return new
            {
                exported = true,
                path = file.FullName,
                exportMode = exVal?.ToString(),
                contentAvailable = headerOnly ? false : (bool?)null,
                note = headerOnly
                    ? "Openness exports only the header of this type (author, version, comment): it is a Unified faceplate, graphic, "
                        + "text list or script module type. Its content comes from the saved project file."
                    : null,
                suggestedCall = headerOnly
                    ? "TiaProjectFile(list, objectKind=libraryType, name=" + (typeName ?? "<type>") + ") for its typeKind; for a faceplate "
                        + "TiaProjectFile(get, objectKind=faceplate, name=" + (typeName ?? "<type>") + ") (save the project first or pass saveFirst)."
                    : null
            };
        }

        public static object CreateProjectLibraryTypeFromDocument(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string documentDirectory,
            string fileNameWithoutExtension,
            string importOptions,
            string addVersionTypeName,
            string createOptions,
            string device,
            string folderPath = null,
            string replaceExisting = null)
        {
            if (string.IsNullOrWhiteSpace(documentDirectory))
            {
                throw new ArgumentException("args.documentDirectory is required for tia.project.library.type.create_from_document.");
            }

            if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            {
                throw new ArgumentException("args.fileNameWithoutExtension (or name) is required.");
            }

            var dir = new DirectoryInfo(Path.GetFullPath(documentDirectory.Trim()));
            if (!dir.Exists)
            {
                throw new DirectoryNotFoundException("documentDirectory not found: " + dir.FullName);
            }

            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var asm = pl.GetType().Assembly;
            var importT = asm.GetType("Siemens.Engineering.Library.LibraryImportOptions", true);
            if (importT == null || !importT.IsEnum)
            {
                throw new InvalidOperationException("LibraryImportOptions not found as enum.");
            }

            var iVal = string.IsNullOrWhiteSpace(importOptions)
                ? Enum.Parse(importT, "None")
                : Enum.Parse(importT, importOptions, true);

            // STEP 7 documents (S7DCL, SCL, SimaticML) need the PLC block or type folder as target environment;
            // without one TIA answers "The selected target is invalid".
            var target = string.IsNullOrWhiteSpace(device)
                ? null
                : ResolveDocumentTargetGroup(tiaPortalInstance, tiaPortalType, projectKey, device, dir, fileNameWithoutExtension.Trim());

            if (!string.IsNullOrWhiteSpace(addVersionTypeName) && addVersionTypeName != "_")
            {
                var t = FindLibraryTypeByNameInTree(GetProperty(pl, "TypeFolder"), addVersionTypeName.Trim());
                if (t == null)
                {
                    throw new InvalidOperationException("LibraryType not found for addVersion: " + addVersionTypeName);
                }

                var versions = GetProperty(t, "Versions");
                if (versions == null)
                {
                    throw new InvalidOperationException("LibraryType has no Versions.");
                }

                var cOptsT = asm.GetType("Siemens.Engineering.Library.Types.CreateOptions", true);
                var cVal = string.IsNullOrWhiteSpace(createOptions)
                    ? Enum.Parse(cOptsT, "None")
                    : Enum.Parse(cOptsT, createOptions, true);
                var versionArgs = target == null
                    ? new object[] { dir, fileNameWithoutExtension.Trim(), cVal, iVal }
                    : new object[] { dir, fileNameWithoutExtension.Trim(), target, cVal, iVal };
                var m = FindCreateFromDocuments(versions, versionArgs.Length, importT)
                    ?? throw new InvalidOperationException("Versions.CreateFromDocuments(...) not found.");
                var versionResult = m.Invoke(versions, versionArgs);
                var createdVersion = GetProperty(versionResult, "CreatedVersion");
                return new
                {
                    created = true,
                    mode = "addVersion",
                    typeName = addVersionTypeName.Trim(),
                    device = device?.Trim(),
                    createdVersion = GetProperty(createdVersion, "VersionNumber")?.ToString(),
                    createdVersionState = GetProperty(createdVersion, "State")?.ToString(),
                    transferResultState = GetProperty(versionResult, "TransferResultState")?.ToString(),
                    messages = DescribeTransferMessages(versionResult)
                };
            }

            // A new type goes into the user folder folderPath (created when missing), else the root.
            var typeRoot = string.IsNullOrWhiteSpace(folderPath)
                ? GetProperty(pl, "TypeFolder")
                : ResolveLibraryFolder(GetProperty(pl, "TypeFolder"), folderPath, create: true);
            var types = GetProperty(typeRoot, "Types");
            if (types == null)
            {
                throw new InvalidOperationException("TypeFolder.Types is null.");
            }

            // A PLC object with the same name blocks the import ("instance with the same name already exists"); with
            // replaceExisting it is deleted first and comes back as the typed instance.
            string replaced = null;
            if (target != null && string.Equals(replaceExisting?.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            {
                var existing = FindPlcObjectInGroup(target, fileNameWithoutExtension.Trim());
                if (existing != null)
                {
                    replaced = existing.GetType().Name + " " + TiaOpennessProjectOperations.GetStringProperty(existing, "Name");
                    InvokeUnwrapped(RequirePublicMethod(existing, "Delete", 0), existing, new object[0]);
                }
            }
            var typeArgs = target == null
                ? new object[] { dir, fileNameWithoutExtension.Trim(), iVal }
                : new object[] { dir, fileNameWithoutExtension.Trim(), target, iVal };
            var createM = FindCreateFromDocuments(types, typeArgs.Length, importT)
                ?? throw new InvalidOperationException("CreateFromDocuments(DirectoryInfo, string, ..., LibraryImportOptions) not on LibraryTypeComposition.");
            var typeResult = createM.Invoke(types, typeArgs);
            var createdType = GetProperty(typeResult, "CreatedType");
            return new
            {
                created = true,
                mode = "newType",
                device = device?.Trim(),
                folderPath = string.IsNullOrWhiteSpace(folderPath) ? null : folderPath.Trim(),
                replacedExisting = replaced,
                createdType = TiaOpennessProjectOperations.GetStringProperty(createdType, "Name"),
                createdTypeGuid = GetProperty(createdType, "Guid")?.ToString(),
                transferResultState = GetProperty(typeResult, "TransferResultState")?.ToString(),
                messages = DescribeTransferMessages(typeResult)
            };
        }

        /// <summary>
        /// Message texts of a TypeCreateTransferResults / VersionCreateTransferResults (Messages: TransferResultMessage.Message);
        /// null when there are none. TransferResultState Warning comes with these messages (manual "Creating new type from document").
        /// </summary>
        internal static List<string> DescribeTransferMessages(object transferResult)
        {
            var texts = (GetProperty(transferResult, "Messages") as IEnumerable ?? new object[0]).Cast<object>()
                .Select(m => TiaOpennessProjectOperations.GetStringProperty(m, "Message"))
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .ToList();
            return texts.Count == 0 ? null : texts;
        }

        private static MethodInfo FindCreateFromDocuments(object composition, int parameterCount, Type importOptionsType)
        {
            return composition.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    m => m.Name == "CreateFromDocuments" && m.GetParameters().Length == parameterCount
                        && m.GetParameters()[0].ParameterType == typeof(DirectoryInfo)
                        && m.GetParameters()[1].ParameterType == typeof(string)
                        && m.GetParameters()[parameterCount - 1].ParameterType == importOptionsType);
        }

        /// <summary>
        /// PlcSoftware.BlockGroup of <paramref name="device"/>, or PlcSoftware.TypeGroup when the document declares a PLC
        /// data type (a .udt file or a source whose first declaration is TYPE).
        /// </summary>
        /// <summary>Block or PLC data type named <paramref name="name"/> in a PLC group or its sub groups.</summary>
        private static object FindPlcObjectInGroup(object group, string name)
        {
            if (group == null)
            {
                return null;
            }

            foreach (var compositionName in new[] { "Types", "Blocks" })
            {
                if (GetProperty(group, compositionName) is IEnumerable items)
                {
                    var match = items.Cast<object>().FirstOrDefault(o => string.Equals(TiaOpennessProjectOperations.GetStringProperty(o, "Name"), name, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        return match;
                    }
                }
            }

            if (GetProperty(group, "Groups") is IEnumerable groups)
            {
                foreach (var sub in groups)
                {
                    var match = FindPlcObjectInGroup(sub, name);
                    if (match != null)
                    {
                        return match;
                    }
                }
            }

            return null;
        }

        private static object ResolveDocumentTargetGroup(            object tiaPortalInstance, Type tiaPortalType, string projectKey, string device, DirectoryInfo dir, string fileName)
        {
            var prj = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, device.Trim(), out var dev, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + device + ". " + hint);
            }

            var plc = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareOnStation(
                    dev, TiaOpennessProjectOperations.GetStringProperty(dev, "Name"), tiaPortalType)
                ?? throw new InvalidOperationException("Device '" + device.Trim() + "' has no PLC software.");
            return GetProperty(plc, DeclaresPlcDataType(dir, fileName) ? "TypeGroup" : "BlockGroup");
        }

        internal static bool DeclaresPlcDataType(DirectoryInfo dir, string fileName)
        {
            if (File.Exists(Path.Combine(dir.FullName, fileName + ".udt")))
            {
                return true;
            }

            var source = new[] { ".s7dcl", ".scl" }
                .Select(ext => Path.Combine(dir.FullName, fileName + ext))
                .FirstOrDefault(File.Exists);
            if (source == null)
            {
                return false;
            }

            foreach (var line in File.ReadLines(source))
            {
                var text = line.Trim();
                // "TYPE" may stand alone with the name on the next line, as the SD export writes it.
                if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^TYPE(\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    return true;
                }

                if (text.StartsWith("FUNCTION", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("DATA_BLOCK", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("ORGANIZATION_BLOCK", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return false;
        }

        public static object CreateProjectLibraryTypeFromVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string typeName,
            string typeGuid,
            string version,
            string newTypeName,
            string sourceTypeName,
            string sourceTypeGuid,
            string sourceVersion,
            string sourceScope,
            string globalLibraryKey)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var typeRoot = GetProperty(pl, "TypeFolder");
            var types = GetProperty(typeRoot, "Types");
            if (types == null)
            {
                throw new InvalidOperationException("TypeFolder.Types is null.");
            }

            // V21: LibraryTypeComposition offers only CreateFromDocuments(...) and Find(string); the manual documents no way to
            // create a library type from a type version. Refuse before anything is resolved instead of probing a missing method.
            if (!types.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(m => m.Name == "CreateFrom"))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Openness offers no way to create a library type from a type version (" + types.GetType().Name
                    + " has only CreateFromDocuments and Find). Nothing was changed.",
                    "To copy a type from a global library into the project library use TiaLibraryContent(update) with "
                    + "sourceScope global and targetScope project; to create a type from SIMATIC SD documents use "
                    + "TiaProjectLibrary(typeCreateFromDocument); a new version of an existing type comes from "
                    + "TiaProjectLibrary(typeVersionEdit) and TiaProjectLibrary(typeVersionRelease).");
            }

            var sName = !string.IsNullOrWhiteSpace(sourceTypeName) ? sourceTypeName : typeName;
            var sGuid = !string.IsNullOrWhiteSpace(sourceTypeGuid) ? sourceTypeGuid : typeGuid;
            var sVer = !string.IsNullOrWhiteSpace(sourceVersion) ? sourceVersion : version;
            object sourceVer;
            if (!string.IsNullOrWhiteSpace(sourceScope) && sourceScope.Trim().Equals("global", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(globalLibraryKey))
                {
                    throw new ArgumentException("args.globalLibrary (or sourceLibrary) is required when sourceScope=global for create_from_version.");
                }

                sourceVer = TiaOpennessGlobalLibraryContentOperations.GetLibraryTypeVersionObject(
                    tiaPortalInstance,
                    tiaPortalType,
                    globalLibraryKey.Trim(),
                    sName,
                    sGuid,
                    sVer);
            }
            else
            {
                sourceVer = GetProjectLibraryTypeVersion(
                    tiaPortalInstance, tiaPortalType, projectKey, sName, sGuid, sVer);
            }

            if (sourceVer == null)
            {
                throw new InvalidOperationException("Source type version not found for create_from_version.");
            }

            if (string.IsNullOrWhiteSpace(newTypeName) || newTypeName == "_")
            {
                if (!TiaOpennessProjectOperations.TryInvokeAny(
                        types, "CreateFrom", out var created, sourceVer))
                {
                    throw new InvalidOperationException("Types.CreateFrom(LibraryTypeVersion) not found or failed.");
                }

                return new
                {
                    created = true,
                    mode = "CreateFrom(version)",
                    newType = new { name = TiaOpennessProjectOperations.GetStringProperty(created, "Name"), kind = created?.GetType().Name }
                };
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(
                    types, "CreateFrom", out var c2, sourceVer, newTypeName.Trim()))
            {
                return new
                {
                    created = true,
                    mode = "CreateFrom(version,name)",
                    newType = new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(c2, "Name") ?? newTypeName.Trim(),
                        kind = c2?.GetType().Name
                    }
                };
            }

            throw new InvalidOperationException("CreateFrom with newTypeName: no matching overload on LibraryTypeComposition.");
        }

        /// <summary>sourceKind of masterCopyCreate: root group property, item composition (null = the group itself).</summary>
        private static readonly Dictionary<string, (string Root, string Items)> MasterCopySourceKinds =
            new Dictionary<string, (string Root, string Items)>(StringComparer.OrdinalIgnoreCase)
            {
                ["PlcCodeBlock"] = ("BlockGroup", "Blocks"),
                ["PlcType"] = ("TypeGroup", "Types"),
                ["PlcTagTable"] = ("TagTableGroup", "TagTables"),
                ["PlcWatchTable"] = ("WatchAndForceTableGroup", "WatchTables"),
                ["PlcBlockGroup"] = ("BlockGroup", null),
                ["PlcTypeGroup"] = ("TypeGroup", null),
                ["PlcTagTableGroup"] = ("TagTableGroup", null),
                ["PlcUnit"] = (null, null),
                ["Device"] = (null, null)
            };

        /// <summary>An object by name anywhere below the root group, or for group kinds the folder at the slash path.</summary>
        private static object FindMasterCopySource(object plcSoftware, (string Root, string Items) kind, string nameOrPath)
        {
            var root = GetProperty(plcSoftware, kind.Root);
            if (kind.Items == null)
            {
                var folder = root;
                foreach (var segment in nameOrPath.Split('/').Select(s => s.Trim()).Where(s => s.Length > 0))
                {
                    folder = (GetProperty(folder, "Groups") as IEnumerable ?? new object[0]).Cast<object>()
                        .FirstOrDefault(g => string.Equals(TiaOpennessProjectOperations.GetStringProperty(g, "Name"), segment, StringComparison.OrdinalIgnoreCase));
                    if (folder == null)
                    {
                        return null;
                    }
                }

                return ReferenceEquals(folder, root) ? null : folder;
            }

            var pending = new Stack<object>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var group = pending.Pop();
                var match = (GetProperty(group, kind.Items) as IEnumerable ?? new object[0]).Cast<object>()
                    .FirstOrDefault(o => string.Equals(TiaOpennessProjectOperations.GetStringProperty(o, "Name"), nameOrPath, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }

                foreach (var sub in (GetProperty(group, "Groups") as IEnumerable ?? new object[0]).Cast<object>())
                {
                    pending.Push(sub);
                }
            }

            return null;
        }

        public static object CreateMasterCopyFromPlcObject(            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string device,
            string sourceKind,
            string blockName,
            string masterCopyFolderPath,
            object targetLibrary = null)
        {
            if (string.IsNullOrWhiteSpace(device))
            {
                throw new ArgumentException("args.device is required for tia.project.library.master_copy.create (PLC or HMI device name/path).");
            }

            var kind = string.IsNullOrWhiteSpace(sourceKind) ? "PlcCodeBlock" : sourceKind.Trim();
            if (!MasterCopySourceKinds.ContainsKey(kind))
            {
                throw new ArgumentException(
                    "args.sourceKind '" + kind + "' is unknown; valid: " + string.Join(", ", MasterCopySourceKinds.Keys) + ".");
            }

            if (string.IsNullOrWhiteSpace(blockName))
            {
                throw new ArgumentException("args.blockName is required: the object name, or the folder path for a group source.");
            }

            var prj = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, device.Trim(), out var dev, out var dh))
            {
                throw new InvalidOperationException("Device not found: " + device + ". " + dh);
            }

            object codeBlock;
            if (string.Equals(kind, "Device", StringComparison.OrdinalIgnoreCase))
            {
                // Stations are IMasterCopySource as well; masterCopyInstantiate targetKind Device creates them again.
                codeBlock = TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, blockName.Trim(), out var station, out _) ? station : null;
            }
            else
            {
                var asm = tiaPortalType.Assembly;
                var plcSwType = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareType(asm, dev);
                if (plcSwType == null)
                {
                    throw new InvalidOperationException("PlcSoftware type not in Openness assembly.");
                }

                var sw = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareOnStation(dev, device.Trim(), tiaPortalType);
                if (sw == null)
                {
                    throw new InvalidOperationException("PlcSoftware not found on device (GetService or DeviceItems).");
                }

                // Besides code blocks, PLC data types, tag tables, watch tables and whole PLC folders are
                // IMasterCopySource in V21.
                codeBlock = string.Equals(kind, "PlcUnit", StringComparison.OrdinalIgnoreCase)
                    ? (TiaOpennessPlcSoftwareOperations.UnitCompositionOf(sw, device.Trim()) as IEnumerable ?? new object[0]).Cast<object>()
                        .FirstOrDefault(u => string.Equals(TiaOpennessProjectOperations.GetStringProperty(u, "Name"), blockName.Trim(), StringComparison.OrdinalIgnoreCase))
                    : kind == "PlcCodeBlock"
                    ? FindPlcCodeBlockByName(sw, blockName.Trim())
                    : FindMasterCopySource(sw, MasterCopySourceKinds[kind], blockName.Trim());
            }

            if (codeBlock == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, kind + " not found: " + blockName.Trim() + ".", "Names: TiaPlcSoftware(list) or groupList of the matching objectKind.");
            }

            // targetLibrary: an open global library (TiaLibraryContent(masterCopyCreate)).
            var pl = targetLibrary ?? GetProperty(prj, "ProjectLibrary");
            var mcf = GetProperty(pl, "MasterCopyFolder");
            if (mcf == null)
            {
                throw new InvalidOperationException(pl?.GetType().Name + ".MasterCopyFolder is null.");
            }

            var targetFolder = mcf;
            var tfp = (masterCopyFolderPath ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(tfp) && tfp != "." && tfp != "/")
            {
                // Missing folders are created ("Target master copy folder not found").
                targetFolder = ResolveLibraryFolder(mcf, tfp, create: true);
            }

            var mComp = GetProperty(targetFolder, "MasterCopies");
            if (mComp == null)
            {
                throw new InvalidOperationException("No MasterCopies on target folder.");
            }

            var mCreate = mComp.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "Create" && x.GetParameters().Length == 1
                        && x.GetParameters()[0].ParameterType.IsInstanceOfType(codeBlock));
            if (mCreate == null)
            {
                mCreate = mComp.GetType()
                    .GetMethod(
                        "Create",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { codeBlock.GetType() },
                        null);
            }

            if (mCreate == null)
            {
                throw new InvalidOperationException("MasterCopyComposition.Create(IMasterCopySource) not found for " + codeBlock.GetType().Name);
            }

            object mc;
            try
            {
                mc = mCreate.Invoke(mComp, new object[] { codeBlock });
            }
            catch (TargetInvocationException ex) when (codeBlock.GetType().Name == "PlcWatchTable"
                && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "TIA Portal refused the master copy of watch table '" + blockName.Trim() + "': "
                    + TiaOpennessExceptionClassifier.Unwrap(ex).Message,
                    "Openness lists watch tables as a master copy source, but TIA Portal V21 refuses them without a reason. "
                    + "To reuse a watch table: TiaPlcSoftware(export) and TiaPlcSoftware(import) with objectKind watchTable.",
                    ex);
            }

            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(mc, "Name"),
                kind = mc?.GetType().Name,
                device = device.Trim(),
                blockName = blockName.Trim(),
                masterCopyFolderPath = tfp
            };
        }

        public static object InstantiateProjectLibraryMasterCopyInProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string masterCopyName,
            string masterCopyFolderPath,
            string targetKind,
            string device,
            string newObjectName,
            string targetGroup,
            string parentDevice)
        {
            if (string.IsNullOrWhiteSpace(masterCopyName))
            {
                throw new ArgumentException("args.masterCopyName (or name) is required for tia.project.library.master_copy.instantiate.");
            }

            var prj = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var pl = GetProperty(prj, "ProjectLibrary");
            if (pl == null)
            {
                throw new InvalidOperationException("Project has no ProjectLibrary.");
            }

            var mcRoot = GetProperty(pl, "MasterCopyFolder");
            if (mcRoot == null)
            {
                throw new InvalidOperationException("ProjectLibrary has no MasterCopyFolder.");
            }

            var tfp = (masterCopyFolderPath ?? string.Empty).Trim();
            var searchRoot = mcRoot;
            if (!string.IsNullOrEmpty(tfp) && tfp != "." && tfp != "/")
            {
                var r = ResolveFolderByPathNameSegments(mcRoot, tfp, "Folders", "Name");
                searchRoot = r ?? mcRoot;
            }

            var copy = FindMasterCopyInTree(searchRoot, masterCopyName.Trim());
            if (copy == null)
            {
                throw new InvalidOperationException("Master copy not in project library: " + masterCopyName);
            }

            var tgp = (targetGroup ?? string.Empty).Trim();
            var parentDev = (parentDevice ?? string.Empty).Trim();
            var kRaw = (targetKind ?? string.Empty).Trim();
            var k = string.IsNullOrEmpty(kRaw)
                ? (string.IsNullOrWhiteSpace(device) ? "Auto" : "PlcBlocks")
                : kRaw;

            if (k.Equals("Device", StringComparison.OrdinalIgnoreCase) || k.Equals("Devices", StringComparison.OrdinalIgnoreCase))
            {
                return InstantiateProjectLibraryMasterCopyAsDevice(
                    prj, copy, masterCopyName, newObjectName, tfp, tgp);
            }

            if (k.Equals("Subnet", StringComparison.OrdinalIgnoreCase))
            {
                return InstantiateProjectLibraryMasterCopyAsSubnetStrict(
                    prj, copy, masterCopyName, newObjectName, tfp);
            }

            if (k.Equals("DeviceItem", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(parentDev))
                {
                    throw new ArgumentException("args.parentDevice (or hostDevice, parent) is required when targetKind is DeviceItem.");
                }

                return InstantiateProjectLibraryMasterCopyAsDeviceItemStrict(
                    prj, copy, masterCopyName, newObjectName, tfp, parentDev);
            }

            if (k.Equals("DeviceGroup", StringComparison.OrdinalIgnoreCase)
                || k.Equals("DeviceUserGroup", StringComparison.OrdinalIgnoreCase))
            {
                return InstantiateProjectLibraryMasterCopyAsDeviceUserGroupStrict(
                    prj, copy, masterCopyName, newObjectName, tfp, tgp);
            }

            if (k.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            {
                return InstantiateProjectLibraryMasterCopyAuto(
                    prj, copy, tiaPortalType, masterCopyName, newObjectName, tfp, device, parentDev);
            }

            if (string.IsNullOrWhiteSpace(device))
            {
                throw new ArgumentException("args.device is required when targetKind is PlcBlocks or PlcUnit.");
            }

            if (k.Equals("PlcUnit", StringComparison.OrdinalIgnoreCase))
            {
                return InstantiateMasterCopyAsUnit(prj, copy, tiaPortalType, masterCopyName, device, newObjectName);
            }

            if (!k.Equals("PlcBlocks", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    "args.targetKind: supported values are 'Auto', 'PlcBlocks', 'PlcUnit', 'Device', 'DeviceItem', 'DeviceGroup' (or 'DeviceUserGroup'), 'Subnet'.");
            }

            return InstantiateProjectLibraryMasterCopyPlcBlocks(
                prj, copy, tiaPortalType, masterCopyName, device, newObjectName, tfp);
        }

        private static bool IsWrongTypeException(Exception ex)
        {
            for (var cur = ex; cur != null; cur = cur.InnerException)
            {
                if (cur.Message != null
                    && cur.Message.IndexOf("wrong type", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                if (string.Equals(cur.GetType().Name, "EngineeringTargetInvocationException", StringComparison.Ordinal)
                    && cur.InnerException != null)
                {
                    if (IsWrongTypeException(cur.InnerException))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static MethodInfo FindCreateFromMasterCopyMethod(object composition, object copy)
        {
            MethodInfo cFrom = composition.GetType().GetMethod(
                "CreateFrom",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { copy.GetType() },
                null);
            if (cFrom == null)
            {
                var ct = copy.GetType();
                foreach (var m in composition.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (!string.Equals(m.Name, "CreateFrom", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var p = m.GetParameters();
                    if (p.Length == 1 && p[0].ParameterType.IsAssignableFrom(ct))
                    {
                        cFrom = m;
                        break;
                    }
                }
            }

            return cFrom;
        }

        private static object InvokeCreateFromOnCompositionGeneric(
            object composition,
            object copy,
            string newObjectName,
            string notFoundDetail)
        {
            if (composition == null)
            {
                throw new InvalidOperationException("Composition is null for CreateFrom(MasterCopy). " + notFoundDetail);
            }

            var cFrom = FindCreateFromMasterCopyMethod(composition, copy);
            if (cFrom == null)
            {
                throw new InvalidOperationException(
                    "CreateFrom(MasterCopy) not found on " + composition.GetType().Name + ". " + notFoundDetail);
            }

            object created;
            if (!string.IsNullOrWhiteSpace(newObjectName) && newObjectName != "_")
            {
                if (!TiaOpennessProjectOperations.TryInvokeAny(
                        composition, "CreateFrom", out created, copy, newObjectName.Trim()))
                {
                    created = cFrom.Invoke(composition, new object[] { copy });
                }
            }
            else
            {
                created = cFrom.Invoke(composition, new object[] { copy });
            }

            if (created == null)
            {
                throw new InvalidOperationException("CreateFrom(MasterCopy) returned null. " + notFoundDetail);
            }

            return created;
        }

        private static bool TryInvokeCreateFromProbe(
            object composition,
            object copy,
            string newObjectName,
            out object created)
        {
            created = null;
            if (composition == null)
            {
                return false;
            }

            // A composition without a matching CreateFrom(MasterCopy) is a probe miss,
            // not an error: the Auto chain must continue with the next composition.
            if (FindCreateFromMasterCopyMethod(composition, copy) == null)
            {
                return false;
            }

            try
            {
                created = InvokeCreateFromOnCompositionGeneric(composition, copy, newObjectName, string.Empty);
                return true;
            }
            catch (TargetInvocationException tie) when (IsWrongTypeException(tie))
            {
                return false;
            }
            catch (Exception ex) when (IsWrongTypeException(ex))
            {
                return false;
            }
        }

        /// <summary>
        /// Enumerates the devices directly contained in a created <c>DeviceUserGroup</c> so the
        /// instantiate response can report the result without an extra device list call.
        /// </summary>
        private static object[] DescribeDevicesInGroup(object group, string groupPath)
        {
            var items = new List<object>();
            if (GetProperty(group, "Devices") is IEnumerable devices)
            {
                foreach (var d in devices)
                {
                    if (d == null)
                    {
                        continue;
                    }

                    items.Add(new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(d, "Name"),
                        path = groupPath ?? string.Empty
                    });
                }
            }

            return items.ToArray();
        }

        private static object ResolveDeviceUserGroupCompositionForCreateFrom(object prj, string targetGroupPath)
        {
            var tgp = (targetGroupPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(tgp))
            {
                var root = TiaOpennessDeviceOperations.GetDeviceGroupsRoot(prj, out var rh);
                if (root == null)
                {
                    throw new InvalidOperationException("Project has no DeviceGroups / DeviceUserGroups. " + (rh ?? string.Empty));
                }

                return root;
            }

            if (!TiaOpennessDeviceOperations.TryFindDeviceUserGroupByPath(prj, tgp, out var parentGroup, out var gh))
            {
                throw new InvalidOperationException("Device user group not found: " + tgp + ". " + gh);
            }

            var childComp = GetProperty(parentGroup, "Groups") ?? GetProperty(parentGroup, "DeviceUserGroups");
            if (childComp == null)
            {
                throw new InvalidOperationException(
                    "Device user group has no Groups / DeviceUserGroups composition: " + tgp);
            }

            return childComp;
        }

        /// <summary>PlcUnitComposition.CreateFrom(MasterCopy): a software unit with its blocks, types and tags.</summary>
        private static object InstantiateMasterCopyAsUnit(
            object prj, object copy, Type tiaPortalType, string masterCopyName, string device, string newObjectName)
        {
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, device.Trim(), out var dev, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + device + ". " + hint);
            }

            var units = TiaOpennessPlcSoftwareOperations.UnitCompositionOf(
                TiaOpennessPlcSoftwareOperations.FindPlcSoftwareOnStation(dev, device.Trim(), tiaPortalType), device.Trim());
            var create = units.GetType().GetMethod("CreateFrom", BindingFlags.Instance | BindingFlags.Public, null, new[] { copy.GetType() }, null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcUnitComposition.CreateFrom(MasterCopy) is not available.");
            var unit = create.Invoke(units, new[] { copy });
            if (!string.IsNullOrWhiteSpace(newObjectName) && newObjectName != "_")
            {
                SetBlockAttribute(unit, "Name", newObjectName.Trim());
            }

            return new
            {
                created = true,
                targetKind = "PlcUnit",
                masterCopyName = masterCopyName.Trim(),
                device = device.Trim(),
                newObjectName = TiaOpennessProjectOperations.GetStringProperty(unit, "Name")
            };
        }

        private static object InstantiateProjectLibraryMasterCopyPlcBlocks(
            object prj,
            object copy,
            Type tiaPortalType,
            string masterCopyName,
            string device,
            string newObjectName,
            string tfp)
        {
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(prj, device.Trim(), out var dev, out var dh2))
            {
                throw new InvalidOperationException("Device not found: " + device + ". " + dh2);
            }

            var asm = tiaPortalType.Assembly;
            var plcSwType = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareType(asm, dev);
            var sw = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareOnStation(dev, device.Trim(), tiaPortalType);
            if (sw == null)
            {
                throw new InvalidOperationException("PlcSoftware not found on device.");
            }

            var blocks = FindPlcBlockComposition(sw);
            if (blocks == null)
            {
                throw new InvalidOperationException("Plc block composition (BlockGroup.Blocks) not found.");
            }

            var cFrom = blocks.GetType()
                .GetMethod(
                    "CreateFrom",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { copy.GetType() },
                    null);
            if (cFrom == null)
            {
                throw new InvalidOperationException("PlcBlockComposition.CreateFrom(MasterCopy) not found for " + copy.GetType().Name);
            }

            var wantedName = string.IsNullOrWhiteSpace(newObjectName) || newObjectName == "_" ? null : newObjectName.Trim();
            var numbersBefore = new HashSet<string>(EnumerateBlocksRecursive(sw).Select(BlockNumberKey));
            var created = cFrom.Invoke(blocks, new object[] { copy });
            var newBlocks = created is IEnumerable sequence && !(created is string)
                ? sequence.Cast<object>().Where(b => b != null).ToList()
                : new List<object> { created };
            var newBlock = newBlocks.FirstOrDefault();
            var notices = new List<string>();

            // PlcBlockComposition.CreateFrom(MasterCopy) has no name overload; the block is renamed afterwards, and a block
            // number that is already taken is renumbered, else the program is inconsistent.
            if (wantedName != null)
            {
                if (newBlocks.Count != 1)
                {
                    notices.Add("newName was not applied: the master copy created " + newBlocks.Count + " blocks.");
                }
                else if (!string.Equals(TiaOpennessProjectOperations.GetStringProperty(newBlock, "Name"), wantedName, StringComparison.Ordinal))
                {
                    SetBlockAttribute(newBlock, "Name", wantedName);
                }
            }

            foreach (var block in newBlocks)
            {
                var number = BlockNumberOf(block);
                if (number > 0 && numbersBefore.Contains(BlockNumberKey(block)))
                {
                    // Numbers are unique per block kind (FB, FC, DB, OB); AutoNumber alone kept the taken number.
                    var group = BlockNumberGroup(block);
                    var free = 1;
                    while (numbersBefore.Contains(group + ":" + free))
                    {
                        free++;
                    }

                    SetBlockAttribute(block, "AutoNumber", false);
                    SetBlockAttribute(block, "Number", free);
                    numbersBefore.Add(group + ":" + free);
                    notices.Add(group + " number " + number + " was taken; '" + TiaOpennessProjectOperations.GetStringProperty(block, "Name")
                        + "' now has number " + BlockNumberOf(block) + ".");
                }
            }

            return new
            {
                created = true,
                targetKind = "PlcBlocks",
                masterCopyName = masterCopyName.Trim(),
                device = device.Trim(),
                newObjectName = TiaOpennessProjectOperations.GetStringProperty(newBlock, "Name"),
                createdBlocks = newBlocks.Count > 1 ? newBlocks.Select(b => TiaOpennessProjectOperations.GetStringProperty(b, "Name")).ToList() : null,
                kind = newBlock?.GetType().Name,
                masterCopyFolderPath = tfp ?? string.Empty,
                notices = notices.Count > 0 ? notices : null
            };
        }

        private static void SetBlockAttribute(object block, string name, object value)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(block, "SetAttribute", out _, out var error, name, value))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "The block '" + TiaOpennessProjectOperations.GetStringProperty(block, "Name") + "' was created, but " + name
                    + " could not be set: " + error,
                    "Rename or renumber it with TiaPlcSoftware(attributeSet, block).");
            }
        }

        /// <summary>Number space of a block: FB, FC, OB, or DB for every data block kind.</summary>
        private static string BlockNumberGroup(object block)
        {
            var kind = block.GetType().Name;
            return kind.EndsWith("DB", StringComparison.Ordinal) ? "DB" : kind;
        }

        private static string BlockNumberKey(object block)
        {
            return BlockNumberGroup(block) + ":" + BlockNumberOf(block).ToString(CultureInfo.InvariantCulture);
        }

        private static int BlockNumberOf(object block)
        {
            var value = GetProperty(block, "Number");
            return value == null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        private static IEnumerable<object> EnumerateBlocksRecursive(object plcSoftware)
        {
            var pending = new Stack<object>();
            pending.Push(GetProperty(plcSoftware, "BlockGroup"));
            while (pending.Count > 0)
            {
                var group = pending.Pop();
                if (group == null)
                {
                    continue;
                }

                if (GetProperty(group, "Blocks") is IEnumerable groupBlocks)
                {
                    foreach (var block in groupBlocks)
                    {
                        yield return block;
                    }
                }

                if (GetProperty(group, "Groups") is IEnumerable groups)
                {
                    foreach (var sub in groups)
                    {
                        pending.Push(sub);
                    }
                }
            }
        }

        private static object InstantiateProjectLibraryMasterCopyAsSubnetStrict(
            object prj,
            object copy,
            string masterCopyName,
            string newObjectName,
            string tfp)
        {
            var subnets = GetProperty(prj, "Subnets");
            if (subnets == null)
            {
                throw new InvalidOperationException("Project.Subnets is null (cannot create subnet from master copy).");
            }

            try
            {
                var created = InvokeCreateFromOnCompositionGeneric(
                    subnets, copy, newObjectName, "SubnetComposition");
                var nm = TiaOpennessProjectOperations.GetStringProperty(created, "Name");
                return new
                {
                    created = true,
                    targetKind = "Subnet",
                    masterCopyName = masterCopyName.Trim(),
                    newObjectName = nm,
                    name = nm,
                    kind = created.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty
                };
            }
            catch (Exception ex) when (IsWrongTypeException(ex))
            {
                throw new InvalidOperationException(
                    "Master copy is not compatible with SubnetComposition.CreateFrom(MasterCopy).", ex);
            }
        }

        private static object InstantiateProjectLibraryMasterCopyAsDeviceUserGroupStrict(
            object prj,
            object copy,
            string masterCopyName,
            string newObjectName,
            string tfp,
            string targetGroupPath)
        {
            var composition = ResolveDeviceUserGroupCompositionForCreateFrom(prj, targetGroupPath);
            try
            {
                var created = InvokeCreateFromOnCompositionGeneric(
                    composition, copy, newObjectName, "DeviceUserGroupComposition");
                var nm = TiaOpennessProjectOperations.GetStringProperty(created, "Name");
                var tgpOut = string.IsNullOrWhiteSpace(targetGroupPath) ? null : targetGroupPath.Trim();
                var groupPath = tgpOut == null ? nm : tgpOut + "/" + nm;
                var devicesInGroup = DescribeDevicesInGroup(created, groupPath);
                return new
                {
                    created = true,
                    targetKind = "DeviceGroup",
                    masterCopyName = masterCopyName.Trim(),
                    newObjectName = nm,
                    deviceUserGroup = nm,
                    targetGroup = tgpOut,
                    deviceCount = devicesInGroup.Length,
                    devices = devicesInGroup,
                    kind = created.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty
                };
            }
            catch (Exception ex) when (IsWrongTypeException(ex))
            {
                throw new InvalidOperationException(
                    "Master copy is not compatible with DeviceUserGroupComposition.CreateFrom(MasterCopy).", ex);
            }
        }

        private static object InstantiateProjectLibraryMasterCopyAsDeviceItemStrict(
            object prj,
            object copy,
            string masterCopyName,
            string newObjectName,
            string tfp,
            string parentDeviceName)
        {
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    prj, parentDeviceName.Trim(), out var host, out var hint))
            {
                throw new InvalidOperationException("Device not found for parentDevice: " + parentDeviceName + ". " + hint);
            }

            var items = GetProperty(host, "DeviceItems");
            if (items == null)
            {
                throw new InvalidOperationException("Device has no DeviceItems composition.");
            }

            try
            {
                var created = InvokeCreateFromOnCompositionGeneric(
                    items, copy, newObjectName, "DeviceItemComposition");
                var nm = TiaOpennessProjectOperations.GetStringProperty(created, "Name");
                return new
                {
                    created = true,
                    targetKind = "DeviceItem",
                    masterCopyName = masterCopyName.Trim(),
                    parentDevice = parentDeviceName.Trim(),
                    newObjectName = nm,
                    kind = created.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty
                };
            }
            catch (Exception ex) when (IsWrongTypeException(ex))
            {
                throw new InvalidOperationException(
                    "Master copy is not compatible with DeviceItemComposition.CreateFrom(MasterCopy).", ex);
            }
        }

        private static object InstantiateProjectLibraryMasterCopyAuto(
            object prj,
            object copy,
            Type tiaPortalType,
            string masterCopyName,
            string newObjectName,
            string tfp,
            string device,
            string parentDevice)
        {
            if (TryInvokeCreateFromProbe(GetProperty(prj, "Subnets"), copy, newObjectName, out var subnetCreated))
            {
                var sn = TiaOpennessProjectOperations.GetStringProperty(subnetCreated, "Name");
                return new
                {
                    created = true,
                    targetKind = "Subnet",
                    resolvedTargetKind = "Subnet",
                    masterCopyName = masterCopyName.Trim(),
                    newObjectName = sn,
                    name = sn,
                    kind = subnetCreated.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty
                };
            }

            var rootGroups = TiaOpennessDeviceOperations.GetDeviceGroupsRoot(prj, out _);
            if (TryInvokeCreateFromProbe(rootGroups, copy, newObjectName, out var groupCreated))
            {
                var gn = TiaOpennessProjectOperations.GetStringProperty(groupCreated, "Name");
                var devicesInGroup = DescribeDevicesInGroup(groupCreated, gn);
                return new
                {
                    created = true,
                    targetKind = "DeviceGroup",
                    resolvedTargetKind = "DeviceGroup",
                    masterCopyName = masterCopyName.Trim(),
                    newObjectName = gn,
                    deviceUserGroup = gn,
                    targetGroup = default(string),
                    deviceCount = devicesInGroup.Length,
                    devices = devicesInGroup,
                    kind = groupCreated.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty
                };
            }

            if (!string.IsNullOrWhiteSpace(parentDevice)
                && TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    prj, parentDevice.Trim(), out var hostDev, out _)
                && TryInvokeCreateFromProbe(GetProperty(hostDev, "DeviceItems"), copy, newObjectName, out var itemCreated))
            {
                var inm = TiaOpennessProjectOperations.GetStringProperty(itemCreated, "Name");
                return new
                {
                    created = true,
                    targetKind = "DeviceItem",
                    resolvedTargetKind = "DeviceItem",
                    masterCopyName = masterCopyName.Trim(),
                    parentDevice = parentDevice.Trim(),
                    newObjectName = inm,
                    kind = itemCreated.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty
                };
            }

            var devices = GetProperty(prj, "Devices");
            if (TryInvokeCreateFromProbe(devices, copy, newObjectName, out var devCreated))
            {
                var renameNotes = ApplyNewDeviceName(devCreated, newObjectName);
                var dn = TiaOpennessProjectOperations.GetStringProperty(devCreated, "Name");
                return new
                {
                    created = true,
                    targetKind = "Device",
                    resolvedTargetKind = "Device",
                    masterCopyName = masterCopyName.Trim(),
                    device = dn,
                    newObjectName = dn,
                    kind = devCreated.GetType().Name,
                    masterCopyFolderPath = tfp ?? string.Empty,
                    notes = renameNotes
                };
            }

            if (!string.IsNullOrWhiteSpace(device))
            {
                return InstantiateProjectLibraryMasterCopyPlcBlocks(
                    prj, copy, tiaPortalType, masterCopyName, device, newObjectName, tfp);
            }

            throw new InvalidOperationException(
                "Master copy '" + masterCopyName.Trim()
                + "' did not match any HW CreateFrom target (Subnet, DeviceUserGroup at project root, DeviceItem+parentDevice, Device). "
                + "Pass args.device for PlcBlocks or set targetKind / parentDevice.");
        }

        /// <summary>Renames a station created from a master copy to newName; null when no name was requested.</summary>
        private static List<string> ApplyNewDeviceName(object device, string newObjectName)
        {
            if (string.IsNullOrWhiteSpace(newObjectName) || newObjectName.Trim() == "_")
            {
                return null;
            }

            var notes = TiaOpennessDeviceOperations.RenameCreatedStation(device, newObjectName);
            return notes.Count == 0 ? null : notes;
        }

        /// <summary>
        /// TIA user manual: create a hardware <see cref="Siemens.Engineering.HW.Device"/>
        /// in the project from a project-library <see cref="Siemens.Engineering.Library.MasterCopy"/>,
        /// e.g. <c>project.Devices.CreateFrom(MasterCopy)</c> (HMI panel, station, …).
        /// </summary>
        private static object InstantiateProjectLibraryMasterCopyAsDevice(
            object prj,
            object copy,
            string masterCopyName,
            string newObjectName,
            string masterCopyFolderPathUsed,
            string targetGroupPath)
        {
            object devices;
            var tgp = (targetGroupPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(tgp))
            {
                devices = GetProperty(prj, "Devices");
                if (devices == null)
                {
                    throw new InvalidOperationException("Project.Devices is null (cannot create device from master copy).");
                }
            }
            else
            {
                if (!TiaOpennessDeviceOperations.TryFindDeviceUserGroupByPath(prj, tgp, out var group, out var gh))
                {
                    throw new InvalidOperationException("Device user group not found for targetGroup: " + tgp + ". " + gh);
                }

                devices = GetProperty(group, "Devices");
                if (devices == null)
                {
                    throw new InvalidOperationException("Device user group has no Devices composition: " + tgp + ".");
                }
            }

            object newDevice;
            try
            {
                newDevice = InvokeCreateFromOnCompositionGeneric(
                    devices, copy, newObjectName, "DeviceComposition");
            }
            catch (Exception ex) when (IsWrongTypeException(ex))
            {
                throw new InvalidOperationException(
                    "Master copy is not compatible with DeviceComposition.CreateFrom(MasterCopy). "
                    + "Hint: folder master copies (multi-device templates, e.g. '8x ...') require targetKind "
                    + "DeviceUserGroup, or omit targetKind and device so Auto probes the correct target. "
                    + "Do not fall back to single-device master copies.", ex);
            }

            var renameNotes = ApplyNewDeviceName(newDevice, newObjectName);
            var dn = TiaOpennessProjectOperations.GetStringProperty(newDevice, "Name");
            return new
            {
                created = true,
                targetKind = "Device",
                masterCopyName = masterCopyName.Trim(),
                device = dn,
                newObjectName = dn,
                kind = newDevice.GetType().Name,
                targetGroup = string.IsNullOrEmpty(tgp) ? null : tgp,
                masterCopyFolderPath = masterCopyFolderPathUsed ?? string.Empty,
                notes = renameNotes
            };
        }

        public static object CleanupProjectLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string cleanupMode,
            string allUnderTypeFolder,
            string typeGuidsComma)
        {
            var pl = GetResolvedProjectLibrary(
                tiaPortalInstance, tiaPortalType, projectKey);

            // V21: ProjectLibrary.CleanUpLibrary(IEnumerable<ILibraryTypeOrFolderSelection>, CleanUpMode) with
            // CleanUpMode PreserveDefaultVersionOfUnusedTypes | DeleteUnusedTypes (the bridge looked
            // for CleanupLibraryMode and Cleanup, which V21 does not have).
            var m = pl.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(x => x.Name == "CleanUpLibrary" && x.GetParameters().Length == 2)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "ProjectLibrary.CleanUpLibrary(selection, CleanUpMode) is not available in this TIA Portal version.");
            var modeT = m.GetParameters()[1].ParameterType;
            var modeName = string.IsNullOrWhiteSpace(cleanupMode) ? "PreserveDefaultVersionOfUnusedTypes" : cleanupMode.Trim();
            if (!Enum.GetNames(modeT).Any(n => string.Equals(n, modeName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "cleanupMode '" + modeName + "' is unknown. Nothing was changed.",
                    "Valid values: " + string.Join(", ", Enum.GetNames(modeT)) + ".");
            }

            var modeV = Enum.Parse(modeT, modeName, true);
            var tRoot = GetProperty(
                pl,
                "TypeFolder");
            if (tRoot == null)
            {
                throw new InvalidOperationException("No TypeFolder on project library.");
            }

            var wantAll = allUnderTypeFolder != null
                && (allUnderTypeFolder.Equals("true", StringComparison.OrdinalIgnoreCase) || allUnderTypeFolder == "1");
            if (!wantAll && string.IsNullOrWhiteSpace(typeGuidsComma))
            {
                return new
                {
                    success = false,
                    message = "tia.project.library.cleanup: set allUnderTypeFolder=true (entire TypeFolder) or typeGuids (comma-separated) for selected LibraryType objects."
                };
            }

            var selectionType = m.GetParameters()[0].ParameterType.GetGenericArguments().FirstOrDefault() ?? typeof(object);
            var selection = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(selectionType));
            var unresolved = new List<string>();
            if (wantAll)
            {
                selection.Add(tRoot);
            }
            else
            {
                var typeObjs = new List<object>();
                foreach (var g in typeGuidsComma.Split(
                             new[] { ',', ';' },
                             StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Guid.TryParse(
                            g.Trim(),
                            out var id) && FindLibraryTypeByGuidInTree(
                            tRoot,
                            id,
                            out var lt))
                    {
                        typeObjs.Add(
                            lt);
                    }
                    else
                    {
                        unresolved.Add(g.Trim());
                    }
                }

                if (typeObjs.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "No library type found for typeGuids " + string.Join(", ", unresolved) + ". Nothing was changed.",
                        "Type Guids: TiaProjectLibrary(typesList).");
                }

                foreach (var type in typeObjs)
                {
                    selection.Add(type);
                }
            }

            m.Invoke(
                pl,
                new object[] { selection, modeV });
            return new
            {
                cleaned = true,
                mode = modeV.ToString(),
                allUnderTypeFolder = wantAll,
                selectedTypes = wantAll ? (int?)null : selection.Count,
                unresolvedTypeGuids = unresolved.Count > 0 ? unresolved : null
            };
        }

        public static object ListTypeVersionInstances(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string typeName,
            string typeGuid,
            string version,
            string device,
            string scopeKind)
        {
            var scope = ResolveInstanceSearchScope(tiaPortalInstance, tiaPortalType, projectKey, device, scopeKind, out var deviceName);
            List<object> versions;
            if (string.IsNullOrWhiteSpace(version))
            {
                // Every version, so instances of outdated versions show up too.
                var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
                var type = ResolveProjectLibraryType(tiaPortalType, pl, typeName, typeGuid)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Library type not found: " + (typeName ?? typeGuid) + ".", "Types: TiaProjectLibrary(typesList).");
                versions = (GetProperty(type, "Versions") as IEnumerable ?? new object[0]).Cast<object>().Where(o => o != null).ToList();
            }
            else
            {
                var v = GetProjectLibraryTypeVersion(tiaPortalInstance, tiaPortalType, projectKey, typeName, typeGuid, version)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type version not found: " + version.Trim() + ".", "Versions: TiaProjectLibrary(typesList).");
                versions = new List<object> { v };
            }

            var rows = new List<object>();
            var versionErrors = new List<object>();
            foreach (var v in versions)
            {
                var versionNumber = GetProperty(v, "VersionNumber")?.ToString();
                var isDefault = GetBoolProperty(v, "IsDefault");
                IEnumerable found;
                try
                {
                    found = InvokeFindInstances(v, scope, tiaPortalType.Assembly) as IEnumerable ?? new object[0];
                }
                catch (Exception ex) when (versions.Count > 1 && (ex is TargetInvocationException || ex is InvalidOperationException))
                {
                    versionErrors.Add(new { version = versionNumber, error = (ex.InnerException ?? ex).Message });
                    continue;
                }

                foreach (var o in found.Cast<object>())
                {
                    if (o == null)
                    {
                        continue;
                    }

                    var inst = GetProperty(o, "LibraryTypeInstance");
                    rows.Add(
                        new
                        {
                            index = rows.Count,
                            name = TiaOpennessProjectOperations.GetStringProperty(o, "Name"),
                            kind = o.GetType().Name,
                            instanceKind = inst?.GetType().Name,
                            instanceName = TiaOpennessProjectOperations.GetStringProperty(inst, "Name"),
                            version = versionNumber,
                            isDefaultVersion = isDefault
                        });
                }
            }

            return new
            {
                count = rows.Count,
                device = deviceName,
                scopeKind = (scopeKind ?? "PlcSoftware").Trim(),
                versionsSearched = versions.Count,
                versionErrors = versionErrors.Count > 0 ? versionErrors : null,
                items = rows
            };
        }

        public static object HarmonizeProjectLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string harmonizeMode,
            string allTypesInLibrary,
            string typeNameList)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            return HarmonizeILibrary(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                pl,
                harmonizeMode,
                allTypesInLibrary,
                typeNameList);
        }

        /// <summary>
        /// Calls <c>ILibrary.HarmonizeProject(…)</c> on a project library or an open <b>global</b> user library (same TIA API).
        /// Per Siemens: when the receiver is a global library, the project library is harmonized first, then the project.
        /// </summary>
        public static object HarmonizeILibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object library,
            string harmonizeMode,
            string allTypesInLibrary,
            string typeNameList)
        {
            if (library == null)
            {
                throw new ArgumentNullException(nameof(library));
            }

            var selection = BuildLibraryTypeFolderSelection(
                library,
                allTypesInLibrary,
                typeNameList);
            return HarmonizeILibraryWithSelection(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                library,
                harmonizeMode,
                selection);
        }

        /// <summary>Builds <c>TypeFolder</c> or per-type selection for <see cref="HarmonizeILibraryWithSelection"/> / update flows.</summary>
        internal static object[] BuildLibraryTypeFolderSelection(
            object library,
            string allTypesInLibrary,
            string typeNameList)
        {
            if (library == null)
            {
                throw new ArgumentNullException(nameof(library));
            }

            if (!string.IsNullOrWhiteSpace(allTypesInLibrary) && allTypesInLibrary.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                var tf = GetProperty(library, "TypeFolder");
                if (tf == null)
                {
                    throw new InvalidOperationException("No TypeFolder on library (project or global).");
                }

                return new object[] { tf };
            }

            if (!string.IsNullOrWhiteSpace(typeNameList))
            {
                var tf2 = GetProperty(library, "TypeFolder");
                var acc = new List<object>();
                foreach (var t in typeNameList.Split(
                             new[] { ',', ';' },
                             StringSplitOptions.RemoveEmptyEntries).Select(
                             x => x.Trim()))
                {
                    var o = FindLibraryTypeByNameInTree(tf2, t);
                    if (o != null)
                    {
                        acc.Add(o);
                    }
                }

                if (acc.Count == 0)
                {
                    throw new InvalidOperationException("No types found for typeNameList / use allTypesInLibrary=true for TypeFolder.");
                }

                return acc.ToArray();
            }

            throw new ArgumentException("Set allTypesInLibrary=true (TypeFolder) or typeNameList (comma-separated type names).");
        }

        /// <summary>Like <see cref="HarmonizeILibrary"/> but reuses a prebuilt selection (e.g. for tests).</summary>
        internal static object HarmonizeILibraryWithSelection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object library,
            string harmonizeMode,
            object[] selection)
        {
            if (library == null || selection == null)
            {
                throw new ArgumentNullException(library == null ? nameof(library) : nameof(selection));
            }

            var hMethod = library.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(
                    x => x.Name == "HarmonizeProject" && x.GetParameters().Length == 3);
            if (hMethod == null)
            {
                throw new InvalidOperationException(
                    "HarmonizeProject(…) not found on " + library.GetType().Name + " (ILibrary / project or global library).");
            }

            var optT = hMethod.GetParameters()[2].ParameterType;
            if (!optT.IsEnum)
            {
                optT = tiaPortalType.Assembly.GetType("Siemens.Engineering.HarmonizeProjectOptions", false, false)
                    ?? library.GetType().Assembly.GetType("Siemens.Engineering.HarmonizeProjectOptions", false, false);
            }

            if (optT == null || !optT.IsEnum)
            {
                throw new InvalidOperationException("Harmonize project options type not found (3rd parameter of HarmonizeProject or HarmonizeProjectOptions).");
            }

            var m = (harmonizeMode ?? "NamesAndPaths").Trim();
            object optionsVal;
            if (m.Equals("Names", StringComparison.OrdinalIgnoreCase) || m.Equals("HarmonizeNames", StringComparison.OrdinalIgnoreCase))
            {
                optionsVal = Enum.Parse(optT, "HarmonizeNames", true);
            }
            else if (m.Equals("Paths", StringComparison.OrdinalIgnoreCase) || m.Equals("HarmonizePaths", StringComparison.OrdinalIgnoreCase))
            {
                optionsVal = Enum.Parse(optT, "HarmonizePaths", true);
            }
            else if (m.Equals("NamesAndPaths", StringComparison.OrdinalIgnoreCase) || m.Equals("Both", StringComparison.OrdinalIgnoreCase) || m.Equals("All", StringComparison.OrdinalIgnoreCase) || m.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                var a = (Enum)Enum.Parse(optT, "HarmonizeNames", true);
                var b = (Enum)Enum.Parse(optT, "HarmonizePaths", true);
                optionsVal = OrEnums(
                    a,
                    b);
            }
            else if (Enum.GetNames(optT).Any(n => string.Equals(n, m, StringComparison.OrdinalIgnoreCase) && !string.Equals(n, "None", StringComparison.Ordinal)))
            {
                optionsVal = Enum.Parse(optT, m, true);
            }
            else
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "harmonizeMode '" + m + "' is unknown. Nothing was changed.",
                    "Valid values: Names, Paths, NamesAndPaths (default).");
            }

            // HarmonizeProject(IEnumerable<ILibraryTypeOrFolderSelection>, IEnumerable<IUpdateProjectScope>, HarmonizeProjectOptions):
            // MethodInfo.Invoke accepts no object[] for these parameters, so both lists are built with the parameters' element types.
            var hParameters = hMethod.GetParameters();
            var selectionType = hParameters[0].ParameterType.GetGenericArguments().FirstOrDefault()
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "HarmonizeProject: unexpected selection parameter " + hParameters[0].ParameterType.Name + ".");
            var scopeType = hParameters[1].ParameterType.GetGenericArguments().FirstOrDefault()
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "HarmonizeProject: unexpected scope parameter " + hParameters[1].ParameterType.Name + ".");
            var typedSelection = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(selectionType));
            foreach (var item in selection)
            {
                typedSelection.Add(item);
            }

            var scopes = BuildUpdateProjectScopes(tiaPortalInstance, tiaPortalType, projectKey, null, scopeType, "harmonize", out var scopeNames);
            InvokeUnwrapped(hMethod, library, new[] { typedSelection, scopes, optionsVal });
            return new
            {
                harmonized = true,
                harmonizeMode = optionsVal?.ToString(),
                selectionCount = selection.Length,
                scopeCount = scopes.Count,
                devices = scopeNames,
                libraryKind = library.GetType().Name
            };
        }

        private static Enum OrEnums(
            Enum a,
            Enum b)
        {
            var ai = ((IConvertible)a).ToInt32(
                NumberFormatInfo.InvariantInfo);
            var bi = ((IConvertible)b).ToInt32(
                NumberFormatInfo.InvariantInfo);
            return (Enum)Enum.ToObject(
                a.GetType(),
                ai | bi);
        }

        #region Helpers

        internal static string GetProjectPathString(object project)
        {
            if (project == null)
            {
                return null;
            }

            var p = project.GetType().GetProperty("Path", BindingFlags.Instance | BindingFlags.Public);
            var v = p?.GetValue(project, null);
            if (v is FileInfo fi)
            {
                return fi.FullName;
            }

            return v?.ToString();
        }

        private static (int types, int folders) CountTypeTree(object typeFolder)
        {
            if (typeFolder == null)
            {
                return (0, 0);
            }

            var types = 0;
            var folders = 0;
            if (GetProperty(typeFolder, "Types") is IEnumerable tEnum)
            {
                foreach (var o in tEnum)
                {
                    if (o != null)
                    {
                        types++;
                    }
                }
            }

            if (GetProperty(typeFolder, "Folders") is IEnumerable fEnum)
            {
                foreach (var s in fEnum)
                {
                    if (s != null)
                    {
                        folders++;
                    }

                    var c = CountTypeTree(s);
                    types += c.types;
                    folders += c.folders;
                }
            }

            return (types, folders);
        }

        private static (int copies, int folders) CountMasterCopyTree(object mcf)
        {
            if (mcf == null)
            {
                return (0, 0);
            }

            var c = 0;
            var f = 0;
            if (GetProperty(mcf, "MasterCopies") is IEnumerable e)
            {
                foreach (var o in e)
                {
                    if (o != null)
                    {
                        c++;
                    }
                }
            }

            if (GetProperty(mcf, "Folders") is IEnumerable fe)
            {
                foreach (var s in fe)
                {
                    if (s != null)
                    {
                        f++;
                    }

                    var sub = CountMasterCopyTree(s);
                    c += sub.copies;
                    f += sub.folders;
                }
            }

            return (c, f);
        }

        private static object SummarizeFolderName(object folder, string dflt)
        {
            if (folder == null)
            {
                return new { name = dflt, kind = (string)null };
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(folder, "Name") ?? dflt,
                kind = folder.GetType().Name
            };
        }

        private static object GetProperty(object o, string name) =>
            o == null
                ? null
                : o.GetType()
                    .GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                    ?.GetValue(
                        o,
                        null);

        /// <summary>Project <c>ProjectLibrary</c> for <c>ILibrary</c> update / compare helpers.</summary>
        public static object GetProjectLibraryObject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            return GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
        }

        private static object GetResolvedProjectLibrary(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var p = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var pl = GetProperty(p, "ProjectLibrary");
            if (pl == null)
            {
                throw new InvalidOperationException("Project has no ProjectLibrary.");
            }

            return pl;
        }

        private static object GetProjectLibraryTypeVersion(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string typeName,
            string typeGuid,
            string version)
        {
            var pl = GetResolvedProjectLibrary(tiaPortalInstance, tiaPortalType, projectKey);
            var t = ResolveProjectLibraryType(tiaPortalType, pl, typeName, typeGuid);
            if (t == null)
            {
                return null;
            }

            return PickLibraryTypeVersion(t, version);
        }

        private static object PickLibraryTypeVersion(object libraryType, string version)
        {
            var comp = GetProperty(libraryType, "Versions");
            if (!(comp is IEnumerable e))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(version) && Version.TryParse(version.Trim(), out var vParse))
            {
                return comp.GetType()
                    .GetMethod(
                        "Find",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { typeof(Version) },
                        null)
                    ?.Invoke(
                        comp,
                        new object[] { vParse });
            }

            if (int.TryParse(
                    (version ?? string.Empty).Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var idx))
            {
                var l = e.Cast<object>().ToList();
                if (idx >= 0 && idx < l.Count)
                {
                    return l[idx];
                }
            }

            foreach (var o in e)
            {
                if (o != null && GetBoolProperty(o, "IsDefault"))
                {
                    return o;
                }
            }

            return e.Cast<object>().FirstOrDefault();
        }

        private static object ResolveProjectLibraryType(
            Type tiaPortalType,
            object projectLibrary,
            string typeName,
            string typeGuid)
        {
            if (!string.IsNullOrWhiteSpace(typeGuid) && Guid.TryParse(typeGuid.Trim(), out var g))
            {
                if (TryInvokeFindGuid(
                        projectLibrary,
                        "FindType",
                        g,
                        out var t) && t != null)
                {
                    return t;
                }

                if (FindLibraryTypeByGuidInTree(GetProperty(projectLibrary, "TypeFolder"), g, out var t2))
                {
                    return t2;
                }

                throw new InvalidOperationException("No type for typeGuid: " + typeGuid);
            }

            if (string.IsNullOrWhiteSpace(typeName))
            {
                throw new ArgumentException("Set typeName or typeGuid for project library type.");
            }

            var t3 = FindLibraryTypeByNameInTree(
                GetProperty(
                    projectLibrary,
                    "TypeFolder"),
                typeName.Trim());
            if (t3 == null)
            {
                throw new InvalidOperationException("Type not in project library: " + typeName);
            }

            return t3;
        }

        private static bool GetBoolProperty(object o, string p)
        {
            var v = o?.GetType()
                .GetProperty(
                    p,
                    BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(
                    o,
                    null);
            return v is bool b && b;
        }

        private static bool FindLibraryTypeByGuidInTree(object typeFolder, Guid g, out object t)
        {
            t = null;
            if (typeFolder == null)
            {
                return false;
            }

            if (GetProperty(typeFolder, "Types") is IEnumerable e)
            {
                foreach (var o in e)
                {
                    if (o == null)
                    {
                        continue;
                    }

                    if (GetGuidOrEmpty(o) == g)
                    {
                        t = o;
                        return true;
                    }
                }
            }

            if (GetProperty(typeFolder, "Folders") is IEnumerable f)
            {
                foreach (var s in f)
                {
                    if (FindLibraryTypeByGuidInTree(
                            s,
                            g,
                            out t))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Guid? GetGuidOrEmpty(object o)
        {
            var p = o?.GetType()
                .GetProperty("Guid", BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return null;
            }

            var v = p.GetValue(o, null);
            return v is Guid g ? g : (Guid?)null;
        }

        private static object FindLibraryTypeByNameInTree(object typeFolder, string name)
        {
            if (typeFolder == null)
            {
                return null;
            }

            if (GetProperty(typeFolder, "Types") is object types)
            {
                var m = types.GetType()
                    .GetMethod(
                        "Find",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { typeof(string) },
                        null);
                var t = m?.Invoke(
                    types,
                    new object[] { name });
                if (t != null)
                {
                    return t;
                }
            }

            if (GetProperty(typeFolder, "Folders") is IEnumerable f)
            {
                foreach (var s in f)
                {
                    var t2 = FindLibraryTypeByNameInTree(
                        s,
                        name);
                    if (t2 != null)
                    {
                        return t2;
                    }
                }
            }

            return null;
        }

        private static bool TryInvokeFindGuid(object lib, string name, Guid g, out object o)
        {
            o = null;
            var m = lib?.GetType()
                .GetMethod(
                    name,
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(Guid) },
                    null);
            if (m == null)
            {
                return false;
            }

            o = m.Invoke(
                lib,
                new object[] { g });
            return o != null;
        }

        private static object FindMasterCopyInTree(object root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (GetProperty(
                    root,
                    "MasterCopies") is object mc)
            {
                var mFind = mc.GetType()
                    .GetMethod(
                        "Find",
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        new[] { typeof(string) },
                        null);
                var found = mFind?.Invoke(
                    mc,
                    new object[] { name });
                if (found != null)
                {
                    return found;
                }
            }

            if (GetProperty(root, "Folders") is IEnumerable e)
            {
                foreach (var s in e)
                {
                    var t2 = FindMasterCopyInTree(
                        s,
                        name);
                    if (t2 != null)
                    {
                        return t2;
                    }
                }
            }

            return null;
        }

        private static object FindPlcCodeBlockByName(object plcSw, string blockName)
        {
            var blockGroup = GetProperty(
                GetProperty(
                    plcSw,
                    "BlockGroup"),
                "Groups") as IEnumerable;
            if (blockGroup != null)
            {
                var idx = 0;
                foreach (var g in blockGroup)
                {
                    var blocks = GetProperty(
                        g,
                        "Blocks");
                    if (TryFindInComposition(
                            blocks,
                            "Find",
                            blockName,
                            out var f))
                    {
                        return f;
                    }

                    idx++;
                    if (idx > 20)
                    {
                        break; // cap group scan
                    }
                }
            }

            var b2 = GetProperty(
                GetProperty(
                    plcSw,
                    "BlockGroup"),
                "Blocks");
            if (TryFindInComposition(
                    b2,
                    "Find",
                    blockName,
                    out var found))
            {
                return found;
            }

            return null;
        }

        private static bool TryFindInComposition(object comp, string method, string name, out object f)
        {
            f = null;
            if (comp == null)
            {
                return false;
            }

            var m = comp.GetType()
                .GetMethod(
                    method,
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
            f = m?.Invoke(
                comp,
                new object[] { name });
            return f != null;
        }

        private static object FindPlcBlockComposition(object sw)
        {
            var g = GetProperty(
                sw,
                "BlockGroup");
            var b = g == null
                ? null
                : GetProperty(
                    g,
                    "Blocks");
            if (b != null)
            {
                return b;
            }

            return GetProperty(
                sw,
                "Blocks");
        }

        private static object ResolveFolderByPathNameSegments(
            object root,
            string rel,
            string subCollectionName,
            string nameField)
        {
            if (string.IsNullOrEmpty(rel) || root == null)
            {
                return null;
            }

            var current = root;
            foreach (var p in rel.Split(
                         new[] { '/', '\\' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                var w = p.Trim();
                if (w.Length == 0)
                {
                    continue;
                }

                var f = GetProperty(
                    current,
                    subCollectionName) as IEnumerable;
                if (f == null)
                {
                    return null;
                }

                object match = null;
                foreach (var c in f)
                {
                    if (c == null)
                    {
                        continue;
                    }

                    if (string.Equals(
                            TiaOpennessProjectOperations.GetStringProperty(
                                c,
                                nameField),
                            w,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        match = c;
                        break;
                    }
                }

                if (match == null)
                {
                    return null;
                }

                current = match;
            }

            return current;
        }

        private static Type ResolveEngineeringType(
            Type tiaPortalType,
            object any,
            string full)
        {
            return tiaPortalType.Assembly.GetType(
                       full,
                       false,
                       false) ?? any.GetType().Assembly.GetType(
                full,
                false,
                false);
        }
        #endregion
    }
}
