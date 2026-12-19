// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Allow list of the IPv4 addresses that online and download operations may reach, checked before TIA Portal is
    /// called; every other address is refused. The list (address or CIDR network plus a description) is stored in
    /// <c>%LOCALAPPDATA%\DataLogXE\TiaMcpXE\allowed-addresses.txt</c>, one entry per line, <c>#</c> starts the description.
    /// Every online operation is either a read or a write (<see cref="OnlineAccess"/>), and the user allows each of them
    /// separately: an entry takes effect for reading only after the user ticks Read for it in the TiaMcpXE window, and for
    /// writing only after the user ticks Write. The ticks live in memory only (<see cref="SetAllowed"/>), so every start
    /// of TiaMcpXE.UI begins with nothing allowed. The orchestrator passes the ticked entries with every call to its
    /// workers (<see cref="WorkerMessage.AllowedAddresses"/>, <see cref="WorkerMessage.AllowedWriteAddresses"/>).
    /// </summary>
    public static class AllowedTargetAddresses
    {
        /// <summary>The kind of online access an operation needs.</summary>
        public enum OnlineAccess
        {
            /// <summary>Reads from the CPU or panel: go online, upload, online compare, reading values, diagnostics.</summary>
            Read,

            /// <summary>Changes the CPU or panel: download, writing values, operating state, loading values into the CPU.</summary>
            Write
        }

        public const string FileName = "allowed-addresses.txt";

        private static volatile string[] _allowed = Array.Empty<string>();

        private static volatile string[] _allowedWrite = Array.Empty<string>();

        public static string FilePath => TiaMcpUserData.FilePath(FileName);

        /// <summary>Entries the user allowed for reading in this run of TiaMcpXE.UI (or that the orchestrator passed to this worker).</summary>
        public static IReadOnlyList<string> Allowed => _allowed;

        /// <summary>Entries the user allowed for writing in this run of TiaMcpXE.UI (or that the orchestrator passed to this worker).</summary>
        public static IReadOnlyList<string> AllowedWrite => _allowedWrite;

        /// <summary>The entries allowed for <paramref name="access"/>.</summary>
        public static IReadOnlyList<string> AllowedFor(OnlineAccess access) => access == OnlineAccess.Write ? _allowedWrite : _allowed;

        /// <summary>
        /// Replaces the entries allowed for reading and, when <paramref name="writeEntries"/> is given, for writing (null
        /// keeps the write entries); invalid and empty entries are dropped. Never persisted.
        /// </summary>
        public static void SetAllowed(IEnumerable<string> readEntries, IEnumerable<string> writeEntries = null)
        {
            _allowed = Clean(readEntries);
            if (writeEntries != null)
            {
                _allowedWrite = Clean(writeEntries);
            }

            DropAnsweredRequests();
        }

        private static string[] Clean(IEnumerable<string> entries)
        {
            return (entries ?? Enumerable.Empty<string>())
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim())
                .Where(IsValidEntry)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>"read" or "write", as the details of a PERMISSION_DENIED error carry it.</summary>
        public static string AccessName(OnlineAccess access) => access == OnlineAccess.Write ? "write" : "read";

        /// <summary>An address a call was refused for, until the user allows it or dismisses the request.</summary>
        public sealed class AccessRequest
        {
            public string Address { get; set; }

            /// <summary>The operation that asked last, e.g. TiaPlcOnline(status).</summary>
            public string Operation { get; set; }

            public DateTime RequestedUtc { get; set; }

            /// <summary>How often a call was refused for this address.</summary>
            public int Count { get; set; }

            /// <summary>A reading call was refused for this address and reading is still not allowed.</summary>
            public bool NeedsRead { get; set; }

            /// <summary>A writing call was refused for this address and writing is still not allowed.</summary>
            public bool NeedsWrite { get; set; }
        }

        /// <summary>Key of the refused addresses in the details of a PERMISSION_DENIED error.</summary>
        public const string RefusedAddressesKey = "refusedAddresses";

        /// <summary>Key of the refused operation in the details of a PERMISSION_DENIED error.</summary>
        public const string RefusedOperationKey = "operation";

        /// <summary>Key of the access the refused operation needs ("read" or "write") in the details of a PERMISSION_DENIED error.</summary>
        public const string RefusedAccessKey = "access";

        private const int MaxRequests = 20;
        private static readonly object RequestSync = new object();
        private static readonly List<AccessRequest> RequestList = new List<AccessRequest>();

        /// <summary>Raised (on the thread of the refused call) when the list of open requests changed.</summary>
        public static event EventHandler RequestsChanged;

        /// <summary>
        /// The addresses calls were refused for and that are still not allowed, oldest first. The TiaMcpXE window shows
        /// them to the user as suggestions; nothing is allowed until the user ticks Read or Write.
        /// </summary>
        public static IReadOnlyList<AccessRequest> Requests
        {
            get
            {
                lock (RequestSync)
                {
                    return RequestList
                        .Select(r => new AccessRequest
                        {
                            Address = r.Address,
                            Operation = r.Operation,
                            RequestedUtc = r.RequestedUtc,
                            Count = r.Count,
                            NeedsRead = r.NeedsRead,
                            NeedsWrite = r.NeedsWrite
                        })
                        .ToList();
                }
            }
        }

        /// <summary>Remembers the addresses of a refused call (also of a call a worker refused) as requests.</summary>
        public static void NoteRefused(IEnumerable<string> addresses, string operation, OnlineAccess access)
        {
            var changed = false;
            var allowed = AllowedFor(access);
            lock (RequestSync)
            {
                foreach (var raw in addresses ?? Enumerable.Empty<string>())
                {
                    var address = (raw ?? string.Empty).Trim();
                    if (address.IndexOf('/') >= 0 || !IsValidEntry(address) || Matches(address, allowed))
                    {
                        continue;
                    }

                    var known = RequestList.FirstOrDefault(r => string.Equals(r.Address, address, StringComparison.OrdinalIgnoreCase));
                    if (known == null)
                    {
                        if (RequestList.Count >= MaxRequests)
                        {
                            RequestList.RemoveAt(0);
                        }

                        known = new AccessRequest { Address = address };
                        RequestList.Add(known);
                    }

                    known.Operation = string.IsNullOrWhiteSpace(operation) ? known.Operation : operation.Trim();
                    known.RequestedUtc = DateTime.UtcNow;
                    known.Count++;
                    if (access == OnlineAccess.Write)
                    {
                        known.NeedsWrite = true;
                    }
                    else
                    {
                        known.NeedsRead = true;
                    }

                    changed = true;
                }
            }

            if (changed)
            {
                RaiseRequestsChanged();
            }
        }

        /// <summary>Forgets the given requests (the user removed the suggestion), or all of them when null.</summary>
        public static void DismissRequests(IEnumerable<string> addresses = null)
        {
            int removed;
            lock (RequestSync)
            {
                if (addresses == null)
                {
                    removed = RequestList.Count;
                    RequestList.Clear();
                }
                else
                {
                    var set = new HashSet<string>(addresses.Where(a => a != null).Select(a => a.Trim()), StringComparer.OrdinalIgnoreCase);
                    removed = RequestList.RemoveAll(r => set.Contains(r.Address));
                }
            }

            if (removed > 0)
            {
                RaiseRequestsChanged();
            }
        }

        private static void DropAnsweredRequests()
        {
            var allowed = _allowed;
            var allowedWrite = _allowedWrite;
            int removed;
            lock (RequestSync)
            {
                // A request ends once every access it asked for is allowed; the part still missing stays.
                foreach (var request in RequestList)
                {
                    request.NeedsRead &= !Matches(request.Address, allowed);
                    request.NeedsWrite &= !Matches(request.Address, allowedWrite);
                }

                removed = RequestList.RemoveAll(r => !r.NeedsRead && !r.NeedsWrite);
            }

            if (removed > 0)
            {
                RaiseRequestsChanged();
            }
        }

        private static void RaiseRequestsChanged()
        {
            try
            {
                RequestsChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                // A listener of the window must never fail the refused call.
                System.Diagnostics.Trace.TraceWarning("AllowedTargetAddresses.RequestsChanged listener failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Notes the addresses of a PERMISSION_DENIED error that another process (a worker) raised, read from its details.
        /// </summary>
        public static void NoteRefusedFromDetails(string errorCode, object details)
        {
            if (!string.Equals(errorCode, McpErrorCodes.PermissionDenied, StringComparison.Ordinal)
                || !(details is System.Text.Json.JsonElement element)
                || element.ValueKind != System.Text.Json.JsonValueKind.Object
                || !element.TryGetProperty(RefusedAddressesKey, out var list)
                || list.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return;
            }

            var operation = element.TryGetProperty(RefusedOperationKey, out var op) && op.ValueKind == System.Text.Json.JsonValueKind.String
                ? op.GetString()
                : null;
            var access = element.TryGetProperty(RefusedAccessKey, out var kind) && kind.ValueKind == System.Text.Json.JsonValueKind.String
                && string.Equals(kind.GetString(), "write", StringComparison.OrdinalIgnoreCase)
                    ? OnlineAccess.Write
                    : OnlineAccess.Read;
            NoteRefused(
                list.EnumerateArray().Where(a => a.ValueKind == System.Text.Json.JsonValueKind.String).Select(a => a.GetString()).ToList(),
                operation,
                access);
        }

        /// <summary>One line of the allow list file.</summary>
        public sealed class Entry
        {
            public string Address { get; set; }

            public string Description { get; set; }
        }

        /// <summary>Entries of the allow list file; an empty list when the file does not exist.</summary>
        public static IReadOnlyList<Entry> ReadFile()
        {
            return File.Exists(FilePath) ? ParseFile(File.ReadAllText(FilePath)) : new List<Entry>();
        }

        /// <summary>Writes the addresses and descriptions (never the Allow ticks) to the allow list file.</summary>
        public static void WriteFile(IEnumerable<Entry> entries)
        {
            var file = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, FormatFile(entries), new UTF8Encoding(false));
        }

        /// <summary>Lines "address # description"; lines without an address are skipped.</summary>
        public static IReadOnlyList<Entry> ParseFile(string text)
        {
            var entries = new List<Entry>();
            foreach (var line in (text ?? string.Empty).Split('\n'))
            {
                var hash = line.IndexOf('#');
                var address = (hash >= 0 ? line.Substring(0, hash) : line).Trim();
                if (address.Length == 0)
                {
                    continue;
                }

                entries.Add(new Entry
                {
                    Address = address,
                    Description = hash >= 0 ? line.Substring(hash + 1).Trim() : string.Empty
                });
            }

            return entries;
        }

        public static string FormatFile(IEnumerable<Entry> entries)
        {
            var text = new StringBuilder();
            foreach (var entry in entries ?? Enumerable.Empty<Entry>())
            {
                var address = (entry?.Address ?? string.Empty).Trim();
                if (address.Length == 0)
                {
                    continue;
                }

                var description = (entry.Description ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
                text.Append(address).Append(description.Length == 0 ? string.Empty : " # " + description).Append("\r\n");
            }

            return text.ToString();
        }

        /// <summary>True when <paramref name="address"/> equals an entry or lies in an entry's CIDR network.</summary>
        internal static bool Matches(string address, IEnumerable<string> entries)
        {
            if (!TryParseIpv4(address, out var value))
            {
                return false;
            }

            foreach (var entry in entries)
            {
                var slash = entry.IndexOf('/');
                var host = slash < 0 ? entry : entry.Substring(0, slash);
                if (!TryParseIpv4(host, out var network))
                {
                    continue;
                }

                var prefix = 32;
                if (slash >= 0 && (!int.TryParse(entry.Substring(slash + 1), out prefix) || prefix < 0 || prefix > 32))
                {
                    continue;
                }

                var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
                if ((value & mask) == (network & mask))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>True when the entry (address or CIDR network) is valid and covers <paramref name="address"/>.</summary>
        public static bool Covers(string entry, string address)
        {
            return IsValidEntry(entry) && Matches(address, new[] { entry.Trim() });
        }

        /// <summary>True for a dotted IPv4 address (192.0.2.10) or an IPv4 CIDR network (192.0.2.0/24).</summary>
        public static bool IsValidEntry(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                return false;
            }

            entry = entry.Trim();
            var slash = entry.IndexOf('/');
            var host = slash < 0 ? entry : entry.Substring(0, slash);
            if (host.Split('.').Length != 4 || !TryParseIpv4(host, out _))
            {
                return false;
            }

            return slash < 0 || (int.TryParse(entry.Substring(slash + 1), out var prefix) && prefix >= 0 && prefix <= 32);
        }

        /// <summary>
        /// Throws PERMISSION_DENIED unless every IPv4 address of <paramref name="addresses"/> is allowed for
        /// <paramref name="access"/> (ticked Read for a reading operation, Write for a writing one). Other entries (e.g. the
        /// PROFIBUS address of a DP interface) are not checked; a list without any IPv4 address is refused, because an
        /// unknown target cannot be checked.
        /// </summary>
        public static void Refuse(IEnumerable<string> addresses, string operation, OnlineAccess access)
        {
            var targets = (addresses ?? Enumerable.Empty<string>())
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Where(a => a.IndexOf('/') < 0 && IsValidEntry(a))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var tick = access == OnlineAccess.Write ? "Write" : "Read";
            var hint = "Only addresses that the user ticked in the TiaMcpXE window (button Online access) are reachable: Read for "
                + "reading operations, Write for writing ones (download, writing values, operating state, loading values); the ticks "
                + "are cleared at every start of TiaMcpXE. Ask the user to click Online access in the TiaMcpXE window, tick " + tick
                + " for the address (it is already suggested there) and save, then repeat the call; do not edit the allow list on the "
                + "user's behalf. For tests use a simulation target (e.g. an S7-PLCSIM instance, TiaPlcSim) on an allowed address.";
            if (targets.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.PermissionDenied,
                    operation + " refused: no IPv4 target address is known, so it cannot be checked against the allowed addresses.",
                    "Give the CPU or panel interface an IPv4 address in the project (TiaNetworkNode(setIpv4)). " + hint);
            }

            var allowed = AllowedFor(access);
            var refused = targets.Where(a => !Matches(a, allowed)).ToList();
            if (refused.Count > 0)
            {
                NoteRefused(refused, operation, access);
                var name = AccessName(access);
                throw new TiaMcpException(
                    McpErrorCodes.PermissionDenied,
                    operation + " refused: " + string.Join(", ", refused) + (refused.Count == 1 ? " is" : " are")
                    + " not allowed for " + name + " access (allowed for " + name + " in this session: "
                    + (allowed.Count == 0 ? "none" : string.Join(", ", allowed)) + ").",
                    hint,
                    details: new Dictionary<string, object>
                    {
                        [RefusedAddressesKey] = refused.ToArray(),
                        [RefusedOperationKey] = operation,
                        [RefusedAccessKey] = name
                    });
            }
        }

        private static bool TryParseIpv4(string text, out uint value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text) || !IPAddress.TryParse(text.Trim(), out var ip)
                || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            {
                return false;
            }

            var bytes = ip.GetAddressBytes();
            value = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
            return true;
        }
    }
}
