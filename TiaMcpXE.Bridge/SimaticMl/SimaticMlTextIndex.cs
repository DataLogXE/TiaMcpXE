// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One user-visible text of a PLC object with its location.</summary>
    internal sealed class SimaticMlTextOccurrence
    {
        /// <summary>title | comment | networkTitle | networkComment | interfaceComment | codeComment | stringConstant | startValue | tagComment</summary>
        public string Scope;
        public string Location;
        public int? Network;
        public string Member;
        public int? Line;
        public string Culture;
        public string Text;

        /// <summary>Comment inherited from a type (shown read-only in TIA Portal).</summary>
        public bool Informative;
    }

    /// <summary>Enumerates every searchable text of a <see cref="SimaticMlDocument"/>.</summary>
    internal static class SimaticMlTextIndex
    {
        public static readonly string[] AllScopes =
        {
            "title", "comment", "networkTitle", "networkComment", "interfaceComment", "codeComment", "stringConstant", "startValue", "tagComment"
        };

        /// <summary>Scopes searched when none are given (start values are opt-in).</summary>
        public static readonly string[] DefaultScopes = AllScopes.Where(s => s != "startValue").ToArray();

        public static IEnumerable<SimaticMlTextOccurrence> Enumerate(SimaticMlDocument doc)
        {
            switch (doc.Kind)
            {
                case "block":
                    return Block(doc.Block);
                case "tagTable":
                    return TagTable(doc.TagTable);
                default:
                    return Type(doc.Type);
            }
        }

        private static IEnumerable<SimaticMlTextOccurrence> Block(SimaticMlBlock block)
        {
            foreach (var o in Texts(block.Title, "title", "block title"))
            {
                yield return o;
            }

            foreach (var o in Texts(block.Comment, "comment", "block comment"))
            {
                yield return o;
            }

            foreach (var o in Interface(block.Interface))
            {
                yield return o;
            }

            foreach (var network in block.Networks)
            {
                var label = "network " + network.Index;
                foreach (var o in Texts(network.Title, "networkTitle", label + " title"))
                {
                    o.Network = network.Index;
                    yield return o;
                }

                foreach (var o in Texts(network.Comment, "networkComment", label + " comment"))
                {
                    o.Network = network.Index;
                    yield return o;
                }

                foreach (var c in network.CodeComments.Where(c => !string.IsNullOrWhiteSpace(c.Text)))
                {
                    yield return new SimaticMlTextOccurrence
                    {
                        Scope = "codeComment",
                        Location = label + " line " + c.Line,
                        Network = network.Index,
                        Line = c.Line,
                        Text = c.Text
                    };
                }

                foreach (var s in network.StringConstants)
                {
                    yield return new SimaticMlTextOccurrence
                    {
                        Scope = "stringConstant",
                        Location = s.Line > 0 ? label + " line " + s.Line : label,
                        Network = network.Index,
                        Line = s.Line > 0 ? s.Line : (int?)null,
                        Text = s.Text
                    };
                }
            }
        }

        private static IEnumerable<SimaticMlTextOccurrence> TagTable(SimaticMlTagTable table)
        {
            foreach (var tag in table.Tags.Concat(table.UserConstants))
            {
                foreach (var o in Texts(tag.Comment, "tagComment", "tag " + tag.Name))
                {
                    o.Member = tag.Name;
                    yield return o;
                }
            }
        }

        private static IEnumerable<SimaticMlTextOccurrence> Type(SimaticMlType type)
        {
            return Texts(type.Title, "title", "type title")
                .Concat(Texts(type.Comment, "comment", "type comment"))
                .Concat(Interface(type.Interface));
        }

        private static IEnumerable<SimaticMlTextOccurrence> Interface(IEnumerable<SimaticMlSection> sections)
        {
            foreach (var section in sections)
            {
                foreach (var member in section.Members)
                {
                    foreach (var o in Member(member, section.Name, member.Name))
                    {
                        yield return o;
                    }
                }
            }
        }

        private static IEnumerable<SimaticMlTextOccurrence> Member(SimaticMlMember member, string section, string path)
        {
            foreach (var o in Texts(member.Comment, "interfaceComment", "interface " + section + "." + path))
            {
                o.Member = path;
                o.Informative = member.Informative;
                yield return o;
            }

            if (!string.IsNullOrWhiteSpace(member.StartValue))
            {
                yield return new SimaticMlTextOccurrence
                {
                    Scope = "startValue",
                    Location = "interface " + section + "." + path + " start value",
                    Member = path,
                    Text = member.StartValue,
                    Informative = member.Informative
                };
            }

            foreach (var child in member.Members)
            {
                foreach (var o in Member(child, section, path + "." + child.Name))
                {
                    yield return o;
                }
            }
        }

        private static IEnumerable<SimaticMlTextOccurrence> Texts(SimaticMlText texts, string scope, string location)
        {
            foreach (var pair in texts)
            {
                yield return new SimaticMlTextOccurrence { Scope = scope, Location = location, Culture = pair.Key, Text = pair.Value };
            }
        }
    }
}
