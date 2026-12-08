// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaHmiUnified validate (Validate without compiling) and crossReferenceList
    /// (CrossReferenceService) for every objectKind whose Openness objects offer them.
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PCrossReferenceFilter =
            "Optional CrossReferenceFilter: all (default; the object with its references), withReferences, "
            + "withoutReferences, unused.";

        private static IEnumerable<McpToolOperation> BuildHmiUnifiedCheckOperations(HmiUnifiedKind kind)
        {
            var validate = Array.IndexOf(TiaOpennessHmiUnifiedOperations.ValidatableSegments, kind.BridgeSegment) >= 0;
            var crossReferences = Array.IndexOf(TiaOpennessHmiUnifiedOperations.CrossReferenceSegments, kind.BridgeSegment) >= 0;
            if (!validate && !crossReferences)
            {
                yield break;
            }

            var prefix = "tia.project.hmi_unified." + kind.BridgeSegment + ".";
            var selector = new List<McpToolParameter> { Param("path", PProject), Param("device", PDevice) };
            string[] required;
            string target;
            switch (kind.Kind)
            {
                case "screen":
                    selector.Add(Param("screenName", PScreenName));
                    selector.Add(Param("name", "Optional screen item name; omit to check the screen itself."));
                    required = new[] { "device", "screenName" };
                    target = "one screen or screen item";
                    break;
                case "tag":
                    selector.Add(Param("name", "HMI tag name."));
                    selector.Add(Param("tagTable", PTagTable));
                    required = new[] { "device", "name" };
                    target = "one HMI tag";
                    break;
                case "loggingTag":
                    selector.Add(Param("name", "Logging tag name."));
                    selector.Add(Param("tagName", "Optional HMI tag that owns the logging tag; needed when the name exists on several tags."));
                    selector.Add(Param("tagTable", PTagTable));
                    required = new[] { "device", "name" };
                    target = "one logging tag";
                    break;
                case "runtimeSetting":
                    selector.Add(Param("scope", "Optional runtime settings scope: root (default), opcUa or maxLogin offer Validate()."));
                    required = new[] { "device" };
                    target = "the runtime settings scope";
                    break;
                default:
                    selector.Add(Param("name", kind.Label.Substring(0, 1).ToUpperInvariant() + kind.Label.Substring(1) + " name."));
                    required = new[] { "device", "name" };
                    target = "one " + kind.Label;
                    break;
            }

            if (validate)
            {
                yield return KindOp(
                    "validate",
                    kind.Kind,
                    prefix + "validate",
                    "validate " + kind.Label,
                    "Run Validate() on " + target + " and report the properties Openness flags, e.g. a missing tag "
                    + "connection, an invalid address or an unknown reference, without compiling the HMI software. Use it "
                    + "where TiaHmiUnified(compile, software) is not possible (a Unified Comfort Panel without runtime "
                    + "password). valid true means Openness reported no error for this object only; warnings do not make it "
                    + "invalid. Returns: name, valid, count, errorCount, warningCount, items[].propertyName, items[].errors[], "
                    + "items[].warnings[].",
                    required,
                    selector.ToArray(),
                    readOnly: true);
            }

            if (crossReferences)
            {
                yield return KindOp(
                    "crossReferenceList",
                    kind.Kind,
                    prefix + "cross_reference_list",
                    "list " + kind.Label + " references",
                    "List where " + target + " is used, via GetService<CrossReferenceService>().GetCrossReferences(filter): "
                    + "screens, screen items, alarms, scripts and other objects that reference it. Run it before delete or "
                    + "rename. serviceAvailable false means this object registers no cross-reference service. Returns: "
                    + "name, serviceAvailable, count, truncated, items[] (name, typeName, path, references[] with "
                    + "locations[]: name, access, referenceLocation, referenceType).",
                    required,
                    selector.Concat(new[] { Param("filter", PCrossReferenceFilter) }).ToArray(),
                    readOnly: true);
            }
        }
    }
}
