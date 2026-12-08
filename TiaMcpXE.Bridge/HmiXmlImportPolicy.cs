// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Rules of the WinCC Unified XML import (feature request "direct access before XML"): every
    /// importXml names why XML is needed, a replace of existing content first returns a plan, and the cost is visible.
    /// Measured in TIA V21 Upd. 3 on a screen with 192 items: export 2:24 min, import 9:24 min; one direct itemSet
    /// about 1 s.
    /// </summary>
    public static class HmiXmlImportPolicy
    {
        public const string NewObject = "newObject";
        public const string NoDirectOperation = "noDirectOperation";
        public const string UserRequestedXml = "userRequestedXml";
        public const string CrossProjectTransfer = "crossProjectTransfer";

        /// <summary>Help topic with the task-to-operation table (TiaHmiUnified(help, topic=directVsXml)).</summary>
        public const string HelpTopic = "directVsXml";

        /// <summary>Seconds per screen item for an import (192 items in 564 s).</summary>
        public const double ImportSecondsPerScreenItem = 2.95;

        /// <summary>Seconds per screen item for an export (192 items in 144 s).</summary>
        public const double ExportSecondsPerScreenItem = 0.75;

        /// <summary>Seconds per changed property written directly (itemSet).</summary>
        public const double DirectSecondsPerChange = 1.0;

        /// <summary>Seconds per HMI tag of a tag table import (estimate; tags are created one by one).</summary>
        public const double ImportSecondsPerTag = 0.5;

        /// <summary>An export followed by an import of the same object within this time is a round trip.</summary>
        public static readonly TimeSpan RoundTripWindow = TimeSpan.FromMinutes(60);

        public static readonly IReadOnlyList<string> Justifications = new[] { NewObject, NoDirectOperation, UserRequestedXml, CrossProjectTransfer };

        private static readonly ConcurrentDictionary<string, DateTime> Exports = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The canonical justification; throws XML_JUSTIFICATION_REQUIRED when it is missing or unknown, and
        /// INVALID_ARGUMENT when noDirectOperation comes without missingOperation.
        /// </summary>
        public static string RequireJustification(string justification, string missingOperation, string target)
        {
            var value = justification?.Trim();
            var match = Justifications.FirstOrDefault(j => string.Equals(j, value, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.XmlJustificationRequired,
                    (string.IsNullOrEmpty(value) ? "importXml needs a justification" : "Unknown justification '" + value + "'")
                    + " (" + string.Join(", ", Justifications) + "). Nothing was imported into " + target + ".",
                    "Change existing objects with direct operations (itemSet, itemBindTag, faceplateInterfaceCopy, set/tag, ...); "
                    + "the task-to-operation table: TiaHmiUnified(help, topic=" + HelpTopic + "). Use XML for a new object, when no "
                    + "direct operation exists (justification noDirectOperation with missingOperation), when the user asked for XML, "
                    + "or for a transfer from another project.",
                    details: new { allowed = Justifications });
            }

            if (match == NoDirectOperation && string.IsNullOrWhiteSpace(missingOperation))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "justification noDirectOperation needs missingOperation: the change no direct operation can make. Nothing was imported.",
                    "Check TiaHmiUnified(help, topic=" + HelpTopic + ") first; most property, binding, interface and event changes have one.");
            }

            return match;
        }

        public static int EstimateScreenImportSeconds(int itemCount)
        {
            return (int)Math.Ceiling(Math.Max(0, itemCount) * ImportSecondsPerScreenItem);
        }

        public static int EstimateScreenExportSeconds(int itemCount)
        {
            return (int)Math.Ceiling(Math.Max(0, itemCount) * ExportSecondsPerScreenItem);
        }

        public static int EstimateTagTableImportSeconds(int tagCount)
        {
            return (int)Math.Ceiling(Math.Max(0, tagCount) * ImportSecondsPerTag);
        }

        public static int EstimateDirectSeconds(int changeCount)
        {
            return (int)Math.Ceiling(Math.Max(0, changeCount) * DirectSecondsPerChange);
        }

        /// <summary>Remembers an export for the round trip hint; the key names kind, device and object.</summary>
        public static void RecordExport(string kind, string device, string name, DateTime utcNow)
        {
            Exports[Key(kind, device, name)] = utcNow;
        }

        /// <summary>The round-trip hint when the same object was exported shortly before this import; otherwise null.</summary>
        public static string RoundTripHint(string kind, string device, string name, DateTime utcNow)
        {
            if (!Exports.TryGetValue(Key(kind, device, name), out var exported) || utcNow - exported > RoundTripWindow || utcNow < exported)
            {
                return null;
            }

            var operations = string.Equals(kind, "tagTable", StringComparison.OrdinalIgnoreCase)
                ? "set/tag, create/tag"
                : "itemSet, itemBindTag, faceplateInterfaceCopy";
            return "Export->import round trip detected on " + name + " (exported " + (int)Math.Round((utcNow - exported).TotalMinutes)
                + " min ago). For property changes use " + operations + " (TiaHmiUnified(help, topic=" + HelpTopic + ")).";
        }

        private static string Key(string kind, string device, string name)
        {
            // The device is left out: a call may name it or take the default, and screen names rarely repeat across devices.
            return (kind ?? string.Empty).Trim() + "|" + (name ?? string.Empty).Trim();
        }
    }
}
