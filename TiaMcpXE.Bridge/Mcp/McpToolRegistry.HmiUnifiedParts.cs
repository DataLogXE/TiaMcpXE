// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: generic part operations (partGet, partCreate, partSet, partDelete) for the nested parts and
    /// compositions below WinCC Unified screens and screen items, HMI tags, and connections.
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PPartPath =
            "Slash-separated path from the root object: a property name selects a part or composition (e.g. TrendAreas, "
            + "Interface, Points, PressedStateTags, Members, Thresholds, DriverProperties); on a composition a segment "
            + "selects an element by name or index (#0). Example: TrendAreas/#0/LeftValueAxes. Empty = the root object.";

        private static IEnumerable<McpToolOperation> BuildHmiUnifiedPartOperations(HmiUnifiedKind kind)
        {
            if (kind.Kind != "screen" && kind.Kind != "tag" && kind.Kind != "connection")
            {
                yield break;
            }

            var prefix = "tia.project.hmi_unified." + kind.BridgeSegment + ".part.";
            var root = new List<McpToolParameter> { Param("path", PProject), Param("device", PDevice) };
            string[] rootRequired;
            string rootText;
            switch (kind.Kind)
            {
                case "screen":
                    root.Add(Param("screenName", PScreenName));
                    root.Add(Param("name", "Screen item name; omit to start at the screen itself."));
                    rootRequired = new[] { "device", "screenName" };
                    rootText = "a screen or screen item (e.g. trend areas, value axes, help lines, selection items, points, "
                        + "pressed state tags, faceplate or custom control Interface, Dynamizations, EventHandlers)";
                    break;
                case "tag":
                    root.Add(Param("name", "HMI tag name."));
                    root.Add(Param("tagTable", PTagTable));
                    rootRequired = new[] { "device", "name" };
                    rootText = "an HMI tag (Members of structured tags, Thresholds, LoggingTags)";
                    break;
                default:
                    root.Add(Param("name", PConnectionName));
                    rootRequired = new[] { "device", "name" };
                    rootText = "a connection (DriverProperties: Value per PropertyName)";
                    break;
            }

            yield return KindOp(
                "partGet",
                kind.Kind,
                prefix + "get",
                "read nested part",
                "Read the object or composition at partPath below " + rootText + ". An object returns its attributes, type "
                + "and compositions with element counts; a composition returns elements[] (index, name, type) and its Create "
                + "overloads. Returns the attributes or the element list.",
                Req(rootRequired),
                root.Concat(new[] { Param("partPath", PPartPath) }).ToArray(),
                readOnly: true);

            yield return KindOp(
                "partCreate",
                kind.Kind,
                prefix + "create",
                "create nested part",
                "Create an element in the composition at partPath below " + rootText + " via Create(), Create(partName), "
                + "Create(enum partName), Create(x, y) for value \"x,y\" (points), or the generic Create<partType>(partName) "
                + "(e.g. Dynamizations: partType TagDynamization, partName the property). partGet on the composition lists "
                + "the valid partType values. Returns: created, partPath, name, index, type.",
                Req(rootRequired.Concat(new[] { "partPath" }).ToArray()),
                root.Concat(new[]
                {
                    Param("partPath", PPartPath),
                    Param("partName", "Optional name or enum value passed to Create (e.g. axis name, or the property name for a dynamization)."),
                    Param("value", "Optional \"x,y\" for Create(Int32, Int32), e.g. a polyline point."),
                    Param("partType", "Optional type for a generic Create<T>(String), short name such as TagDynamization or ScriptDynamization; needs partName.")
                }).ToArray());

            yield return KindOp(
                "partSet",
                kind.Kind,
                prefix + "set",
                "set nested part property",
                "Set one attribute (dotted path allowed) or text (MultilingualText, optional language) of the object at "
                + "partPath below " + rootText + "; value \"\" empties a string property. A string list takes a JSON array or "
                + "comma-separated names, e.g. Tags of Dynamizations/<property>/Trigger (after its Type is Tags): "
                + "[\"TagA\",\"TagB\"]. Returns: updated, partPath, attribute, value.",
                Req(rootRequired.Concat(new[] { "partPath", "attribute", "value" }).ToArray()),
                root.Concat(new[]
                {
                    Param("partPath", PPartPath),
                    Param("attribute", PHmiObjectAttribute),
                    Param("value", PValue),
                    Param("language", PLanguage)
                }).ToArray());

            // The connection's OpcUaAlarm service (GetService<OpcUaAlarm>, DisplayNames/GetNodeId/Import) ended the
            // TIA Portal V21 process in a live test on an OPC UA connection without server address; it is not offered.
            yield return KindOp(
                "partDelete",
                kind.Kind,
                prefix + "delete",
                "delete nested part",
                "Delete the element at partPath below " + rootText + " via Delete(). "
                + (kind.Kind == "tag"
                    ? "The Upper and Lower Threshold cannot be deleted; partDelete switches them off (ValueType None). "
                        + "Returns: deleted, partPath, and for thresholds cleared, note."
                    : kind.Kind == "screen"
                        ? "A faceplate Interface property (Interface/<name>) cannot be deleted; partDelete removes its binding "
                            + "instead (deletes its dynamizations and empties a tag name or text in Value). Returns: deleted, "
                            + "partPath, and for interface properties cleared, propertyName, previousValue, removedDynamizations, note."
                        : "Returns: deleted, partPath."),
                Req(rootRequired.Concat(new[] { "partPath" }).ToArray()),
                root.Concat(new[] { Param("partPath", PPartPath) }).ToArray(),
                destructive: true);
        }
    }
}
