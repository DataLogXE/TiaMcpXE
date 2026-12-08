// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// External sources (SCL / DB / UDT / STL text files) of a PlcSoftware: import files into
    /// PlcSoftware.ExternalSourceGroup and generate blocks from them, or generate source files from existing blocks.
    /// Openness: PlcExternalSourceComposition.CreateFromFile(name, path), PlcExternalSource.GenerateBlocksFromSource,
    /// PlcExternalSourceSystemGroup.GenerateSource(IEnumerable&lt;PlcBlock&gt;, FileInfo, GenerateOptions).
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private static readonly string[] ExternalSourceExtensions = { ".scl", ".db", ".udt", ".awl" };

        /// <summary>
        /// Imports one source file or every source file of a directory and generates the blocks. Sources are generated in
        /// passes until no further source succeeds, so files that depend on each other (FB before its instance DB, called
        /// FCs before the OB) need no particular order.
        /// </summary>
        public static object ImportPlcExternalSources(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            string sourcePath,
            bool keepSources,
            string sourcesJson = null,
            string sourceText = null,
            string fileName = null)
        {
            var method = BlockKind.BridgeMethodPrefix + ".source.import";
            var inline = PlcInlineSources.Parse(sourcesJson, sourceText, fileName, sourcePath);
            if (inline.Count == 0 && string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException(
                    "args.sourcePath (file or directory) or inline sources (sources, or sourceText with fileName) are required for "
                    + method + ".");
            }

            if (inline.Count == 0)
            {
                return ImportPlcExternalSourceFiles(
                    tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, ResolveExternalSourceFiles(sourcePath), keepSources);
            }

            var directory = PlcInlineSources.WriteToTemporaryDirectory(inline);
            try
            {
                return ImportPlcExternalSourceFiles(
                    tiaPortalInstance, tiaPortalType, projectKey, deviceKey, groupPath, ResolveExternalSourceFiles(directory), keepSources);
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    TiaMcpCallContext.AddNotice("The temporary source folder " + directory + " was not deleted: " + ex.Message);
                }
            }
        }

        private static object ImportPlcExternalSourceFiles(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string groupPath,
            List<FileInfo> files,
            bool keepSources)
        {
            var method = BlockKind.BridgeMethodPrefix + ".source.import";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var sourceGroup = GetProperty(sw, "ExternalSourceGroup")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcSoftware.ExternalSourceGroup not found.");
            var sources = GetProperty(sourceGroup, "ExternalSources")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcExternalSourceSystemGroup.ExternalSources not found.");
            var normalizedGroup = NormalizeGroupPath(groupPath);
            var blockGroup = string.IsNullOrEmpty(normalizedGroup) ? null : ResolveGroupByPath(sw, normalizedGroup, BlockKind);
            var typeGroup = string.IsNullOrEmpty(normalizedGroup) ? null : TryResolveGroupByPath(sw, normalizedGroup, TypeKind);

            var pending = new List<ExternalSourceItem>();
            var results = new List<ExternalSourceItem>();
            foreach (var file in files)
            {
                var item = new ExternalSourceItem { File = file.FullName, SourceName = file.Name };
                results.Add(item);
                try
                {
                    DeleteExternalSourceIfExists(sources, file.Name);
                    item.Source = InvokeMethod(sources, "CreateFromFile", new object[] { file.Name, file.FullName });
                    pending.Add(item);
                }
                catch (Exception ex)
                {
                    item.Status = "error";
                    item.Message = "CreateFromFile failed: " + DescribeOpennessError(ex);
                }
            }

            var pass = 0;
            while (pending.Count > 0)
            {
                pass++;
                var progressed = false;
                foreach (var item in pending.ToArray())
                {
                    TiaMcpCallContext.ReportProgress(results.Count - pending.Count, results.Count, item.SourceName);
                    if (TiaMcpCallContext.StopRequested())
                    {
                        break;
                    }

                    try
                    {
                        var isType = string.Equals(Path.GetExtension(item.File), ".udt", StringComparison.OrdinalIgnoreCase);
                        item.Blocks = GenerateBlocksFromSource(item.Source, isType ? typeGroup : blockGroup);
                        item.Status = "generated";
                        item.Pass = pass;
                        item.Message = null;
                        pending.Remove(item);
                        progressed = true;
                    }
                    catch (Exception ex)
                    {
                        item.Status = "error";
                        item.Message = DescribeOpennessError(ex);
                        var typeHint = LibraryTypeInstanceHint(item.Message);
                        if (typeHint != null)
                        {
                            TiaMcpCallContext.AddNotice(item.SourceName + ": " + typeHint);
                        }

                        var code = McpErrorMapper.MapMessage(item.Message);
                        if (code == McpErrorCodes.OnlineMode || code == McpErrorCodes.SessionLost)
                        {
                            throw new TiaMcpException(code, "Generate blocks from " + item.SourceName + " failed: " + item.Message);
                        }
                    }
                }

                if (!progressed || TiaMcpCallContext.StopRequested())
                {
                    break;
                }
            }

            TiaMcpCallContext.ReportProgress(results.Count, results.Count, null);
            foreach (var item in results.Where(r => r.Source != null && !keepSources))
            {
                try
                {
                    InvokeMethod(item.Source, "Delete", new object[0]);
                    item.SourceKept = false;
                }
                catch (Exception ex)
                {
                    item.SourceKept = true;
                    TiaMcpCallContext.AddNotice("External source " + item.SourceName + " was not deleted: " + DescribeOpennessError(ex));
                }
            }

            if (keepSources)
            {
                results.Where(r => r.Source != null).ToList().ForEach(r => r.SourceKept = true);
            }

            var generated = results.Count(r => r.Status == "generated");
            if (generated > 0)
            {
                TiaMcpCallContext.AddNotice("Generated blocks are not compiled yet; run TiaPlcSoftware(compile) before get or export.");
            }

            return new
            {
                device = deviceName,
                groupPath = normalizedGroup,
                sourceCount = results.Count,
                generatedCount = generated,
                errorCount = results.Count - generated,
                passes = pass,
                items = results.Select(r => new
                {
                    source = r.SourceName,
                    status = r.Status,
                    blocks = r.Blocks,
                    pass = r.Pass,
                    message = r.Message,
                    sourceKept = r.SourceKept
                }).ToArray()
            };
        }

        /// <summary>
        /// Generates one source file per selected block via PlcExternalSourceSystemGroup.GenerateSource. The extension
        /// follows the block: .db for data blocks, .awl for STL, .scl otherwise (LAD/FBD blocks are rejected by Openness).
        /// </summary>
        public static object ExportPlcExternalSources(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            string targetPath,
            bool withDependencies,
            bool overwrite)
        {
            var method = BlockKind.BridgeMethodPrefix + ".source.export";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName, out var projectName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var sourceGroup = GetProperty(sw, "ExternalSourceGroup")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcSoftware.ExternalSourceGroup not found.");
            var generateM = sourceGroup.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "GenerateSource" && m.GetParameters().Length == 3)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcExternalSourceSystemGroup.GenerateSource(blocks, FileInfo, GenerateOptions) not found.");
            var parameters = generateM.GetParameters();
            var blockType = parameters[0].ParameterType.GetGenericArguments().FirstOrDefault()
                ?? throw new InvalidOperationException("GenerateSource has no generic block parameter.");
            var optionsValue = Enum.Parse(parameters[2].ParameterType, withDependencies ? "WithDependencies" : "None");

            var startGroup = ResolveGroupByPath(sw, groupPath, BlockKind);
            var startPath = NormalizeGroupPath(groupPath);
            var refs = CollectObjectRefs(startGroup, startPath, BlockKind, recursive);
            var nameList = PlcObjectSelection.ParseList(names).ToList();
            if (!string.IsNullOrWhiteSpace(name))
            {
                nameList.Insert(0, name.Trim());
            }

            var items = new List<object>();
            var selected = new List<PlcObjectRef>();
            if (nameList.Count > 0)
            {
                var byName = refs.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                foreach (var requested in nameList.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (byName.TryGetValue(requested, out var found))
                    {
                        selected.Add(found);
                    }
                    else
                    {
                        items.Add(new { name = requested, status = "error", reason = McpErrorCodes.NotFound });
                    }
                }
            }
            else
            {
                var filter = (nameFilter ?? string.Empty).Trim();
                selected.AddRange(refs.Where(r => filter.Length == 0 || r.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            var directory = string.IsNullOrWhiteSpace(targetPath)
                ? PlcExportTargetResolver.DefaultDirectory(projectName, deviceName, "sources")
                : Path.GetFullPath(targetPath.Trim());
            if (File.Exists(directory))
            {
                throw new ArgumentException("targetPath '" + directory + "' is an existing file; pass a directory.");
            }

            Directory.CreateDirectory(directory);
            for (var i = 0; i < selected.Count; i++)
            {
                var r = selected[i];
                TiaMcpCallContext.ReportProgress(i, selected.Count, r.Name);
                var extension = ExternalSourceExtensionFor(r.Item);
                var file = Path.Combine(directory, Path.GetFileNameWithoutExtension(PlcExportTargetResolver.FileNameFor(r.Name)) + extension);
                if (File.Exists(file))
                {
                    if (!overwrite)
                    {
                        items.Add(new { name = r.Name, groupPath = r.GroupPath, objectType = r.ObjectType, status = "skipped", reason = "exists", path = file });
                        continue;
                    }

                    File.Delete(file);
                }

                try
                {
                    var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(blockType));
                    list.Add(r.Item);
                    generateM.Invoke(sourceGroup, new[] { list, new FileInfo(file), optionsValue });
                    items.Add(new { name = r.Name, groupPath = r.GroupPath, objectType = r.ObjectType, status = "exported", path = file });
                }
                catch (Exception ex)
                {
                    var message = DescribeOpennessError(ex);
                    items.Add(new { name = r.Name, groupPath = r.GroupPath, objectType = r.ObjectType, status = "error", reason = McpErrorMapper.MapMessage(message), message });
                }
            }

            TiaMcpCallContext.ReportProgress(selected.Count, selected.Count, null);
            var statuses = items.Select(o => (string)o.GetType().GetProperty("status").GetValue(o)).ToList();
            return new
            {
                device = deviceName,
                groupPath = startPath,
                targetDirectory = directory,
                withDependencies,
                exportedCount = statuses.Count(s => s == "exported"),
                skippedCount = statuses.Count(s => s == "skipped"),
                errorCount = statuses.Count(s => s == "error"),
                items = items.ToArray()
            };
        }

        private sealed class ExternalSourceItem
        {
            public string File;
            public string SourceName;
            public object Source;
            public string Status = "pending";
            public string Message;
            public string[] Blocks;
            public int? Pass;
            public bool? SourceKept;
        }

        private static List<FileInfo> ResolveExternalSourceFiles(string sourcePath)
        {
            var full = Path.GetFullPath(sourcePath.Trim());
            if (Directory.Exists(full))
            {
                var files = new DirectoryInfo(full).GetFiles()
                    .Where(f => ExternalSourceExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (files.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "No source files (" + string.Join(", ", ExternalSourceExtensions) + ") in " + full + ".");
                }

                return files;
            }

            var single = new FileInfo(full);
            if (!single.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Source file or directory not found: " + full);
            }

            if (!ExternalSourceExtensions.Contains(single.Extension, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    "Unsupported source extension '" + single.Extension + "'; expected " + string.Join(", ", ExternalSourceExtensions)
                    + ". SimaticML XML goes through TiaPlcSoftware(import).");
            }

            return new List<FileInfo> { single };
        }

        private static void DeleteExternalSourceIfExists(object sources, string name)
        {
            var existing = InvokeMethod(sources, "Find", new object[] { name });
            if (existing != null)
            {
                InvokeMethod(existing, "Delete", new object[0]);
            }
        }

        private static string[] GenerateBlocksFromSource(object source, object targetGroup)
        {
            var methods = source.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == "GenerateBlocksFromSource")
                .ToArray();
            MethodInfo generateM;
            object[] args;
            if (targetGroup != null)
            {
                generateM = methods.FirstOrDefault(
                    m => m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType.IsInstanceOfType(targetGroup))
                    ?? throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "GenerateBlocksFromSource does not accept a " + targetGroup.GetType().Name + " target.");
                args = new[] { targetGroup, Enum.Parse(generateM.GetParameters()[1].ParameterType, "None") };
            }
            else
            {
                generateM = methods.FirstOrDefault(m => m.GetParameters().Length == 1)
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "GenerateBlocksFromSource(GenerateBlockOption) not found.");
                args = new[] { Enum.Parse(generateM.GetParameters()[0].ParameterType, "None") };
            }

            var result = InvokeUnwrapped(generateM, source, args);
            var names = new List<string>();
            if (result is IEnumerable seq)
            {
                foreach (var o in seq)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(o, "Name");
                    if (!string.IsNullOrEmpty(n))
                    {
                        names.Add(n);
                    }
                }
            }

            return names.ToArray();
        }

        private static string ExternalSourceExtensionFor(object block)
        {
            var typeName = block.GetType().Name;
            if (typeName.EndsWith("DB", StringComparison.Ordinal))
            {
                return ".db";
            }

            var language = TryGetProperty(block, "ProgrammingLanguage")?.ToString();
            return string.Equals(language, "STL", StringComparison.OrdinalIgnoreCase) ? ".awl" : ".scl";
        }

        private static object TryResolveGroupByPath(object plcSw, string groupPath, PlcObjectKindInfo kind)
        {
            try
            {
                return ResolveGroupByPath(plcSw, groupPath, kind);
            }
            catch (InvalidOperationException)
            {
                // UDT sources fall back to the root type folder when the block folder has no type counterpart.
                return null;
            }
        }

        private static object InvokeMethod(object target, string methodName, object[] args)
        {
            var m = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(x => x.Name == methodName && x.GetParameters().Length == args.Length)
                ?? throw new InvalidOperationException(target.GetType().Name + "." + methodName + " not found.");
            return InvokeUnwrapped(m, target, args);
        }

        private static object InvokeUnwrapped(MethodInfo method, object target, object[] args)
        {
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                throw TiaOpennessExceptionClassifier.Unwrap(tie.InnerException);
            }
        }

        private static string DescribeOpennessError(Exception ex)
        {
            var inner = TiaOpennessExceptionClassifier.Unwrap(ex);
            var messages = new List<string>();
            for (var e = inner; e != null; e = e.InnerException)
            {
                if (!string.IsNullOrWhiteSpace(e.Message) && !messages.Contains(e.Message.Trim()))
                {
                    messages.Add(e.Message.Trim());
                }
            }

            return string.Join(" | ", messages);
        }
    }
}
