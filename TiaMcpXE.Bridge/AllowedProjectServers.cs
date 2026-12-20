// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>The kind of access a Multiuser operation needs on a remote project server.</summary>
    public enum ProjectServerAccess
    {
        /// <summary>Groups, server projects, lock state, sessions, markings; creating a Multiuser session.</summary>
        Read,

        /// <summary>Add project, exclusive session, server project view, mark, unmark, commit.</summary>
        Write,

        /// <summary>Deleting a local session from the server.</summary>
        Delete
    }

    /// <summary>
    /// Allow list of the remote Multiuser project servers, with a Read, a Write and a Delete tick
    /// (<see cref="ProjectServerAccess"/>), like the PLC addresses (<see cref="AllowedTargetAddresses"/>). Entries are <c>host</c> or
    /// <c>host:port</c> plus a description, stored in <c>%LOCALAPPDATA%\DataLogXE\TiaMcpXE\allowed-project-servers.txt</c>;
    /// an entry takes effect only after the user ticks it in the TiaMcpXE window, the ticks live in memory only, and the
    /// orchestrator passes them with every call to its workers. The local project server of TIA Portal needs no tick.
    /// </summary>
    public static class AllowedProjectServers
    {
        public const string FileName = "allowed-project-servers.txt";

        private static volatile string[] _allowed = Array.Empty<string>();

        private static volatile string[] _allowedWrite = Array.Empty<string>();

        private static volatile string[] _allowedDelete = Array.Empty<string>();

        public static string FilePath => TiaMcpUserData.FilePath(FileName);

        /// <summary>Entries ticked for reading in this run of TiaMcpXE.UI (or passed to this worker).</summary>
        public static IReadOnlyList<string> Allowed => _allowed;

        /// <summary>Entries ticked for changes in this run of TiaMcpXE.UI (or passed to this worker).</summary>
        public static IReadOnlyList<string> AllowedWrite => _allowedWrite;

        /// <summary>Entries ticked for deleting sessions in this run of TiaMcpXE.UI (or passed to this worker).</summary>
        public static IReadOnlyList<string> AllowedDelete => _allowedDelete;

        private static string[] For(ProjectServerAccess access) =>
            access == ProjectServerAccess.Write ? _allowedWrite : access == ProjectServerAccess.Delete ? _allowedDelete : _allowed;

        /// <summary>
        /// Replaces the entries allowed for reading and, when given, for changes and for deleting (null keeps them);
        /// invalid and empty entries are dropped. Never persisted.
        /// </summary>
        public static void SetAllowed(IEnumerable<string> readEntries, IEnumerable<string> writeEntries = null, IEnumerable<string> deleteEntries = null)
        {
            _allowed = Clean(readEntries);
            if (writeEntries != null)
            {
                _allowedWrite = Clean(writeEntries);
            }

            if (deleteEntries != null)
            {
                _allowedDelete = Clean(deleteEntries);
            }
        }

        private static string[] Clean(IEnumerable<string> entries)
        {
            return (entries ?? Enumerable.Empty<string>())
                .Where(IsValidEntry)
                .Select(Normalize)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public static IReadOnlyList<AllowedTargetAddresses.Entry> ReadFile()
        {
            return File.Exists(FilePath) ? AllowedTargetAddresses.ParseFile(File.ReadAllText(FilePath)) : new List<AllowedTargetAddresses.Entry>();
        }

        public static void WriteFile(IEnumerable<AllowedTargetAddresses.Entry> entries)
        {
            var file = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, AllowedTargetAddresses.FormatFile(entries), new UTF8Encoding(false));
        }

        /// <summary>True for a host name or address with an optional :port (no scheme, path or spaces).</summary>
        public static bool IsValidEntry(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                return false;
            }

            var text = entry.Trim();
            if (text.IndexOf("://", StringComparison.Ordinal) >= 0 || text.IndexOfAny(new[] { ' ', '/', '\\', '#' }) >= 0)
            {
                return false;
            }

            var address = MultiuserServerAddress.Parse(text);
            var colon = text.LastIndexOf(':');
            if (colon > 0 && address.Port == null)
            {
                return false;
            }

            if (address.Port != null && (address.Port < 1 || address.Port > 65535))
            {
                return false;
            }

            return address.Host.Length > 0 && address.Host.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_');
        }

        /// <summary>Canonical form of an entry: lower-case host with the optional :port.</summary>
        public static string Normalize(string entry)
        {
            var address = MultiuserServerAddress.Parse(entry);
            return address.Port == null ? address.Host : address.Host + ":" + address.Port;
        }

        /// <summary>True when host (with any port, or the given port) is ticked for the access; the local project server is always allowed.</summary>
        public static bool IsAllowed(string host, int port, ProjectServerAccess access = ProjectServerAccess.Read)
        {
            return Matches(host, port, For(access));
        }

        internal static bool Matches(string host, int port, IEnumerable<string> entries)
        {
            var address = MultiuserServerAddress.Parse(host);
            if (address.IsLocal)
            {
                return true;
            }

            foreach (var entry in entries)
            {
                var allowed = MultiuserServerAddress.Parse(entry);
                if (allowed.SameHost(address.Host) && (allowed.Port == null || allowed.Port == port))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Throws PERMISSION_DENIED unless <paramref name="hostAndPort"/> ("host:port", or "local" for the local project
        /// server) is ticked for <paramref name="access"/>. A server that cannot be identified is refused.
        /// </summary>
        public static void Refuse(string hostAndPort, string operation, ProjectServerAccess access = ProjectServerAccess.Write)
        {
            var tick = access.ToString();
            var hint = "Project servers need the " + tick + " tick in the TiaMcpXE window (settings menu, Project servers); "
                + "ticks are cleared at every start of TiaMcpXE. Ask the user to tick the server; do not edit the allow list on "
                + "the user's behalf. The local project server needs no tick.";
            if (string.Equals(hostAndPort, MultiuserServerAddress.LocalMarker, StringComparison.Ordinal))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(hostAndPort))
            {
                throw new TiaMcpException(McpErrorCodes.PermissionDenied,
                    operation + " refused: the project server of this session is unknown, so it cannot be checked against the allowed servers.",
                    "Create a connection to the server with TiaMultiuser(serverCreate) under the alias of the session. " + hint);
            }

            var address = MultiuserServerAddress.Parse(hostAndPort);
            if (address.Port == null && !address.IsLocal)
            {
                // An alias without connection: unknown server.
                throw new TiaMcpException(McpErrorCodes.PermissionDenied,
                    operation + " refused: no project server connection named " + hostAndPort.Trim() + " exists in this TIA Portal version.",
                    hint);
            }

            var allowed = For(access);
            if (!Matches(address.Host, address.Port ?? 0, allowed))
            {
                throw new TiaMcpException(McpErrorCodes.PermissionDenied,
                    operation + " refused: project server " + address.Host + ":" + address.Port + " is not ticked for " + tick
                    + " (" + tick + " in this session: " + (allowed.Length == 0 ? "none" : string.Join(", ", allowed)) + ").",
                    hint);
            }
        }
    }
}
