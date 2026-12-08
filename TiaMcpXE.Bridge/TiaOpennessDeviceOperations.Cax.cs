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
    /// CAx data exchange (AutomationML) via <c>Project.GetService&lt;CaxProvider&gt;</c>: export of a project
    /// (<c>Export(ProjectBase, FileInfo)</c>) or one station (<c>Export(Device, FileInfo)</c>) and import
    /// (<c>Import(FileInfo, CaxImportOptions)</c>), all returning a <c>TransferResult</c> (V19+ overloads without log file).
    /// The import must not run under exclusive access (Openness throws), so it is neither wrapped in exclusive access nor in
    /// an undo transaction.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        internal const string CaxDefaultImportOption = "RetainTiaDevice";
        private const int CaxMaxMessages = 500;

        internal static object CaxExport(object portal, Type portalType, string projectKey, string deviceKey, string targetPath, bool allMessages)
        {
            var file = new FileInfo(Path.GetFullPath(RequireAmlPath(targetPath, "targetPath")));
            if (file.Exists)
            {
                throw new TiaMcpException(
                    McpErrorCodes.AlreadyExists,
                    "Target file already exists: " + file.FullName + ".",
                    "Choose a new targetPath; existing files are not overwritten.");
            }

            file.Directory?.Create();
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            object target = project;
            string deviceName = null;
            if (!string.IsNullOrWhiteSpace(deviceKey))
            {
                if (!TryFindDeviceInProject(project, deviceKey.Trim(), out target, out var hint))
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + deviceKey.Trim() + ". " + hint, "TiaDevice(list) shows the station names.");
                }

                deviceName = TiaOpennessProjectOperations.GetStringProperty(target, "Name");
            }

            var provider = ResolveCaxProvider(project);
            var transfer = InvokeCax(provider, "Export", target, file);
            file.Refresh();
            var result = DescribeTransferResult(transfer, allMessages);
            result["scope"] = deviceName == null ? "project" : "device";
            result["device"] = deviceName;
            result["path"] = file.FullName;
            result["fileWritten"] = file.Exists;
            if (file.Exists)
            {
                result["fileSize"] = file.Length;
                result["content"] = SummarizeAml(file.FullName);
            }

            return result;
        }

        internal static object CaxImport(object portal, Type portalType, string projectKey, string sourcePath, string importOption, bool allMessages)
        {
            var full = TiaMcpPathGuard.EnsureFileExists(RequireAmlPath(sourcePath, "sourcePath"), "AML");
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var provider = ResolveCaxProvider(project);
            var option = ParseEnumForMethodParameter(
                provider,
                "Import",
                1,
                string.IsNullOrWhiteSpace(importOption) ? CaxDefaultImportOption : importOption.Trim());

            var before = SnapshotDeviceKeys(project);
            var transfer = InvokeCax(provider, "Import", new FileInfo(full), option);
            var after = SnapshotDeviceKeys(project);

            var result = DescribeTransferResult(transfer, allMessages);
            result["path"] = full;
            result["importOption"] = option.ToString();
            result["devicesAdded"] = after.Except(before, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            result["devicesRemoved"] = before.Except(after, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            result["deviceCount"] = after.Count;
            return result;
        }

        private static string RequireAmlPath(string path, string key)
        {
            var value = Required(path, key);
            if (!string.Equals(Path.GetExtension(value), ".aml", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("args." + key + " must name an .aml file (CAx data is AutomationML).");
            }

            return value;
        }

        private static object ResolveCaxProvider(object project)
        {
            var provider = FindRegisteredService(project, "CaxProvider");
            if (provider != null)
            {
                return provider;
            }

            var providerType = project.GetType().Assembly.GetType("Siemens.Engineering.Cax.CaxProvider")
                ?? AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("Siemens.Engineering.Cax.CaxProvider", throwOnError: false))
                    .FirstOrDefault(t => t != null);
            provider = providerType == null ? null : InvokeGetServiceAny(project, providerType);
            return provider ?? throw new TiaMcpException(
                McpErrorCodes.OperationNotSupported,
                "The project offers no CaxProvider service.",
                "CAx export/import needs the TIA Portal Openness option and a single-user project or the server project of a multiuser project.");
        }

        /// <summary>
        /// Calls the TransferResult overload of <c>CaxProvider.Export</c> / <c>Import</c> (two parameters) and surfaces the
        /// Openness exception text, e.g. for an import under exclusive access or missing UMAC function rights.
        /// </summary>
        private static object InvokeCax(object provider, string method, object first, object second)
        {
            var candidate = provider.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m =>
                {
                    if (m.Name != method)
                    {
                        return false;
                    }

                    var p = m.GetParameters();
                    return p.Length == 2 && p[0].ParameterType.IsInstanceOfType(first) && p[1].ParameterType.IsInstanceOfType(second);
                });
            if (candidate == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "CaxProvider." + method + " with TransferResult is not available for " + first.GetType().Name + ".",
                    "The TransferResult overloads exist from Openness V19 on.");
            }

            try
            {
                return candidate.Invoke(provider, new[] { first, second });
            }
            catch (TargetInvocationException ex)
            {
                var inner = TiaOpennessExceptionClassifier.Unwrap(ex);
                if (TiaOpennessExceptionClassifier.IsSessionLoss(inner))
                {
                    throw inner;
                }

                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "CaxProvider." + method + " failed: " + inner.Message,
                    method == "Import"
                        ? "CAx import needs project write access (UMAC: Modify project via Openness API) and no Openness exclusive access; a server project open beside a local session receives the import."
                        : null,
                    inner);
            }
        }

        /// <summary>
        /// TransferResult summary: <c>problems</c> are the Warning/Error leaf messages with the object chain they belong to
        /// (parent messages only inherit the worst child state); <c>messages</c> is the whole tree when requested.
        /// </summary>
        private static Dictionary<string, object> DescribeTransferResult(object transfer, bool allMessages)
        {
            var flat = new List<CaxTransferMessage>();
            FlattenTransferMessages(GetPropertyValue(transfer, "Messages") as IEnumerable, 0, flat);
            var state = GetPropertyValue(transfer, "State")?.ToString();
            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["state"] = state,
                ["ok"] = state != null && state != "Error",
                ["errorCount"] = GetPropertyValue(transfer, "ErrorCount"),
                ["warningCount"] = GetPropertyValue(transfer, "WarningCount"),
                ["messageCount"] = flat.Count,
                ["problems"] = CaxTransferMessage.Problems(flat, CaxMaxMessages)
            };
            if (allMessages)
            {
                result["messages"] = flat.Take(CaxMaxMessages)
                    .Select(m => (object)new { depth = m.Depth, state = m.State, message = m.Text })
                    .ToArray();
                result["messagesTruncated"] = flat.Count > CaxMaxMessages;
            }

            return result;
        }

        private static void FlattenTransferMessages(IEnumerable messages, int depth, List<CaxTransferMessage> sink)
        {
            if (messages == null)
            {
                return;
            }

            foreach (var message in AsEnumerable(messages))
            {
                var entry = new CaxTransferMessage(
                    depth,
                    GetPropertyValue(message, "State")?.ToString(),
                    GetPropertyValue(message, "Message") as string);
                sink.Add(entry);
                var before = sink.Count;
                FlattenTransferMessages(GetPropertyValue(message, "Messages") as IEnumerable, depth + 1, sink);
                entry.IsLeaf = sink.Count == before;
            }
        }

        private static HashSet<string> SnapshotDeviceKeys(object project)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (device, parentPath) in EnumerateAllProjectDevices(project))
            {
                var name = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? "?";
                keys.Add(string.IsNullOrEmpty(parentPath) || parentPath == UnassignedPathLabel ? name : parentPath + "/" + name);
            }

            return keys;
        }

        /// <summary>Device names and role counts of an exported file; a read problem becomes a notice, not an error.</summary>
        private static object SummarizeAml(string path)
        {
            try
            {
                var summary = (Dictionary<string, object>)CaxAmlDocument.Inspect(path, null, includeTree: false, maxDepth: null);
                return new
                {
                    devices = ((object[])summary["devices"]).Length,
                    subnets = ((object[])summary["subnets"]).Length,
                    ioSystems = ((object[])summary["ioSystems"]).Length,
                    tagTables = ((object[])summary["tagTables"]).Length,
                    roleCounts = summary["roleCounts"]
                };
            }
            catch (Exception ex) when (ex is TiaMcpException || ex is IOException || ex is UnauthorizedAccessException)
            {
                TiaMcpCallContext.AddNotice("The exported AML file could not be summarized: " + ex.Message);
                return null;
            }
        }
    }
}
