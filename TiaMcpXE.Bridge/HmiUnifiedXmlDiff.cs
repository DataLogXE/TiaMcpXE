// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Compares the custom XML of a WinCC Unified screen or HMI tag table (as exportXml writes it) with the current state,
    /// so importXml can say what a replace would change and which direct calls do the same: per object
    /// (screen item or tag, keyed by Name) the changed properties, each marked direct when one itemSet or set call can
    /// write it.
    /// </summary>
    public static class HmiUnifiedXmlDiff
    {
        /// <summary>One changed property of one object.</summary>
        public sealed class Change
        {
            /// <summary>Property as itemSet/set takes it: Left, StraightScale.EndValue, Interface/Enable; Dynamizations/BackColor for others.</summary>
            public string Property { get; set; }

            /// <summary>The value in the XML file (leaf values only).</summary>
            public string Value { get; set; }

            /// <summary>Language of a changed multilingual text entry.</summary>
            public string Language { get; set; }

            /// <summary>True when one direct call writes it (itemSet attribute + value, or set with attribute + value).</summary>
            public bool Direct { get; set; }
        }

        public sealed class ObjectChanges
        {
            public string Name { get; set; }

            public List<Change> Changes { get; } = new List<Change>();
        }

        public sealed class Result
        {
            public List<string> Added { get; } = new List<string>();

            public List<string> Removed { get; } = new List<string>();

            public List<ObjectChanges> Changed { get; } = new List<ObjectChanges>();

            /// <summary>Changes of the screen or tag table itself (not of its items).</summary>
            public List<Change> OwnerChanges { get; } = new List<Change>();

            public int UnchangedCount { get; set; }

            public int ExistingCount { get; set; }

            public int IncomingCount { get; set; }

            /// <summary>True when every difference can be written by direct calls (nothing added or removed).</summary>
            public bool AllDirect => Added.Count == 0 && Removed.Count == 0
                && OwnerChanges.All(c => c.Direct) && Changed.All(o => o.Changes.All(c => c.Direct));

            public bool HasChanges => Added.Count > 0 || Removed.Count > 0 || OwnerChanges.Count > 0 || Changed.Count > 0;

            /// <summary>Distinct changed properties over all objects, in first-seen order.</summary>
            public List<string> ChangedProperties => OwnerChanges.Concat(Changed.SelectMany(o => o.Changes))
                .Select(c => c.Property).Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Compares two documents: <paramref name="collectionName"/> holds the objects (ScreenItems or HmiTagComposition),
        /// each keyed by its Name element; everything else of the root belongs to the owner. Element names in
        /// <paramref name="ignoredOwnerElements"/> are left out of the owner comparison (e.g. alarms handled elsewhere).
        /// </summary>
        public static Result Compare(XElement current, XElement incoming, string collectionName, IEnumerable<string> ignoredOwnerElements = null)
        {
            if (current == null || incoming == null)
            {
                throw new ArgumentNullException(current == null ? nameof(current) : nameof(incoming));
            }

            var result = new Result();
            var ignored = new HashSet<string>(ignoredOwnerElements ?? Enumerable.Empty<string>(), StringComparer.Ordinal) { collectionName };
            CompareChildren(current, incoming, string.Empty, ignored, result.OwnerChanges);

            var currentItems = Items(current, collectionName);
            var incomingItems = Items(incoming, collectionName);
            result.ExistingCount = currentItems.Count;
            result.IncomingCount = incomingItems.Count;
            foreach (var pair in incomingItems)
            {
                if (!currentItems.TryGetValue(pair.Key, out var existing))
                {
                    result.Added.Add(pair.Key);
                    continue;
                }

                var changes = new List<Change>();
                CompareChildren(existing, pair.Value, string.Empty, new HashSet<string>(StringComparer.Ordinal) { "Name" }, changes);
                if (changes.Count == 0)
                {
                    result.UnchangedCount++;
                }
                else
                {
                    var objectChanges = new ObjectChanges { Name = pair.Key };
                    objectChanges.Changes.AddRange(changes);
                    result.Changed.Add(objectChanges);
                }
            }

            result.Removed.AddRange(currentItems.Keys.Where(k => !incomingItems.ContainsKey(k)));
            return result;
        }

        private static Dictionary<string, XElement> Items(XElement root, string collectionName)
        {
            var items = new Dictionary<string, XElement>(StringComparer.Ordinal);
            var collection = root.Element(collectionName);
            if (collection == null)
            {
                return items;
            }

            foreach (var element in collection.Elements())
            {
                var name = element.Element("Name")?.Value;
                if (!string.IsNullOrEmpty(name) && !items.ContainsKey(name))
                {
                    items[name] = element;
                }
            }

            return items;
        }

        private static void CompareChildren(XElement current, XElement incoming, string prefix, ISet<string> ignored, List<Change> changes)
        {
            var names = incoming.Elements().Select(e => e.Name.LocalName)
                .Concat(current.Elements().Select(e => e.Name.LocalName))
                .Where(n => !ignored.Contains(n))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            foreach (var name in names)
            {
                var a = current.Elements(name).ToList();
                var b = incoming.Elements(name).ToList();
                var path = prefix.Length == 0 ? name : prefix + "." + name;
                if (b.Count == 0)
                {
                    // The file leaves the property out: an import does not write it, so it is no change.
                    continue;
                }

                if (a.Count == 0 && b.Count == 1)
                {
                    // New in the file (e.g. the first dynamization of an item): compared with an empty element.
                    CompareElement(new XElement(b[0].Name), b[0], path, prefix.Length == 0, changes);
                    continue;
                }

                if (a.Count != 1 || b.Count != 1)
                {
                    if (!SameElements(a, b))
                    {
                        changes.Add(new Change { Property = path });
                    }

                    continue;
                }

                CompareElement(a[0], b[0], path, prefix.Length == 0, changes);
            }
        }

        private static void CompareElement(XElement current, XElement incoming, string path, bool topLevel, List<Change> changes)
        {
            if (!incoming.HasElements && !current.HasElements)
            {
                if (!SameText(current.Value, incoming.Value))
                {
                    changes.Add(new Change
                    {
                        Property = path,
                        Value = incoming.Value,
                        // Type is the class of a screen item: another class needs a new item.
                        Direct = !string.Equals(incoming.Name.LocalName, "HmiTagReferenceName", StringComparison.Ordinal)
                            && !(topLevel && string.Equals(path, "Type", StringComparison.Ordinal))
                    });
                }

                return;
            }

            var name = incoming.Name.LocalName;
            if (topLevel && string.Equals(name, "Interface", StringComparison.Ordinal))
            {
                CompareKeyed(current, incoming, "InterfaceProperty", "PropertyName", "Interface/", changes, compareValue: true);
                return;
            }

            if (topLevel && (string.Equals(name, "Dynamizations", StringComparison.Ordinal)
                || string.Equals(name, "PropertyEventHandlers", StringComparison.Ordinal)))
            {
                var childName = string.Equals(name, "Dynamizations", StringComparison.Ordinal) ? "Dynamization" : "PropertyEventHandler";
                CompareKeyed(current, incoming, childName, "PropertyName", name + "/", changes, compareValue: false);
                return;
            }

            if (IsMultilingualText(incoming))
            {
                var currentTexts = current.Elements("Item").ToDictionary(
                    i => i.Element("Language")?.Value ?? string.Empty, i => i.Element("Text")?.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
                foreach (var item in incoming.Elements("Item"))
                {
                    var language = item.Element("Language")?.Value ?? string.Empty;
                    var text = item.Element("Text")?.Value ?? string.Empty;
                    if (!currentTexts.TryGetValue(language, out var old) || !SameText(old, text))
                    {
                        changes.Add(new Change { Property = path, Value = text, Language = language, Direct = topLevel && language.Length > 0 });
                    }
                }

                return;
            }

            if (incoming.Elements().Any(e => incoming.Elements(e.Name).Count() > 1) || incoming.Element("HmiTagReferenceName") != null)
            {
                // Lists (points, events, mapping entries) and tag references are written by other operations.
                if (!SameElements(new List<XElement> { current }, new List<XElement> { incoming }))
                {
                    changes.Add(new Change { Property = path });
                }

                return;
            }

            CompareChildren(current, incoming, path, new HashSet<string>(StringComparer.Ordinal), changes);
        }

        /// <summary>Interface properties, dynamizations and property events by their PropertyName.</summary>
        private static void CompareKeyed(
            XElement current,
            XElement incoming,
            string childName,
            string keyName,
            string prefix,
            List<Change> changes,
            bool compareValue)
        {
            var existing = current.Elements(childName)
                .GroupBy(e => e.Element(keyName)?.Value ?? string.Empty, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in incoming.Elements(childName))
            {
                var key = element.Element(keyName)?.Value ?? string.Empty;
                seen.Add(key);
                existing.TryGetValue(key, out var old);
                if (!compareValue)
                {
                    if (old == null || !XNode.DeepEquals(Normalize(old), Normalize(element)))
                    {
                        changes.Add(new Change { Property = prefix + key });
                    }

                    continue;
                }

                var newValue = element.Element("Value");
                var oldValue = old?.Element("Value");
                if (newValue != null && (oldValue == null || !SameText(oldValue.Value, newValue.Value)))
                {
                    changes.Add(new Change { Property = prefix + key, Value = newValue.Value, Direct = true });
                }

                var newDyn = element.Element("Dynamizations");
                var oldDyn = old?.Element("Dynamizations");
                var newHas = newDyn != null && newDyn.HasElements;
                var oldHas = oldDyn != null && oldDyn.HasElements;
                if ((newHas || oldHas) && (newHas != oldHas || !XNode.DeepEquals(Normalize(oldDyn), Normalize(newDyn))))
                {
                    changes.Add(new Change { Property = prefix + key + " (dynamization)" });
                }
            }

            if (!compareValue)
            {
                foreach (var removed in existing.Keys.Where(k => !seen.Contains(k)))
                {
                    changes.Add(new Change { Property = prefix + removed + " (removed)" });
                }
            }
        }

        private static bool IsMultilingualText(XElement element)
        {
            var children = element.Elements().ToList();
            return children.Count > 0 && children.All(c => c.Name.LocalName == "Item" && c.Element("Language") != null && c.Element("Text") != null);
        }

        private static bool SameElements(List<XElement> a, List<XElement> b)
        {
            return a.Count == b.Count && a.Zip(b, (x, y) => XNode.DeepEquals(Normalize(x), Normalize(y))).All(same => same);
        }

        /// <summary>Copy without whitespace-only text, so indentation of a hand-edited file is no change.</summary>
        private static XElement Normalize(XElement element)
        {
            if (element == null)
            {
                return null;
            }

            var copy = new XElement(element);
            foreach (var text in copy.DescendantNodes().OfType<XText>().ToList())
            {
                if (string.IsNullOrWhiteSpace(text.Value) && text.Parent != null && text.Parent.HasElements)
                {
                    text.Remove();
                }
                else
                {
                    text.Value = NormalizeLineBreaks(text.Value);
                }
            }

            return copy;
        }

        /// <summary>
        /// Equal texts up to line breaks: a file read back from disk has LF where the live object has CR LF (XML parsers
        /// normalize line breaks), e.g. in script code of dynamizations.
        /// </summary>
        private static bool SameText(string a, string b)
        {
            return string.Equals(NormalizeLineBreaks(a), NormalizeLineBreaks(b), StringComparison.Ordinal);
        }

        private static string NormalizeLineBreaks(string text)
        {
            return text?.Replace("\r\n", "\n").Replace('\r', '\n');
        }
    }
}
