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
    /// Multiuser Engineering of TIA Portal Openness (namespace Siemens.Engineering.Multiuser): project server connections
    /// (TiaPortal.ProjectServers), server groups and server projects, local sessions (CreateLocalSession, GetLocalSessions,
    /// DeleteLocalSessionFromServer, LocalSessions.Open and OpenServerProject), the lock state of a server project, markings
    /// (MarkingService) and CloseAndCommit. Everything is late-bound: the types live in Siemens.Engineering.dll (V19, V20)
    /// and Siemens.Engineering.Base.dll (V21); V19 has no server groups and no MarkObjects, UnmarkObjects or IsMarkable.
    /// </summary>
    public static partial class TiaOpennessMultiuserOperations
    {
        public const string MethodPrefix = "tia.multiuser.";

        /// <summary>Uniform notice of every write in a Multiuser local session.</summary>
        public const string LocalSessionWriteNotice =
            "Multiuser local session: TIA marks the changed objects for you; check them in to the server in TIA Portal "
            + "(Openness has no check-in for local sessions) after review.";

        public static object Dispatch(string method, StringLookupArgs args, object portal, Type portalType)
        {
            switch (method)
            {
                case "tia.multiuser.server.list":
                    return ListServers(portal, portalType);
                case "tia.multiuser.server.create":
                    return CreateServer(portal, portalType, Required(args.Get("alias", null), "alias"), Required(args.Get("host", null), "host"),
                        args.Get("port", null), args.Get("protocol", null));
                case "tia.multiuser.server.set":
                    return SetServer(portal, portalType, Required(args.Get("server", null), "server"), args.Get("host", null),
                        args.Get("port", null), args.Get("protocol", null));
                case "tia.multiuser.server.delete":
                    return DeleteServer(portal, portalType, Required(args.Get("server", null), "server"));
                case "tia.multiuser.group.list":
                    return ListGroups(portal, portalType, Required(args.Get("server", null), "server"));
                case "tia.multiuser.project.list":
                    return ListServerProjects(portal, portalType, Required(args.Get("server", null), "server"), args.Get("group", null));
                case "tia.multiuser.project.add":
                    return AddProjectToServer(portal, portalType, Required(args.Get("server", null), "server"), args.Get("group", null),
                        Required(args.Get("projectFile", null), "projectFile"));
                case "tia.multiuser.lock.get":
                    return GetLockState(portal, portalType, Required(args.Get("server", null), "server"),
                        Required(args.Get("serverProject", null), "serverProject"));
                case "tia.multiuser.session.list":
                    return ListSessions(portal, portalType, Required(args.Get("server", null), "server"),
                        Required(args.Get("serverProject", null), "serverProject"));
                case "tia.multiuser.session.create":
                    return CreateSession(portal, portalType, Required(args.Get("server", null), "server"),
                        Required(args.Get("serverProject", null), "serverProject"), Required(args.Get("name", null), "name"),
                        Required(args.Get("directory", null), "directory"), args.Get("mode", null));
                case "tia.multiuser.session.delete":
                    return DeleteSession(portal, portalType, Required(args.Get("server", null), "server"),
                        Required(args.Get("serverProject", null), "serverProject"), Required(args.Get("session", null), "session"),
                        MultiuserSessionFolder.ParseDecision(args.Get("deleteLocalFolder", null)));
                case "tia.multiuser.session.open":
                    return OpenSession(portal, portalType, Required(args.Get("session", null), "session"), serverProjectView: false);
                case "tia.multiuser.server_project.open":
                    return OpenSession(portal, portalType, Required(args.Get("session", null), "session"), serverProjectView: true);
                case "tia.multiuser.session.state":
                    return GetSessionState(portal, portalType, args.Get("path", null));
                case "tia.multiuser.marking.list":
                    return ListMarkings(portal, portalType, args.Get("path", null), args.AsBool("conflictsOnly", false));
                case "tia.multiuser.marking.state":
                    return GetMarkStates(portal, portalType, args.Get("path", null), MultiuserObjectSelector.Parse(args));
                case "tia.multiuser.marking.mark":
                    return ChangeMarkings(portal, portalType, args.Get("path", null), MultiuserObjectSelector.Parse(args), mark: true);
                case "tia.multiuser.marking.unmark":
                    return ChangeMarkings(portal, portalType, args.Get("path", null), MultiuserObjectSelector.Parse(args), mark: false);
                case "tia.multiuser.commit":
                    return Commit(portal, portalType, args.Get("path", null), args.Get("comment", null), args.AsBool("deleteSession", false),
                        MultiuserSessionFolder.ParseDecision(args.Get("deleteLocalFolder", null)));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown Multiuser method: " + method + ".");
            }
        }

        // ----- server connections -----------------------------------------------------------------------------------

        private static object ListServers(object portal, Type portalType)
        {
            var servers = Enumerate(ProjectServers(portal, portalType)).Select(DescribeServer).ToList();
            return new
            {
                count = servers.Count,
                servers,
                note = servers.Count == 0
                    ? "No project server connection; create one with TiaMultiuser(serverCreate)."
                    : "Connections and logins are stored per TIA Portal version; log in to a server once in the TIA Portal user "
                      + "interface of this version before reading it."
            };
        }

        private static object CreateServer(object portal, Type portalType, string alias, string host, string portText, string protocolText)
        {
            alias = alias.Trim();
            var address = MultiuserServerAddress.Parse(host);
            var port = ParsePort(portText) ?? address.Port ?? 8735;
            var protocol = ParseProtocol(protocolText, address.Scheme);
            var composition = ProjectServers(portal, portalType);
            var clash = Enumerate(composition).FirstOrDefault(s =>
                string.Equals(StringProperty(s, "ServerName"), alias, StringComparison.OrdinalIgnoreCase)
                || (MultiuserServerAddress.Parse(StringProperty(s, "Host")).SameHost(address.Host) && IntProperty(s, "Port") == port));
            if (clash != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists,
                    "A project server connection with this alias or address already exists: " + StringProperty(clash, "ServerName") + ".",
                    "TiaMultiuser(serverList) shows the connections; change one with TiaMultiuser(serverSet).");
            }

            var create = composition.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Length == 4)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "ProjectServerComposition.Create is not available in this Openness version.");
            var protocolValue = Enum.Parse(create.GetParameters()[1].ParameterType, protocol, true);
            var server = Call(() => InvokeMethod(create, composition, alias, protocolValue, address.Host, port), "Create project server connection " + alias);
            return new { created = true, server = DescribeServer(server) };
        }

        private static object SetServer(object portal, Type portalType, string serverKey, string host, string portText, string protocolText)
        {
            if (string.IsNullOrWhiteSpace(host) && string.IsNullOrWhiteSpace(portText) && string.IsNullOrWhiteSpace(protocolText))
            {
                throw new ArgumentException("Pass at least one of host, port or protocol.");
            }

            var server = ResolveServer(portal, portalType, serverKey);
            RefuseLocalServerChange(server, "change");
            var alias = StringProperty(server, "ServerName");
            var oldPort = IntProperty(server, "Port");
            var changed = new List<string>();

            // SetProtocol resets the port to the protocol's default (live V21: Http -> 80), so the protocol goes first.
            if (!string.IsNullOrWhiteSpace(protocolText))
            {
                var method = server.GetType().GetMethod("SetProtocol", BindingFlags.Instance | BindingFlags.Public)
                    ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "ProjectServer.SetProtocol is not available in this Openness version.");
                var value = Enum.Parse(method.GetParameters()[0].ParameterType, ParseProtocol(protocolText, null), true);
                Call(() => InvokeMethod(method, server, value), "SetProtocol");
                changed.Add("protocol");
            }

            if (!string.IsNullOrWhiteSpace(host))
            {
                var address = MultiuserServerAddress.Parse(host);
                Call(() => Invoke(server, "SetHostName", address.Host), "SetHostName");
                changed.Add("host");
            }

            if (!string.IsNullOrWhiteSpace(portText))
            {
                var port = ParsePort(portText).Value;
                Call(() => Invoke(server, "SetPort", port), "SetPort");
                changed.Add("port");
            }

            // The changed object still reports the old values: read the connection again.
            object Reread() => Enumerate(ProjectServers(portal, portalType))
                .FirstOrDefault(s => string.Equals(StringProperty(s, "ServerName"), alias, StringComparison.OrdinalIgnoreCase)) ?? server;
            var updated = Reread();

            // SetHostName and SetProtocol put the port back to the protocol's default (live V21: 80); keep the old port
            // unless a new one was given.
            if (string.IsNullOrWhiteSpace(portText) && IntProperty(updated, "Port") != oldPort)
            {
                Call(() => Invoke(updated, "SetPort", oldPort), "SetPort");
                updated = Reread();
            }

            return new { updated = true, changed, server = DescribeServer(updated) };
        }

        private static object DeleteServer(object portal, Type portalType, string serverKey)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            RefuseLocalServerChange(server, "delete");
            var described = DescribeServer(server);
            Call(() => Invoke(server, "DeleteConnection"), "DeleteConnection");
            return new
            {
                deleted = true,
                server = described,
                note = "Only the connection of this TIA Portal version was removed; server projects and sessions on the server are unchanged."
            };
        }

        // ----- groups and server projects ---------------------------------------------------------------------------

        private static object ListGroups(object portal, Type portalType, string serverKey)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            AllowedProjectServers.Refuse(DescribeAddress(server), "Listing the server groups", ProjectServerAccess.Read);
            if (server.GetType().GetMethod("GetProjectServerGroups", BindingFlags.Instance | BindingFlags.Public) == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    "Project server groups need TIA Portal V20 or newer (ProjectServer.GetProjectServerGroups).",
                    "Use TiaMultiuser(projectList) without group.");
            }

            var groups = Call(() => Enumerate(Invoke(server, "GetProjectServerGroups")).ToList(), "GetProjectServerGroups");
            var items = groups.Select(g => new
            {
                name = StringProperty(g, "Name"),
                serverProjects = Call(() => Enumerate(Invoke(g, "GetServerProjects")).Select(p => StringProperty(p, "ProjectName")).ToArray(), "GetServerProjects")
            }).ToList();
            return new { server = StringProperty(server, "ServerName"), count = items.Count, groups = items };
        }

        private static object ListServerProjects(object portal, Type portalType, string serverKey, string groupName)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            AllowedProjectServers.Refuse(DescribeAddress(server), "Listing the server projects", ProjectServerAccess.Read);
            var owner = string.IsNullOrWhiteSpace(groupName) ? server : ResolveGroup(server, groupName);
            var projects = Call(() => Enumerate(Invoke(owner, "GetServerProjects")).ToList(), "GetServerProjects");
            var items = projects.Select(p => new
            {
                name = StringProperty(p, "ProjectName"),
                serverAlias = StringProperty(p, "ServerAlias")
            }).ToList();
            return new
            {
                server = StringProperty(server, "ServerName"),
                group = string.IsNullOrWhiteSpace(groupName) ? null : groupName.Trim(),
                count = items.Count,
                serverProjects = items
            };
        }

        private static object AddProjectToServer(object portal, Type portalType, string serverKey, string groupName, string projectFile)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            AllowedProjectServers.Refuse(DescribeAddress(server), "Adding a project to the server");
            var full = Path.GetFullPath(projectFile.Trim());
            if (!File.Exists(full))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Project file not found: " + full + ".", "Pass the .ap* file of a closed single-user project.");
            }

            if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetExtension(full), @"^\.ap\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                throw new ArgumentException("projectFile must be the .ap* file of a single-user project, not " + Path.GetExtension(full) + ".");
            }

            RefuseOpenProjectFile(portal, portalType, full);
            var owner = string.IsNullOrWhiteSpace(groupName) ? server : ResolveGroup(server, groupName);
            var name = Path.GetFileNameWithoutExtension(full);
            var existing = Call(() => Enumerate(Invoke(server, "GetServerProjects")).Select(p => StringProperty(p, "ProjectName")).ToList(), "GetServerProjects");
            if (existing.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "The server already has a project named " + name + ".",
                    "Rename the local project or work with the server project through TiaMultiuser(sessionCreate).");
            }

            Call(() => Invoke(owner, "AddProjectToServer", new FileInfo(full)), "AddProjectToServer");
            return new
            {
                added = true,
                server = StringProperty(server, "ServerName"),
                group = string.IsNullOrWhiteSpace(groupName) ? null : groupName.Trim(),
                serverProject = name,
                note = "The local project file is unchanged. Openness cannot delete server projects; do that on the project server."
            };
        }

        // ----- lock state and sessions ------------------------------------------------------------------------------

        private static object GetLockState(object portal, Type portalType, string serverKey, string projectName)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            AllowedProjectServers.Refuse(DescribeAddress(server), "Reading the lock state", ProjectServerAccess.Read);
            var info = ResolveServerProject(server, projectName);
            return DescribeLock(server, info);
        }

        private static object ListSessions(object portal, Type portalType, string serverKey, string projectName)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            AllowedProjectServers.Refuse(DescribeAddress(server), "Listing the sessions", ProjectServerAccess.Read);
            var info = ResolveServerProject(server, projectName);
            var sessions = Call(() => Enumerate(Invoke(server, "GetLocalSessions", info)).Select(DescribeSessionInfo).ToList(), "GetLocalSessions");
            return new
            {
                server = StringProperty(server, "ServerName"),
                serverProject = StringProperty(info, "ProjectName"),
                count = sessions.Count,
                sessions,
                note = "GetLocalSessions lists the local sessions of this Windows user on this server project."
            };
        }

        private static object CreateSession(
            object portal, Type portalType, string serverKey, string projectName, string sessionName, string directory, string modeText)
        {
            var server = ResolveServer(portal, portalType, serverKey);
            // A Multiuser session only fetches the server project for the user (Read); an exclusive one locks it for everyone (Write).
            var exclusive = ParseMode(modeText) == "Exclusive";
            AllowedProjectServers.Refuse(DescribeAddress(server), exclusive ? "Creating an exclusive session" : "Creating a local session",
                exclusive ? ProjectServerAccess.Write : ProjectServerAccess.Read);
            var info = ResolveServerProject(server, projectName);
            sessionName = sessionName.Trim();
            if (sessionName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException("name must be a valid folder name.");
            }

            var dir = Path.GetFullPath(directory.Trim());
            if (!Directory.Exists(dir))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "directory does not exist: " + dir + ".",
                    "Create the folder first; the session is written to <directory>\\<name>.");
            }

            var target = Path.Combine(dir, sessionName);
            if (Directory.Exists(target) || File.Exists(target))
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "The session folder already exists: " + target + ".", "Pick another name or folder.");
            }

            // The deepest files of a session sit about 120 characters below the session folder (LS\System\...).
            const int MaxSessionFolderLength = 120;
            if (target.Length > MaxSessionFolderLength)
            {
                throw new ArgumentException("The session folder path is " + target.Length + " characters long; keep <directory>\\<name> at most "
                    + MaxSessionFolderLength + " characters, because TIA Portal stores deep paths below it.");
            }

            var create = server.GetType().GetMethod("CreateLocalSession", BindingFlags.Instance | BindingFlags.Public)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "ProjectServer.CreateLocalSession is not available.");
            var mode = ParseMode(modeText);
            var modeValue = Enum.Parse(create.GetParameters()[3].ParameterType, mode, true);
            var created = Call(() => InvokeMethod(create, server, info, sessionName, new DirectoryInfo(dir), modeValue), "CreateLocalSession");
            var result = DescribeSessionInfo(created);
            return new
            {
                created = true,
                mode,
                server = StringProperty(server, "ServerName"),
                serverProject = StringProperty(info, "ProjectName"),
                session = result,
                lockState = mode == "Exclusive" ? DescribeLock(server, info) : null,
                next = mode == "Exclusive"
                    ? "TiaMultiuser(sessionOpen) with session " + SessionFolderOf(created) + "; commit with TiaMultiuser(commit)."
                    : "TiaMultiuser(sessionOpen) with session " + SessionFolderOf(created) + "; check in from TIA Portal."
            };
        }

        private static object DeleteSession(
            object portal, Type portalType, string serverKey, string projectName, string sessionKey, bool? deleteLocalFolder)
        {
            const string Operation = "Deleting a local session";
            var server = ResolveServer(portal, portalType, serverKey);
            var address = DescribeAddress(server);

            // Removing a session deletes no data on the server: a Multiuser session needs what creating it needs (Read), an
            // exclusive one (or one whose mode is unknown) Write, because it releases the lock of the server project.
            AllowedProjectServers.Refuse(address, Operation, ProjectServerAccess.Read);
            var info = ResolveServerProject(server, projectName);
            var sessions = Call(() => Enumerate(Invoke(server, "GetLocalSessions", info)).ToList(), "GetLocalSessions");
            var session = ResolveSessionInfo(sessions, sessionKey);
            var folder = SessionFolderOf(session);
            var sessionFile = folder == null ? null : MultiuserSessionFile.Read(folder);
            if (sessionFile == null || sessionFile.IsExclusive)
            {
                AllowedProjectServers.Refuse(address, sessionFile == null ? Operation + " of unknown mode" : "Deleting an exclusive session",
                    ProjectServerAccess.Write);
            }

            RefuseOpenSession(portal, portalType, folder);
            var existsLocally = folder != null && Directory.Exists(folder);
            if (existsLocally && deleteLocalFolder == null)
            {
                throw MultiuserSessionFolder.DecisionRequired("TiaMultiuser(sessionDelete)", folder, sessionFile?.IsExclusive == true);
            }

            var deleteFolder = existsLocally && deleteLocalFolder == true;
            if (deleteFolder)
            {
                MultiuserSessionFolder.Validate(folder, IntProperty(session, "SessionId"));
            }

            var described = DescribeSessionInfo(session);
            Call(() => Invoke(server, "DeleteLocalSessionFromServer", info, session), "DeleteLocalSessionFromServer");
            var lockState = DescribeLock(server, info);
            if (!existsLocally)
            {
                return new
                {
                    deleted = true,
                    session = described,
                    localFolderDeleted = false,
                    localFolder = folder,
                    lockState,
                    note = "The session was removed from the server; it had no local folder."
                };
            }

            if (!deleteFolder)
            {
                return new
                {
                    deleted = true,
                    session = described,
                    localFolderDeleted = false,
                    localFolder = folder,
                    lockState,
                    note = "The session was removed from the server; the local folder was kept as requested. " + MultiuserSessionFolder.OrphanNotice
                };
            }

            var removed = MultiuserSessionFolder.Delete(folder);
            if (removed.Warning != null)
            {
                TiaMcpCallContext.AddNotice(removed.Warning);
            }

            return new
            {
                deleted = true,
                session = described,
                localFolderDeleted = removed.Deleted,
                localFolder = folder,
                freedBytes = removed.FreedBytes,
                lockState,
                warning = removed.Warning
            };
        }

        /// <summary>Refuses a session that is open in this or in another TIA Portal instance of this version.</summary>
        private static void RefuseOpenSession(object portal, Type portalType, string folder)
        {
            if (IsSessionOpen(portal, portalType, folder))
            {
                throw new TiaMcpException(McpErrorCodes.ProjectInUse, "The session " + folder + " is open in this TIA Portal instance; nothing was changed.",
                    "Close it first with TiaProject(close).");
            }

            var other = ProcessWithSessionOpen(portalType, folder);
            if (other != null)
            {
                throw new TiaMcpException(McpErrorCodes.ProjectInUse,
                    "The session " + folder + " is open in TIA Portal process " + other.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "; nothing was changed.",
                    "Close it in that instance first (TiaInstance(list) shows the instances).");
            }
        }

        /// <summary>Id of a TIA Portal process (TiaPortal.GetProcesses) whose open project lies in the session folder, or null.</summary>
        private static int? ProcessWithSessionOpen(Type portalType, string folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return null;
            }

            var prefix = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            var getProcesses = portalType.GetMethod("GetProcesses", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            var processes = getProcesses == null ? null : TryCall(() => getProcesses.Invoke(null, null) as IEnumerable);
            foreach (var process in processes ?? new object[0])
            {
                var path = TryCall(() => (TryProperty(process, "ProjectPath") as FileInfo)?.FullName);
                if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return TryCall(() => (int?)IntProperty(process, "Id"));
                }
            }

            return null;
        }

        private static object OpenSession(object portal, Type portalType, string sessionKey, bool serverProjectView)
        {
            var folder = NormalizeSessionFolder(sessionKey);
            var address = MultiuserSessionFile.Read(folder);
            if (serverProjectView)
            {
                var server = TryResolveServerByAlias(portal, portalType, address?.ServerAlias);
                AllowedProjectServers.Refuse(server == null ? address?.ServerAlias : DescribeAddress(server), "Opening the server project");
            }

            RequireNothingOpen(portal, portalType, folder);
            var sessions = PortalProperty(portal, portalType, "LocalSessions");
            var session = Call(
                () => Invoke(sessions, serverProjectView ? "OpenServerProject" : "Open", new FileInfo(folder)),
                serverProjectView ? "OpenServerProject" : "Open session");
            var state = DescribeOpenSession(session);
            return new
            {
                opened = true,
                session = state,
                next = serverProjectView
                    ? "Change the server project with the other tools, then TiaMultiuser(commit) with a comment; TiaProject(save) is not "
                      + "possible in the server project view."
                    : IsExclusive(address)
                        ? "Change the project, TiaProject(save), then TiaMultiuser(commit) with a comment."
                        : "Mark objects with TiaMultiuser(mark), change them, TiaProject(save); check in from TIA Portal."
            };
        }

        // ----- open session: state, markings, commit ----------------------------------------------------------------

        private static object GetSessionState(object portal, Type portalType, string projectKey)
        {
            var session = ResolveOpenSession(portal, portalType, projectKey);
            return DescribeOpenSession(session);
        }

        private static object ListMarkings(object portal, Type portalType, string projectKey, bool conflictsOnly)
        {
            var session = ResolveOpenSession(portal, portalType, projectKey);
            AllowedProjectServers.Refuse(SessionServerAddress(portal, portalType, session), "Reading the markings", ProjectServerAccess.Read);
            var markings = Call(() => Invoke(Property(session, "MarkingService"), "GetMarkings"), "GetMarkings");
            var all = Enumerate(Property(markings, "AllMarkings")).Select(DescribeMarking).ToList();
            var conflicted = Enumerate(Property(markings, "ConflictedMarkings")).Select(DescribeMarking).ToList();
            return new
            {
                project = StringProperty(Property(session, "Project"), "Name"),
                count = conflictsOnly ? conflicted.Count : all.Count,
                conflictCount = conflicted.Count,
                markings = conflictsOnly ? null : all,
                conflicts = conflicted
            };
        }

        private static object GetMarkStates(object portal, Type portalType, string projectKey, IReadOnlyList<MultiuserObjectSelector> selectors)
        {
            var session = ResolveOpenSession(portal, portalType, projectKey);
            AllowedProjectServers.Refuse(SessionServerAddress(portal, portalType, session), "Reading the mark state", ProjectServerAccess.Read);
            var service = Property(session, "MarkingService");
            var items = new List<object>();
            foreach (var selector in selectors)
            {
                var target = selector.Resolve(portal, portalType, projectKey);
                var info = Call(() => Invoke(service, "GetMarkStateInfo", target), "GetMarkStateInfo");
                items.Add(new
                {
                    @object = selector.Describe(),
                    isMarkable = TryProperty(info, "IsMarkable") as bool?,
                    markState = TryProperty(info, "MarkState")?.ToString()
                });
            }

            return new { count = items.Count, items };
        }

        private static object ChangeMarkings(object portal, Type portalType, string projectKey, IReadOnlyList<MultiuserObjectSelector> selectors, bool mark)
        {
            var session = ResolveOpenSession(portal, portalType, projectKey);
            var kind = SessionKind(session);
            if (kind != "localSession")
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                    "Markings are used in a Multiuser local session; this is " + KindLabel(kind) + ".",
                    kind == "exclusiveSession" ? "An exclusive session locks the whole server project: change objects without marking." : "Use TiaMultiuser(commit) to commit the server project.");
            }

            // TIA reports markings to the server at once, so other users see them: a change on the server.
            AllowedProjectServers.Refuse(SessionServerAddress(portal, portalType, session), mark ? "Marking objects" : "Unmarking objects");

            var service = Property(session, "MarkingService");
            var methodName = mark ? "MarkObjects" : "UnmarkObjects";
            if (service.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public) == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    "MarkingService." + methodName + " needs TIA Portal V20 or newer; in V19 mark the objects in TIA Portal.",
                    "TIA marks objects you change in a local session automatically.");
            }

            var accepted = new List<object>();
            var acceptedNames = new List<string>();
            var refused = new List<object>();
            foreach (var selector in selectors)
            {
                object target;
                try
                {
                    target = selector.Resolve(portal, portalType, projectKey);
                }
                catch (TiaMcpException ex)
                {
                    refused.Add(new { @object = selector.Describe(), reason = ex.Message });
                    continue;
                }

                var markable = IsMarkable(service, target);
                if (markable == false)
                {
                    refused.Add(new
                    {
                        @object = selector.Describe(),
                        reason = "not markable (TIA marks blocks, PLC data types and single PLC tags; tag tables, folders, PLC software "
                                 + "and devices are not markable)"
                    });
                    continue;
                }

                accepted.Add(target);
                acceptedNames.Add(selector.Describe());
            }

            if (accepted.Count > 0)
            {
                var list = CreateEngineeringObjectList(service, methodName, accepted);
                Call(() => Invoke(service, methodName, list), methodName);
            }

            var upToDate = TryCall(() => (bool?)Invoke(session, "IsUptoDate"));
            if (upToDate == false)
            {
                TiaMcpCallContext.AddNotice("The local session is not up to date with the server project; update it in TIA Portal before you "
                    + "change marked objects.");
            }

            return new
            {
                marked = mark ? acceptedNames : null,
                unmarked = mark ? null : acceptedNames,
                refused,
                upToDate,
                note = refused.Count == 0 ? null : "The refused objects were left unchanged; the others were " + (mark ? "marked." : "unmarked.")
            };
        }

        private static object Commit(object portal, Type portalType, string projectKey, string comment, bool deleteSession, bool? deleteLocalFolder)
        {
            if (string.IsNullOrWhiteSpace(comment))
            {
                throw new ArgumentException("args.comment is required: it is the commit comment on the project server.");
            }

            var session = ResolveOpenSession(portal, portalType, projectKey);
            var kind = SessionKind(session);
            var folder = SessionFolderOfOpen(session);
            var address = folder == null ? null : MultiuserSessionFile.Read(folder);
            if (kind == "localSession")
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                    "A Multiuser local session cannot be checked in through Openness (CloseAndCommit needs the server project).",
                    "Save with TiaProject(save) and check in from TIA Portal; or open the server project view with "
                    + "TiaMultiuser(serverProjectOpen) and commit there.");
            }

            var server = TryResolveServerByAlias(portal, portalType, address?.ServerAlias);
            AllowedProjectServers.Refuse(server == null ? address?.ServerAlias : DescribeAddress(server), "Commit");
            var upToDate = TryCall(() => (bool?)Invoke(session, "IsUptoDate"));
            if (upToDate == false)
            {
                throw new TiaMcpException(McpErrorCodes.MultiuserSessionOutdated,
                    "The session is not up to date with the server project; nothing was committed.",
                    "Update the session in TIA Portal (or close it and open the server project again), then commit.");
            }

            var conflicts = TryCall(() => Enumerate(Property(Invoke(Property(session, "MarkingService"), "GetMarkings"), "ConflictedMarkings")).Count());
            if (conflicts > 0)
            {
                throw new TiaMcpException(McpErrorCodes.MultiuserProjectLocked,
                    conflicts + " marked object(s) conflict with markings of other users; nothing was committed.",
                    "TiaMultiuser(markingList) with conflictsOnly true lists them; resolve them in TIA Portal.");
            }

            var online = OnlinePlcs(portal, portalType, projectKey);
            if (online.Count > 0)
            {
                throw new TiaMcpException(McpErrorCodes.OnlineMode,
                    "PLC " + string.Join(", ", online) + " is connected online; nothing was committed.",
                    "Go offline with TiaDevice(goOffline), then commit.");
            }

            // Deleting the exclusive session after the commit leaves its folder without function: the user decides, before
            // anything is committed, whether it goes too.
            var removeSession = deleteSession && kind == "exclusiveSession";
            var folderExists = removeSession && folder != null && Directory.Exists(folder);
            if (folderExists && deleteLocalFolder == null)
            {
                throw MultiuserSessionFolder.DecisionRequired("TiaMultiuser(commit) with deleteSession true", folder, exclusive: true, afterCommit: true);
            }

            var deleteFolder = folderExists && deleteLocalFolder == true;
            if (deleteFolder)
            {
                MultiuserSessionFolder.Validate(folder, address?.SessionId ?? 0);
            }

            var project = Property(session, "Project");
            var projectName = StringProperty(project, "Name");
            if (kind == "exclusiveSession" && TiaOpennessProjectOperations.IsProjectModified(project) == true)
            {
                Call(() => Invoke(session, "Save"), "Save session");
            }

            var revision = Call(() => Invoke(session, "CloseAndCommit", comment.Trim()), "CloseAndCommit");
            object deleted = null;
            object lockState = null;
            if (server != null && address != null)
            {
                var info = TryCall(() => FindServerProject(server, address.ProjectName));
                if (info != null && removeSession)
                {
                    var sessions = Call(() => Enumerate(Invoke(server, "GetLocalSessions", info)).ToList(), "GetLocalSessions");
                    var own = sessions.FirstOrDefault(s => IntProperty(s, "SessionId") == address.SessionId);
                    if (own != null)
                    {
                        Call(() => Invoke(server, "DeleteLocalSessionFromServer", info, own), "DeleteLocalSessionFromServer");
                        deleted = DescribeSessionInfo(own);
                    }
                }

                if (info != null)
                {
                    lockState = DescribeLock(server, info);
                }
            }

            // The folder goes only after the session is gone from the server.
            MultiuserSessionFolder.DeleteResult removed = null;
            if (deleted != null && deleteFolder)
            {
                removed = MultiuserSessionFolder.Delete(folder);
                if (removed.Warning != null)
                {
                    TiaMcpCallContext.AddNotice(removed.Warning);
                }
            }

            var stillLocked = (lockState?.GetType().GetProperty("isLocked")?.GetValue(lockState) as bool?) == true;
            return new
            {
                committed = true,
                revision = revision is int r ? (int?)r : null,
                kind,
                project = projectName,
                comment = comment.Trim(),
                sessionClosed = true,
                deletedSession = deleted,
                localFolderDeleted = deleted == null ? (bool?)null : removed?.Deleted ?? false,
                localFolder = deleted == null ? null : folder,
                freedBytes = removed?.FreedBytes,
                warning = removed?.Warning,
                lockState,
                note = kind == "exclusiveSession" && stillLocked
                    ? "The server project stays locked until the exclusive session is deleted: TiaMultiuser(sessionDelete) or commit with deleteSession true."
                    : deleted != null && folderExists && !deleteFolder
                        ? "The local folder was kept as requested. " + MultiuserSessionFolder.OrphanNotice
                        : null
            };
        }

        // ----- multiuser notice for writes of other tools -------------------------------------------------------------

        /// <summary>
        /// Notice after a write in a Multiuser session (called by the bridge for every non read-only call): local sessions get
        /// the uniform check-in hint, sessions that are not up to date a warning. Never throws.
        /// </summary>
        internal static void AddWriteNotice(object portal, Type portalType, string projectKey)
        {
            try
            {
                var sessions = PortalProperty(portal, portalType, "LocalSessions");
                if (!Enumerate(sessions).Any())
                {
                    return;
                }

                TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _, out var session);
                if (session == null)
                {
                    return;
                }

                var kind = SessionKind(session);
                if (kind == "localSession")
                {
                    TiaMcpCallContext.AddNotice(LocalSessionWriteNotice);
                }
                else
                {
                    TiaMcpCallContext.AddNotice("Multiuser " + (kind == "exclusiveSession" ? "exclusive session" : "server project view")
                        + ": commit the changes with TiaMultiuser(commit) and a comment.");
                }

                if (TryCall(() => (bool?)Invoke(session, "IsUptoDate")) == false)
                {
                    TiaMcpCallContext.AddNotice("The Multiuser session is not up to date with the server project.");
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                System.Diagnostics.Trace.TraceWarning("Multiuser notice skipped: " + ex.Message);
            }
        }

        // ----- descriptions -----------------------------------------------------------------------------------------

        internal static object DescribeServer(object server)
        {
            var raw = StringProperty(server, "Host");
            var address = MultiuserServerAddress.Parse(raw);
            var port = IntProperty(server, "Port");
            var local = address.IsLocal;
            return new
            {
                alias = StringProperty(server, "ServerName"),
                host = address.Host,
                port,
                protocol = address.Scheme,
                local,
                allowedRead = local || AllowedProjectServers.IsAllowed(address.Host, port, ProjectServerAccess.Read),
                allowedWrite = local || AllowedProjectServers.IsAllowed(address.Host, port, ProjectServerAccess.Write)
            };
        }

        /// <summary>Address of the project server of an open session or server project, for the allow list check.</summary>
        private static string SessionServerAddress(object portal, Type portalType, object session)
        {
            var folder = SessionFolderOfOpen(session);
            var address = folder == null ? null : MultiuserSessionFile.Read(folder);
            var server = TryResolveServerByAlias(portal, portalType, address?.ServerAlias);
            return server == null ? address?.ServerAlias : DescribeAddress(server);
        }

        private static string DescribeAddress(object server)
        {
            var address = MultiuserServerAddress.Parse(StringProperty(server, "Host"));
            return address.IsLocal ? MultiuserServerAddress.LocalMarker : address.Host + ":" + IntProperty(server, "Port");
        }

        private static object DescribeSessionInfo(object info)
        {
            var folder = SessionFolderOf(info);
            var address = folder == null ? null : MultiuserSessionFile.Read(folder);
            return new
            {
                sessionId = IntProperty(info, "SessionId"),
                name = folder == null ? null : Path.GetFileName(folder),
                folder,
                mode = address == null ? null : (address.IsExclusive ? "Exclusive" : "Multiuser"),
                existsLocally = folder != null && Directory.Exists(folder)
            };
        }

        private static object DescribeLock(object server, object info)
        {
            var provider = Call(() => Invoke(server, "GetLockStateProvider", info), "GetLockStateProvider");
            var locked = Call(() => (bool)Invoke(provider, "IsProjectLocked"), "IsProjectLocked");
            var owner = locked ? TryCall(() => Invoke(provider, "GetLockOwner") as string) : null;
            return new { isLocked = locked, owner = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim() };
        }

        private static object DescribeOpenSession(object session)
        {
            var project = Property(session, "Project");
            var kind = SessionKind(session);
            var folder = SessionFolderOfOpen(session);
            var address = folder == null ? null : MultiuserSessionFile.Read(folder);
            var markings = TryCall(() => Invoke(Property(session, "MarkingService"), "GetMarkings"));
            return new
            {
                kind,
                project = StringProperty(project, "Name"),
                path = (TryProperty(project, "Path") as FileInfo)?.FullName,
                sessionFolder = folder,
                sessionId = address?.SessionId,
                serverAlias = address?.ServerAlias,
                upToDate = TryCall(() => (bool?)Invoke(session, "IsUptoDate")),
                modified = TiaOpennessProjectOperations.IsProjectModified(project),
                markingCount = markings == null ? (int?)null : Enumerate(TryProperty(markings, "AllMarkings")).Count(),
                conflictCount = markings == null ? (int?)null : Enumerate(TryProperty(markings, "ConflictedMarkings")).Count(),
                canSave = kind != "serverProject",
                canCommit = kind != "localSession"
            };
        }

        private static object DescribeMarking(object marking)
        {
            var target = TryProperty(marking, "MarkedObject");
            return new
            {
                @object = DescribeEngineeringObject(target),
                markState = TryProperty(marking, "MarkState")?.ToString()
            };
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
                var typeName = current.GetType().Name;
                if (typeName == "Project" || typeName == "MultiuserProject")
                {
                    break;
                }

                var name = StringProperty(current, "Name");
                if (!string.IsNullOrEmpty(name) && !typeName.EndsWith("Group", StringComparison.Ordinal)
                    && !typeName.EndsWith("Composition", StringComparison.Ordinal)
                    && (parts.Count == 0 || !string.Equals(parts[0], name, StringComparison.Ordinal)))
                {
                    parts.Insert(0, name);
                }

                current = TryProperty(current, "Parent");
            }

            return eo.GetType().Name.Replace("Impl", string.Empty) + " " + string.Join("/", parts);
        }

        /// <summary>localSession (…\LS\), exclusiveSession or serverProject (…\SV\, told apart by the .als session file).</summary>
        internal static string SessionKind(object session)
        {
            var path = (TryProperty(Property(session, "Project"), "Path") as FileInfo)?.FullName;
            return KindFromPath(path, folder => MultiuserSessionFile.Read(folder));
        }

        internal static string KindFromPath(string projectPath, Func<string, MultiuserSessionFile> readSessionFile)
        {
            if (string.IsNullOrEmpty(projectPath))
            {
                return "unknown";
            }

            var directory = Path.GetDirectoryName(projectPath) ?? string.Empty;
            var leaf = Path.GetFileName(directory);
            if (string.Equals(leaf, "LS", StringComparison.OrdinalIgnoreCase))
            {
                return "localSession";
            }

            if (string.Equals(leaf, "SV", StringComparison.OrdinalIgnoreCase))
            {
                var address = readSessionFile(Path.GetDirectoryName(directory));
                return address != null && address.IsExclusive ? "exclusiveSession" : "serverProject";
            }

            return "unknown";
        }

        /// <summary>LocalSession.IsUptoDate, or null when it cannot be read (e.g. the server is not reachable).</summary>
        internal static bool? TryIsUpToDate(object session)
        {
            return TryCall(() => (bool?)Invoke(session, "IsUptoDate"));
        }

        internal static string KindLabel(string kind)
        {
            switch (kind)
            {
                case "localSession":
                    return "a local session";
                case "exclusiveSession":
                    return "an exclusive session";
                case "serverProject":
                    return "the server project view";
                default:
                    return "a Multiuser project";
            }
        }

        // ----- resolution -------------------------------------------------------------------------------------------

        private static object ProjectServers(object portal, Type portalType)
        {
            return PortalProperty(portal, portalType, "ProjectServers");
        }

        private static object PortalProperty(object portal, Type portalType, string name)
        {
            var property = portalType.GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "TiaPortal." + name + " is not available in this Openness version.");
            return property.GetValue(portal, null);
        }

        internal static object ResolveServer(object portal, Type portalType, string key)
        {
            var servers = Enumerate(ProjectServers(portal, portalType)).ToList();
            var matches = MatchServers(servers.Select(s => (s, StringProperty(s, "ServerName"), StringProperty(s, "Host"), IntProperty(s, "Port"))).ToList(), key);
            if (matches.Count == 1)
            {
                return matches[0];
            }

            var candidates = servers.Select(s => StringProperty(s, "ServerName") + " (" + MultiuserServerAddress.Parse(StringProperty(s, "Host")).Host + ":" + IntProperty(s, "Port") + ")").ToArray();
            throw new TiaMcpException(
                matches.Count == 0 ? McpErrorCodes.NotFound : McpErrorCodes.InvalidArgument,
                (matches.Count == 0 ? "No project server connection matches '" : "Several project server connections match '") + key.Trim() + "'. Connections: "
                + (candidates.Length == 0 ? "(none)" : string.Join(", ", candidates)) + ".",
                "Pass the alias exactly, or host:port; TiaMultiuser(serverCreate) adds a connection.");
        }

        /// <summary>Exact alias first, then host (scheme and trailing slash ignored) with an optional :port.</summary>
        internal static List<T> MatchServers<T>(IReadOnlyList<(T Server, string Alias, string Host, int Port)> servers, string key)
        {
            var trimmed = (key ?? string.Empty).Trim();
            var byAlias = servers.Where(s => string.Equals(s.Alias, trimmed, StringComparison.OrdinalIgnoreCase)).Select(s => s.Server).ToList();
            if (byAlias.Count > 0)
            {
                return byAlias;
            }

            var wanted = MultiuserServerAddress.Parse(trimmed);
            return servers
                .Where(s => MultiuserServerAddress.Parse(s.Host).SameHost(wanted.Host) && (wanted.Port == null || wanted.Port == s.Port))
                .Select(s => s.Server)
                .ToList();
        }

        private static object TryResolveServerByAlias(object portal, Type portalType, string alias)
        {
            if (string.IsNullOrWhiteSpace(alias))
            {
                return null;
            }

            return Enumerate(ProjectServers(portal, portalType))
                .FirstOrDefault(s => string.Equals(StringProperty(s, "ServerName"), alias.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static object ResolveGroup(object server, string groupName)
        {
            if (server.GetType().GetMethod("GetProjectServerGroups", BindingFlags.Instance | BindingFlags.Public) == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "Project server groups need TIA Portal V20 or newer.",
                    "Leave group out.");
            }

            var groups = Call(() => Enumerate(Invoke(server, "GetProjectServerGroups")).ToList(), "GetProjectServerGroups");
            var match = groups.Where(g => string.Equals(StringProperty(g, "Name"), groupName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count == 1)
            {
                return match[0];
            }

            throw new TiaMcpException(McpErrorCodes.NotFound, "Server group '" + groupName.Trim() + "' not found. Groups: "
                + (groups.Count == 0 ? "(none)" : string.Join(", ", groups.Select(g => StringProperty(g, "Name")))) + ".",
                "TiaMultiuser(groupList) lists the groups.");
        }

        private static object FindServerProject(object server, string projectName)
        {
            return Call(() => Enumerate(Invoke(server, "GetServerProjects")).ToList(), "GetServerProjects")
                .FirstOrDefault(p => string.Equals(StringProperty(p, "ProjectName"), projectName?.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static object ResolveServerProject(object server, string projectName)
        {
            var projects = Call(() => Enumerate(Invoke(server, "GetServerProjects")).ToList(), "GetServerProjects");
            var match = projects.Where(p => string.Equals(StringProperty(p, "ProjectName"), projectName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count == 1)
            {
                return match[0];
            }

            throw new TiaMcpException(match.Count == 0 ? McpErrorCodes.NotFound : McpErrorCodes.InvalidArgument,
                (match.Count == 0 ? "Server project '" : "Several server projects are named '") + projectName.Trim() + "'"
                + (match.Count == 0 ? " not found" : string.Empty) + ". Server projects: "
                + (projects.Count == 0 ? "(none)" : string.Join(", ", projects.Select(p => StringProperty(p, "ProjectName")))) + ".",
                "TiaMultiuser(projectList) lists the server projects.");
        }

        private static object ResolveSessionInfo(IReadOnlyList<object> sessions, string key)
        {
            var trimmed = key.Trim();
            var matches = sessions.Where(s =>
            {
                var folder = SessionFolderOf(s);
                return IntProperty(s, "SessionId").ToString(System.Globalization.CultureInfo.InvariantCulture) == trimmed
                       || string.Equals(Path.GetFileName(folder ?? string.Empty), trimmed, StringComparison.OrdinalIgnoreCase)
                       || (folder != null && Path.IsPathRooted(trimmed)
                           && string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), NormalizeSessionFolder(trimmed), StringComparison.OrdinalIgnoreCase));
            }).ToList();
            if (matches.Count == 1)
            {
                return matches[0];
            }

            throw new TiaMcpException(matches.Count == 0 ? McpErrorCodes.NotFound : McpErrorCodes.InvalidArgument,
                (matches.Count == 0 ? "No local session matches '" : "Several local sessions match '") + trimmed + "'. Sessions: "
                + (sessions.Count == 0 ? "(none)" : string.Join(", ", sessions.Select(s => IntProperty(s, "SessionId") + " " + Path.GetFileName(SessionFolderOf(s) ?? "?")))) + ".",
                "Pass the sessionId, the session name or its folder (TiaMultiuser(sessionList)).");
        }

        /// <summary>The open Multiuser session of the project key; refuses single-user projects.</summary>
        private static object ResolveOpenSession(object portal, Type portalType, string projectKey)
        {
            TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _, out var session);
            return session ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                "The project is a single-user project, not a Multiuser session.",
                "Open a session with TiaMultiuser(sessionOpen) or TiaMultiuser(serverProjectOpen).");
        }

        private static void RequireNothingOpen(object portal, Type portalType, string folder)
        {
            var open = new List<string>();
            foreach (var p in Enumerate(PortalProperty(portal, portalType, "Projects")))
            {
                open.Add("project " + StringProperty(p, "Name"));
            }

            foreach (var s in Enumerate(PortalProperty(portal, portalType, "LocalSessions")))
            {
                open.Add(KindLabel(SessionKind(s)) + " of " + StringProperty(Property(s, "Project"), "Name"));
            }

            if (open.Count > 0)
            {
                throw new TiaMcpException(McpErrorCodes.ProjectInUse,
                    "TIA Portal opens one project or session at a time; open now: " + string.Join(", ", open) + ". Nothing was opened.",
                    "Close it first with TiaProject(close), or use another instance (TiaInstance(acquire)).");
            }

            if (!Directory.Exists(folder))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Session folder not found: " + folder + ".",
                    "Pass the folder that TiaMultiuser(sessionCreate) returned (it contains the .als* file).");
            }
        }

        private static bool IsSessionOpen(object portal, Type portalType, string folder)
        {
            if (folder == null)
            {
                return false;
            }

            return Enumerate(PortalProperty(portal, portalType, "LocalSessions"))
                .Any(s => string.Equals(SessionFolderOfOpen(s), folder, StringComparison.OrdinalIgnoreCase));
        }

        private static void RefuseOpenProjectFile(object portal, Type portalType, string full)
        {
            foreach (var p in Enumerate(PortalProperty(portal, portalType, "Projects")))
            {
                var path = (TryProperty(p, "Path") as FileInfo)?.FullName;
                if (path != null && string.Equals(Path.GetFullPath(path), full, StringComparison.OrdinalIgnoreCase))
                {
                    throw new TiaMcpException(McpErrorCodes.ProjectInUse, "The project is open in this TIA Portal instance.",
                        "Save and close it with TiaProject(close), then add it to the server.");
                }
            }
        }

        private static void RefuseLocalServerChange(object server, string action)
        {
            if (MultiuserServerAddress.Parse(StringProperty(server, "Host")).IsLocal)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                    "The local project server connection of TIA Portal cannot be " + (action == "delete" ? "deleted" : "changed") + " here.",
                    "Manage it in TIA Portal.");
            }
        }

        private static List<string> OnlinePlcs(object portal, Type portalType, string projectKey)
        {
            var result = new List<string>();
            var states = TryCall(() => TiaOpennessPlcSoftwareOperations.GetOnlineStates(portal, portalType, projectKey, null));
            if (states?.GetType().GetProperty("items")?.GetValue(states) is IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item.GetType().GetProperty("isOnline")?.GetValue(item) as bool? == true)
                    {
                        result.Add(item.GetType().GetProperty("device")?.GetValue(item) as string ?? "?");
                    }
                }
            }

            return result;
        }

        // ----- session folders ---------------------------------------------------------------------------------------

        /// <summary>Folder of a LocalSessionInfo: ProjectFileInfo names the session folder (it holds &lt;name&gt;.als*).</summary>
        private static string SessionFolderOf(object info)
        {
            var file = TryProperty(info, "ProjectFileInfo") as FileInfo;
            return file == null ? null : Path.GetFullPath(file.FullName).TrimEnd('\\');
        }

        /// <summary>Session folder of an open session: parent of the LS or SV folder of its project file.</summary>
        internal static string SessionFolderOfOpen(object session)
        {
            var path = (TryProperty(TryProperty(session, "Project"), "Path") as FileInfo)?.FullName;
            return SessionFolderOfProjectPath(path);
        }

        internal static string SessionFolderOfProjectPath(string projectPath)
        {
            if (string.IsNullOrEmpty(projectPath))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(projectPath);
            var leaf = Path.GetFileName(directory ?? string.Empty);
            return string.Equals(leaf, "LS", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "SV", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(directory)
                : null;
        }

        /// <summary>Accepts the session folder, its .als* file, or a project file inside LS/SV; returns the session folder.</summary>
        internal static string NormalizeSessionFolder(string key)
        {
            var full = Path.GetFullPath((key ?? string.Empty).Trim().Trim('"')).TrimEnd('\\');
            var extension = Path.GetExtension(full);
            if (System.Text.RegularExpressions.Regex.IsMatch(extension, @"^\.als\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                return Path.GetDirectoryName(full);
            }

            if (System.Text.RegularExpressions.Regex.IsMatch(extension, @"^\.amc\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                return SessionFolderOfProjectPath(full) ?? full;
            }

            return full;
        }

        private static bool IsExclusive(MultiuserSessionFile address)
        {
            return address != null && address.IsExclusive;
        }

        // ----- arguments ---------------------------------------------------------------------------------------------

        internal static int? ParsePort(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var port)
                || port < 1 || port > 65535)
            {
                throw new ArgumentException("port must be a number from 1 to 65535.");
            }

            return port;
        }

        /// <summary>Https unless Http is asked for explicitly (or the host starts with http://).</summary>
        internal static string ParseProtocol(string text, string schemeOfHost)
        {
            var value = string.IsNullOrWhiteSpace(text) ? schemeOfHost : text.Trim();
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "https", StringComparison.OrdinalIgnoreCase))
            {
                return "Https";
            }

            if (string.Equals(value, "http", StringComparison.OrdinalIgnoreCase))
            {
                return "Http";
            }

            throw new ArgumentException("protocol must be Https (default) or Http.");
        }

        internal static string ParseMode(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || string.Equals(text.Trim(), "multiuser", StringComparison.OrdinalIgnoreCase))
            {
                return "Multiuser";
            }

            if (string.Equals(text.Trim(), "exclusive", StringComparison.OrdinalIgnoreCase))
            {
                return "Exclusive";
            }

            throw new ArgumentException("mode must be Multiuser (default) or Exclusive.");
        }

        private static string Required(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required.");
            }

            return value;
        }

        // ----- markings --------------------------------------------------------------------------------------------

        private static bool? IsMarkable(object service, object target)
        {
            if (service.GetType().GetMethod("IsMarkable", BindingFlags.Instance | BindingFlags.Public) != null)
            {
                return TryCall(() => (bool?)Invoke(service, "IsMarkable", target));
            }

            var info = TryCall(() => Invoke(service, "GetMarkStateInfo", target));
            return TryProperty(info, "IsMarkable") as bool?;
        }

        /// <summary>MarkObjects/UnmarkObjects take IEnumerable&lt;IEngineeringObject&gt;: build a typed list.</summary>
        private static object CreateEngineeringObjectList(object service, string methodName, IReadOnlyList<object> items)
        {
            var parameterType = service.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public).GetParameters()[0].ParameterType;
            var elementType = parameterType.IsGenericType ? parameterType.GetGenericArguments()[0] : typeof(object);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));
            foreach (var item in items)
            {
                list.Add(item);
            }

            return list;
        }

        // ----- errors and reflection ------------------------------------------------------------------------------------

        /// <summary>Runs an Openness call and turns a MultiuserException into a TiaMcpException with a clear code.</summary>
        private static T Call<T>(Func<T> call, string action)
        {
            try
            {
                return call();
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw MapError(ex.InnerException, action);
            }
            catch (Exception ex) when (!(ex is TiaMcpException) && !(ex is ArgumentException) && !(ex is OutOfMemoryException) && IsOpennessException(ex))
            {
                throw MapError(ex, action);
            }
        }

        private static void Call(Action call, string action)
        {
            Call<object>(() =>
            {
                call();
                return null;
            }, action);
        }

        private static T TryCall<T>(Func<T> call)
        {
            try
            {
                return call();
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                return default;
            }
        }

        private static bool IsOpennessException(Exception ex)
        {
            return (ex.GetType().Namespace ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal);
        }

        /// <summary>Error code and hint for a Multiuser message of TIA Portal (English texts of V19 to V21).</summary>
        internal static Exception MapError(Exception ex, string action)
        {
            if (ex is TiaMcpException || ex is ArgumentException)
            {
                return ex;
            }

            var text = (ex.Message ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
            while (text.Contains("  "))
            {
                text = text.Replace("  ", " ");
            }

            var (code, hint) = Classify(text);
            return new TiaMcpException(code, action + " failed: " + text.Trim(), hint);
        }

        internal static (string Code, string Hint) Classify(string message)
        {
            bool Has(string s) => message.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("logging in") || Has("login information") || Has("Anmeld"))
            {
                return (McpErrorCodes.MultiuserLoginRequired,
                    "Log in to this project server once in the TIA Portal user interface of this version (project server > connect, "
                    + "save the login); Openness uses the stored login of the Windows user. The server never enters credentials.");
            }

            if (Has("cannot be reached") || Has("not reachable") || Has("nicht erreichbar"))
            {
                return (McpErrorCodes.MultiuserServerUnreachable,
                    "Check host, port and protocol (TiaMultiuser(serverList)), the network and that the project server service runs.");
            }

            if (Has("already locked") || Has("acquire the lock") || Has("is locked"))
            {
                return (McpErrorCodes.MultiuserProjectLocked,
                    "TiaMultiuser(lockState) shows the lock owner; an exclusive session holds the lock until it is deleted.");
            }

            if (Has("server project not opened") || Has("ensure that the server project is open"))
            {
                return (McpErrorCodes.MultiuserServerProjectNotOpen,
                    "Commit works in the server project view (TiaMultiuser(serverProjectOpen)) and in exclusive sessions; check in a "
                    + "local session from TIA Portal.");
            }

            if (Has("Browsable to mark") || Has("Browsable to unmark") || Has("Unable to Mark") || Has("Unable to Unmark"))
            {
                return (McpErrorCodes.MultiuserNotMarkable,
                    "Blocks, PLC data types and single PLC tags are markable; tag tables, folders and devices are not "
                    + "(TiaMultiuser(markState)).");
            }

            if (Has("not up to date") || Has("outdated"))
            {
                return (McpErrorCodes.MultiuserSessionOutdated, "Update the session in TIA Portal, then retry.");
            }

            if (Has("Saving is not supported in the server project"))
            {
                return (McpErrorCodes.OperationNotSupported, "Commit the server project with TiaMultiuser(commit) and a comment.");
            }

            if (Has("already open"))
            {
                return (McpErrorCodes.ProjectInUse, "TIA Portal opens one project or session at a time; close it with TiaProject(close).");
            }

            if (Has("does not exist") || Has("not found"))
            {
                return (McpErrorCodes.NotFound, "Check the names and folders (TiaMultiuser(projectList), TiaMultiuser(sessionList)).");
            }

            if (Has("licen"))
            {
                return (McpErrorCodes.PermissionDenied, "Multiuser Engineering needs its license on this PC (Automation License Manager).");
            }

            return (McpErrorCodes.OpennessError, "TIA Portal refused the Multiuser call; see the message.");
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
                throw MapError(ex.InnerException, name);
            }
        }

        private static object TryProperty(object target, string name)
        {
            try
            {
                return target?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(target);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                return null;
            }
        }

        private static string StringProperty(object target, string name)
        {
            return TryProperty(target, name) as string;
        }

        private static int IntProperty(object target, string name)
        {
            return TryProperty(target, name) is int value ? value : 0;
        }

        private static object Invoke(object target, string name, params object[] arguments)
        {
            var method = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == name && m.GetParameters().Length == arguments.Length)
                .FirstOrDefault(m => m.GetParameters().Select((p, i) => arguments[i] == null || p.ParameterType.IsInstanceOfType(arguments[i])).All(ok => ok))
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    target.GetType().Name + "." + name + " with " + arguments.Length + " arguments is not available in this Openness version.");
            return InvokeMethod(method, target, arguments);
        }

        private static object InvokeMethod(MethodInfo method, object target, params object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw MapError(ex.InnerException, method.Name);
            }
        }
    }
}
