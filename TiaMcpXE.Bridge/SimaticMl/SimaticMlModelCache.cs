// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// LRU cache of parsed SimaticML documents keyed by <c>project|plc|kind|name</c>. An entry is valid only while the
    /// object's modification stamp (e.g. ModifiedDate|CompileDate|IsConsistent) is unchanged, so repeated reads and
    /// searches skip the Openness export.
    /// </summary>
    internal sealed class SimaticMlModelCache
    {
        public const int DefaultMaxEntries = 1000;
        public const long DefaultMaxBytes = 256L * 1024 * 1024;

        public static readonly SimaticMlModelCache Shared = new SimaticMlModelCache(DefaultMaxEntries, DefaultMaxBytes);

        private readonly object _gate = new object();
        private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new Dictionary<string, LinkedListNode<Entry>>(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<Entry> _lru = new LinkedList<Entry>();
        private readonly int _maxEntries;
        private readonly long _maxBytes;
        private long _bytes;

        private sealed class Entry
        {
            public string Key;
            public string Stamp;
            public SimaticMlDocument Document;
            public long Bytes;
        }

        public SimaticMlModelCache(int maxEntries, long maxBytes)
        {
            _maxEntries = Math.Max(1, maxEntries);
            _maxBytes = Math.Max(1, maxBytes);
        }

        private const char ScopeSeparator = '#';

        [ThreadStatic]
        private static string _currentScope;

        /// <summary>
        /// Cache partition of the TIA session running on the current (STA) thread. Each session sets its own scope, so two
        /// TIA instances with equally named projects never share entries, and a session loss clears only its own entries.
        /// </summary>
        public static string CurrentScope
        {
            get => _currentScope;
            set => _currentScope = value;
        }

        public static string Key(string project, string plc, string kind, string name)
        {
            var key = (project ?? string.Empty) + "|" + (plc ?? string.Empty) + "|" + kind + "|" + name;
            var scope = _currentScope;
            return string.IsNullOrEmpty(scope) ? key : scope + ScopeSeparator + key;
        }

        /// <summary>Removes the entries of one session scope (see <see cref="CurrentScope"/>).</summary>
        public void ClearScope(string scope)
        {
            if (string.IsNullOrEmpty(scope))
            {
                Clear();
                return;
            }

            var prefix = scope + ScopeSeparator;
            lock (_gate)
            {
                var node = _lru.First;
                while (node != null)
                {
                    var next = node.Next;
                    if (node.Value.Key.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        RemoveNode(node);
                    }

                    node = next;
                }
            }
        }

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count;
                }
            }
        }

        public bool TryGet(string key, string stamp, out SimaticMlDocument document)
        {
            lock (_gate)
            {
                document = null;
                if (!_entries.TryGetValue(key, out var node))
                {
                    return false;
                }

                if (!string.Equals(node.Value.Stamp, stamp, StringComparison.Ordinal))
                {
                    RemoveNode(node);
                    return false;
                }

                _lru.Remove(node);
                _lru.AddFirst(node);
                document = node.Value.Document;
                return true;
            }
        }

        /// <param name="approxBytes">Approximate memory weight (the XML file size is a good proxy).</param>
        public void Put(string key, string stamp, SimaticMlDocument document, long approxBytes)
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var existing))
                {
                    RemoveNode(existing);
                }

                var node = _lru.AddFirst(new Entry { Key = key, Stamp = stamp, Document = document, Bytes = Math.Max(1, approxBytes) });
                _entries[key] = node;
                _bytes += node.Value.Bytes;
                while ((_entries.Count > _maxEntries || _bytes > _maxBytes) && _lru.Last != null && _lru.Last != node)
                {
                    RemoveNode(_lru.Last);
                }
            }
        }

        public void Invalidate(string key)
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var node))
                {
                    RemoveNode(node);
                }
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _entries.Clear();
                _lru.Clear();
                _bytes = 0;
            }
        }

        private void RemoveNode(LinkedListNode<Entry> node)
        {
            _entries.Remove(node.Value.Key);
            _lru.Remove(node);
            _bytes -= node.Value.Bytes;
        }
    }
}
