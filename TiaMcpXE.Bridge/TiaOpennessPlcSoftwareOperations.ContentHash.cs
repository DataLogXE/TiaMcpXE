// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// contentHash of PLC objects and the expectedContentHash guard of writes: a client reads an object, keeps its hash,
    /// and a later write is refused with CONTENT_CHANGED when the object changed in between (another client, the TIA user).
    /// Blocks and PLC data types hash their FingerprintProvider fingerprints (code, interface, comments, properties ...),
    /// so compiling does not change the hash; tag and watch tables hash ModifiedTimeStamp.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        /// <summary>Value of expectedContentHash for an object that must not exist yet (create, import of a new object).</summary>
        public const string AbsentContentHash = "absent";

        public const string ExpectedContentHashKey = "expectedContentHash";

        private static readonly string[] BlockStampProperties = { "ModifiedDate", "InterfaceModifiedDate", "CodeModifiedDate" };

        private static readonly string[] TableStampProperties = { "ModifiedTimeStamp", "ModifiedDate" };

        /// <summary>objectKind of a TiaPlcSoftware bridge method that supports contentHash, or null.</summary>
        public static string ContentHashKindOfMethod(string normalizedMethod)
        {
            if (string.IsNullOrEmpty(normalizedMethod))
            {
                return null;
            }

            foreach (var kind in new[] { BlockKind, TypeKind, TagTableKind, WatchTableKind })
            {
                if (normalizedMethod.StartsWith(kind.BridgeMethodPrefix + ".", StringComparison.Ordinal))
                {
                    return kind.Kind;
                }
            }

            return null;
        }

        /// <summary>
        /// Parses expectedContentHash: a JSON object of object name to hash, or a single hash for the object named by
        /// <paramref name="name"/>. Hash "absent" means the object must not exist.
        /// </summary>
        public static IReadOnlyDictionary<string, string> ParseExpectedContentHashes(string raw, string name, string method)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return map;
            }

            var text = raw.Trim();
            if (text.StartsWith("{", StringComparison.Ordinal))
            {
                JsonObject obj;
                try
                {
                    obj = JsonNode.Parse(text) as JsonObject;
                }
                catch (JsonException ex)
                {
                    throw new ArgumentException("expectedContentHash is not valid JSON: " + ex.Message);
                }

                if (obj == null || obj.Count == 0)
                {
                    throw new ArgumentException("expectedContentHash must be a hash or a non-empty JSON object of object name to hash.");
                }

                foreach (var pair in obj)
                {
                    var value = pair.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                    if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(value))
                    {
                        throw new ArgumentException("expectedContentHash entry '" + pair.Key + "' needs a hash string (or \"absent\").");
                    }

                    map[pair.Key.Trim()] = value.Trim();
                }

                return map;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException(
                    "A single expectedContentHash needs args.name; " + method + " writes objects named in other arguments, so pass "
                    + "a JSON object of object name to hash, e.g. {\"FB_Pump\":\"3f2a...\"}.");
            }

            map[name.Trim()] = text;
            return map;
        }

        /// <summary>
        /// Compares the current contentHash of every object in <paramref name="expected"/>; throws CONTENT_CHANGED listing
        /// each mismatch with its current hash.
        /// </summary>
        public static void CheckExpectedContentHashes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string groupPath,
            IReadOnlyDictionary<string, string> expected,
            string method)
        {
            var current = ComputeContentHashes(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, objectKind, groupPath, expected.Keys, method);
            var changed = new List<object>();
            foreach (var pair in expected)
            {
                var now = current[pair.Key];
                if (!string.Equals(now, pair.Value, StringComparison.OrdinalIgnoreCase))
                {
                    changed.Add(new { name = pair.Key, expected = pair.Value, current = now });
                }
            }

            if (changed.Count > 0)
            {
                var first = changed.Count == 1 ? expected.Keys.First(k => !string.Equals(current[k], expected[k], StringComparison.OrdinalIgnoreCase)) : null;
                throw new TiaMcpException(
                    McpErrorCodes.ContentChanged,
                    first != null
                        ? objectKind + " " + first + " changed since it was read (expectedContentHash does not match); nothing was written."
                        : changed.Count + " objects changed since they were read (expectedContentHash does not match); nothing was written.",
                    "Read the object again (TiaPlcSoftware(get) or attributeGet), merge your change into the current content, and "
                        + "write with its new contentHash. details.changed lists the current hashes.",
                    null,
                    new { changed });
            }
        }

        /// <summary>contentHash of each named object, "absent" for objects that do not exist.</summary>
        public static Dictionary<string, string> ComputeContentHashes(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string groupPath,
            IEnumerable<string> names,
            string method)
        {
            var kind = KindByName(objectKind);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out _);
            var root = ResolveGroupByPath(sw, null, kind);
            var start = string.IsNullOrWhiteSpace(groupPath) ? root : ResolveGroupByPath(sw, groupPath, kind);
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names)
            {
                var item = FindItemRecursive(start, name.Trim(), kind, out _, NormalizeGroupPath(groupPath))
                    ?? (ReferenceEquals(start, root) ? null : FindItemRecursive(root, name.Trim(), kind, out _, string.Empty));
                result[name] = item == null ? AbsentContentHash : ContentHash(sw, item, kind);
            }

            return result;
        }

        /// <summary>contentHash of one block, type, tag table or watch table (32 hex characters), or null when unavailable.</summary>
        private static string ContentHash(object plcSoftware, object item, PlcObjectKindInfo kind)
        {
            var parts = new List<string> { kind.Kind, TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? string.Empty };
            if (ReferenceEquals(kind, BlockKind) || ReferenceEquals(kind, TypeKind))
            {
                var prints = ReadFingerprints(plcSoftware, item);
                if (prints != null && prints.Count > 0)
                {
                    parts.AddRange(prints.Select(p => p.Key + "=" + p.Value));
                }
                else
                {
                    parts.AddRange(StampValues(item, BlockStampProperties));
                }

                var knowHowProtected = TryGetNullableBool(item, "IsKnowHowProtected");
                if (knowHowProtected.HasValue)
                {
                    parts.Add(knowHowProtected.Value ? "khp" : "open");
                }
            }
            else
            {
                var stamp = StampValues(item, TableStampProperties).ToList();
                if (stamp.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        kind.Kind + " " + parts[1] + " offers no ModifiedTimeStamp; contentHash is not available for it.");
                }

                parts.AddRange(stamp);
            }

            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", parts)));
                return BitConverter.ToString(bytes, 0, 16).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>contentHash of one resolved object for read results; null when it cannot be computed.</summary>
        private static string TryContentHash(object plcSoftware, object item, PlcObjectKindInfo kind)
        {
            try
            {
                return ContentHash(plcSoftware, item, kind);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                TiaMcpCallContext.AddNotice("contentHash of " + kind.Kind + " could not be computed: " + DescribeOpennessError(ex));
                return null;
            }
        }

        private static SortedDictionary<string, string> ReadFingerprints(object plcSoftware, object item)
        {
            var providerType = plcSoftware?.GetType().Assembly.GetType("Siemens.Engineering.SW.FingerprintProvider", false);
            if (providerType == null)
            {
                return null;
            }

            var provider = GetGenericService(item, providerType);
            if (provider == null || !(InvokeMethodNamed(provider, "GetFingerprints", new object[0]) is IEnumerable seq))
            {
                return null;
            }

            var prints = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in seq)
            {
                prints[TryGetProperty(f, "Id")?.ToString() ?? "?"] = TryGetProperty(f, "Value")?.ToString();
            }

            return prints;
        }

        private static IEnumerable<string> StampValues(object item, IEnumerable<string> properties)
        {
            foreach (var property in properties)
            {
                var value = TryGetProperty(item, property);
                if (value != null)
                {
                    yield return property + "=" + (value is DateTime dt ? dt.ToString("o") : value.ToString());
                }
            }
        }

        /// <summary>Openness error text for other operation classes (VCI).</summary>
        internal static string DescribeError(Exception ex)
        {
            return DescribeOpennessError(ex);
        }

        /// <summary>
        /// A PLC object for a project service such as VCI: objectKind block, type, tagTable, watchTable or technologyObject by
        /// name, or plcSoftware for the PLC software itself (its name in <paramref name="softwareName"/>).
        /// </summary>
        internal static object ResolvePlcObjectForService(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string objectKind, string name, string groupPath,
            string method, out string softwareName)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out _);
            softwareName = TiaOpennessProjectOperations.GetStringProperty(sw, "Name");
            if (string.Equals(objectKind, "plcSoftware", StringComparison.Ordinal))
            {
                return sw;
            }

            return ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, KindByName(objectKind), name, groupPath, method, out _, out _);
        }
    }
}
