// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Help topics that are not an operation: operation help with topic=&lt;guide&gt; returns them without a TIA session.
    /// directVsXml maps WinCC Unified tasks to the direct operation and says when XML is allowed.
    /// </summary>
    public static class McpHelpGuides
    {
        private sealed class Row
        {
            public string Task;
            public string Operation;
            public string Xml;
            public string Example;
        }

        private static readonly Row[] DirectVsXmlRows =
        {
            new Row
            {
                Task = "Set a property of a screen item (position, size, text, color, format, nested part)",
                Operation = "itemSet (attribute + value, or attributes JSON; nested parts dotted: StraightScale.EndValue)",
                Xml = "no",
                Example = "{\"operation\":\"itemSet\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"IOField_1\",\"attributes\":\"{\\\"Left\\\":20,\\\"Top\\\":10,\\\"BackColor\\\":\\\"#FF0000\\\"}\"}"
            },
            new Row
            {
                Task = "Set an interface property of a faceplate (static value or the tag name of a tag parameter)",
                Operation = "itemSet with attribute Interface/<name>; read the values with itemGet (interface[])",
                Xml = "no",
                Example = "{\"operation\":\"itemSet\",\"objectKind\":\"screen\",\"screenName\":\"Overview\",\"name\":\"instCheckbox_1_Rotation\",\"attribute\":\"Interface/Enable\",\"value\":\"True\"}"
            },
            new Row
            {
                Task = "The same property on many items (e.g. 32 checkbox faceplates)",
                Operation = "itemSet with a wildcard in name or names (list), optionally itemType/containedType; or faceplateInterfaceCopy from one wired instance",
                Xml = "no",
                Example = "{\"operation\":\"itemSet\",\"objectKind\":\"screen\",\"screenName\":\"Overview\",\"name\":\"instCheckbox_*\",\"containedType\":\"FP_Checkbox\",\"attribute\":\"Interface/Enable\",\"value\":\"True\"}"
            },
            new Row
            {
                Task = "Bind an HMI tag to a property (value, threshold, range, bit mapping)",
                Operation = "itemBindTag",
                Xml = "no",
                Example = "{\"operation\":\"itemBindTag\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"Rect_1\",\"tagName\":\"Level\",\"propertyName\":\"BackColor\",\"threshold\":\"100\",\"valueAbove\":\"red\",\"valueBelow\":\"white\"}"
            },
            new Row
            {
                Task = "Bind a member of a structured HMI tag (UDT or array)",
                Operation = "itemBindTag with the member path in tagName (indices of the HMI tag, starting at 0)",
                Xml = "no",
                Example = "{\"operation\":\"itemBindTag\",\"objectKind\":\"screen\",\"screenName\":\"Overview\",\"name\":\"IOField_Count\",\"tagName\":\"DB_Visu.station[0].line[1].slot[7].count\"}"
            },
            new Row
            {
                Task = "Wire many faceplate instances to their own tags",
                Operation = "itemBindTag with name wildcard and {n} in tagName, or faceplateInterfaceCopy with tagReplace",
                Xml = "no",
                Example = "{\"operation\":\"faceplateInterfaceCopy\",\"objectKind\":\"screen\",\"screenName\":\"Overview\",\"source\":\"instMotor_1\",\"targets\":\"instMotor_*\",\"tagReplace\":\"{\\\"from\\\":\\\"_1\\\",\\\"to\\\":\\\"_{n}\\\"}\",\"dryRun\":\"false\"}"
            },
            new Row
            {
                Task = "Remove a binding or dynamization",
                Operation = "itemUnbind (also Interface/<name>; several items with a wildcard in name)",
                Xml = "no",
                Example = "{\"operation\":\"itemUnbind\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"Rect_1\",\"propertyName\":\"BackColor\"}"
            },
            new Row
            {
                Task = "Create or change an event script",
                Operation = "itemEventCreate (scriptEdit/scriptCheck for script text)",
                Xml = "no",
                Example = "{\"operation\":\"itemEventCreate\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"Button_1\",\"eventType\":\"Tapped\",\"script\":\"HMIRuntime.Tags.SysFct.SetTagValue('Start', 1);\"}"
            },
            new Row
            {
                Task = "Script dynamization of a property",
                Operation = "itemBindScript (triggerType, triggerTags)",
                Xml = "no",
                Example = "{\"operation\":\"itemBindScript\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"Text_1\",\"propertyName\":\"Visible\",\"script\":\"return Tags('Mode').Read() == 2;\"}"
            },
            new Row
            {
                Task = "New screen item",
                Operation = "itemCreate (+ attributes, containedType for a faceplate)",
                Xml = "no",
                Example = "{\"operation\":\"itemCreate\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"IOField_2\",\"itemType\":\"HmiIOField\",\"attributes\":\"{\\\"Left\\\":40,\\\"Top\\\":80}\"}"
            },
            new Row
            {
                Task = "Delete screen items",
                Operation = "itemDelete (several with a wildcard; dryRun lists them first)",
                Xml = "no",
                Example = "{\"operation\":\"itemDelete\",\"objectKind\":\"screen\",\"screenName\":\"Main\",\"name\":\"Old_*\",\"dryRun\":\"false\"}"
            },
            new Row
            {
                Task = "Create or change an HMI tag",
                Operation = "create/tag, set/tag (TiaBatch for many)",
                Xml = "no",
                Example = "{\"operation\":\"set\",\"objectKind\":\"tag\",\"name\":\"Level\",\"attributes\":\"{\\\"Connection\\\":\\\"HMI_Connection_1\\\",\\\"PlcTag\\\":\\\"DB_Tank.Level\\\"}\"}"
            },
            new Row
            {
                Task = "Create or change alarms",
                Operation = "create/discreteAlarm, set/discreteAlarm (attributes for several properties), create/analogAlarm",
                Xml = "no",
                Example = "{\"operation\":\"set\",\"objectKind\":\"discreteAlarm\",\"name\":\"Alarm_1\",\"attribute\":\"EventText\",\"value\":\"Pump 1 overload\"}"
            },
            new Row
            {
                Task = "Many different calls at once",
                Operation = "TiaBatch(run), up to 50 calls in one request",
                Xml = "no",
                Example = "{\"tool\":\"TiaBatch\",\"operation\":\"run\",\"calls\":\"[{\\\"tool\\\":\\\"TiaHmiUnified\\\",\\\"operation\\\":\\\"set\\\",\\\"objectKind\\\":\\\"tag\\\",\\\"name\\\":\\\"T1\\\",\\\"attribute\\\":\\\"Comment\\\",\\\"value\\\":\\\"Inlet\\\"}]\"}"
            },
            new Row
            {
                Task = "New large screen from a template (more than about 50 items)",
                Operation = "-",
                Xml = "yes: importXml with justification newObject",
                Example = "{\"operation\":\"importXml\",\"objectKind\":\"screen\",\"name\":\"Line2\",\"importDir\":\"C:\\\\Temp\\\\Screens\",\"justification\":\"newObject\",\"saveFirst\":\"true\"}"
            },
            new Row
            {
                Task = "Transfer a screen or tag table to another project",
                Operation = "-",
                Xml = "yes: exportXml, then importXml with justification crossProjectTransfer",
                Example = "{\"operation\":\"importXml\",\"objectKind\":\"tagTable\",\"name\":\"Motors\",\"importDir\":\"C:\\\\Temp\\\\Tags\",\"justification\":\"crossProjectTransfer\"}"
            }
        };

        /// <summary>Guide topics per tool name.</summary>
        public static IReadOnlyList<string> TopicsFor(string toolName)
        {
            return string.Equals(toolName, "TiaHmiUnified", StringComparison.OrdinalIgnoreCase)
                ? new[] { HmiXmlImportPolicy.HelpTopic }
                : new string[0];
        }

        /// <summary>The guide for a topic of a tool; null when the topic is no guide.</summary>
        public static object TryGet(string toolName, string topic)
        {
            if (!TopicsFor(toolName).Any(t => string.Equals(t, topic?.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            return new
            {
                tool = "TiaHmiUnified",
                topic = HmiXmlImportPolicy.HelpTopic,
                rule = "WinCC Unified: change existing objects ONLY with direct operations. exportXml/importXml are a LAST RESORT: "
                    + "use them only when no direct operation exists for the change (importXml justification noDirectOperation with "
                    + "missingOperation) or when the user explicitly asks for XML (userRequestedXml). Never re-import a whole screen "
                    + "to change a few properties.",
                why = "Measured in TIA V21 Upd. 3 on a screen with 192 items: exportXml 2:24 min, importXml 9:24 min, and the import "
                    + "replaces the whole screen (changes of other users since the export are lost). A direct itemSet takes about 1 s "
                    + "per item. A failing Openness import can end TIA, so importXml runs only on a saved project (saveFirst).",
                enforced = "importXml requires justification; on a screen with items or a table with tags it returns a plan "
                    + "(changedItems, changedProperties, suggestedCalls) until confirmReplace true, and applyAsDirect true writes "
                    + "the differences of a screen file directly.",
                notes = new[]
                {
                    "Every example call also takes device when the project has more than one HMI device.",
                    "Member paths of structured tags use the indices of the HMI tag (the HMI view starts at 0), not those of the PLC.",
                    "Read without files: TiaHmiUnified(get, screen) or itemGet with detail full (properties, dynamizations, interface values)."
                },
                table = DirectVsXmlRows.Select(r => new { task = r.Task, operation = r.Operation, xmlAllowed = r.Xml, example = r.Example }).ToArray()
            };
        }
    }
}
