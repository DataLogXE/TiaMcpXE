// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Address of a project server as TIA Portal stores it in ProjectServer.Host (e.g. "https://server.example/" or
    /// "net.tcp://localhost/"), or as a client passes it ("server.example", "server.example:8735", "https://server.example").
    /// </summary>
    public sealed class MultiuserServerAddress
    {
        /// <summary>Allow-list key of the local project server of TIA Portal, which needs no tick.</summary>
        public const string LocalMarker = "local";

        public string Scheme { get; private set; }

        public string Host { get; private set; }

        public int? Port { get; private set; }

        /// <summary>The local project server of TIA Portal (net.tcp or localhost).</summary>
        public bool IsLocal =>
            string.Equals(Scheme, "net.tcp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || Host == "127.0.0.1"
            || Host == "::1";

        public static MultiuserServerAddress Parse(string text)
        {
            var value = (text ?? string.Empty).Trim();
            string scheme = null;
            var separator = value.IndexOf("://", StringComparison.Ordinal);
            if (separator > 0)
            {
                scheme = value.Substring(0, separator).ToLowerInvariant();
                value = value.Substring(separator + 3);
            }

            var slash = value.IndexOf('/');
            if (slash >= 0)
            {
                value = value.Substring(0, slash);
            }

            int? port = null;
            var colon = value.LastIndexOf(':');
            if (colon > 0 && value.IndexOf(':') == colon
                && int.TryParse(value.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                port = parsed;
                value = value.Substring(0, colon);
            }

            return new MultiuserServerAddress { Scheme = scheme, Host = value.Trim().ToLowerInvariant(), Port = port };
        }

        public bool SameHost(string host)
        {
            return !string.IsNullOrEmpty(Host) && string.Equals(Host, (host ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// The &lt;name&gt;.als* file in a session folder: WorkspaceAddress with id (session id), projectName, serverUri
    /// (musrv:&lt;alias&gt;) and isExclusive.
    /// </summary>
    public sealed class MultiuserSessionFile
    {
        public int SessionId { get; private set; }

        public string ProjectName { get; private set; }

        public string ServerAlias { get; private set; }

        public bool IsExclusive { get; private set; }

        /// <summary>Reads the .als* file of a session folder; null when there is none or it cannot be read.</summary>
        public static MultiuserSessionFile Read(string sessionFolder)
        {
            try
            {
                if (string.IsNullOrEmpty(sessionFolder) || !Directory.Exists(sessionFolder))
                {
                    return null;
                }

                var file = Directory.GetFiles(sessionFolder, "*.als*", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetExtension(f), @"^\.als\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                return file == null ? null : Parse(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
            {
                return null;
            }
        }

        public static MultiuserSessionFile Parse(string xml)
        {
            var root = XDocument.Parse(xml).Root;
            if (root == null)
            {
                return null;
            }

            var uri = (string)root.Attribute("serverUri") ?? string.Empty;
            return new MultiuserSessionFile
            {
                SessionId = int.TryParse((string)root.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0,
                ProjectName = (string)root.Attribute("projectName"),
                ServerAlias = uri.StartsWith("musrv:", StringComparison.OrdinalIgnoreCase) ? uri.Substring(6) : uri,
                IsExclusive = string.Equals((string)root.Attribute("isExclusive"), "true", StringComparison.OrdinalIgnoreCase)
            };
        }
    }

    /// <summary>
    /// One object for the marking operations: objectType block, type, tag (name in tagTable), tagTable, watchTable,
    /// technologyObject or device, or a JSON array <c>objects</c> of such entries.
    /// </summary>
    internal sealed class MultiuserObjectSelector
    {
        internal static readonly string[] Kinds = { "block", "type", "tag", "tagTable", "watchTable", "technologyObject", "device" };

        public string Kind { get; private set; }

        public string Device { get; private set; }

        public string Name { get; private set; }

        public string GroupPath { get; private set; }

        public string TagTable { get; private set; }

        public static IReadOnlyList<MultiuserObjectSelector> Parse(StringLookupArgs args)
        {
            var json = args.Get("objects", null);
            if (!string.IsNullOrWhiteSpace(json))
            {
                return ParseArray(json, args.Get("device", null));
            }

            return new[] { Create(args.Get("objectType", null), args.Get("name", null), args.Get("device", null), args.Get("groupPath", null), args.Get("tagTable", null)) };
        }

        internal static IReadOnlyList<MultiuserObjectSelector> ParseArray(string json, string defaultDevice)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException("objects must be a JSON array of {objectType, name, device, groupPath, tagTable}: " + ex.Message);
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
                {
                    throw new ArgumentException("objects must be a non-empty JSON array of {objectType, name, device, groupPath, tagTable}.");
                }

                var result = new List<MultiuserObjectSelector>();
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        throw new ArgumentException("Every entry of objects must be an object with objectType and name.");
                    }

                    string Get(string key) => item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    result.Add(Create(Get("objectType"), Get("name"), Get("device") ?? defaultDevice, Get("groupPath"), Get("tagTable")));
                }

                return result;
            }
        }

        internal static MultiuserObjectSelector Create(string kind, string name, string device, string groupPath, string tagTable)
        {
            if (string.IsNullOrWhiteSpace(kind))
            {
                throw new ArgumentException("args.objectType is required (" + string.Join(", ", Kinds) + "), or pass objects.");
            }

            var canonical = Kinds.FirstOrDefault(k => string.Equals(k, kind.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("objectType must be one of " + string.Join(", ", Kinds) + ".");
            if (canonical == "device")
            {
                if (string.IsNullOrWhiteSpace(device) && string.IsNullOrWhiteSpace(name))
                {
                    throw new ArgumentException("objectType device needs device (or name).");
                }

                return new MultiuserObjectSelector { Kind = canonical, Device = string.IsNullOrWhiteSpace(device) ? name.Trim() : device.Trim() };
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("name is required for objectType " + canonical + ".");
            }

            if (canonical == "tag" && string.IsNullOrWhiteSpace(tagTable))
            {
                throw new ArgumentException("objectType tag needs tagTable (the PLC tag table of the tag).");
            }

            return new MultiuserObjectSelector
            {
                Kind = canonical,
                Name = name.Trim(),
                Device = string.IsNullOrWhiteSpace(device) ? null : device.Trim(),
                GroupPath = string.IsNullOrWhiteSpace(groupPath) ? null : groupPath.Trim(),
                TagTable = string.IsNullOrWhiteSpace(tagTable) ? null : tagTable.Trim()
            };
        }

        public object Resolve(object portal, Type portalType, string projectKey)
        {
            const string method = TiaOpennessMultiuserOperations.MethodPrefix + "marking";
            if (Kind == "device")
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
                if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, Device, out var device, out var hint))
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + Device + ". " + hint);
                }

                return device;
            }

            if (Kind == "tag")
            {
                var table = TiaOpennessPlcSoftwareOperations.ResolvePlcObjectForService(
                    portal, portalType, projectKey, Device, "tagTable", TagTable, GroupPath, method, out _);
                var tags = table.GetType().GetProperty("Tags")?.GetValue(table) as System.Collections.IEnumerable;
                foreach (var tag in tags ?? new object[0])
                {
                    if (string.Equals(TiaOpennessProjectOperations.GetStringProperty(tag, "Name"), Name, StringComparison.OrdinalIgnoreCase))
                    {
                        return tag;
                    }
                }

                throw new TiaMcpException(McpErrorCodes.NotFound, "PLC tag " + Name + " not found in tag table " + TagTable + ".");
            }

            return TiaOpennessPlcSoftwareOperations.ResolvePlcObjectForService(portal, portalType, projectKey, Device, Kind, Name, GroupPath, method, out _);
        }

        public string Describe()
        {
            switch (Kind)
            {
                case "device":
                    return "device " + Device;
                case "tag":
                    return "tag " + TagTable + "/" + Name + (Device == null ? string.Empty : " (" + Device + ")");
                default:
                    return Kind + " " + Name + (Device == null ? string.Empty : " (" + Device + ")");
            }
        }
    }
}
