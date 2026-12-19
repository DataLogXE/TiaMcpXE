// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Allow list of the remote Multiuser project servers that writing TiaMultiuser operations (projectAdd, sessionCreate,
    /// sessionDelete, serverProjectOpen, commit) may change. Entries are <c>host</c> or <c>host:port</c> plus a description,
    /// stored in <c>%LOCALAPPDATA%\DataLogXE\TiaMcpXE\allowed-project-servers.txt</c>; like
    /// <see cref="AllowedTargetAddresses"/>, an entry takes effect only after the user ticks Allow for it in the TiaMcpXE
    /// window, the ticks live in memory only, and the orchestrator passes them with every call to its workers. The local
    /// project server of TIA Portal needs no tick.
    /// </summary>
    public static class AllowedProjectServers
    {
        public const string FileName = "allowed-project-servers.txt";

        private static volatile string[] _allowed = Array.Empty<string>();

        public static string FilePath => TiaMcpUserData.FilePath(FileName);

        public static IReadOnlyList<string> Allowed => _allowed;

        /// <summary>Replaces the allowed entries; invalid and empty entries are dropped. Never persisted.</summary>
        public static void SetAllowed(IEnumerable<string> entries)
        {
            _allowed = (entries ?? Enumerable.Empty<string>())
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

        /// <summary>True when host (with any port, or the given port) is ticked; the local project server is always allowed.</summary>
        public static bool IsAllowed(string host, int port)
        {
            return Matches(host, port, _allowed);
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
        /// server) is allowed. A server that cannot be identified is refused.
        /// </summary>
        public static void Refuse(string hostAndPort, string operation)
        {
            const string hint = "Only project servers that the user ticked Allow for in the TiaMcpXE window (settings > Safety settings, "
                + "project servers) can be changed; the ticks are cleared at every start of TiaMcpXE. Reading needs no tick. Ask the "
                + "user to allow the server; do not edit the allow list on the user's behalf. The local project server needs no tick.";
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

            if (!Matches(address.Host, address.Port ?? 0, _allowed))
            {
                var allowed = _allowed;
                throw new TiaMcpException(McpErrorCodes.PermissionDenied,
                    operation + " refused: project server " + address.Host + ":" + address.Port + " is not allowed (allowed in this session: "
                    + (allowed.Length == 0 ? "none" : string.Join(", ", allowed)) + ").",
                    hint);
            }
        }
    }
}
