// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// WinCC Unified panel from a template. Openness V21 can neither set the secure transfer password nor switch
    /// "Activate encrypted transfer" off, so a new panel never compiles without the user. A panel whose encrypted transfer
    /// was switched off once in TIA Portal keeps that setting as master copy (live test V21: MTP700 template,
    /// instantiated in another project, type changed to MTP1000, compiled with 0 errors). The template lives in a global
    /// library; this creates a station from it instead of from the catalog. Test projects only: the transfer to the
    /// panel is then unencrypted.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        /// <summary>Value of transferTemplate that selects <see cref="DefaultUnifiedTemplateLibraryPath"/>.</summary>
        public const string DefaultTemplateKeyword = "default";

        /// <summary>Environment variable that overrides the default template library path.</summary>
        public const string UnifiedTemplateEnvironmentVariable = "TIA_MCP_UNIFIED_TEMPLATE_LIBRARY";

        /// <summary>%LOCALAPPDATA%\DataLogXE\TiaMcpXE\templates\V&lt;major&gt;\UnifiedPanelTemplates\UnifiedPanelTemplates.al&lt;major&gt;.</summary>
        internal static string DefaultUnifiedTemplateLibraryPath(int majorVersion)
        {
            var overridden = Environment.GetEnvironmentVariable(UnifiedTemplateEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(overridden))
            {
                return overridden.Trim();
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DataLogXE", "TiaMcpXE", "templates", "V" + majorVersion, "UnifiedPanelTemplates", "UnifiedPanelTemplates.al" + majorVersion);
        }

        /// <summary>How the user builds the template library once; part of every "template missing" answer.</summary>
        internal static string UnifiedTemplateBuildHint(string libraryPath)
        {
            return "Build the template once: create a WinCC Unified Comfort Panel in a scratch project, ask the user to clear "
                + "'Activate encrypted transfer' in TIA Portal (HMI device > Runtime settings > General; Openness cannot do it), "
                + "then TiaLibrary(create) at " + Path.GetDirectoryName(Path.GetDirectoryName(libraryPath)) + " with name "
                + Path.GetFileNameWithoutExtension(libraryPath) + ", TiaLibraryContent(masterCopyCreateFromDevice) with that panel and "
                + "TiaLibrary(save).";
        }

        public static object CreateUnifiedPanelFromTemplate(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string newDeviceName,
            string deviceType,
            string transferTemplate,
            string templateMasterCopy,
            string parentGroup)
        {
            var major = tiaPortalType.Assembly.GetName().Version?.Major ?? 0;
            var libraryPath = string.Equals(transferTemplate?.Trim(), DefaultTemplateKeyword, StringComparison.OrdinalIgnoreCase)
                ? DefaultUnifiedTemplateLibraryPath(major)
                : Path.GetFullPath(transferTemplate.Trim());
            if (!File.Exists(libraryPath))
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "The template library " + libraryPath + " does not exist, so no panel was created. Nothing was changed.",
                    UnifiedTemplateBuildHint(libraryPath) + " Without template create the panel without transferTemplate; the user then "
                    + "enters the transfer password in TIA Portal.");
            }

            if (string.IsNullOrWhiteSpace(projectKey))
            {
                // The library and type-change steps below need the project key; without path take the only open project
                // (reference run: the call failed without an explicit path).
                projectKey = TiaOpennessProjectLibraryOperations.GetProjectPathString(
                    TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, null, out _));
            }

            var name = newDeviceName.Trim();
            var openedHere = false;
            JsonElement masterCopies;
            try
            {
                masterCopies = ToJson(TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryMasterCopies(tiaPortalInstance, tiaPortalType, libraryPath, null));
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                // Not open yet in this TIA Portal instance.
                TiaOpennessGlobalLibraryOperations.OpenGlobalLibrary(tiaPortalInstance, tiaPortalType, libraryPath, false, "ReadOnly");
                openedHere = true;
                masterCopies = ToJson(TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryMasterCopies(tiaPortalInstance, tiaPortalType, libraryPath, null));
            }

            try
            {
                var available = MasterCopyNames(masterCopies);
                var template = PickTemplate(available, templateMasterCopy, libraryPath);
                var existedInProject = MasterCopyNames(ToJson(
                        TiaOpennessProjectLibraryOperations.ListProjectLibraryMasterCopies(tiaPortalInstance, tiaPortalType, projectKey, null)))
                    .Contains(template, StringComparer.OrdinalIgnoreCase);
                if (!existedInProject)
                {
                    TiaOpennessGlobalLibraryContentOperations.InstantiateGlobalLibraryMasterCopyInProject(
                        tiaPortalInstance, tiaPortalType, libraryPath, projectKey, template, null);
                }

                try
                {
                    TiaOpennessProjectLibraryOperations.InstantiateProjectLibraryMasterCopyInProject(
                        tiaPortalInstance, tiaPortalType, projectKey, template, null, "Device", null, name, parentGroup, null);
                }
                finally
                {
                    if (!existedInProject)
                    {
                        TiaOpennessProjectLibraryOperations.DeleteProjectLibraryMasterCopy(tiaPortalInstance, tiaPortalType, projectKey, template, null);
                    }
                }

                string typeChange = null;
                if (!string.IsNullOrWhiteSpace(deviceType))
                {
                    var wanted = HardwareTypeIdentifier.Normalize(deviceType);
                    var details = ToJson(GetDeviceDetails(tiaPortalInstance, tiaPortalType, projectKey, name, 1));
                    var current = HeadTypeIdentifier(details);
                    if (current != null && !SameType(current, wanted))
                    {
                        ChangeDeviceItemType(tiaPortalInstance, tiaPortalType, projectKey, name, name, wanted);
                        typeChange = current + " -> " + wanted;
                    }
                }

                TiaMcpCallContext.AddNotice(
                    "Panel '" + name + "' comes from the template '" + template + "': encrypted transfer is off (test projects only), so it "
                    + "compiles without a transfer password. For a real plant the user sets the password in TIA Portal.");
                return new
                {
                    created = true,
                    name,
                    softwareKind = "HmiSoftware",
                    fromTemplate = new { library = libraryPath, masterCopy = template, typeChange },
                    encryptedTransfer = false,
                    parentPath = string.IsNullOrWhiteSpace(parentGroup) ? UnassignedPathLabel : parentGroup.Trim()
                };
            }
            finally
            {
                if (openedHere)
                {
                    try
                    {
                        TiaOpennessGlobalLibraryOperations.CloseGlobalLibrary(tiaPortalInstance, tiaPortalType, libraryPath);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException))
                    {
                        TiaMcpCallContext.AddNotice("The template library stays open: " + ex.Message);
                    }
                }
            }
        }

        private static JsonElement ToJson(object value)
        {
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(value)))
            {
                return doc.RootElement.Clone();
            }
        }

        /// <summary>Names in the items[] of a master copy list result.</summary>
        internal static List<string> MasterCopyNames(JsonElement list)
        {
            if (list.ValueKind != JsonValueKind.Object || !list.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return new List<string>();
            }

            return items.EnumerateArray()
                .Select(i => i.ValueKind == JsonValueKind.Object && i.TryGetProperty("name", out var n) ? n.GetString() : null)
                .Where(n => !string.IsNullOrEmpty(n))
                .ToList();
        }

        /// <summary>The named master copy, or the only one of the library; an error names the choices.</summary>
        internal static string PickTemplate(IReadOnlyList<string> available, string requested, string libraryPath)
        {
            if (!string.IsNullOrWhiteSpace(requested))
            {
                var match = available.FirstOrDefault(a => string.Equals(a, requested.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }
            else if (available.Count == 1)
            {
                return available[0];
            }

            throw new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                (string.IsNullOrWhiteSpace(requested)
                    ? "The template library " + libraryPath + " holds " + available.Count + " master copies"
                    : "The template library " + libraryPath + " has no master copy '" + requested.Trim() + "'")
                + "; nothing was created.",
                available.Count == 0
                    ? UnifiedTemplateBuildHint(libraryPath)
                    : "Pass templateMasterCopy: " + string.Join(", ", available) + ".");
        }

        private static string HeadTypeIdentifier(JsonElement details)
        {
            if (!details.TryGetProperty("deviceItems", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            return items.EnumerateArray()
                .Select(i => i.TryGetProperty("typeIdentifier", out var t) ? t.GetString() : null)
                .FirstOrDefault(IsCatalogTypeIdentifier);
        }

        private static bool SameType(string a, string b)
        {
            string Compact(string s) => (s ?? string.Empty).Replace(" ", string.Empty);
            return string.Equals(Compact(a), Compact(b), StringComparison.OrdinalIgnoreCase);
        }
    }
}
