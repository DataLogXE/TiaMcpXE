// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>A project server connection of one TIA Portal version (TiaPortal.ProjectServers).</summary>
    public sealed class DiscoveredProjectServer
    {
        /// <summary>TIA version label, e.g. <c>V21</c>.</summary>
        public string Version { get; set; }

        /// <summary>Name of the connection in this TIA Portal version; the same server can have another name in another version.</summary>
        public string Alias { get; set; }

        /// <summary>Lower-case host name or address.</summary>
        public string Host { get; set; }

        public int Port { get; set; }

        public bool Local { get; set; }
    }

    /// <summary>A row the Online access dialog can add to the project server list: <c>host:port</c> and a description.</summary>
    public sealed class ProjectServerSuggestion
    {
        public string Address { get; set; }

        public string Description { get; set; }
    }

    /// <summary>Result of reading the project server connections of the running TIA Portal instances.</summary>
    public sealed class ProjectServerScanResult
    {
        public List<DiscoveredProjectServer> Servers { get; } = new List<DiscoveredProjectServer>();

        /// <summary>Version labels of the instances whose connections were read (one per instance).</summary>
        public List<string> ReadVersions { get; } = new List<string>();

        /// <summary>Running TIA Portal instances that were not read because they are not attached.</summary>
        public int NotAttached { get; set; }

        /// <summary>Instances whose list could not be read, with the reason.</summary>
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// Turns the project server connections of the TIA Portal instances into rows of the allowed project server list.
    /// Every TIA Portal version keeps its own connections, under names of its own; the allow list checks only host and
    /// port (<see cref="AllowedProjectServers"/>), so connections are merged by <c>host:port</c> and the description names
    /// every name with its versions, e.g. <c>abc (V19), abd (V20)</c>. The local project server is left out (always
    /// allowed), and so is every server an entry of the list already covers. Nothing is ever ticked here.
    /// </summary>
    public static class ProjectServerDiscovery
    {
        /// <summary>Reads the result of <c>tia.multiuser.server.list</c> (anonymous object in process, JSON from a worker).</summary>
        public static IReadOnlyList<DiscoveredProjectServer> ParseServerList(object result, string version)
        {
            var element = result is JsonElement json ? json : JsonDocument.Parse(JsonSerializer.Serialize(result)).RootElement;
            var list = new List<DiscoveredProjectServer>();
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty("servers", out var servers)
                || servers.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var server in servers.EnumerateArray())
            {
                var host = Text(server, "host");
                if (string.IsNullOrWhiteSpace(host))
                {
                    continue;
                }

                list.Add(new DiscoveredProjectServer
                {
                    Version = version,
                    Alias = Text(server, "alias"),
                    Host = MultiuserServerAddress.Parse(host).Host,
                    Port = server.TryGetProperty("port", out var port) && port.ValueKind == JsonValueKind.Number ? port.GetInt32() : 0,
                    Local = server.TryGetProperty("local", out var local) && local.ValueKind == JsonValueKind.True
                });
            }

            return list;
        }

        /// <summary>
        /// Rows for the remote servers in <paramref name="found"/> that no entry of <paramref name="existing"/> covers, one
        /// per <c>host:port</c>, in the order found.
        /// </summary>
        public static IReadOnlyList<ProjectServerSuggestion> Suggest(IEnumerable<DiscoveredProjectServer> found, IEnumerable<string> existing)
        {
            var entries = (existing ?? Enumerable.Empty<string>())
                .Where(AllowedProjectServers.IsValidEntry)
                .Select(AllowedProjectServers.Normalize)
                .ToList();

            return (found ?? Enumerable.Empty<DiscoveredProjectServer>())
                .Where(s => s != null && !s.Local && !MultiuserServerAddress.Parse(s.Host).IsLocal && s.Port > 0)
                .Where(s => AllowedProjectServers.IsValidEntry(Address(s)))
                .GroupBy(Address, StringComparer.OrdinalIgnoreCase)
                .Where(g => !AllowedProjectServers.Matches(g.First().Host, g.First().Port, entries))
                .Select(g => new ProjectServerSuggestion { Address = g.Key, Description = Describe(g) })
                .ToList();
        }

        /// <summary><c>abc (V19, V20)</c> or <c>abc (V19), abd (V20)</c>; a connection without a name shows its versions only.</summary>
        internal static string Describe(IEnumerable<DiscoveredProjectServer> servers)
        {
            return string.Join(", ", servers
                .GroupBy(s => (s.Alias ?? string.Empty).Trim(), StringComparer.Ordinal)
                .OrderBy(g => g.Min(s => VersionOrder(s.Version)))
                .Select(g =>
                {
                    var versions = string.Join(", ", g.Select(s => s.Version).Where(v => !string.IsNullOrWhiteSpace(v))
                        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(VersionOrder).ThenBy(v => v, StringComparer.OrdinalIgnoreCase));
                    if (g.Key.Length == 0)
                    {
                        return versions.Length == 0 ? "TIA Portal" : "TIA Portal " + versions;
                    }

                    return versions.Length == 0 ? g.Key : g.Key + " (" + versions + ")";
                }));
        }

        private static string Address(DiscoveredProjectServer server) =>
            AllowedProjectServers.Normalize(server.Host + ":" + server.Port.ToString(CultureInfo.InvariantCulture));

        private static int VersionOrder(string version)
        {
            var digits = new string((version ?? string.Empty).Where(char.IsDigit).ToArray());
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : int.MaxValue;
        }

        private static string Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
