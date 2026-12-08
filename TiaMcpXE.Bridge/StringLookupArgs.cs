// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Case-insensitive string-key lookup with bool/int coercion. Used for MCP <c>args</c> dictionaries
    /// (e.g. <c>path</c>, <c>upgrade</c>, <c>processId</c>) inside <see cref="TiaBridgeService"/> and
    /// the TIA Openness operation helpers.
    /// </summary>
    public sealed class StringLookupArgs
    {
        private readonly IReadOnlyDictionary<string, string> _source;

        public StringLookupArgs(IDictionary<string, string> source)
        {
            _source = ToReadOnlyCaseInsensitiveOrWrap(source);
        }

        public string this[string key] => Get(key, null);

        public string Get(string key, string @default)
        {
            return string.IsNullOrWhiteSpace(key) ? @default : TryGet(key) ?? @default;
        }

        /// <summary>Whether <paramref name="key"/> exists in the argument map (case-insensitive), including empty values.</summary>
        public bool HasArgument(string key)
        {
            return TryGetRaw(key, out _);
        }

        /// <summary>Returns the raw string for <paramref name="key"/> if present; otherwise false.</summary>
        public bool TryGetRaw(string key, out string value)
        {
            value = null;
            if (_source == null || string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (_source.TryGetValue(key, out value))
            {
                return true;
            }

            foreach (var k in _source.Keys)
            {
                if (k != null && k.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    value = _source[k];
                    return true;
                }
            }

            return false;
        }

        public bool AsBool(string key)
        {
            return IsTrueString(TryGet(key));
        }

        /// <summary>Boolean argument with a default for a missing or empty value (true/1/yes vs. false/0/no).</summary>
        public bool AsBool(string key, bool @default)
        {
            var raw = TryGet(key);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return @default;
            }

            return IsTrueString(raw);
        }

        public int? AsInt(string key)
        {
            var raw = TryGet(key);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (int.TryParse(raw, out var parsed))
            {
                return parsed;
            }

            return null;
        }

        private string TryGet(string key)
        {
            return TryGetRaw(key, out var v) ? v : null;
        }

        private static IReadOnlyDictionary<string, string> ToReadOnlyCaseInsensitiveOrWrap(
            IDictionary<string, string> d)
        {
            if (d is null)
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            return new Dictionary<string, string>(d, StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsTrueString(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return false;
            }

            return string.Equals(s, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase);
        }
    }
}
