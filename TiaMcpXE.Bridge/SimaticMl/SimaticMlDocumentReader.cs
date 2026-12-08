// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reads SimaticML exports (TIA V21: Interface v5, FlgNet v5, StructuredText v4) into <see cref="SimaticMlDocument"/>.
    /// Elements are matched by local name, so namespace versions do not matter. Pure: no Openness access.
    /// </summary>
    internal static class SimaticMlDocumentReader
    {
        /// <summary>Array start values kept per member; the rest is only counted (large recipe DBs).</summary>
        public const int MaxSubelements = 16;

        public static SimaticMlDocument ReadFile(string path)
        {
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true }))
            {
                return Read(XDocument.Load(reader, LoadOptions.None));
            }
        }

        public static SimaticMlDocument Read(string xml)
        {
            using (var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true }))
            {
                return Read(XDocument.Load(reader, LoadOptions.None));
            }
        }

        public static SimaticMlDocument Read(XDocument document)
        {
            var root = document.Root ?? throw new InvalidDataException("SimaticML document has no root element.");
            var doc = new SimaticMlDocument
            {
                EngineeringVersion = Child(root, "Engineering")?.Attribute("version")?.Value
            };

            var obj = root.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.", StringComparison.Ordinal))
                ?? throw new InvalidDataException("SimaticML document contains no SW.* object.");
            var local = obj.Name.LocalName;
            if (local.StartsWith("SW.Blocks.", StringComparison.Ordinal))
            {
                doc.Kind = "block";
                doc.Block = ReadBlock(obj);
            }
            else if (local == "SW.Tags.PlcTagTable")
            {
                doc.Kind = "tagTable";
                doc.TagTable = ReadTagTable(obj);
            }
            else if (local.StartsWith("SW.Types.", StringComparison.Ordinal))
            {
                doc.Kind = "type";
                doc.Type = ReadType(obj);
            }
            else
            {
                throw new InvalidDataException("Unsupported SimaticML object: " + local);
            }

            return doc;
        }

        private static SimaticMlBlock ReadBlock(XElement obj)
        {
            var attributes = Child(obj, "AttributeList");
            var block = new SimaticMlBlock
            {
                BlockType = obj.Name.LocalName.Substring("SW.Blocks.".Length),
                Name = Value(attributes, "Name"),
                Namespace = NullIfEmpty(Value(attributes, "Namespace")),
                Language = Value(attributes, "ProgrammingLanguage"),
                MemoryLayout = Value(attributes, "MemoryLayout"),
                SecondaryType = Value(attributes, "SecondaryType"),
                InstanceOfName = Value(attributes, "InstanceOfName"),
                HeaderAuthor = NullIfEmpty(Value(attributes, "HeaderAuthor")),
                HeaderFamily = NullIfEmpty(Value(attributes, "HeaderFamily")),
                HeaderName = NullIfEmpty(Value(attributes, "HeaderName")),
                HeaderVersion = NullIfEmpty(Value(attributes, "HeaderVersion"))
            };
            if (int.TryParse(Value(attributes, "Number"), out var number))
            {
                block.Number = number;
            }

            block.Interface = ReadInterface(Child(attributes, "Interface"));
            var objects = Child(obj, "ObjectList");
            ReadTitleAndComment(objects, block.Title, block.Comment);

            var index = 0;
            foreach (var unit in Children(objects, "SW.Blocks.CompileUnit"))
            {
                block.Networks.Add(ReadNetwork(unit, ++index));
            }

            return block;
        }

        private static SimaticMlNetwork ReadNetwork(XElement unit, int index)
        {
            var attributes = Child(unit, "AttributeList");
            var network = new SimaticMlNetwork
            {
                Index = index,
                Language = Value(attributes, "ProgrammingLanguage")
            };
            ReadTitleAndComment(Child(unit, "ObjectList"), network.Title, network.Comment);

            var source = Child(attributes, "NetworkSource")?.Elements().FirstOrDefault();
            if (source == null)
            {
                network.SourceKind = "empty";
                return network;
            }

            switch (source.Name.LocalName)
            {
                case "StructuredText":
                    network.SourceKind = "scl";
                    SimaticMlSclRenderer.Render(source, network);
                    break;
                case "FlgNet":
                    network.SourceKind = "flgnet";
                    SimaticMlFlgNetRenderer.Render(source, network);
                    break;
                case "StatementList":
                    network.SourceKind = "stl";
                    SimaticMlStlRenderer.Render(source, network);
                    break;
                case "Graph":
                    network.SourceKind = "graph";
                    network.Warnings.Add("GRAPH networks are not rendered.");
                    break;
                default:
                    network.SourceKind = "other";
                    network.Warnings.Add("Network source '" + source.Name.LocalName + "' is not rendered.");
                    break;
            }

            return network;
        }

        private static SimaticMlTagTable ReadTagTable(XElement obj)
        {
            var table = new SimaticMlTagTable { Name = Value(Child(obj, "AttributeList"), "Name") };
            var objects = Child(obj, "ObjectList");
            foreach (var element in Children(objects))
            {
                var local = element.Name.LocalName;
                if (local != "SW.Tags.PlcTag" && local != "SW.Tags.PlcUserConstant")
                {
                    continue;
                }

                var attributes = Child(element, "AttributeList");
                var tag = new SimaticMlTag
                {
                    Name = Value(attributes, "Name"),
                    DataType = Value(attributes, "DataTypeName"),
                    Address = NullIfEmpty(Value(attributes, "LogicalAddress")),
                    Value = NullIfEmpty(Value(attributes, "Value"))
                };
                ReadTitleAndComment(Child(element, "ObjectList"), null, tag.Comment);
                (local == "SW.Tags.PlcTag" ? table.Tags : table.UserConstants).Add(tag);
            }

            return table;
        }

        private static SimaticMlType ReadType(XElement obj)
        {
            var attributes = Child(obj, "AttributeList");
            var type = new SimaticMlType
            {
                Name = Value(attributes, "Name"),
                Namespace = NullIfEmpty(Value(attributes, "Namespace")),
                Interface = ReadInterface(Child(attributes, "Interface"))
            };
            ReadTitleAndComment(Child(obj, "ObjectList"), type.Title, type.Comment);
            return type;
        }

        private static List<SimaticMlSection> ReadInterface(XElement interfaceElement)
        {
            var sections = new List<SimaticMlSection>();
            var container = Child(interfaceElement, "Sections");
            foreach (var section in Children(container, "Section"))
            {
                sections.Add(new SimaticMlSection
                {
                    Name = section.Attribute("Name")?.Value,
                    Members = Children(section, "Member").Select(ReadMember).ToList()
                });
            }

            return sections;
        }

        private static SimaticMlMember ReadMember(XElement element)
        {
            var member = new SimaticMlMember
            {
                Name = element.Attribute("Name")?.Value,
                Datatype = element.Attribute("Datatype")?.Value,
                Remanence = element.Attribute("Remanence")?.Value,
                Informative = string.Equals(element.Attribute("Informative")?.Value, "true", StringComparison.OrdinalIgnoreCase),
                StartValue = Child(element, "StartValue")?.Value
            };

            var comment = Child(element, "Comment");
            if (comment != null)
            {
                if (string.Equals(comment.Attribute("Informative")?.Value, "true", StringComparison.OrdinalIgnoreCase))
                {
                    member.Informative = true;
                }

                foreach (var text in Children(comment, "MultiLanguageText"))
                {
                    AddText(member.Comment, text.Attribute("Lang")?.Value, text.Value);
                }
            }

            // Struct members are direct children; UDT / multi-instance members come wrapped in Sections/Section.
            member.Members.AddRange(Children(element, "Member").Select(ReadMember));
            foreach (var nested in Children(Child(element, "Sections"), "Section"))
            {
                member.Members.AddRange(Children(nested, "Member").Select(ReadMember));
            }

            foreach (var sub in Children(element, "Subelement"))
            {
                member.SubelementCount++;
                if (member.Subelements.Count < MaxSubelements)
                {
                    member.Subelements.Add(new KeyValuePair<string, string>(
                        sub.Attribute("Path")?.Value ?? string.Empty,
                        Child(sub, "StartValue")?.Value));
                }
            }

            return member;
        }

        /// <summary>Reads MultilingualText Title/Comment children of an ObjectList (title may be null to skip).</summary>
        private static void ReadTitleAndComment(XElement objectList, SimaticMlText title, SimaticMlText comment)
        {
            foreach (var text in Children(objectList, "MultilingualText"))
            {
                var composition = text.Attribute("CompositionName")?.Value;
                var target = composition == "Title" ? title : composition == "Comment" ? comment : null;
                if (target == null)
                {
                    continue;
                }

                foreach (var item in Children(Child(text, "ObjectList"), "MultilingualTextItem"))
                {
                    var attributes = Child(item, "AttributeList");
                    AddText(target, Value(attributes, "Culture"), Value(attributes, "Text"));
                }
            }
        }

        private static void AddText(SimaticMlText target, string culture, string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                target[culture ?? string.Empty] = text;
            }
        }

        internal static XElement Child(XElement parent, string localName)
        {
            return parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        }

        internal static IEnumerable<XElement> Children(XElement parent, string localName = null)
        {
            return parent == null
                ? Enumerable.Empty<XElement>()
                : parent.Elements().Where(e => localName == null || e.Name.LocalName == localName);
        }

        private static string Value(XElement attributes, string localName)
        {
            return Child(attributes, localName)?.Value;
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }
}
