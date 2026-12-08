// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Data block members without export ("Accessing DB value parameter without export", Openness V21):
    /// <c>DataBlock.Interface.Members</c>, <c>MemberComposition.Find("Motor.Speed[0]")</c> and
    /// <c>Member.GetAttribute/SetAttribute</c> for StartValue, Retain, ExternalAccessible, ExternalVisible, ExternalWritable
    /// and Setpoint (read only: DataTypeName, Snapshot, DefaultValue, AssignedProDiagFB). Unlike documentWrite the DB keeps
    /// its object identity.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        /// <summary>Cap on members returned by one memberGet call.</summary>
        internal const int MaxMembersPerCall = 2000;

        /// <summary>Attribute a bare JSON value in memberSet writes.</summary>
        private const string DefaultMemberAttribute = "StartValue";

        /// <summary>Reads the members of one data block, the whole tree or the subtree below <paramref name="memberPath"/>.</summary>
        public static object GetDbMembers(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string memberPath, int maxDepth)
        {
            var method = BlockKind.BridgeMethodPrefix + ".member.get";
            var block = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind, name, groupPath, method, out var deviceName, out _);
            var members = DataBlockMembers(block);
            var depth = maxDepth <= 0 ? 8 : Math.Min(maxDepth, 30);
            string prefix = null;
            if (!string.IsNullOrWhiteSpace(memberPath))
            {
                var found = FindMember(members, memberPath.Trim())
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, MemberNotFoundMessage(members, memberPath.Trim()));
                prefix = CanonicalMemberPath(memberPath);
            }

            var rows = new List<Dictionary<string, object>>();
            var truncated = false;
            foreach (var member in EnumerateMemberComposition(members))
            {
                if (CollectMember(member, null, depth, prefix, rows))
                {
                    truncated = true;
                    break;
                }
            }

            return new
            {
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(block, "Name"),
                blockType = block.GetType().Name,
                count = rows.Count,
                truncated,
                members = rows.ToArray()
            };
        }

        /// <summary>
        /// Writes member attributes from a JSON object: member path → value (StartValue) or → object of attribute → value,
        /// e.g. {"Recipe.speed": "12.5", "Recipe.mode": {"StartValue": "2", "Retain": true}}.
        /// </summary>
        public static object SetDbMembers(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string membersJson)
        {
            var method = BlockKind.BridgeMethodPrefix + ".member.set";
            RequireArg(membersJson, "members", method);
            JsonObject requested;
            try
            {
                requested = JsonNode.Parse(membersJson) as JsonObject ?? throw new ArgumentException("members must be a JSON object.");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("members must be a JSON object of member path to value: " + ex.Message);
            }

            if (requested.Count == 0 || requested.Count > McpBulkArguments.MaxItems)
            {
                throw new ArgumentException("members must name 1 to " + McpBulkArguments.MaxItems + " member paths.");
            }

            var block = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind, name, groupPath, method, out var deviceName, out _);
            var members = DataBlockMembers(block);
            var results = new List<object>();
            foreach (var entry in requested)
            {
                var member = FindMember(members, entry.Key.Trim());
                if (member == null)
                {
                    results.Add(new { member = entry.Key, status = "error", message = MemberNotFoundMessage(members, entry.Key.Trim()) });
                    continue;
                }

                foreach (var pair in MemberAttributeValues(entry.Value))
                {
                    object before = null;
                    try
                    {
                        before = ToJsonFriendly(InvokeMethod(member, "GetAttribute", new object[] { pair.Key }));
                        SetOpennessValue(member, pair.Key, pair.Value);
                        results.Add(new
                        {
                            member = entry.Key,
                            attribute = pair.Key,
                            status = "set",
                            before,
                            after = ToJsonFriendly(InvokeMethod(member, "GetAttribute", new object[] { pair.Key }))
                        });
                    }
                    catch (Exception ex)
                    {
                        results.Add(new { member = entry.Key, attribute = pair.Key, status = "error", before, message = DescribeOpennessError(ex) });
                    }
                }
            }

            var setCount = results.Count(r => (string)r.GetType().GetProperty("status").GetValue(r) == "set");
            return new
            {
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(block, "Name"),
                setCount,
                errorCount = results.Count - setCount,
                results = results.ToArray(),
                hint = setCount > 0 ? "Compile the PLC software (TiaPlcSoftware(compile)) before downloading or exporting the DB." : null
            };
        }

        /// <summary>One block of the PLC by name, searched in all block folders (used by the safety operations).</summary>
        internal static object FindPlcBlock(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name)
        {
            return ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind, name, null, BlockKind.BridgeMethodPrefix + ".find", out _, out _);
        }

        /// <summary>A bare JSON value means StartValue; an object lists attribute → value.</summary>
        internal static List<KeyValuePair<string, object>> MemberAttributeValues(JsonNode value)
        {
            var values = new List<KeyValuePair<string, object>>();
            if (value is JsonObject attributes)
            {
                foreach (var pair in attributes)
                {
                    values.Add(new KeyValuePair<string, object>(pair.Key.Trim(), JsonScalar(pair.Value)));
                }
            }
            else
            {
                values.Add(new KeyValuePair<string, object>(DefaultMemberAttribute, JsonScalar(value)));
            }

            return values;
        }

        private static object JsonScalar(JsonNode node)
        {
            if (node == null)
            {
                return null;
            }

            if (node is JsonValue v && v.TryGetValue(out string s))
            {
                return s;
            }

            return node.ToJsonString().Trim('"');
        }

        private static object DataBlockMembers(object block)
        {
            var blockInterface = TryGetProperty(block, "Interface")
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    TiaOpennessProjectOperations.GetStringProperty(block, "Name") + " is a " + block.GetType().Name
                    + "; Openness exposes Interface.Members only on data blocks (global, instance and array DBs). Read other "
                    + "interfaces with TiaPlcSoftware(get, block).");
            return GetProperty(blockInterface, "Members")
                ?? throw new InvalidOperationException("PlcBlockInterface.Members not found on " + blockInterface.GetType().Name + ".");
        }

        /// <summary>
        /// MemberComposition.Find with the dotted path (documented for structs, UDTs and array elements), then a match on
        /// the canonical path (TIA V21 lists every member flat, array elements as recipe.data.data[0]), then a walk by segment.
        /// </summary>
        private static object FindMember(object members, string path)
        {
            var found = TryFindInComposition(members, path);
            if (found != null)
            {
                return found;
            }

            var canonical = CanonicalMemberPath(path);
            found = EnumerateMemberComposition(members).FirstOrDefault(m =>
                string.Equals(CanonicalMemberPath(TiaOpennessProjectOperations.GetStringProperty(m, "Name")), canonical, StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                return found;
            }

            object current = null;
            var composition = members;
            foreach (var segment in SplitMemberPath(path))
            {
                current = TryFindInComposition(composition, segment)
                    ?? EnumerateMemberComposition(composition)
                        .FirstOrDefault(m => string.Equals(TiaOpennessProjectOperations.GetStringProperty(m, "Name"), segment, StringComparison.OrdinalIgnoreCase));
                if (current == null)
                {
                    return null;
                }

                composition = NestedMembers(current);
            }

            return current;
        }

        private static object TryFindInComposition(object composition, string name)
        {
            if (composition == null)
            {
                return null;
            }

            var find = composition.GetType().GetMethod("Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            if (find == null)
            {
                return null;
            }

            try
            {
                return find.Invoke(composition, new object[] { name });
            }
            catch (TargetInvocationException)
            {
                // Find rejects some path forms; the segment walk in FindMember takes over.
                return null;
            }
        }

        /// <summary>Splits Motor.Speed[0] into Motor, Speed[0]; dots inside quotes or brackets do not split.</summary>
        internal static List<string> SplitMemberPath(string path)
        {
            var segments = new List<string>();
            var current = new System.Text.StringBuilder();
            var bracket = 0;
            var quoted = false;
            foreach (var c in path)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    continue;
                }

                if (!quoted && c == '[')
                {
                    bracket++;
                }
                else if (!quoted && c == ']')
                {
                    bracket--;
                }

                if (c == '.' && !quoted && bracket == 0)
                {
                    segments.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }

                current.Append(c);
            }

            segments.Add(current.ToString().Trim());
            return segments.Where(s => s.Length > 0).ToList();
        }

        /// <summary>
        /// Path as a user writes it: quotes removed and TIA's array element names folded, so recipe.data.data[0].temp becomes
        /// recipe.data[0].temp.
        /// </summary>
        internal static string CanonicalMemberPath(string path)
        {
            var segments = SplitMemberPath(path ?? string.Empty);
            var folded = new List<string>();
            foreach (var segment in segments)
            {
                var bracket = segment.IndexOf('[');
                if (bracket > 0 && folded.Count > 0
                    && string.Equals(folded[folded.Count - 1], segment.Substring(0, bracket), StringComparison.OrdinalIgnoreCase))
                {
                    folded[folded.Count - 1] = segment;
                    continue;
                }

                folded.Add(segment);
            }

            return string.Join(".", folded);
        }

        /// <summary>
        /// Adds the member and its nested members (when Openness nests them) below <paramref name="prefix"/> to
        /// <paramref name="rows"/>; returns true when the cap was hit.
        /// </summary>
        private static bool CollectMember(object member, string parentPath, int maxDepth, string prefix, List<Dictionary<string, object>> rows)
        {
            if (rows.Count >= MaxMembersPerCall)
            {
                return true;
            }

            var memberName = TiaOpennessProjectOperations.GetStringProperty(member, "Name") ?? string.Empty;
            var rawPath = string.IsNullOrEmpty(parentPath) || memberName.StartsWith(parentPath + ".", StringComparison.Ordinal)
                ? memberName
                : parentPath + "." + memberName;
            var path = CanonicalMemberPath(rawPath);
            var segmentCount = SplitMemberPath(path).Count;
            var inScope = prefix == null
                || string.Equals(path, prefix, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(prefix + "[", StringComparison.OrdinalIgnoreCase);
            var prefixDepth = prefix == null ? 0 : SplitMemberPath(prefix).Count;
            var isAncestor = prefix != null
                && (prefix.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase)
                    || prefix.StartsWith(path + "[", StringComparison.OrdinalIgnoreCase));
            if ((!inScope && !isAncestor) || segmentCount - prefixDepth > maxDepth)
            {
                return false;
            }

            if (inScope)
            {
                rows.Add(ReadMemberRow(member, path));
            }

            foreach (var child in EnumerateMemberComposition(NestedMembers(member)))
            {
                if (CollectMember(child, rawPath, maxDepth, prefix, rows))
                {
                    return true;
                }
            }

            return false;
        }

        private static Dictionary<string, object> ReadMemberRow(object member, string path)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = path };
            foreach (var info in GetAttributeInfoList(member))
            {
                var attribute = TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                if (string.IsNullOrEmpty(attribute) || attribute == "Name")
                {
                    continue;
                }

                try
                {
                    var value = ToJsonFriendly(InvokeMethod(member, "GetAttribute", new object[] { attribute }));
                    if (value != null && !(value is string s && s.Length == 0))
                    {
                        row[char.ToLowerInvariant(attribute[0]) + attribute.Substring(1)] = value;
                    }
                }
                catch (Exception ex)
                {
                    // Openness reports some attributes that do not apply to this member (e.g. StartValue of a Struct).
                    row[char.ToLowerInvariant(attribute[0]) + attribute.Substring(1) + "Error"] = DescribeOpennessError(ex);
                }
            }

            return row;
        }

        /// <summary>Nested members of a struct, UDT or array member: CLR property Members, else IEngineeringObject.GetComposition("Members").</summary>
        private static object NestedMembers(object member)
        {
            var property = TryGetProperty(member, "Members");
            if (property != null)
            {
                return property;
            }

            var getComposition = member.GetType().GetInterfaces()
                .Where(i => i.Name == "IEngineeringObject")
                .Select(i => i.GetMethod("GetComposition", new[] { typeof(string) }))
                .FirstOrDefault(m => m != null);
            if (getComposition == null)
            {
                return null;
            }

            try
            {
                return getComposition.Invoke(member, new object[] { "Members" });
            }
            catch (TargetInvocationException)
            {
                // Elementary members have no Members composition.
                return null;
            }
        }

        private static IEnumerable<object> EnumerateMemberComposition(object composition)
        {
            if (!(composition is IEnumerable items))
            {
                yield break;
            }

            foreach (var item in items)
            {
                if (item != null)
                {
                    yield return item;
                }
            }
        }

        private static string MemberNotFoundMessage(object members, string path)
        {
            var top = EnumerateMemberComposition(members)
                .Select(m => TiaOpennessProjectOperations.GetStringProperty(m, "Name"))
                .Where(n => !string.IsNullOrEmpty(n) && n.IndexOf('.') < 0)
                .Take(20)
                .ToList();
            return "Member not found: " + path + ". Top-level members: " + (top.Count == 0 ? "(none)" : string.Join(", ", top))
                + ". Use dotted paths with array indexes, e.g. Recipe.data[0].speed.";
        }
    }
}
