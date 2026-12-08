// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One explicit text change: the complete new text for one location, formulated by the client (AI).</summary>
    internal sealed class SimaticMlTextEdit
    {
        public string Object;
        public string Location;
        public string Scope;
        public string Culture;
        public string Before;
        public string After;
    }

    /// <summary>Outcome of one <see cref="SimaticMlTextEdit"/>.</summary>
    internal sealed class SimaticMlTextEditResult
    {
        public SimaticMlTextEdit Edit;

        /// <summary>applied | planned | mismatch (current text differs from before) | notFound | rejected</summary>
        public string Status;
        public string Current;
        public string Reason;
    }

    /// <summary>
    /// Applies explicit text edits to a SimaticML document. Addresses texts with the locations reported by
    /// textSearch (block title/comment, network N title/comment, interface Section.member, network N line L for code
    /// comments, tag Name) and writes a new text only where the current text equals <c>before</c>. Never derives texts
    /// itself: there is no pattern replacement. Code, string constants, start values and inherited comments are never
    /// editable.
    /// </summary>
    internal static class SimaticMlTextEditor
    {
        public static readonly string[] EditableScopes =
        {
            "title", "comment", "networkTitle", "networkComment", "interfaceComment", "codeComment", "tagComment"
        };

        private static readonly Regex CodeLocation = new Regex(@"^network (?<n>\d+) line (?<line>\d+)$", RegexOptions.IgnoreCase);

        private sealed class Slot
        {
            public string Scope;
            public string Location;
            public string Culture;
            public int? Network;
            public int? Line;
            public XElement Element;
        }

        /// <summary>Applies (or with <paramref name="dryRun"/> only checks) the edits; one result per edit.</summary>
        public static List<SimaticMlTextEditResult> Apply(XDocument document, IEnumerable<SimaticMlTextEdit> edits, bool dryRun)
        {
            var slots = CollectSlots(document);
            var used = new HashSet<XElement>();
            var results = new List<SimaticMlTextEditResult>();
            foreach (var edit in edits)
            {
                results.Add(ApplyOne(slots, used, edit, dryRun));
            }

            return results;
        }

        /// <summary>Scope implied by a textSearch location (used when an edit has no scope).</summary>
        public static string ScopeOf(string location)
        {
            var value = (location ?? string.Empty).Trim();
            if (value.EndsWith(" title", StringComparison.OrdinalIgnoreCase))
            {
                return value.StartsWith("network ", StringComparison.OrdinalIgnoreCase) ? "networkTitle" : "title";
            }

            if (value.EndsWith(" comment", StringComparison.OrdinalIgnoreCase))
            {
                return value.StartsWith("network ", StringComparison.OrdinalIgnoreCase) ? "networkComment" : "comment";
            }

            if (value.StartsWith("interface ", StringComparison.OrdinalIgnoreCase))
            {
                return "interfaceComment";
            }

            if (value.StartsWith("tag ", StringComparison.OrdinalIgnoreCase))
            {
                return "tagComment";
            }

            return CodeLocation.IsMatch(value) ? "codeComment" : null;
        }

        private static SimaticMlTextEditResult ApplyOne(List<Slot> slots, HashSet<XElement> used, SimaticMlTextEdit edit, bool dryRun)
        {
            var result = new SimaticMlTextEditResult { Edit = edit };
            var scope = string.IsNullOrWhiteSpace(edit.Scope) ? ScopeOf(edit.Location) : edit.Scope.Trim();
            if (scope == null || !EditableScopes.Contains(scope, StringComparer.Ordinal))
            {
                result.Status = "rejected";
                result.Reason = "Only titles and comments are editable (scope " + (scope ?? "unknown") + ").";
                return result;
            }

            List<Slot> candidates;
            var code = CodeLocation.Match(edit.Location ?? string.Empty);
            if (scope == "codeComment" && code.Success)
            {
                var network = int.Parse(code.Groups["n"].Value);
                var line = int.Parse(code.Groups["line"].Value);
                candidates = slots
                    .Where(s => s.Scope == scope && s.Network == network && !used.Contains(s.Element))
                    .OrderBy(s => s.Line == line ? 0 : 1)
                    .ToList();
            }
            else
            {
                candidates = slots
                    .Where(s => s.Scope == scope
                        && string.Equals(s.Location, edit.Location?.Trim(), StringComparison.OrdinalIgnoreCase)
                        && (string.IsNullOrEmpty(edit.Culture) || string.IsNullOrEmpty(s.Culture)
                            || string.Equals(s.Culture, edit.Culture, StringComparison.OrdinalIgnoreCase))
                        && !used.Contains(s.Element))
                    .ToList();
            }

            if (candidates.Count == 0)
            {
                result.Status = "notFound";
                return result;
            }

            // textSearch reports code comments trimmed ("// text" is stored with its leading blank), so they match
            // without surrounding whitespace and keep it when written.
            var trimmedCompare = scope == "codeComment";
            var match = candidates.FirstOrDefault(s => SameText(s.Element.Value, edit.Before))
                ?? (trimmedCompare ? candidates.FirstOrDefault(s => SameText(s.Element.Value.Trim(), edit.Before?.Trim())) : null);
            if (match == null)
            {
                result.Status = "mismatch";
                result.Current = candidates[0].Element.Value;
                result.Reason = "The current text differs from before (changed in TIA meanwhile); search again and reformulate.";
                return result;
            }

            used.Add(match.Element);
            if (!dryRun)
            {
                var after = edit.After ?? string.Empty;
                if (trimmedCompare && !SameText(match.Element.Value, edit.Before))
                {
                    var current = match.Element.Value;
                    var leading = current.Substring(0, current.Length - current.TrimStart().Length);
                    var trailing = current.Substring(current.TrimEnd().Length);
                    after = leading + after.Trim() + trailing;
                }

                match.Element.Value = after;
            }

            result.Status = dryRun ? "planned" : "applied";
            return result;
        }

        private static bool SameText(string current, string before)
        {
            return string.Equals(Normalize(current), Normalize(before), StringComparison.Ordinal);
        }

        private static string Normalize(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n");
        }

        private static List<Slot> CollectSlots(XDocument document)
        {
            var slots = new List<Slot>();
            var obj = document.Root?.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.", StringComparison.Ordinal));
            if (obj == null)
            {
                return slots;
            }

            var objects = SimaticMlDocumentReader.Child(obj, "ObjectList");
            var label = obj.Name.LocalName.StartsWith("SW.Types.", StringComparison.Ordinal) ? "type" : "block";
            AddMultilingual(slots, objects, "Title", "title", label + " title", null);
            AddMultilingual(slots, objects, "Comment", "comment", label + " comment", null);

            var interfaceElement = SimaticMlDocumentReader.Child(SimaticMlDocumentReader.Child(obj, "AttributeList"), "Interface");
            foreach (var section in SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(interfaceElement, "Sections"), "Section"))
            {
                foreach (var member in SimaticMlDocumentReader.Children(section, "Member"))
                {
                    AddMember(slots, member, section.Attribute("Name")?.Value, member.Attribute("Name")?.Value);
                }
            }

            var index = 0;
            foreach (var unit in SimaticMlDocumentReader.Children(objects, "SW.Blocks.CompileUnit"))
            {
                var network = ++index;
                var unitObjects = SimaticMlDocumentReader.Child(unit, "ObjectList");
                AddMultilingual(slots, unitObjects, "Title", "networkTitle", "network " + network + " title", network);
                AddMultilingual(slots, unitObjects, "Comment", "networkComment", "network " + network + " comment", network);
                AddCodeComments(slots, unit, network);
            }

            foreach (var tag in SimaticMlDocumentReader.Children(objects).Where(e => e.Name.LocalName == "SW.Tags.PlcTag" || e.Name.LocalName == "SW.Tags.PlcUserConstant"))
            {
                var name = SimaticMlDocumentReader.Child(SimaticMlDocumentReader.Child(tag, "AttributeList"), "Name")?.Value;
                AddMultilingual(slots, SimaticMlDocumentReader.Child(tag, "ObjectList"), "Comment", "tagComment", "tag " + name, null);
            }

            return slots;
        }

        /// <summary>Code comments with the SCL line number as rendered by <see cref="SimaticMlSclRenderer"/>.</summary>
        private static void AddCodeComments(List<Slot> slots, XElement unit, int network)
        {
            var source = SimaticMlDocumentReader.Child(SimaticMlDocumentReader.Child(SimaticMlDocumentReader.Child(unit, "AttributeList"), "NetworkSource"), "StructuredText");
            if (source == null)
            {
                return;
            }

            var line = 1;
            foreach (var element in source.Descendants())
            {
                var name = element.Name.LocalName;
                if (name == "NewLine")
                {
                    line += int.TryParse(element.Attribute("Num")?.Value, out var n) && n > 0 ? n : 1;
                }
                else if (name == "LineComment" || name == "Comment")
                {
                    foreach (var text in element.Elements().Where(e => e.Name.LocalName == "Text"))
                    {
                        slots.Add(new Slot { Scope = "codeComment", Location = "network " + network + " line " + line, Network = network, Line = line, Element = text });
                        line += text.Value.Count(c => c == '\n');
                    }
                }
            }
        }

        private static void AddMember(List<Slot> slots, XElement member, string section, string path)
        {
            var comment = SimaticMlDocumentReader.Child(member, "Comment");
            var informative = IsTrue(member.Attribute("Informative")?.Value) || IsTrue(comment?.Attribute("Informative")?.Value);
            if (comment != null && !informative)
            {
                foreach (var text in SimaticMlDocumentReader.Children(comment, "MultiLanguageText"))
                {
                    slots.Add(new Slot { Scope = "interfaceComment", Location = "interface " + section + "." + path, Culture = text.Attribute("Lang")?.Value, Element = text });
                }
            }

            var nested = SimaticMlDocumentReader.Children(member, "Member")
                .Concat(SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(member, "Sections"), "Section")
                    .SelectMany(s => SimaticMlDocumentReader.Children(s, "Member")));
            foreach (var child in nested)
            {
                AddMember(slots, child, section, path + "." + child.Attribute("Name")?.Value);
            }
        }

        private static void AddMultilingual(List<Slot> slots, XElement objectList, string composition, string scope, string location, int? network)
        {
            foreach (var mlt in SimaticMlDocumentReader.Children(objectList, "MultilingualText").Where(e => e.Attribute("CompositionName")?.Value == composition))
            {
                foreach (var item in SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(mlt, "ObjectList"), "MultilingualTextItem"))
                {
                    var attributes = SimaticMlDocumentReader.Child(item, "AttributeList");
                    var text = SimaticMlDocumentReader.Child(attributes, "Text");
                    if (text != null && !text.HasElements)
                    {
                        slots.Add(new Slot
                        {
                            Scope = scope,
                            Location = location,
                            Culture = SimaticMlDocumentReader.Child(attributes, "Culture")?.Value,
                            Network = network,
                            Element = text
                        });
                    }
                }
            }
        }

        private static bool IsTrue(string value)
        {
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
