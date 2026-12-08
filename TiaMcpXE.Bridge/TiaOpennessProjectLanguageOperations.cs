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
    /// Project languages (Project.LanguageSettings): read the active, editing and reference languages, add or remove
    /// active languages (ActiveLanguages.Add/Remove of a Languages entry) and set the editing or reference language
    /// (no second project language could be added for multilingual texts).
    /// </summary>
    internal static class TiaOpennessProjectLanguageOperations
    {
        public static object GetProjectLanguages(object tiaPortalInstance, Type tiaPortalType, string projectKey)
        {
            var settings = LanguageSettings(tiaPortalInstance, tiaPortalType, projectKey);
            return Describe(settings);
        }

        public static object SetProjectLanguages(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string add,
            string remove,
            string editingLanguage,
            string referenceLanguage)
        {
            var settings = LanguageSettings(tiaPortalInstance, tiaPortalType, projectKey);
            var available = GetProperty(settings, "Languages");
            var active = GetProperty(settings, "ActiveLanguages");
            var added = new List<string>();
            var removed = new List<string>();
            var notRemoved = new List<string>();
            var removeCultures = Cultures(remove).ToList();
            foreach (var culture in removeCultures)
            {
                if (FindIn(active, culture) == null)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Language " + culture.Name + " is not an active project language. Nothing was changed.", null);
                }
            }

            foreach (var culture in Cultures(add))
            {
                var language = FindLanguage(available, culture, "available");
                if (FindIn(active, culture) == null)
                {
                    Invoke(active, "Add", language);
                    added.Add(culture.Name);
                }
            }

            foreach (var (property, raw) in new[] { ("EditingLanguage", editingLanguage), ("ReferenceLanguage", referenceLanguage) })
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                // The V21 manual: setting an inactive language via Openness adds it to the active languages.
                var culture = Cultures(raw).Single();
                var wasActive = FindIn(active, culture) != null;
                var language = FindLanguage(available, culture, "available");
                var info = settings.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public);
                try
                {
                    info.SetValue(settings, language, null);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }

                if (!wasActive && FindIn(active, culture) != null && !added.Contains(culture.Name))
                {
                    added.Add(culture.Name);
                }
            }

            // Editing and reference language are set first, so a former one can be removed in the same call.
            foreach (var culture in removeCultures)
            {
                var language = FindIn(active, culture)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Language " + culture.Name + " is not an active project language.", null);
                // LanguageAssociation.Remove returns false when TIA keeps the language.
                if (Invoke(active, "Remove", language) is bool done && !done)
                {
                    notRemoved.Add(culture.Name);
                    continue;
                }

                removed.Add(culture.Name);
            }

            if (notRemoved.Count > 0)
            {
                TiaMcpCallContext.AddNotice(
                    "TIA Portal kept the active language(s) " + string.Join(", ", notRemoved)
                    + " (ActiveLanguages.Remove returned false). If it is the editing or reference language, "
                    + "pass another editingLanguage/referenceLanguage in the same call.");
            }

            var result = (IDictionary<string, object>)Describe(settings);
            result["added"] = added;
            result["removed"] = removed;
            if (notRemoved.Count > 0)
            {
                result["notRemoved"] = notRemoved;
            }

            return result;
        }

        /// <summary>
        /// Project texts (all multilingual texts of the project, e.g. comments, alarm texts, text list entries) to an
        /// .xlsx file via ProjectBase.ExportProjectTexts(path, sourceCulture, targetCulture) with one target language column;
        /// without targetLanguage the only other active language is the target.
        /// </summary>
        public static object ExportProjectTexts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string targetPath,
            string sourceLanguage,
            string targetLanguage,
            bool overwrite)
        {
            var file = RequireXlsxPath(targetPath, "targetPath");
            if (file.Exists && !overwrite)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "'" + file.FullName + "' exists already. Nothing was written.", "Pass overwrite true or another targetPath.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var settings = GetProperty(project, "LanguageSettings");
            var active = GetProperty(settings, "ActiveLanguages");
            var source = string.IsNullOrWhiteSpace(sourceLanguage)
                ? GetProperty(settings, "ReferenceLanguage") ?? GetProperty(settings, "EditingLanguage")
                : FindActive(active, Cultures(sourceLanguage).Single());
            var sourceCulture = (GetProperty(source, "Culture") as CultureInfo)?.Name;
            var targets = string.IsNullOrWhiteSpace(targetLanguage)
                ? Enumerate(active).Where(l => !string.Equals((GetProperty(l, "Culture") as CultureInfo)?.Name, sourceCulture, StringComparison.Ordinal)).ToList()
                : Cultures(targetLanguage).Select(c => FindActive(active, c)).ToList();
            if (targets.Count == 0)
            {
                // One-language project: TIA exports the source language also as target column (live V21).
                targets.Add(source);
            }

            if (targets.Count > 1)
            {
                // The overload with several target languages needs explicit objects ("List of objects which supports
                // texts are required", live V21); the whole project goes out with one target language per file.
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Pass one target language per export (active: "
                    + string.Join(", ", targets.Select(l => (GetProperty(l, "Culture") as CultureInfo)?.Name)) + "). Nothing was written.",
                    "Call textsExport once per target language with targetLanguage set.");
            }

            if (file.Exists)
            {
                file.Delete();
            }

            file.Directory?.Create();
            var targetCulture = (GetProperty(targets[0], "Culture") as CultureInfo)?.Name;
            ExportProjectTextsFile(project, sourceCulture, targetCulture, file);
            file.Refresh();
            return new
            {
                exported = file.Exists,
                path = file.FullName,
                sourceLanguage = sourceCulture,
                targetLanguage = targetCulture
            };
        }

        /// <summary>Project texts from an .xlsx file written by textsExport (ProjectBase.ImportProjectTexts).</summary>
        public static object ImportProjectTexts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string sourcePath,
            bool updateSourceLanguage)
        {
            var file = RequireXlsxPath(sourcePath, "sourcePath");
            if (!file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "'" + file.FullName + "' does not exist.", "Write it with TiaProject(textsExport).");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var (state, log) = ImportProjectTextsFile(project, file, updateSourceLanguage);
            return new
            {
                imported = !string.Equals(state, "Error", StringComparison.OrdinalIgnoreCase),
                state,
                logPath = log,
                updateSourceLanguage
            };
        }

        /// <summary>The cultures of the reference (source) and editing language and of all active languages.</summary>
        internal static (string Reference, string Editing, List<string> Active) ProjectCultures(object project)
        {
            var settings = GetProperty(project, "LanguageSettings");
            string Culture(object language) => (GetProperty(language, "Culture") as CultureInfo)?.Name;
            return (Culture(GetProperty(settings, "ReferenceLanguage")), Culture(GetProperty(settings, "EditingLanguage")),
                Enumerate(GetProperty(settings, "ActiveLanguages")).Select(Culture).ToList());
        }

        internal static void ExportProjectTextsFile(object project, string sourceCulture, string targetCulture, System.IO.FileInfo file)
        {
            var export = project.GetType().GetMethod(
                    "ExportProjectTexts",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(System.IO.FileInfo), typeof(CultureInfo), typeof(CultureInfo) },
                    null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "ProjectBase.ExportProjectTexts is not available.");
            InvokeUnwrapped(export, project, new object[] { file, CultureInfo.GetCultureInfo(sourceCulture), CultureInfo.GetCultureInfo(targetCulture) });
        }

        /// <summary>ImportProjectTexts; returns the result state (Info, Warning, Error) and TIA's log path.</summary>
        internal static (string State, string LogPath) ImportProjectTextsFile(object project, System.IO.FileInfo file, bool updateSourceLanguage)
        {
            var import = project.GetType().GetMethod("ImportProjectTexts", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(System.IO.FileInfo), typeof(bool) }, null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "ProjectBase.ImportProjectTexts is not available.");
            var result = InvokeUnwrapped(import, project, new object[] { file, updateSourceLanguage });
            return (GetProperty(result, "State")?.ToString(),
                (GetProperty(result, "Path") as System.IO.FileSystemInfo)?.FullName ?? GetProperty(result, "Path")?.ToString());
        }

        private static System.IO.FileInfo RequireXlsxPath(string path, string argumentName)
        {
            if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathRooted(path.Trim())
                || !path.Trim().EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "args." + argumentName + " must be an absolute .xlsx file path.", null);
            }

            return new System.IO.FileInfo(path.Trim());
        }

        private static object FindActive(object active, CultureInfo culture)
        {
            return FindIn(active, culture)
                ?? throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Language " + culture.Name + " is not an active project language. Nothing was written.",
                    "TiaProject(languageGet) lists them; TiaProject(languageSet, add) adds one.");
        }

        private static object InvokeUnwrapped(MethodInfo method, object target, object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private static object LanguageSettings(object tiaPortalInstance, Type tiaPortalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            return GetProperty(project, "LanguageSettings")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Project.LanguageSettings is not available.");
        }

        private static IDictionary<string, object> Describe(object settings)
        {
            string Culture(object language)
            {
                return (GetProperty(language, "Culture") as CultureInfo)?.Name;
            }

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["activeLanguages"] = Enumerate(GetProperty(settings, "ActiveLanguages")).Select(Culture).ToList(),
                ["editingLanguage"] = Culture(GetProperty(settings, "EditingLanguage")),
                ["referenceLanguage"] = Culture(GetProperty(settings, "ReferenceLanguage")),
                ["availableLanguageCount"] = Enumerate(GetProperty(settings, "Languages")).Count()
            };
        }

        private static IEnumerable<CultureInfo> Cultures(string list)
        {
            foreach (var name in (list ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0))
            {
                CultureInfo culture;
                try
                {
                    culture = CultureInfo.GetCultureInfo(name);
                }
                catch (CultureNotFoundException)
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "'" + name + "' is no culture name; use e.g. de-DE or en-US.", null);
                }

                yield return culture;
            }
        }

        private static object FindLanguage(object languages, CultureInfo culture, string what)
        {
            return FindIn(languages, culture)
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Language " + culture.Name + " is not " + what + " in this TIA Portal installation. Nothing was changed.",
                    "Installed TIA languages only; check the culture name (e.g. de-DE).");
        }

        private static object FindIn(object composition, CultureInfo culture)
        {
            return Enumerate(composition).FirstOrDefault(l => string.Equals((GetProperty(l, "Culture") as CultureInfo)?.Name, culture.Name, StringComparison.OrdinalIgnoreCase));
        }

        private static IEnumerable<object> Enumerate(object composition)
        {
            return (composition as IEnumerable ?? new object[0]).Cast<object>().Where(o => o != null);
        }

        /// <summary>Invokes a one-argument method and returns its result (null for void).</summary>
        private static object Invoke(object target, string method, object argument)
        {
            var m = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(x => x.Name == method && x.GetParameters().Length == 1)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, target.GetType().Name + "." + method + " is not available.");
            try
            {
                return m.Invoke(target, new[] { argument });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private static object GetProperty(object o, string name)
        {
            return o?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);
        }
    }
}
