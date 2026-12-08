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
    /// Offline reader for AutomationML (CAEX) files written by the TIA Portal CAx export (<c>CaxProvider.Export</c>):
    /// writer header, instance hierarchy (InternalElements with role class, TypeIdentifier, attributes, addresses),
    /// external interfaces (channels, tags, ports) and internal links. No Openness access; the CAEX namespace is ignored so
    /// CAEX 2.15 (TIA) and 3.0 files read the same way.
    /// </summary>
    internal static class CaxAmlDocument
    {
        internal const int DefaultMaxDepth = 8;
        internal const int MaxMaxDepth = 31;

        /// <summary>Reads <paramref name="path"/>; <paramref name="element"/> narrows the tree to one InternalElement.</summary>
        internal static object Inspect(string path, string element, bool includeTree, int? maxDepth)
        {
            var full = TiaMcpPathGuard.EnsureFileExists(path, "AML");
            XDocument doc;
            try
            {
                doc = XDocument.Load(full, LoadOptions.None);
            }
            catch (XmlException ex)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "The AML file is not well-formed XML: " + ex.Message, "Pass a .aml file written by TiaCax(export) or another CAEX tool.");
            }

            var result = Inspect(doc, element, includeTree, maxDepth);
            result["path"] = full;
            result["fileSize"] = new FileInfo(full).Length;
            return result;
        }

        internal static Dictionary<string, object> Inspect(XDocument doc, string element, bool includeTree, int? maxDepth)
        {
            var root = doc.Root;
            if (root == null || root.Name.LocalName != "CAEXFile")
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "The file is no CAEX document (root element CAEXFile missing).", "TIA CAx files are AutomationML with CAEX schema 2.15.");
            }

            var depth = Math.Max(0, Math.Min(MaxMaxDepth, maxDepth ?? DefaultMaxDepth));
            var hierarchies = Children(root, "InstanceHierarchy").ToList();
            var all = new List<(XElement Node, string Path)>();
            foreach (var hierarchy in hierarchies)
            {
                foreach (var top in Children(hierarchy, "InternalElement"))
                {
                    Collect(top, null, all);
                }
            }

            var roleCounts = all
                .GroupBy(e => Role(e.Node) ?? "(none)", StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var interfaceCounts = all
                .SelectMany(e => Children(e.Node, "ExternalInterface"))
                .GroupBy(i => LastSegment(Attr(i, "RefBaseClassPath")) ?? "(none)", StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["schemaVersion"] = Attr(root, "SchemaVersion"),
                ["fileName"] = Attr(root, "FileName"),
                ["writer"] = ReadWriter(root),
                ["documentVersions"] = ReadDocumentVersions(root),
                ["instanceHierarchies"] = hierarchies.Select(h => Attr(h, "Name")).ToArray(),
                ["elementCount"] = all.Count,
                ["roleCounts"] = roleCounts,
                ["interfaceCounts"] = interfaceCounts,
                ["internalLinkCount"] = root.Descendants().Count(d => d.Name.LocalName == "InternalLink"),
                ["devices"] = all.Where(e => IsRole(e.Node, "Device")).Select(e => DescribeDevice(e.Node, e.Path)).ToArray(),
                ["subnets"] = all.Where(e => IsRole(e.Node, "Subnet")).Select(e => DescribeBrief(e.Node, e.Path)).ToArray(),
                ["ioSystems"] = all.Where(e => IsRole(e.Node, "IoSystem")).Select(e => DescribeBrief(e.Node, e.Path)).ToArray(),
                ["tagTables"] = all.Where(e => IsRole(e.Node, "TagTable")).Select(e => DescribeTagTable(e.Node, e.Path)).ToArray()
            };

            if (!includeTree && string.IsNullOrWhiteSpace(element))
            {
                return result;
            }

            List<(XElement Node, string Path)> starts;
            if (string.IsNullOrWhiteSpace(element))
            {
                starts = hierarchies.SelectMany(h => Children(h, "InternalElement")).Select(e => (e, Name(e))).ToList();
            }
            else
            {
                var key = element.Trim().Trim('/');
                starts = all.Where(e => string.Equals(e.Path, key, StringComparison.OrdinalIgnoreCase)).ToList();
                if (starts.Count == 0)
                {
                    starts = all.Where(e => string.Equals(Name(e.Node), key, StringComparison.OrdinalIgnoreCase)).ToList();
                }

                if (starts.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "No InternalElement named or at path '" + key + "' in the AML file.",
                        "Call TiaCax(inspect) without element; devices[].path lists the element paths.");
                }
            }

            result["element"] = string.IsNullOrWhiteSpace(element) ? null : element.Trim();
            result["maxDepth"] = depth;
            result["tree"] = starts.Select(s => DescribeNode(s.Node, s.Path, depth)).ToArray();
            return result;
        }

        private static void Collect(XElement node, string parentPath, List<(XElement, string)> sink)
        {
            var path = parentPath == null ? Name(node) : parentPath + "/" + Name(node);
            sink.Add((node, path));
            foreach (var child in Children(node, "InternalElement"))
            {
                Collect(child, path, sink);
            }
        }

        private static object ReadWriter(XElement root)
        {
            var header = root.Descendants().FirstOrDefault(d => d.Name.LocalName == "WriterHeader");
            if (header == null)
            {
                return null;
            }

            string Text(string name) => header.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
            return new
            {
                name = Text("WriterName"),
                vendor = Text("WriterVendor"),
                version = Text("WriterVersion"),
                release = Text("WriterRelease"),
                lastWritingDateTime = Text("LastWritingDateTime")
            };
        }

        private static object[] ReadDocumentVersions(XElement root)
        {
            return root.Elements()
                .Where(e => e.Name.LocalName == "AdditionalInformation")
                .SelectMany(e => e.Elements().Where(d => d.Name.LocalName == "Document"))
                .Select(d => (object)new { id = Attr(d, "DocumentIdentifier"), version = Attr(d, "Version") })
                .ToArray();
        }

        private static object DescribeDevice(XElement node, string path)
        {
            var attributes = ScalarAttributes(node);
            var items = node.Descendants().Where(d => d.Name.LocalName == "InternalElement").ToList();
            return new
            {
                name = Name(node),
                path,
                typeIdentifier = Get(attributes, "TypeIdentifier"),
                typeName = Get(attributes, "TypeName"),
                deviceItemCount = items.Count(i => IsRole(i, "DeviceItem")),
                headItems = Children(node, "InternalElement")
                    .SelectMany(rack => new[] { rack }.Concat(Children(rack, "InternalElement")))
                    .Where(i => !string.IsNullOrEmpty(Get(ScalarAttributes(i), "TypeIdentifier")))
                    .Take(20)
                    .Select(i => (object)new
                    {
                        name = Name(i),
                        typeIdentifier = Get(ScalarAttributes(i), "TypeIdentifier"),
                        positionNumber = Get(ScalarAttributes(i), "PositionNumber")
                    })
                    .ToArray()
            };
        }

        private static object DescribeBrief(XElement node, string path)
        {
            return new { name = Name(node), path, attributes = ScalarAttributes(node) };
        }

        private static object DescribeTagTable(XElement node, string path)
        {
            var tags = Children(node, "ExternalInterface")
                .Where(i => string.Equals(LastSegment(Attr(i, "RefBaseClassPath")), "Tag", StringComparison.OrdinalIgnoreCase))
                .Select(i => (object)new { name = Attr(i, "Name"), attributes = ScalarAttributes(i) })
                .ToArray();
            return new { name = Name(node), path, tagCount = tags.Length, tags };
        }

        private static object DescribeNode(XElement node, string path, int remainingDepth)
        {
            var children = Children(node, "InternalElement").ToList();
            var interfaces = Children(node, "ExternalInterface")
                .Select(i => (object)new
                {
                    name = Attr(i, "Name"),
                    @class = LastSegment(Attr(i, "RefBaseClassPath")),
                    attributes = ScalarAttributes(i)
                })
                .ToArray();
            var links = Children(node, "InternalLink")
                .Select(l => (object)new { name = Attr(l, "Name"), sideA = Attr(l, "RefPartnerSideA"), sideB = Attr(l, "RefPartnerSideB") })
                .ToArray();
            return new
            {
                name = Name(node),
                path,
                role = Role(node),
                attributes = ScalarAttributes(node),
                addresses = ReadAddresses(node),
                interfaces = interfaces.Length == 0 ? null : interfaces,
                links = links.Length == 0 ? null : links,
                childCount = children.Count,
                children = remainingDepth <= 0
                    ? null
                    : children.Select(c => DescribeNode(c, path + "/" + Name(c), remainingDepth - 1)).ToArray()
            };
        }

        /// <summary>Address list of a DeviceItem (<c>Attribute Name="Address"</c> with numbered entries).</summary>
        internal static object[] ReadAddresses(XElement node)
        {
            var address = Children(node, "Attribute").FirstOrDefault(a => Attr(a, "Name") == "Address");
            if (address == null)
            {
                return null;
            }

            var entries = Children(address, "Attribute")
                .Select(a => (object)ScalarAttributes(a))
                .ToArray();
            return entries.Length == 0 ? null : entries;
        }

        /// <summary>
        /// Direct attributes with a value; nested attributes are flattened as <c>Parent.Child</c> except the address list
        /// (see <see cref="ReadAddresses"/>). Multilingual values keep the first value.
        /// </summary>
        internal static Dictionary<string, string> ScalarAttributes(XElement node)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var attribute in Children(node, "Attribute"))
            {
                var name = Attr(attribute, "Name");
                if (string.IsNullOrEmpty(name) || name == "Address")
                {
                    continue;
                }

                AddAttribute(map, name, attribute);
            }

            return map;
        }

        private static void AddAttribute(Dictionary<string, string> map, string name, XElement attribute)
        {
            var value = Children(attribute, "Value").FirstOrDefault();
            if (value != null && !map.ContainsKey(name))
            {
                map[name] = value.Value;
            }

            foreach (var nested in Children(attribute, "Attribute"))
            {
                var nestedName = Attr(nested, "Name");
                if (!string.IsNullOrEmpty(nestedName))
                {
                    AddAttribute(map, name + "." + nestedName, nested);
                }
            }
        }

        private static string Role(XElement node)
        {
            var supported = Children(node, "SupportedRoleClass").Select(s => Attr(s, "RefRoleClassPath"))
                .Concat(Children(node, "RoleRequirements").Select(s => Attr(s, "RefBaseRoleClassPath")))
                .FirstOrDefault(p => !string.IsNullOrEmpty(p));
            return LastSegment(supported);
        }

        private static bool IsRole(XElement node, string role)
        {
            return string.Equals(Role(node), role, StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<XElement> Children(XElement parent, string localName)
        {
            return parent.Elements().Where(e => e.Name.LocalName == localName);
        }

        private static string Name(XElement node) => Attr(node, "Name") ?? "?";

        private static string Attr(XElement node, string name) => node.Attribute(name)?.Value;

        private static string Get(Dictionary<string, string> map, string key) => map.TryGetValue(key, out var v) ? v : null;

        internal static string LastSegment(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            var i = path.LastIndexOf('/');
            return i < 0 ? path : path.Substring(i + 1);
        }
    }
}
