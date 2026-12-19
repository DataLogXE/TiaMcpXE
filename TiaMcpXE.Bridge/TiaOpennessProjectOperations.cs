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
    /// Project lifecycle via reflection (Siemens.Engineering) — TIA Openness ch. 5.3
    /// (list, open, save, close). Archive/Retrieve lives in
    /// <see cref="TiaOpennessProjectOperations"/> (ProjectArchiveOperations partial),
    /// compile in the ProjectCompileOperations partial.
    /// </summary>
    internal static partial class TiaOpennessProjectOperations
    {
        public static object ListOpenProjects(Assembly engineeringAssembly, object tiaPortalInstance, Type tiaPortalType)
        {
            var items = new List<object>();
            var index = 0;
            foreach (var entry in EnumerateOpenProjectEntries(tiaPortalInstance, tiaPortalType))
            {
                var name = GetStringProperty(entry.Project, "Name");
                var path = GetFileInfoFullName(entry.Project, "Path");
                items.Add(
                    new
                    {
                        index,
                        name,
                        path,
                        kind = entry.LocalSession != null ? TiaOpennessMultiuserOperations.SessionKind(entry.LocalSession) : "project",
                        upToDate = entry.LocalSession == null ? null : TiaOpennessMultiuserOperations.TryIsUpToDate(entry.LocalSession),
                        unsavedChanges = IsProjectModified(entry.Project)
                    });
                index++;
            }

            return new
            {
                count = index,
                items,
                summary = index == 0 ? "No open projects (0)." : "Open projects: " + index
            };
        }

        private static readonly System.Text.RegularExpressions.Regex MultiuserFileExtension =
            new System.Text.RegularExpressions.Regex(@"^\.(amc|als|amp)\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Multiuser files (local session .als, server project .amp, .amc) are no single-user projects: Projects.Open on
        /// an .amc21 ends TIA V21 Upd. 3 with an uncaught NotSupportedException ("ProjectData -> MultiuserProject cannot be
        /// mapped"). Refused before TIA is called.
        /// </summary>
        internal static void RefuseMultiuserFile(string fullPath)
        {
            var extension = Path.GetExtension(fullPath ?? string.Empty);
            if (!MultiuserFileExtension.IsMatch(extension))
            {
                return;
            }

            throw new TiaMcpException(
                McpErrorCodes.UnsafeTarget,
                "'" + Path.GetFileName(fullPath) + "' is a Multiuser file (" + extension + "), not a single-user project; "
                + "Projects.Open on it ends the TIA process (V21). Nothing was opened.",
                "Open a Multiuser session with TiaMultiuser(sessionOpen) (or the server project view with "
                + "TiaMultiuser(serverProjectOpen)) and pass its session folder; the tools then work on the open session.",
                details: new { path = fullPath, extension });
        }

        public static object OpenProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectFilePath,
            bool useOpenWithUpgrade,
            string user = null,
            string password = null,
            string userType = null)
        {
            var logon = TiaOpennessUmacLogon.Create(user, password, userType);
            var full = TiaMcpPathGuard.EnsureFileExists(projectFilePath, "project");
            RefuseMultiuserFile(full);
            var fileInfo = new FileInfo(full);
            var projects = GetProjectComposition(tiaPortalInstance, tiaPortalType);
            foreach (var openProject in EnumerateProjects(projects))
            {
                if (string.Equals(GetFileInfoFullName(openProject, "Path"), full, StringComparison.OrdinalIgnoreCase))
                {
                    return new { opened = true, path = full, usedUpgrade = false, alreadyOpen = true };
                }
            }

            RequireNoOpenProject(projects, "open " + Path.GetFileName(full));
            var projectsType = projects.GetType();
            if (logon != null)
            {
                // Protected project: Open/OpenWithUpgrade(FileInfo, UmacDelegate).
                var name = useOpenWithUpgrade ? "OpenWithUpgrade" : "Open";
                var withLogon = TiaOpennessUmacLogon.FindUmacOverload(projectsType, name, typeof(FileInfo))
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "ProjectComposition." + name + "(FileInfo, UmacDelegate) is not available.");
                InvokeProjectOpen(withLogon, projects, new object[] { fileInfo, logon.ToDelegate(withLogon.GetParameters()[1].ParameterType) }, logon);
                return new { opened = true, path = full, usedUpgrade = useOpenWithUpgrade, user = user.Trim(), credentialsRequested = logon.Requested };
            }

            if (useOpenWithUpgrade)
            {
                var m = projectsType.GetMethod(
                    "OpenWithUpgrade",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(FileInfo) },
                    null);
                if (m != null)
                {
                    InvokeProjectOpen(m, projects, new object[] { fileInfo }, null);
                    return new { opened = true, path = full, usedUpgrade = true };
                }
            }

            var open = projectsType.GetMethod(
                "Open",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(FileInfo) },
                null);
            if (open == null)
            {
                throw new InvalidOperationException("No Open(FileInfo) on project container.");
            }

            InvokeProjectOpen(open, projects, new object[] { fileInfo }, null);
            return new { opened = true, path = full, usedUpgrade = false };
        }

        /// <summary>
        /// Opens the project; a refusal because of UMAC protection or wrong credentials becomes PERMISSION_DENIED with the
        /// way out (user and password), instead of a bare OPENNESS_ERROR.
        /// </summary>
        private static void InvokeProjectOpen(MethodInfo method, object projects, object[] arguments, TiaOpennessUmacLogon logon)
        {
            try
            {
                method.Invoke(projects, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null && IsProjectAccessRefusal(ex.InnerException.Message))
            {
                throw new TiaMcpException(
                    McpErrorCodes.PermissionDenied,
                    ex.InnerException.Message,
                    logon == null
                        ? "The project is protected (UMAC): pass user and password (userType Global for a UMC user) to TiaProject(open)."
                        : "TIA refused the credentials" + (logon.Requested ? string.Empty : " (it did not ask for them)")
                          + ": check user, password and userType (Project for a project user, Global for a UMC user), and that the "
                          + "user has the function right to open the project.");
            }
        }

        /// <summary>True for TIA messages that refuse opening a protected project for missing or wrong credentials.</summary>
        internal static bool IsProjectAccessRefusal(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return false;
            }

            return new[] { "protected", "not authorized", "authoriz", "password", "authenticat", "log on", "logon", "credential", "geschützt", "Passwort", "Anmeld", "berechtigt" }
                .Any(k => message.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static object CreateProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string targetDirectory,
            string projectName)
        {
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new ArgumentException("args.directory is required.", nameof(targetDirectory));
            }

            if (string.IsNullOrWhiteSpace(projectName))
            {
                throw new ArgumentException("args.name is required.", nameof(projectName));
            }

            var projects = GetProjectComposition(tiaPortalInstance, tiaPortalType);
            RequireNoOpenProject(projects, "create " + projectName.Trim());
            var directoryInfo = new DirectoryInfo(Path.GetFullPath(targetDirectory));
            if (!directoryInfo.Exists)
            {
                directoryInfo.Create();
            }

            var projectsType = projects.GetType();
            var create = projectsType.GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(DirectoryInfo), typeof(string) },
                null);
            if (create == null)
            {
                throw new InvalidOperationException("No Create(DirectoryInfo, string) on project container.");
            }

            var project = create.Invoke(projects, new object[] { directoryInfo, projectName });
            return new
            {
                created = true,
                name = GetStringProperty(project, "Name") ?? projectName,
                path = GetFileInfoFullName(project, "Path")
            };
        }

        public static object SaveProject(object tiaPortalInstance, Type tiaPortalType, string projectPathOrName)
        {
            var prj = ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectPathOrName, out _, out var localSession);

            // Multiuser: MultiuserProject has no Save; the owning LocalSession saves the session. The server project view
            // cannot be saved ("Saving is not supported in the server project"): its changes go to the server with commit.
            if (localSession != null && TiaOpennessMultiuserOperations.SessionKind(localSession) == "serverProject")
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "The server project view cannot be saved; nothing was saved.",
                    "Commit the changes to the server with TiaMultiuser(commit) and a comment, or close with TiaProject(close) and "
                    + "discardChanges true to drop them.");
            }

            var saveTarget = localSession ?? prj;
            var save = saveTarget.GetType().GetMethod("Save", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (save == null)
            {
                throw new InvalidOperationException("Project has no public Save().");
            }

            save.Invoke(saveTarget, null);
            return new
            {
                saved = true,
                path = GetFileInfoFullName(prj, "Path") ?? projectPathOrName
            };
        }

        public static object CloseProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectPathOrName,
            bool save = false,
            bool discardChanges = false)
        {
            // Closing discards unsaved changes: never default the project key.
            if (string.IsNullOrWhiteSpace(projectPathOrName))
            {
                throw new ArgumentException("args.path is required for close (project path, name, or index as in TiaProject(list)).");
            }

            if (save && discardChanges)
            {
                throw new ArgumentException("Pass either save or discardChanges, not both.");
            }

            var prj = ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectPathOrName, out _, out var localSession);

            // Openness closes without asking and drops unsaved changes (20 new blocks lost after documentWrite and
            // close); ProjectBase.IsModified tells whether there are any.
            var modified = IsProjectModified(prj);
            if (localSession != null && TiaOpennessMultiuserOperations.SessionKind(localSession) == "serverProject" && !discardChanges)
            {
                // The server project view cannot be saved; Close drops every change that was not committed, without asking.
                throw new TiaMcpException(
                    McpErrorCodes.ProjectUnsaved,
                    "Project '" + (GetStringProperty(prj, "Name") ?? projectPathOrName.Trim()) + "' is the Multiuser server project view: "
                    + "closing drops every change that was not committed. Nothing was closed.",
                    "Commit with TiaMultiuser(commit) and a comment (it closes the view), or pass discardChanges true to close without commit.",
                    details: new { unsavedChanges = modified, kind = "serverProject" });
            }

            if (modified == true && !save && !discardChanges)
            {
                throw new TiaMcpException(
                    McpErrorCodes.ProjectUnsaved,
                    "Project '" + (GetStringProperty(prj, "Name") ?? projectPathOrName.Trim()) + "' has unsaved changes. Nothing was closed.",
                    "Pass save true to save and close, or discardChanges true to close without saving.",
                    details: new { unsavedChanges = true });
            }

            var saved = false;
            if (modified == true && save)
            {
                SaveProject(tiaPortalInstance, tiaPortalType, projectPathOrName);
                saved = true;
            }

            // Multiuser: LocalSession.Close closes the session without committing to the server.
            var closeTarget = localSession ?? prj;
            var close = closeTarget.GetType().GetMethod("Close", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (close == null)
            {
                throw new InvalidOperationException("Project has no public Close().");
            }

            close.Invoke(closeTarget, null);
            return new
            {
                closed = true,
                key = projectPathOrName ?? "?",
                unsavedChanges = modified,
                saved,
                discardedChanges = modified == true && !saved
            };
        }

        /// <summary>ProjectBase.IsModified; null when the object does not offer it (e.g. a multiuser session).</summary>
        internal static bool? IsProjectModified(object project)
        {
            var property = project?.GetType().GetProperty("IsModified", BindingFlags.Instance | BindingFlags.Public);
            return property?.PropertyType == typeof(bool) ? (bool?)(bool)property.GetValue(project, null) : null;
        }

        /// <summary>
        /// TIA Portal keeps one single-user project open per instance; report the open one with the next tool calls instead
        /// of the Openness error "Another project is already open".
        /// </summary>
        private static void RequireNoOpenProject(object projects, string action)
        {
            var open = EnumerateProjects(projects).Cast<object>().FirstOrDefault();
            if (open == null)
            {
                return;
            }

            var openPath = GetFileInfoFullName(open, "Path") ?? GetStringProperty(open, "Name") ?? "?";
            throw new TiaMcpException(
                McpErrorCodes.AlreadyExists,
                "Cannot " + action + ": project '" + openPath + "' is already open in this TIA Portal instance (one project per instance).",
                "TiaProject(save) and TiaProject(close) with path '" + openPath + "', then retry; or start a second instance "
                + "with TiaInstance(start) and retry there.",
                details: new { openProject = openPath });
        }

        private static object GetProjectComposition(object tiaPortalInstance, Type tiaPortalType)
        {
            var projectsProperty = tiaPortalType.GetProperty("Projects", BindingFlags.Instance | BindingFlags.Public);
            if (projectsProperty == null)
            {
                throw new InvalidOperationException("TiaPortal.Projects not found.");
            }

            return projectsProperty.GetValue(tiaPortalInstance, null);
        }

        private static IEnumerable EnumerateProjects(object projectComposition)
        {
            if (projectComposition is IEnumerable e)
            {
                foreach (var p in e)
                {
                    yield return p;
                }
            }
        }

        /// <summary>An open project: single-user <c>Project</c> or the <c>MultiuserProject</c> of a <c>LocalSession</c>.</summary>
        private sealed class OpenProjectEntry
        {
            public object Project;
            public object LocalSession;
        }

        /// <summary>
        /// Enumerates <c>TiaPortal.Projects</c> followed by the projects of <c>TiaPortal.LocalSessions</c>
        /// (Multiuser Engineering local sessions, <c>LocalSession.Project</c>); list indexes follow this order.
        /// </summary>
        private static List<OpenProjectEntry> EnumerateOpenProjectEntries(object tiaPortalInstance, Type tiaPortalType)
        {
            var entries = new List<OpenProjectEntry>();
            foreach (var p in EnumerateProjects(GetProjectComposition(tiaPortalInstance, tiaPortalType)))
            {
                entries.Add(new OpenProjectEntry { Project = p });
            }

            var localSessionsProperty = tiaPortalType.GetProperty("LocalSessions", BindingFlags.Instance | BindingFlags.Public);
            if (localSessionsProperty?.GetValue(tiaPortalInstance, null) is IEnumerable localSessions)
            {
                foreach (var session in localSessions)
                {
                    var projectProperty = session?.GetType().GetProperty("Project", BindingFlags.Instance | BindingFlags.Public);
                    var project = projectProperty?.GetValue(session, null);
                    if (project != null)
                    {
                        entries.Add(new OpenProjectEntry { Project = project, LocalSession = session });
                    }
                }
            }

            return entries;
        }

        internal static string GetStringProperty(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            return p?.GetValue(o, null) as string;
        }

        private static string GetFileInfoFullName(object o, string property)
        {
            if (o == null)
            {
                return null;
            }

            var p = o.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public);
            var v = p?.GetValue(o, null);
            if (v is FileInfo fi)
            {
                return fi.FullName;
            }

            return v is string s ? s : v?.ToString();
        }

        internal static object ResolveOpenProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            out int matchIndex)
        {
            return ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out matchIndex, out _);
        }

        /// <summary>
        /// Resolves an open project by path, name, or list index; <paramref name="localSession"/> is the owning
        /// Multiuser <c>LocalSession</c> when the match is a local session project, otherwise null.
        /// </summary>
        internal static object ResolveOpenProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            out int matchIndex,
            out object localSession)
        {
            matchIndex = -1;
            localSession = null;
            if (string.IsNullOrWhiteSpace(projectKey))
            {
                return ResolveSingleOpenProject(tiaPortalInstance, tiaPortalType, out matchIndex, out localSession);
            }

            var projectKeyTrim = projectKey.Trim();
            TiaMcpPathGuard.EnsureOpenKeyFileExistsIfPathLike(projectKeyTrim, "project");
            var wantPath = TiaMcpPathGuard.TryGetFullPathIfFileExists(projectKeyTrim);
            if (wantPath == null)
            {
                var dir = projectKeyTrim.Trim();
                if (Path.IsPathRooted(dir) && (File.Exists(dir) || Directory.Exists(dir)))
                {
                    wantPath = Path.GetFullPath(dir);
                }
            }
            else
            {
                wantPath = Path.GetFullPath(wantPath);
            }

            var collected = EnumerateOpenProjectEntries(tiaPortalInstance, tiaPortalType);
            for (var i = 0; i < collected.Count; i++)
            {
                var project = collected[i].Project;
                var path = GetFileInfoFullName(project, "Path");
                var n = GetStringProperty(project, "Name");
                if ((wantPath != null && path != null
                        && string.Equals(
                            Path.GetFullPath(path),
                            wantPath,
                            StringComparison.OrdinalIgnoreCase))
                    || (n != null && n.Equals(projectKeyTrim, StringComparison.OrdinalIgnoreCase))
                    || i.ToString() == projectKeyTrim)
                {
                    matchIndex = i;
                    localSession = collected[i].LocalSession;
                    return project;
                }
            }

            // No fallback to a single open project for a non-matching key: omit path to use the only open project.
            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "No open project matches path/name/index: " + projectKey,
                "TiaProject(list) shows the open projects and their index.",
                null,
                new { openProjects = DescribeOpenProjects(collected) });
        }

        /// <summary>
        /// Default project key: the only open project (recorded as defaulted <c>path</c>); none or several open
        /// projects are reported with a dedicated error code.
        /// </summary>
        private static object ResolveSingleOpenProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            out int matchIndex,
            out object localSession)
        {
            var collected = EnumerateOpenProjectEntries(tiaPortalInstance, tiaPortalType);
            if (collected.Count == 1)
            {
                matchIndex = 0;
                localSession = collected[0].LocalSession;
                TiaMcpCallContext.RecordDefault("path", GetStringProperty(collected[0].Project, "Name"));
                return collected[0].Project;
            }

            if (collected.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NoOpenProject,
                    "No open project in the attached TIA Portal session; set args.path or open a project first.");
            }

            throw new TiaMcpException(
                McpErrorCodes.AmbiguousProject,
                "Set args.path: " + collected.Count + " projects are open ("
                + string.Join(", ", collected.Select((e, i) => i + ": " + GetStringProperty(e.Project, "Name"))) + ").",
                null,
                null,
                new { openProjects = DescribeOpenProjects(collected) });
        }

        private static object[] DescribeOpenProjects(List<OpenProjectEntry> entries)
        {
            return entries
                .Select((e, i) => (object)new
                {
                    index = i,
                    name = GetStringProperty(e.Project, "Name"),
                    path = GetFileInfoFullName(e.Project, "Path")
                })
                .ToArray();
        }

        internal static bool TryInvokeAny(object target, string methodName, out object result, params object[] args)
        {
            return TryInvokeAnyCore(target, methodName, out result, rethrow: true, out _, args);
        }

        /// <summary>
        /// Like <see cref="TryInvokeAny"/>, but never throws: Openness <c>DeviceComposition.CreateWithItem</c>
        /// can throw for an invalid type string; we must try the next candidate (e.g. catalog <c>DeviceType</c> object).
        /// </summary>
        internal static bool TryInvokeAnyCatching(
            object target,
            string methodName,
            out object result,
            out string error,
            params object[] args)
        {
            return TryInvokeAnyCore(target, methodName, out result, rethrow: false, out error, args);
        }

        private static bool TryInvokeAnyCore(
            object target,
            string methodName,
            out object result,
            bool rethrow,
            out string error,
            params object[] args)
        {
            result = null;
            error = null;
            if (target == null || string.IsNullOrWhiteSpace(methodName))
            {
                return false;
            }

            var methods = target
                .GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => string.Equals(m.Name, methodName, StringComparison.OrdinalIgnoreCase));

            foreach (var method in methods)
            {
                var parameters = method.GetParameters();
                if (parameters.Length != args.Length)
                {
                    continue;
                }

                if (!CanAssignArguments(parameters, args))
                {
                    continue;
                }

                try
                {
                    result = method.Invoke(target, args);
                    return true;
                }
                catch (TargetInvocationException ex) when (!rethrow)
                {
                    error = ex.InnerException?.Message ?? ex.Message;
                }
            }

            return false;
        }

        private static bool CanAssignArguments(ParameterInfo[] parameters, object[] args)
        {
            for (var i = 0; i < parameters.Length; i++)
            {
                var argument = args[i];
                var parameterType = parameters[i].ParameterType;
                if (argument == null)
                {
                    if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) == null)
                    {
                        return false;
                    }

                    continue;
                }

                if (!parameterType.IsInstanceOfType(argument))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Creates a user group via Openness <c>Composition.Create(string)</c> overloads.</summary>
        internal static bool TryCreateGroupInComposition(object composition, string name, out object newGroup, out string hint)
        {
            newGroup = null;
            hint = string.Empty;
            if (composition == null)
            {
                return false;
            }

            if (TryInvokeAny(composition, "Create", out newGroup, name))
            {
                hint = "Create(string)";
                return newGroup != null;
            }

            if (TryInvokeAny(composition, "Create", out newGroup, name, name))
            {
                hint = "Create(string,string)";
                return newGroup != null;
            }

            return false;
        }

        /// <summary>Deletes an Openness object via parameterless <c>Delete</c> or <c>Delete(bool)</c>.</summary>
        internal static bool TryDeleteObject(object o, out string hint)
        {
            hint = string.Empty;
            if (o == null)
            {
                return false;
            }

            if (TryInvokeAny(o, "Delete", out _, Array.Empty<object>()))
            {
                hint = "Delete()";
                return true;
            }

            if (TryInvokeAny(o, "Delete", out _, true))
            {
                hint = "Delete(bool)";
                return true;
            }

            return false;
        }

        /// <summary>Renames an Openness object when <c>Name</c>, <c>set_Name</c>, or <c>Rename</c> is available.</summary>
        internal static bool TryRenameEngineeringObject(object obj, string newName, out string error)
        {
            error = null;
            if (obj == null)
            {
                error = "Target object is null.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(newName))
            {
                error = "newName is empty.";
                return false;
            }

            var trimmed = newName.Trim();
            var nameProp = obj.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
            if (nameProp != null && nameProp.CanWrite)
            {
                try
                {
                    nameProp.SetValue(obj, trimmed, null);
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }

            if (TryInvokeAnyCatching(obj, "set_Name", out _, out var e1, trimmed))
            {
                return true;
            }

            if (TryInvokeAnyCatching(obj, "Rename", out _, out var e2, trimmed))
            {
                return true;
            }

            // IEngineeringObject.SetAttribute: dynamic attributes can be writable although the CLR property has no setter.
            if (TryInvokeAnyCatching(obj, "SetAttribute", out _, out var e3, "Name", trimmed))
            {
                return true;
            }

            error = !string.IsNullOrEmpty(e3)
                ? e3
                : !string.IsNullOrEmpty(e2)
                    ? e2
                    : (!string.IsNullOrEmpty(e1) ? e1 : "Name is not writable; set_Name/Rename/SetAttribute did not succeed.");
            return false;
        }
    }
}
