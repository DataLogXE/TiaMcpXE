// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Pure rules for <c>TiaHmiUnified(set, tag)</c>: the order in which several attributes are written and the guidance
    /// for a PlcTag that TIA does not find (user test: "controller tag not found" although the tag existed; the HMI
    /// tag's Connection pointed to another PLC).
    /// </summary>
    internal static class HmiTagAssignmentPlanner
    {
        /// <summary>TIA looks a PlcTag up in the PLC of the tag's Connection, so Connection (and PlcName) go first.</summary>
        private static readonly string[] LeadingAttributes = { "Connection", "PlcName" };

        internal static List<KeyValuePair<string, string>> Order(IEnumerable<KeyValuePair<string, string>> assignments)
        {
            var list = (assignments ?? Enumerable.Empty<KeyValuePair<string, string>>()).ToList();
            return list
                .Select((a, i) => (a, rank: LeadingIndex(a.Key), i))
                .OrderBy(x => x.rank)
                .ThenBy(x => x.i)
                .Select(x => x.a)
                .ToList();
        }

        internal static bool IsPlcTag(string attribute) =>
            string.Equals(attribute?.Trim(), "PlcTag", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the error text is TIA's "controller tag ... was not found".</summary>
        internal static bool IsControllerTagNotFound(string message) =>
            !string.IsNullOrEmpty(message)
            && (message.IndexOf("controller tag", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("Steuerungsvariable", StringComparison.OrdinalIgnoreCase) >= 0)
            && (message.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("nicht gefunden", StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>First segment of a PLC tag path: the data block or the tag name (quotes removed).</summary>
        internal static string PlcObjectName(string plcTag)
        {
            if (string.IsNullOrWhiteSpace(plcTag))
            {
                return null;
            }

            var first = plcTag.Trim().Split('.')[0].Trim().Trim('"');
            return first.Length == 0 ? null : first;
        }

        /// <summary>
        /// Missing prerequisite and options for a PlcTag that TIA did not find. <paramref name="connections"/> maps the
        /// device's connection names to their partner PLC (null partner for unknown).
        /// </summary>
        internal static (List<string> Missing, List<McpGuidanceOption> Options) PlcTagNotFound(
            string device,
            string tagName,
            string tagTable,
            string plcTag,
            string currentConnection,
            string currentPartner,
            IReadOnlyList<KeyValuePair<string, string>> connections)
        {
            var missing = new List<string>
            {
                "TIA looks PLC tag '" + plcTag + "' up in the PLC of the HMI tag's Connection: tag '" + tagName + "' uses "
                + (string.IsNullOrWhiteSpace(currentConnection)
                    ? "no connection"
                    : "connection '" + currentConnection + "'"
                      + (string.IsNullOrWhiteSpace(currentPartner) ? " (partner PLC unknown)" : " to PLC '" + currentPartner + "'"))
                + ", and that PLC has no tag '" + plcTag + "' (or it is not accessible from HMI)."
            };

            var options = new List<McpGuidanceOption>();
            foreach (var connection in (connections ?? Array.Empty<KeyValuePair<string, string>>())
                .Where(c => !string.Equals(c.Key, currentConnection, StringComparison.OrdinalIgnoreCase))
                .Take(3))
            {
                options.Add(new McpGuidanceOption(
                    "useConnection " + connection.Key,
                    "Switches the HMI tag to connection '" + connection.Key + "'"
                    + (string.IsNullOrWhiteSpace(connection.Value) ? string.Empty : " (PLC '" + connection.Value + "')")
                    + " and links the PLC tag in one call; Connection is written first.",
                    new McpGuidanceCall("TiaHmiUnified", "set", McpGuidance.Args(
                        ("objectKind", "tag"),
                        ("device", device),
                        ("name", tagName),
                        ("tagTable", tagTable),
                        ("attributes", "{\"Connection\":\"" + connection.Key + "\",\"PlcTag\":\"" + plcTag + "\"}")))));
            }

            var plcObject = PlcObjectName(plcTag);
            if (!string.IsNullOrWhiteSpace(currentPartner) && plcObject != null)
            {
                options.Add(new McpGuidanceOption(
                    "checkPlcTag",
                    "Read-only: shows whether '" + plcObject + "' exists in PLC '" + currentPartner + "' and its members "
                    + "(a DB member needs 'Accessible from HMI').",
                    new McpGuidanceCall("TiaPlcSoftware", "get", McpGuidance.Args(
                        ("objectKind", "block"), ("device", currentPartner), ("name", plcObject)))));
            }

            if (options.Count == 0 || string.IsNullOrWhiteSpace(currentConnection))
            {
                options.Add(new McpGuidanceOption(
                    "listConnections",
                    "Read-only: lists the device's connections and their partner PLCs.",
                    new McpGuidanceCall("TiaHmiUnified", "list", McpGuidance.Args(("objectKind", "connection"), ("device", device)))));
            }

            return (missing, options);
        }

        private static int LeadingIndex(string key)
        {
            for (var i = 0; i < LeadingAttributes.Length; i++)
            {
                if (string.Equals(key?.Trim(), LeadingAttributes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return LeadingAttributes.Length;
        }
    }
}
