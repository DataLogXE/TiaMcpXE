// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Archive / Retrieve support for <see cref="TiaOpennessProjectOperations"/>. Documented calls are
    /// <c>Project.Archive(DirectoryInfo, string, ProjectArchivationMode)</c> and
    /// <c>ProjectComposition.Retrieve(FileInfo, DirectoryInfo)</c>; older Openness archive signatures are reached via
    /// reflection candidates.
    /// </summary>
    internal static partial class TiaOpennessProjectOperations
    {
        private const string ProjectArchivationModeFullName = "Siemens.Engineering.ProjectArchivationMode";

        public static object ArchiveProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectPathOrName,
            string archivePath,
            bool overwrite = false,
            bool save = false)
        {
            if (string.IsNullOrWhiteSpace(archivePath))
            {
                throw new ArgumentException("args.archivePath is required.", nameof(archivePath));
            }

            var project = ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectPathOrName, out _);
            var sourcePath = GetFileInfoFullName(project, "Path") ?? projectPathOrName;
            var archiveFile = new FileInfo(Path.GetFullPath(archivePath));

            // Archive exists only on Siemens.Engineering.Project; a Multiuser local session (MultiuserProject) has none.
            // Refuse up front so save=true does not save the session before failing.
            var projectType = project.GetType();
            if (!projectType.GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(m =>
                    string.Equals(m.Name, "Archive", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Name, "CreateArchive", StringComparison.OrdinalIgnoreCase)))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Openness archives only single-user projects (Project.Archive); '" + projectType.Name
                    + "' (e.g. a Multiuser local session) has no archive API. Nothing was saved or written.",
                    "Archive the Multiuser project on the Multiuser server or in TIA Portal.");
            }

            // TIA refuses both cases with an InvalidOperationException text only; answer them with own codes
            // before anything is written.
            if (archiveFile.Exists && !overwrite)
            {
                throw new TiaMcpException(
                    McpErrorCodes.AlreadyExists,
                    "Archive file '" + archiveFile.FullName + "' exists already. Nothing was written.",
                    "Pass overwrite true to replace it, or another archivePath.");
            }

            var saved = false;
            if (IsProjectModified(project) == true)
            {
                if (!save)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.ProjectUnsaved,
                        "The project has unsaved changes; TIA archives only a saved project. Nothing was written.",
                        "Pass save true to save the project first, or call TiaProject(save).",
                        details: new { unsavedChanges = true });
                }

                SaveProject(tiaPortalInstance, tiaPortalType, projectPathOrName);
                saved = true;
            }

            if (archiveFile.Exists)
            {
                archiveFile.Delete();
            }

            if (archiveFile.Directory != null && !archiveFile.Directory.Exists)
            {
                archiveFile.Directory.Create();
            }

            // Openness versions expose different archive signatures; try common variants.
            if (!TryInvokeArchive(project, archiveFile, out var archiveDiagnostics))
            {
                throw new InvalidOperationException(
                    "No supported native archive API found on project object. Candidates: " + archiveDiagnostics);
            }

            return new
            {
                archived = true,
                sourcePath,
                archivePath = archiveFile.FullName,
                saved,
                summary = "Project archive created."
            };
        }

        public static object RetrieveProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string archivePath,
            string targetDirectory,
            string projectName,
            string user = null,
            string password = null,
            string userType = null)
        {
            var logon = TiaOpennessUmacLogon.Create(user, password, userType);
            if (string.IsNullOrWhiteSpace(archivePath))
            {
                throw new ArgumentException("args.archivePath is required.", nameof(archivePath));
            }

            var archiveFile = new FileInfo(Path.GetFullPath(archivePath));
            if (!archiveFile.Exists)
            {
                throw new FileNotFoundException("Archive file not found.", archiveFile.FullName);
            }

            var projects = GetProjectComposition(tiaPortalInstance, tiaPortalType);
            var destinationDirectory = string.IsNullOrWhiteSpace(targetDirectory)
                ? archiveFile.DirectoryName
                : Path.GetFullPath(targetDirectory);
            if (string.IsNullOrWhiteSpace(destinationDirectory))
            {
                throw new ArgumentException("target directory could not be resolved.", nameof(targetDirectory));
            }

            TiaMcpArchiveRetrieveGuard.EnsureNativeRetrieveTargetAvailable(
                destinationDirectory,
                archiveFile.FullName,
                TiaArchiveObjectKind.Project);
            var archiveObjectName = TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                archiveFile.FullName,
                TiaArchiveObjectKind.Project);

            // V21 ProjectComposition.Retrieve has no name parameter: the project keeps the name stored in the archive.
            if (!string.IsNullOrWhiteSpace(projectName)
                && !string.Equals(projectName.Trim(), archiveObjectName, StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "TIA Openness retrieves the project under the name stored in the archive ('" + archiveObjectName
                    + "'); another name ('" + projectName.Trim() + "') is not supported. Nothing was retrieved.",
                    "Omit name, or retrieve first and copy the project with another name in TIA Portal.");
            }

            var expectedFilePath = TiaMcpArchiveRetrieveGuard.GetExpectedNativeRetrievedFilePath(
                destinationDirectory,
                archiveFile.FullName,
                TiaArchiveObjectKind.Project);

            var directoryInfo = new DirectoryInfo(destinationDirectory);
            if (!directoryInfo.Exists)
            {
                directoryInfo.Create();
            }

            var restoredProject = InvokeRetrieve(projects, archiveFile, directoryInfo, logon);
            TiaMcpArchiveRetrieveGuard.WaitForPostRetrieveSettle();
            TiaMcpArchiveRetrieveGuard.EnsureRetrievedFileExists(
                directoryInfo.FullName,
                archiveFile.FullName,
                TiaArchiveObjectKind.Project,
                useNativePath: true);
            var restoredPath = GetFileInfoFullName(restoredProject, "Path");
            if (string.IsNullOrWhiteSpace(restoredPath))
            {
                restoredPath = expectedFilePath;
            }

            return new
            {
                retrieved = true,
                archivePath = archiveFile.FullName,
                targetDirectory = directoryInfo.FullName,
                name = archiveObjectName,
                expectedFilePath,
                path = restoredPath,
                summary = "Project retrieved from archive."
            };
        }

        private static Type ResolveSiemensEngineeringTypeByFullName(
            string fullName,
            Assembly typeHintFromInstance)
        {
            if (typeHintFromInstance != null)
            {
                var t = typeHintFromInstance.GetType(fullName, false);
                if (t != null)
                {
                    return t;
                }
            }

            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (string.IsNullOrEmpty(asm.FullName)
                        || asm.FullName.IndexOf("Siemens.Engineering", StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    var t = asm.GetType(fullName, false);
                    if (t != null)
                    {
                        return t;
                    }
                }
            }
            catch
            {
                // continue with full scan
            }

            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType(fullName, false);
                    if (t != null)
                    {
                        return t;
                    }
                }
            }
            catch
            {
                // ignored
            }

            return null;
        }

        /// <summary>
        /// Openness documented project archive: <c>Archive(DirectoryInfo, string, ProjectArchivationMode)</c>.
        /// <c>Project</c> may load from <c>Siemens.Engineering.Base</c> while
        /// <c>ProjectArchivationMode</c> lives in another Openness assembly — resolve from the app domain.
        /// </summary>
        private static void InvokeArchiveOrThrow(
            object project,
            FileInfo archiveFile,
            out string diagnostics,
            out bool invokedDocumented)
        {
            invokedDocumented = false;
            diagnostics = null;
            if (project == null || archiveFile == null)
            {
                return;
            }

            if (archiveFile.Directory == null)
            {
                return;
            }

            var projectType = project.GetType();
            var modeType = ResolveSiemensEngineeringTypeByFullName(
                ProjectArchivationModeFullName,
                projectType.Assembly);
            if (modeType == null)
            {
                return;
            }

            var archiveMethod = projectType.GetMethod(
                "Archive",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(DirectoryInfo), typeof(string), modeType },
                null);
            if (archiveMethod == null)
            {
                return;
            }

            object modeValue;
            try
            {
                modeValue = Enum.Parse(modeType, "Compressed", true);
            }
            catch
            {
                var names = Enum.GetNames(modeType);
                var fallbackName = names.FirstOrDefault(n =>
                    string.Equals(n, "DiscardRestorableDataAndCompressed", StringComparison.OrdinalIgnoreCase))
                    ?? names.FirstOrDefault();
                if (fallbackName == null)
                {
                    return;
                }

                modeValue = Enum.Parse(modeType, fallbackName);
            }

            var targetDirectory = archiveFile.Directory;
            var targetName = archiveFile.Name;
            try
            {
                archiveMethod.Invoke(project, new object[] { targetDirectory, targetName, modeValue });
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException(
                    "Project.Archive(DirectoryInfo, string, ProjectArchivationMode) failed: " + (ex.InnerException?.Message ?? ex.Message),
                    ex.InnerException ?? ex);
            }

            invokedDocumented = true;
            diagnostics = "invoked Archive(DirectoryInfo, string, " + modeType.Name + ")";
        }

        private static bool TryInvokeArchive(object project, FileInfo archiveFile, out string diagnostics)
        {
            diagnostics = "none";
            if (project == null || archiveFile == null)
            {
                diagnostics = "project or archive file was null";
                return false;
            }

            // Documented API: Project.Archive(DirectoryInfo, string, ProjectArchivationMode). If Invoke throws, rethrow
            // (e.g. Siemens-Regeln); if type/method missing, try reflection.
            try
            {
                InvokeArchiveOrThrow(project, archiveFile, out var docDiag, out var did);
                if (did)
                {
                    diagnostics = docDiag;
                    return true;
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }

            // If documented signature not available, try reflection (older or alternate API).

            var candidates = project
                .GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m =>
                    string.Equals(m.Name, "Archive", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Name, "CreateArchive", StringComparison.OrdinalIgnoreCase))
                .OrderBy(m => string.Equals(m.Name, "Archive", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(m => m.GetParameters().Length)
                .ToList();

            if (candidates.Count == 0)
            {
                diagnostics = "no Archive/CreateArchive method found";
                return false;
            }

            var candidateSummaries = new List<string>();
            var invokable = new List<Tuple<MethodInfo, object[], int>>();
            foreach (var candidate in candidates)
            {
                var parameters = candidate.GetParameters();
                if (TryBuildArchiveArguments(parameters, archiveFile, out var args, out var score))
                {
                    invokable.Add(Tuple.Create(candidate, args, score));
                }

                candidateSummaries.Add(FormatMethodSignature(candidate));
            }

            Exception lastTie = null;
            foreach (var call in invokable
                .OrderByDescending(x => x.Item3)
                .ThenBy(x => x.Item1.GetParameters().Length))
            {
                try
                {
                    call.Item1.Invoke(project, call.Item2);
                    diagnostics = "invoked " + FormatMethodSignature(call.Item1);
                    return true;
                }
                catch (TargetInvocationException ex)
                {
                    lastTie = ex;
                }
            }

            if (lastTie != null)
            {
                var inner = lastTie.InnerException;
                if (inner != null)
                {
                    throw new InvalidOperationException("Archive method invoked via reflection failed: " + inner.Message, inner);
                }
            }

            diagnostics = string.Join("; ", candidateSummaries);
            return false;
        }

        private static bool TryBuildArchiveArguments(
            ParameterInfo[] parameters,
            FileInfo archiveFile,
            out object[] args,
            out int score)
        {
            args = new object[parameters.Length];
            score = 0;
            var archivePathBound = false;

            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var parameterType = parameter.ParameterType;
                if (parameterType.IsByRef || parameter.IsOut)
                {
                    return false;
                }

                var effectiveType = Nullable.GetUnderlyingType(parameterType) ?? parameterType;
                if (effectiveType == typeof(FileInfo))
                {
                    args[i] = archiveFile;
                    score += 4;
                    archivePathBound = true;
                    continue;
                }

                if (effectiveType == typeof(string))
                {
                    args[i] = archiveFile.FullName;
                    score += 4;
                    archivePathBound = true;
                    continue;
                }

                if (effectiveType == typeof(bool))
                {
                    args[i] = false;
                    score++;
                    continue;
                }

                if (effectiveType.IsEnum)
                {
                    args[i] = GetEnumDefaultValue(effectiveType);
                    score++;
                    continue;
                }

                if (!parameterType.IsValueType || Nullable.GetUnderlyingType(parameterType) != null)
                {
                    args[i] = null;
                    continue;
                }

                return false;
            }

            return archivePathBound;
        }

        private static object GetEnumDefaultValue(Type enumType)
        {
            var names = Enum.GetNames(enumType);
            foreach (var preferredName in new[] { "Default", "None" })
            {
                var match = names.FirstOrDefault(n => string.Equals(n, preferredName, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return Enum.Parse(enumType, match);
                }
            }

            var values = Enum.GetValues(enumType);
            return values.Length > 0 ? values.GetValue(0) : Activator.CreateInstance(enumType);
        }

        private static string FormatMethodSignature(MethodInfo method)
        {
            var parameters = method
                .GetParameters()
                .Select(
                    p =>
                    {
                        var suffix = p.ParameterType.IsByRef ? "&" : string.Empty;
                        return p.ParameterType.Name + suffix + " " + p.Name;
                    });
            return method.Name + "(" + string.Join(", ", parameters) + ")";
        }

        /// <summary>V21 <c>ProjectComposition.Retrieve(FileInfo, DirectoryInfo)</c> (no name, Unarchive or Restore variant exists).</summary>
        private static object InvokeRetrieve(
            object projectComposition,
            FileInfo archiveFile,
            DirectoryInfo targetDirectory,
            TiaOpennessUmacLogon logon)
        {
            if (logon != null)
            {
                // Protected project: Retrieve(FileInfo, DirectoryInfo, UmacDelegate).
                var withLogon = TiaOpennessUmacLogon.FindUmacOverload(projectComposition.GetType(), "Retrieve", typeof(FileInfo), typeof(DirectoryInfo))
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "ProjectComposition.Retrieve(FileInfo, DirectoryInfo, UmacDelegate) is not available.");
                try
                {
                    return withLogon.Invoke(projectComposition, new object[] { archiveFile, targetDirectory, logon.ToDelegate(withLogon.GetParameters()[2].ParameterType) });
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }
            }

            if (TryInvokeAny(projectComposition, "Retrieve", out var result, archiveFile, targetDirectory))
            {
                return result;
            }

            throw new InvalidOperationException("No supported native Retrieve API found on project container.");
        }
    }
}
