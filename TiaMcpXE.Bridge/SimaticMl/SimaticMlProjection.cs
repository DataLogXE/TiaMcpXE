// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Compact JSON-ready view of a <see cref="SimaticMlDocument"/>. Detail levels: <c>summary</c> (header, texts,
    /// member counts, network titles and comments), <c>interface</c> (+ members), <c>full</c> (+ SCL source / LAD-FBD statements).
    /// Null and empty values are omitted to keep results small.
    /// </summary>
    internal static class SimaticMlProjection
    {
        public const string DetailSummary = "summary";
        public const string DetailInterface = "interface";
        public const string DetailFull = "full";

        public sealed class Options
        {
            public string Detail = DetailFull;
            public string Culture;
            public int? Network;
        }

        public static string NormalizeDetail(string detail)
        {
            var value = string.IsNullOrWhiteSpace(detail) ? DetailFull : detail.Trim().ToLowerInvariant();
            if (value != DetailSummary && value != DetailInterface && value != DetailFull)
            {
                throw new ArgumentException("detail must be summary, interface, or full.");
            }

            return value;
        }

        public static Dictionary<string, object> Project(SimaticMlDocument doc, Options options)
        {
            options = options ?? new Options();
            switch (doc.Kind)
            {
                case "block":
                    return ProjectBlock(doc.Block, options);
                case "tagTable":
                    return ProjectTagTable(doc.TagTable, options);
                default:
                    return ProjectType(doc.Type, options);
            }
        }

        private static Dictionary<string, object> ProjectBlock(SimaticMlBlock block, Options options)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            Put(result, "name", block.Name);
            Put(result, "blockType", block.BlockType);
            Put(result, "number", block.Number);
            Put(result, "language", block.Language);
            Put(result, "namespace", block.Namespace);
            Put(result, "secondaryType", block.SecondaryType);
            Put(result, "instanceOf", block.InstanceOfName);
            Put(result, "memoryLayout", block.MemoryLayout);
            var header = new Dictionary<string, object>(StringComparer.Ordinal);
            Put(header, "author", block.HeaderAuthor);
            Put(header, "family", block.HeaderFamily);
            Put(header, "name", block.HeaderName);
            Put(header, "version", block.HeaderVersion);
            Put(result, "header", header);
            Put(result, "title", Texts(block.Title, options));
            Put(result, "comment", Texts(block.Comment, options));

            if (options.Detail == DetailSummary)
            {
                Put(result, "interfaceCounts", block.Interface.Where(s => s.Members.Count > 0).ToDictionary(s => s.Name, s => (object)s.Members.Count));
            }
            else
            {
                Put(result, "interface", Sections(block.Interface, options));
            }

            var networks = block.Networks
                .Where(n => !options.Network.HasValue || n.Index == options.Network.Value)
                .Select(n => ProjectNetwork(n, options))
                .ToList();
            result["networkCount"] = block.Networks.Count;
            Put(result, "networks", networks);
            return result;
        }

        private static Dictionary<string, object> ProjectNetwork(SimaticMlNetwork network, Options options)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["index"] = network.Index
            };
            Put(result, "language", network.Language);
            Put(result, "title", Texts(network.Title, options));
            Put(result, "comment", Texts(network.Comment, options));
            if (network.IsEmpty)
            {
                result["empty"] = true;
            }

            if (options.Detail == DetailSummary)
            {
                return result;
            }

            if (options.Detail == DetailFull)
            {
                Put(result, "scl", network.Scl);
                Put(result, "stl", network.Stl);
                Put(result, "statements", network.Statements);
                Put(result, "warnings", network.Warnings);
            }

            return result;
        }

        private static Dictionary<string, object> ProjectTagTable(SimaticMlTagTable table, Options options)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            Put(result, "name", table.Name);
            result["tagCount"] = table.Tags.Count;
            result["userConstantCount"] = table.UserConstants.Count;
            if (options.Detail != DetailSummary)
            {
                Put(result, "tags", table.Tags.Select(t => Tag(t, options)).ToList());
                Put(result, "userConstants", table.UserConstants.Select(t => Tag(t, options)).ToList());
            }

            return result;
        }

        private static Dictionary<string, object> Tag(SimaticMlTag tag, Options options)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            Put(result, "name", tag.Name);
            Put(result, "dataType", tag.DataType);
            Put(result, "address", tag.Address);
            Put(result, "value", tag.Value);
            Put(result, "comment", Texts(tag.Comment, options));
            return result;
        }

        private static Dictionary<string, object> ProjectType(SimaticMlType type, Options options)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            Put(result, "name", type.Name);
            Put(result, "namespace", type.Namespace);
            Put(result, "title", Texts(type.Title, options));
            Put(result, "comment", Texts(type.Comment, options));
            if (options.Detail == DetailSummary)
            {
                result["memberCount"] = type.Interface.Sum(s => s.Members.Count);
            }
            else
            {
                Put(result, "interface", Sections(type.Interface, options));
            }

            return result;
        }

        private static List<object> Sections(List<SimaticMlSection> sections, Options options)
        {
            return sections
                .Where(s => s.Members.Count > 0)
                .Select(s => (object)new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["section"] = s.Name,
                    ["members"] = s.Members.Select(m => Member(m, options)).ToList()
                })
                .ToList();
        }

        private static Dictionary<string, object> Member(SimaticMlMember member, Options options)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            Put(result, "name", member.Name);
            Put(result, "datatype", member.Datatype);
            Put(result, "startValue", member.StartValue);
            Put(result, "comment", Texts(member.Comment, options));
            if (member.Informative)
            {
                result["informative"] = true;
            }

            if (member.Remanence != null && member.Remanence != "NonRetain")
            {
                result["remanence"] = member.Remanence;
            }

            Put(result, "members", member.Members.Select(m => Member(m, options)).ToList());
            if (member.SubelementCount > 0)
            {
                result["subelementCount"] = member.SubelementCount;
                result["subelements"] = member.Subelements.ToDictionary(p => p.Key, p => (object)p.Value, StringComparer.Ordinal);
                if (member.SubelementCount > member.Subelements.Count)
                {
                    result["subelementsTruncated"] = true;
                }
            }

            return result;
        }

        private static Dictionary<string, string> Texts(SimaticMlText texts, Options options)
        {
            if (texts == null || texts.Count == 0)
            {
                return null;
            }

            var selected = texts
                .Where(p => string.IsNullOrEmpty(options.Culture) || string.Equals(p.Key, options.Culture, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            return selected.Count == 0 ? null : selected;
        }

        private static void Put(Dictionary<string, object> target, string key, object value)
        {
            switch (value)
            {
                case null:
                    return;
                case string s when string.IsNullOrWhiteSpace(s):
                    return;
                case System.Collections.ICollection c when c.Count == 0:
                    return;
                default:
                    target[key] = value;
                    return;
            }
        }
    }
}
