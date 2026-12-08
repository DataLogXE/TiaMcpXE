// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Single source of truth for WinCC Unified <c>HmiConnection</c> properties exposed through MCP
    /// (TIA Portal Openness v21): the Openness property names, their camelCase JSON field names, the write
    /// whitelist accepted by <c>connection.set</c>, and the properties Openness derives from the network
    /// topology and therefore refuses to write. The MCP tool descriptions are generated from this catalog,
    /// so the published documentation cannot drift from the runtime guard.
    /// </summary>
    public static class HmiConnectionPropertyCatalog
    {
        private static readonly PropertyDefinition[] Definitions =
        {
            new PropertyDefinition("Name", "name", writable: true),
            new PropertyDefinition("CommunicationDriver", "communicationDriver", writable: true),
            new PropertyDefinition("InitialAddress", "initialAddress", writable: true),
            // Openness V21 maps the "Online" checkbox of the TIA connection editor to DisabledAtStartup with the
            // opposite meaning of its name (true = online; live, and the manual sample reads
            // "bool online = connection.DisabledAtStartup"). MCP publishes it as Online; the raw name stays an alias.
            new PropertyDefinition("Online", "online", writable: true, isBoolean: true, opennessMember: "DisabledAtStartup"),
            new PropertyDefinition("Comment", "comment", writable: true),
            new PropertyDefinition("Partner", "partner", writable: false),
            new PropertyDefinition("Node", "node", writable: false),
            new PropertyDefinition("Station", "station", writable: false)
        };

        /// <summary>Raw Openness name of <see cref="OnlineProperty"/>; <c>connection.set</c> still accepts it.</summary>
        public const string DisabledAtStartupProperty = "DisabledAtStartup";

        /// <summary>MCP name of the connection editor's "Online" setting (Openness member DisabledAtStartup).</summary>
        public const string OnlineProperty = "Online";

        private static readonly PropertyDefinition DisabledAtStartupAlias =
            new PropertyDefinition(DisabledAtStartupProperty, "disabledAtStartup", writable: true, isBoolean: true);

        /// <summary>Openness property names read by <c>tia.project.hmi_unified.connection.get</c>, in response order.</summary>
        public static readonly string[] ReadProperties =
            Definitions.Select(d => d.OpennessName).ToArray();

        /// <summary>Openness property names accepted by <c>tia.project.hmi_unified.connection.set</c>.</summary>
        public static readonly string[] WriteProperties =
            Definitions.Where(d => d.Writable).Select(d => d.OpennessName).ToArray();

        /// <summary>
        /// Read-only in Openness: these mirror the configured partner PLC and its interface nodes, and change
        /// only through network and device configuration, never through <c>connection.set</c>.
        /// </summary>
        public static readonly string[] ReadOnlyProperties =
            Definitions.Where(d => !d.Writable).Select(d => d.OpennessName).ToArray();

        /// <summary>Openness property names reported per item by <c>tia.project.hmi_unified.connection.list</c>.</summary>
        public static readonly string[] ListProperties =
        {
            "Name",
            "CommunicationDriver",
            "Partner",
            "Node",
            "Online"
        };

        public static bool IsWritable(string attribute)
        {
            return TryResolve(attribute, out var definition) && definition.Writable;
        }

        /// <summary>True when Openness types the property as a boolean, so callers must pass true or false.</summary>
        public static bool IsBoolean(string attribute)
        {
            return TryResolve(attribute, out var definition) && definition.IsBoolean;
        }

        /// <summary>
        /// Catalog spelling for <paramref name="attribute"/> so responses echo the Openness property name
        /// regardless of the casing or JSON field name the caller used. Returns the trimmed input when unknown.
        /// </summary>
        public static string Normalize(string attribute)
        {
            return TryResolve(attribute, out var definition)
                ? definition.OpennessName
                : (attribute ?? string.Empty).Trim();
        }

        /// <summary>
        /// Openness member behind a catalog property: DisabledAtStartup for Online, otherwise the property itself.
        /// </summary>
        public static string OpennessMember(string attribute)
        {
            return TryResolve(attribute, out var definition)
                ? definition.OpennessMember
                : (attribute ?? string.Empty).Trim();
        }

        /// <summary>
        /// Warning for a write of the raw DisabledAtStartup flag with false, which switches the connection offline in
        /// V21 although the name suggests the opposite; null for every other write.
        /// </summary>
        public static string DescribeInvertedWriteWarning(string attribute, string value)
        {
            if (!string.Equals(Normalize(attribute), DisabledAtStartupProperty, StringComparison.Ordinal)
                || !bool.TryParse((value ?? string.Empty).Trim(), out var flag)
                || flag)
            {
                return null;
            }

            return "DisabledAtStartup=false switches the connection OFFLINE: Openness V21 inverts the flag "
                + "(true = online). Use attribute Online with true or false instead.";
        }

        /// <summary>camelCase JSON field for an Openness property name; the trimmed input when unknown.</summary>
        public static string ToJsonField(string opennessName)
        {
            return TryResolve(opennessName, out var definition)
                ? definition.JsonField
                : (opennessName ?? string.Empty).Trim();
        }

        /// <summary>
        /// Rejects read-only and unknown properties before Openness is touched, so the caller receives the
        /// writable list instead of a bare Openness exception.
        /// </summary>
        public static void EnsureWritable(string attribute)
        {
            var trimmed = (attribute ?? string.Empty).Trim();
            if (!TryResolve(trimmed, out var definition))
            {
                throw new InvalidOperationException(
                    "Unknown HmiConnection property '" + trimmed + "'. Writable properties: "
                    + DescribeWritableProperties() + ". Read-only properties: "
                    + DescribeReadOnlyProperties() + ".");
            }

            if (definition.Writable)
            {
                return;
            }

            throw new InvalidOperationException(
                "Property '" + definition.OpennessName + "' is read-only on HmiConnection: it follows the network "
                + "topology (partner PLC and its interface nodes). Change the partner assignment through network and "
                + "device configuration instead. Writable properties: " + DescribeWritableProperties() + ".");
        }

        public static string DescribeWritableProperties()
        {
            return string.Join(", ", WriteProperties);
        }

        public static string DescribeReadOnlyProperties()
        {
            return string.Join(", ", ReadOnlyProperties);
        }

        /// <summary>camelCase fields returned by <c>connection.get</c>, for the published tool description.</summary>
        public static string DescribeGetJsonFields()
        {
            return string.Join(", ", Definitions.Select(d => d.JsonField));
        }

        /// <summary>camelCase item fields returned by <c>connection.list</c>, for the published tool description.</summary>
        public static string DescribeListJsonFields()
        {
            return string.Join(", ", ListProperties.Select(ToJsonField));
        }

        private static bool TryResolve(string attribute, out PropertyDefinition definition)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(attribute))
            {
                return false;
            }

            var trimmed = attribute.Trim();
            definition = Definitions.Concat(new[] { DisabledAtStartupAlias }).FirstOrDefault(
                d => string.Equals(d.OpennessName, trimmed, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(d.JsonField, trimmed, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        private sealed class PropertyDefinition
        {
            public PropertyDefinition(
                string opennessName,
                string jsonField,
                bool writable,
                bool isBoolean = false,
                string opennessMember = null)
            {
                OpennessName = opennessName;
                JsonField = jsonField;
                Writable = writable;
                IsBoolean = isBoolean;
                OpennessMember = opennessMember ?? opennessName;
            }

            public string OpennessName { get; }

            public string OpennessMember { get; }

            public string JsonField { get; }

            public bool Writable { get; }

            public bool IsBoolean { get; }
        }
    }
}
