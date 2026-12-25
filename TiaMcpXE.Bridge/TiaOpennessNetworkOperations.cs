// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Openness hardware network features: <c>NetworkInterface</c>, <c>Node</c>, <c>Subnet</c>, <c>NetworkPort</c>, IO-Systeme (Reflection).
    /// </summary>
    internal static partial class TiaOpennessNetworkOperations
    {
        private const string ProfinetSubnetKind = "Profinet";
        private const string EthernetSubnetTypeIdentifier = "System:Subnet.Ethernet";
        private static readonly string[] ProfinetDeviceNumberAttributeCandidates =
        {
            "DeviceNumber",
            "PnDeviceNumber",
            "ProfinetDeviceNumber",
            "ProfinetDeviceNo",
            "PnDeviceNo",
            "StationNumber",
            "StationNo"
        };

        public static object NetworkInterfacesDiscover(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey?.Trim() ?? string.Empty, out var device, out var dh))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey + ". " + dh);
            }

            var items = new List<object>();
            if (TiaOpennessProjectOperations.GetStringProperty(device, "Name") is not { } devName)
            {
                throw new InvalidOperationException("Device has no Name.");
            }

            WalkForDiscovery(asm, device, null, string.Empty, devName, items);
            ApplyInterfaceDiscoveryEnrichment(asm, device, items);
            return new
            {
                deviceKey = deviceKey,
                count = items.Count,
                items,
                summary = "Network feature rows: " + items.Count
            };
        }

        public static object NetworkInterfacesGet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var (device, ifRow) = ResolveOneInterfaceRow(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _);
            return new
            {
                deviceKey,
                deviceItemPath,
                ifRow
            };
        }

        public static object NetworkNodeGetAttributes(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex)
        {
            var node = ResolveNode(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out var nodeInfos, out _);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in GetAttributeNameCandidates(node).Take(200))
            {
                if (TryGetNodeAttributeString(node, k, out var v) && v != null)
                {
                    map[k] = v;
                }
            }

            if (map.Count == 0)
            {
                if (TiaOpennessProjectOperations.TryInvokeAny(node, "GetAttribute", out var single, "Name"))
                {
                    map["Name"] = single?.ToString() ?? string.Empty;
                }
            }

            var connectedSubnetName = TryGetConnectedSubnetName(node);

            var pnDeviceNumber = default(int?);
            var pnMeta = default(object);
            if (TryResolveProfinetDeviceNumber(
                    asm,
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey,
                    deviceKey,
                    deviceItemPath,
                    node,
                    nodeInfos,
                    out var resolvedPn,
                    out pnMeta))
            {
                pnDeviceNumber = resolvedPn;
            }

            return new
            {
                deviceKey,
                deviceItemPath,
                nodeIndex = nodeIndex ?? 0,
                attributes = map,
                connectedSubnetName,
                pnDeviceNumber,
                pnDeviceNumberMeta = pnMeta
            };
        }

        public static object NetworkNodeSetAttributes(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string attributesJson)
        {
            if (string.IsNullOrWhiteSpace(attributesJson))
            {
                throw new ArgumentException("args.attributesJson is required (JSON object of attributeName -> value).", nameof(attributesJson));
            }

            var node = ResolveNode(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out var infos, out _);
            JsonNode root;
            try
            {
                root = JsonNode.Parse(attributesJson);
            }
            catch (Exception ex)
            {
                throw new ArgumentException("attributesJson is not valid JSON: " + ex.Message, ex);
            }

            if (root is not JsonObject o)
            {
                throw new ArgumentException("attributesJson must be a JSON object.");
            }

            var applied = new List<object>();
            var nif = default(object);
            var metaByName = TiaOpennessDeviceOperations.BuildDeviceItemAttributeMetaMap(node);
            foreach (var p in o)
            {
                var name = p.Key;
                if (string.IsNullOrEmpty(name) || p.Value is null)
                {
                    continue;
                }

                // V21 documents PnDeviceNumber on the IoConnector (read-write), not on the node: try that first.
                if (IsProfinetDeviceNumberAttributeName(name))
                {
                    var pnValue = TiaOpennessJsonCoercion.JsonNodeToClrValue(p.Value);
                    if (TrySetAttributeOnProfinetDeviceNumberTarget(
                            asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, ref nif, node, name, pnValue,
                            out var pnSource, out var pnError))
                    {
                        applied.Add(new { name, ok = true, value = pnValue, source = pnSource });
                    }
                    else
                    {
                        applied.Add(new { name, ok = false, error = pnError });
                    }

                    continue;
                }

                if (!IsAttributeWritable(name, infos))
                {
                    applied.Add(new { name, ok = false, error = "not writable (listAttributeInfos)" });
                    continue;
                }

                // SetAttribute needs a value of the attribute's type: enum attributes such as IpProtocolSelection or
                // NodeType reject the JSON string, so convert like the DeviceItem attribute writer does.
                if (!TryCoerceNodeAttributeValue(node, metaByName, name, p.Value, out var value, out var coerceError))
                {
                    applied.Add(new { name, ok = false, error = coerceError });
                    continue;
                }

                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "SetAttribute", out _, out var nodeSetErr, name, value))
                {
                    applied.Add(new { name, ok = true, value = value is Enum ? value.ToString() : value });

                    // A write can unlock others (PnDeviceNameAutoGeneration = false makes PnDeviceName writable,
                    // UseRouter = true makes RouterAddress writable).
                    infos = GetAttributeInfoRowList(node);
                    metaByName = TiaOpennessDeviceOperations.BuildDeviceItemAttributeMetaMap(node);
                }
                else
                {
                    var detail = string.IsNullOrEmpty(nodeSetErr) ? "SetAttribute not found for name/value" : nodeSetErr;
                    applied.Add(new { name, ok = false, error = detail });
                }
            }

            return new
            {
                deviceKey,
                deviceItemPath,
                nodeIndex = nodeIndex ?? 0,
                results = applied
            };
        }

        public static object NetworkNodeListAttributeInfos(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex)
        {
            var node = ResolveNode(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out _, out _);
            return new
            {
                deviceKey,
                deviceItemPath,
                nodeIndex = nodeIndex ?? 0,
                items = GetAttributeInfoRows(node)
            };
        }

        public static object NetworkSubnetList(Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            return ListSubnetsOnProject(project);
        }

        public static object NetworkSubnetGet(Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string subnetNameOrIndex)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryResolveSubnet(project, subnetNameOrIndex, out var s, out var h))
            {
                throw new InvalidOperationException("Subnet not found: " + subnetNameOrIndex + ". " + h);
            }

            return BuildSubnetInfo(s, project);
        }

        public static object NetworkSubnetCreate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string subnetType,
            string subnetName = null)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var comp = GetPropertyValue(project, "Subnets");
            if (comp == null)
            {
                throw new InvalidOperationException("Project has no Subnets property.");
            }

            // User test: "Profinet/Ethernet" (the documented alias, read literally) went to Openness as a type identifier.
            var requestedType = subnetType;
            subnetType = NormalizeSubnetKind(subnetType);
            if (!string.Equals(requestedType?.Trim(), subnetType, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(requestedType))
            {
                TiaMcpCallContext.RecordDefault("subnetType", subnetType);
            }

            var typeIdentifier = ResolveSubnetTypeIdentifier(subnetType);
            var existing = AsEnumerable(comp as IEnumerable).OfType<object>()
                .Select(x => TiaOpennessProjectOperations.GetStringProperty(x, "Name"))
                .ToList();
            var suggestedName = string.IsNullOrWhiteSpace(subnetName) ? NextFreeSubnetName(existing, subnetType) : subnetName.Trim();

            object created;
            string catchErr = null;
            // Create by subnet type enum first, then the Create overloads with the type identifier or the raw type.
            if (!TryCreateSubnetByEnum(asm, comp, subnetType, out created, out var enumErr)
                && !TiaOpennessProjectOperations.TryInvokeAnyCatching(comp, "Create", out created, out catchErr, typeIdentifier, suggestedName)
                && !TiaOpennessProjectOperations.TryInvokeAnyCatching(comp, "Create", out created, out catchErr, typeIdentifier)
                && !TiaOpennessProjectOperations.TryInvokeAnyCatching(comp, "Create", out created, out catchErr, typeIdentifier, null)
                && (typeIdentifier.Equals(subnetType, StringComparison.OrdinalIgnoreCase)
                    || (!TiaOpennessProjectOperations.TryInvokeAnyCatching(comp, "Create", out created, out catchErr, subnetType, suggestedName)
                        && !TiaOpennessProjectOperations.TryInvokeAnyCatching(comp, "Create", out created, out catchErr, subnetType))))
            {
                throw new InvalidOperationException(
                    "Subnets.Create failed for type: " + subnetType
                    + " (typeIdentifier: " + typeIdentifier + ")"
                    + (enumErr == null ? string.Empty : (". " + enumErr))
                    + (catchErr == null ? string.Empty : (". " + catchErr)));
            }

            // The enum overload names the subnet itself; give it the wanted (or next free PN/IE_n) name.
            var actualName = TiaOpennessProjectOperations.GetStringProperty(created, "Name");
            if (!string.Equals(actualName, suggestedName, StringComparison.Ordinal))
            {
                var nameProperty = created.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                if (nameProperty != null && nameProperty.CanWrite)
                {
                    nameProperty.SetValue(created, suggestedName, null);
                    actualName = TiaOpennessProjectOperations.GetStringProperty(created, "Name");
                }
                else if (!string.IsNullOrWhiteSpace(subnetName))
                {
                    TiaMcpCallContext.AddNotice("The subnet was created as '" + actualName + "'; rename it with TiaNetworkSubnet(setName).");
                }
            }

            return new
            {
                created = true,
                name = actualName,
                subnetType,
                nextSteps = new[]
                {
                    "TiaNetworkSubnet(nodeConnect) with subnet '" + actualName + "' for each interface (TiaNetwork(interfacesDiscover) lists them)."
                }
            };
        }

        /// <summary>
        /// Maps the spellings clients use for an Ethernet subnet (PROFINET, Profinet/Ethernet, PN/IE, Industrial Ethernet)
        /// to the Profinet kind; other values (Profibus, Mpi, Asi, System:Subnet.*) pass through trimmed.
        /// </summary>
        internal static string NormalizeSubnetKind(string subnetType)
        {
            if (string.IsNullOrWhiteSpace(subnetType))
            {
                return ProfinetSubnetKind;
            }

            var s = subnetType.Trim();
            if (s.StartsWith("System:Subnet.", StringComparison.OrdinalIgnoreCase))
            {
                return s;
            }

            var compact = new string(s.Where(char.IsLetter).ToArray()).ToLowerInvariant();
            switch (compact)
            {
                case "profinet":
                case "pn":
                case "pnie":
                case "ie":
                case "ethernet":
                case "industrialethernet":
                case "profinetethernet":
                case "ethernetprofinet":
                case "profinetie":
                case "profinetindustrialethernet":
                    return ProfinetSubnetKind;
                case "profibus":
                case "dp":
                    return "Profibus";
                case "mpi":
                    return "Mpi";
                case "asi":
                case "asinterface":
                    return "Asi";
                default:
                    return s;
            }
        }

        public static object NetworkSubnetSetName(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string subnetNameOrIndex,
            string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("args.newName (or name) is required.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryResolveSubnet(project, subnetNameOrIndex, out var s, out var h))
            {
                throw new InvalidOperationException("Subnet not found. " + h);
            }

            TiaOpennessProjectOperations.GetStringProperty(s, "Name");
            var p = s.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
            if (p != null && p.CanWrite)
            {
                p.SetValue(s, newName, null);
                return new { renamed = true, newName };
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(s, "set_Name", out _, newName) || TiaOpennessProjectOperations.TryInvokeAny(s, "Rename", out _, newName))
            {
                return new { renamed = true, newName };
            }

            throw new InvalidOperationException("Subnet has no public writable Name; rename is not supported here.");
        }

        public static object NetworkSubnetDelete(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string subnetNameOrIndex)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryResolveSubnet(project, subnetNameOrIndex, out var s, out var h))
            {
                throw new InvalidOperationException("Subnet not found. " + h);
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(s, "Delete", out _, Array.Empty<object>()))
            {
                return new { deleted = true };
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(s, "Delete", out _, true))
            {
                return new { deleted = true };
            }

            throw new InvalidOperationException("Subnet.Delete is not available on this object type.");
        }

        public static object NetworkNodeConnectToSubnet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string subnetNameOrIndex)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryResolveSubnet(project, subnetNameOrIndex, out var subnet, out var h))
            {
                throw new InvalidOperationException("Subnet not found. " + h);
            }

            var node = ResolveNode(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out _, out var resolvedPath);
            var before = TryGetConnectedSubnetName(node);
            var target = TiaOpennessProjectOperations.GetStringProperty(subnet, "Name");
            if (!TiaOpennessProjectOperations.TryInvokeAny(node, "ConnectToSubnet", out _, subnet))
            {
                throw new InvalidOperationException("ConnectToSubnet(Subnet) not found or failed for this node.");
            }

            var after = TryGetConnectedSubnetName(node);
            var change = NodeSubnetChangePlanner.Evaluate(true, target, before, after);
            return VerifiedNodeSubnetResult(change, "connected", deviceKey, resolvedPath ?? deviceItemPath, node, before, after);
        }

        /// <summary>
        /// Disconnects the node and reads ConnectedSubnet back, so the result states what TIA actually did (user test:
        /// a client saw the node on PN/IE_1 again and took disconnected true for a lie; integrate had reconnected it).
        /// </summary>
        public static object NetworkNodeDisconnectFromSubnet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex)
        {
            var node = ResolveNode(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out _, out var resolvedPath);
            var before = TryGetConnectedSubnetName(node);
            if (before != null
                && !TiaOpennessProjectOperations.TryInvokeAny(node, "DisconnectFromSubnet", out _, Array.Empty<object>())
                && !TiaOpennessProjectOperations.TryInvokeAny(node, "Disconnect", out _, Array.Empty<object>()))
            {
                throw new InvalidOperationException("Disconnect from subnet: no matching method on node.");
            }

            var after = TryGetConnectedSubnetName(node);
            var change = NodeSubnetChangePlanner.Evaluate(false, null, before, after);
            return VerifiedNodeSubnetResult(change, "disconnected", deviceKey, resolvedPath ?? deviceItemPath, node, before, after);
        }

        private static object VerifiedNodeSubnetResult(
            NodeSubnetChangePlanner.Outcome change,
            string flag,
            string deviceKey,
            string deviceItemPath,
            object node,
            string before,
            string after)
        {
            var resolvedPath = deviceItemPath;
            var nodeName = TiaOpennessProjectOperations.GetStringProperty(node, "Name");
            if (!change.Ok)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    change.Message,
                    change.Hint,
                    details: McpGuidance.Build(
                        new[] { change.Message },
                        new[]
                        {
                            new McpGuidanceOption(
                                "inspect",
                                "Read-only: shows which nodes are on the subnet and the interface rows of the station.",
                                new McpGuidanceCall("TiaNetwork", "interfacesDiscover", McpGuidance.Args(("device", deviceKey))),
                                new McpGuidanceCall("TiaNetworkSubnet", "list"))
                        },
                        new { device = deviceKey, resolvedPath, node = nodeName, subnetBefore = before, subnetAfter = after }));
            }

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [flag] = true,
                ["changed"] = change.Changed,
                ["device"] = deviceKey,
                ["resolvedPath"] = resolvedPath,
                ["node"] = nodeName,
                ["subnetBefore"] = before,
                ["subnetAfter"] = after,
                ["nextSteps"] = new[]
                {
                    "TiaNetwork(hmiConnectionIntegrate) with connectSubnet true (default) connects an HMI or PLC interface "
                    + "that is off a subnet again; pass connectSubnet false to keep it as it is."
                }
            };
        }

        public static object NetworkNodeCreateAndConnectToSubnet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string subnetType,
            string subnetName)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var node = ResolveNode(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out _, out _);

            // V21 offers only Node.CreateAndConnectToSubnet(string nameOfSubnet); the subnet type follows from the node.
            var existing = new List<string>();
            if (GetPropertyValue(project, "Subnets") is IEnumerable subnets)
            {
                foreach (var s in subnets)
                {
                    existing.Add(TiaOpennessProjectOperations.GetStringProperty(s, "Name"));
                }
            }

            var name = string.IsNullOrWhiteSpace(subnetName) ? NextFreeSubnetName(existing, subnetType) : subnetName.Trim();

            // Live test (pump): an existing subnetName ran into the Openness error "Could not set the name";
            // the caller meant this subnet, so the node joins it instead.
            var existingName = existing.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (existingName != null)
            {
                var connected = NetworkNodeConnectToSubnet(
                    asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, existingName);
                TiaMcpCallContext.AddNotice("Subnet '" + existingName + "' exists already: the node was connected to it "
                    + "(TiaNetworkSubnet(nodeConnect)) instead of creating a new subnet.");
                if (connected is Dictionary<string, object> result)
                {
                    result["created"] = false;
                    result["connectedToExisting"] = true;
                    result["subnet"] = existingName;
                }

                return connected;
            }

            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "CreateAndConnectToSubnet", out var newSubnet, out var err, name))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "Node.CreateAndConnectToSubnet('" + name + "') failed: " + err,
                    "A node can be connected to one subnet only; disconnect it first with TiaNetworkSubnet(nodeDisconnect), "
                    + "or connect it to an existing subnet with TiaNetworkSubnet(nodeConnect).");
            }

            return new { created = true, subnet = BuildSubnetInfo(newSubnet, project) };
        }

        /// <summary>
        /// Default name for a new subnet: the first free <c>PN/IE_n</c> (or <c>PROFIBUS_n</c>, <c>MPI_n</c>, <c>ASi_n</c>
        /// when <paramref name="subnetType"/> names that type), as TIA Portal numbers subnets.
        /// </summary>
        internal static string NextFreeSubnetName(IEnumerable<string> existingNames, string subnetType)
        {
            var t = (subnetType ?? string.Empty).ToLowerInvariant();
            var prefix = t.Contains("profibus") ? "PROFIBUS_"
                : t.Contains("mpi") ? "MPI_"
                : t.Contains("asi") ? "ASi_"
                : "PN/IE_";
            var taken = new HashSet<string>(existingNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            for (var n = 1; ; n++)
            {
                if (!taken.Contains(prefix + n))
                {
                    return prefix + n;
                }
            }
        }

        public static object NetworkPortsDiscover(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            return NetworkPortsDiscoverOnDevice(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
        }

        public static object NetworkPortConnectToPort(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceA,
            string deviceItemPathA,
            string deviceB,
            string deviceItemPathB)
        {
            if (string.IsNullOrEmpty(deviceItemPathA) || string.IsNullOrEmpty(deviceItemPathB))
            {
                throw new ArgumentException("deviceItemPathA and deviceItemPathB are required.");
            }

            if (!TryGetNetworkPort(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceA, deviceItemPathA, out var pa, out var pah))
            {
                throw new InvalidOperationException("Network port A not found: " + pah);
            }

            if (!TryGetNetworkPort(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceB, deviceItemPathB, out var pb, out var pbh))
            {
                throw new InvalidOperationException("Network port B not found: " + pbh);
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(pa, "ConnectToPort", out _, pb) || TiaOpennessProjectOperations.TryInvokeAny(pb, "ConnectToPort", out _, pa))
            {
                return new { connected = true };
            }

            throw new InvalidOperationException("ConnectToPort not available or failed on NetworkPort.");
        }

        public static object NetworkPortDisconnect(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            if (!TryGetNetworkPort(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out var p, out var h))
            {
                throw new InvalidOperationException("NetworkPort not found. " + h);
            }

            // V21 has only NetworkPort.DisconnectFromPort(NetworkPort partner); remove every interconnection of this port.
            var partners = AsEnumerable(GetPropertyValue(p, "ConnectedPorts") as IEnumerable).OfType<object>().ToList();
            if (partners.Count == 0)
            {
                return new { disconnected = false, count = 0, partners = Array.Empty<object>(), note = "The port has no interconnection." };
            }

            var results = new List<object>();
            var okCount = 0;
            var errors = new List<string>();
            foreach (var partner in partners)
            {
                var partnerLabel = TiaOpennessDeviceOperations.DescribeNetworkFeatureOwner(partner);
                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(p, "DisconnectFromPort", out _, out var err, partner))
                {
                    okCount++;
                    results.Add(new { partner = partnerLabel, ok = true, error = (string)null });
                }
                else
                {
                    var detail = string.IsNullOrEmpty(err) ? "DisconnectFromPort failed." : err;
                    errors.Add(partnerLabel + ": " + detail);
                    results.Add(new { partner = partnerLabel, ok = false, error = detail });
                }
            }

            if (okCount == 0)
            {
                throw new InvalidOperationException(
                    "DisconnectFromPort failed for every partner port: " + string.Join("; ", errors));
            }

            return new { disconnected = true, count = okCount, partners = results };
        }

        public static object NetworkIoSystemCreate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string ioSystemName)
        {
            var nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _);
            var name = string.IsNullOrWhiteSpace(ioSystemName)
                ? DefaultIoSystemNameFor(GetPropertyValue(nif, "InterfaceType")?.ToString())
                : ioSystemName.Trim();
            if (string.IsNullOrWhiteSpace(ioSystemName))
            {
                TiaMcpCallContext.RecordDefault("ioSystem", name);
            }

            var ios = CreateIoSystemOnInterface(nif, name);
            return new { created = true, name = TiaOpennessProjectOperations.GetStringProperty(ios, "Name") ?? name };
        }

        /// <summary>
        /// Default name of a new IO system: a PROFIBUS interface creates a DP master system, which was named PROFINET IO-System
        /// before.
        /// </summary>
        internal static string DefaultIoSystemNameFor(string interfaceType)
        {
            return interfaceType != null && interfaceType.IndexOf("Profibus", StringComparison.OrdinalIgnoreCase) >= 0
                ? DefaultDpMasterSystemName
                : DefaultIoSystemName;
        }

        internal const string DefaultDpMasterSystemName = "DP master system";

        /// <summary>Creates an IO system on the IO controller of <paramref name="nif"/> (IoController.CreateIoSystem).</summary>
        internal static object CreateIoSystemOnInterface(object nif, string ioSystemName)
        {
            if (GetPropertyValue(nif, "IoControllers") is IEnumerable c)
            {
                var first = AsEnumerable(c).OfType<object>().FirstOrDefault();
                if (first == null)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "No IoController on this NetworkInterface, so it cannot own an IO system.",
                        "Use the PROFINET interface of the CPU (TiaNetwork(interfacesDiscover)).");
                }

                if (TiaOpennessProjectOperations.TryInvokeAny(first, "CreateIoSystem", out var ios, ioSystemName)
                    || TiaOpennessProjectOperations.TryInvokeAny(first, "CreateIoSystem", out ios, ioSystemName, null))
                {
                    return ios;
                }
            }
            else if (TiaOpennessProjectOperations.TryInvokeAny(nif, "CreateIoSystem", out var direct, ioSystemName, null))
            {
                return direct;
            }

            throw new InvalidOperationException("CreateIoSystem is not available on this interface.");
        }

        public static object NetworkIoSystemDelete(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string ioSystemNameOrIndex)
        {
            if (!TryResolveIoSystem(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, ioSystemNameOrIndex, out var io, out var h))
            {
                throw new InvalidOperationException("IO system not found. " + h);
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(io, "Delete", out _, Array.Empty<object>()))
            {
                return new { deleted = true };
            }

            throw new InvalidOperationException("IO system has no public Delete().");
        }

        public static object NetworkIoSystemGet(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string ioSystemNameOrIndex)
        {
            if (!TryResolveIoSystem(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, ioSystemNameOrIndex, out var io, out var h))
            {
                throw new InvalidOperationException("IO system not found. " + h);
            }

            var devices = AsEnumerable(GetPropertyValue(io, "ConnectedIoDevices") as IEnumerable).OfType<object>()
                .Select(c => TiaOpennessDeviceOperations.DescribeNetworkFeatureOwner(GetPropertyValue(c, "Parent")))
                .ToArray();
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(io, "Name"),
                type = io.GetType().FullName,
                number = GetPropertyValue(io, "Number"),
                subnet = TiaOpennessProjectOperations.GetStringProperty(GetPropertyValue(io, "Subnet"), "Name"),
                connectedIoDeviceCount = devices.Length,
                connectedIoDevices = devices
            };
        }

        public static object NetworkIoSystemList(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex)
        {
            var nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _);
            var rows = ListIoSystemsFromNif(nif);
            var connected = ListConnectedIoSystemsFromNif(nif);
            return new
            {
                deviceKey,
                deviceItemPath,
                nodeIndex = nodeIndex ?? 0,
                count = rows.Count,
                items = rows.Select(ToListItem).ToArray(),
                connectedIoSystems = connected.Select(ToListItem).ToArray(),
                summary = (rows.Count == 0 ? "The interface owns no IO system." : ("Owned IO systems: " + rows.Count + "."))
                    + (connected.Count == 0
                        ? string.Empty
                        : " Connected as IO device to: " + string.Join(", ", connected.Select(r => r.name)) + ".")
            };
        }

        public static object NetworkIoSystemSetName(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string ioSystemNameOrIndex,
            string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("newName is required.");
            }

            if (!TryResolveIoSystem(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, ioSystemNameOrIndex, out var io, out var h))
            {
                throw new InvalidOperationException("IO system not found. " + h);
            }

            var p = io.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
            if (p is { CanWrite: true })
            {
                p.SetValue(io, newName, null);
                return new { renamed = true, newName };
            }

            throw new InvalidOperationException("Name is not writable on IO system object.");
        }

        public static object NetworkIoConnectToIoSystem(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string targetDeviceKey,
            string targetDeviceItemPath,
            int? targetNodeIndex,
            string ioSystemNameOrIndex)
        {
            if (string.IsNullOrWhiteSpace(targetDeviceKey) || string.IsNullOrWhiteSpace(targetDeviceItemPath))
            {
                throw new ArgumentException("targetDevice and targetDeviceItemPath are required.");
            }

            if (string.IsNullOrWhiteSpace(deviceKey) || string.IsNullOrWhiteSpace(deviceItemPath))
            {
                throw new ArgumentException("device and deviceItemPath (Io-Device side) are required.");
            }

            if (!TryResolveIoSystem(asm, tiaPortalInstance, tiaPortalType, projectKey, targetDeviceKey, targetDeviceItemPath, targetNodeIndex, ioSystemNameOrIndex, out var ios, out var th))
            {
                throw new InvalidOperationException("Target IO system not found. " + th);
            }

            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                    deviceKey.Trim(),
                    out _,
                    out var dh))
            {
                throw new InvalidOperationException("Device not found. " + dh);
            }

            var nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _);
            object connector = null;
            if (GetPropertyValue(nif, "IoConnectors") is IEnumerable c)
            {
                connector = AsEnumerable(c).OfType<object>().FirstOrDefault();
            }
            if (connector == null && nif is not null)
            {
                TryFindIoConnectorInDevice(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out connector);
            }

            if (connector == null)
            {
                throw new InvalidOperationException("No IoConnector found for the device/Interface.");
            }

            // V21 "Connecting an IO connector to an IO system": the IoConnector must not be connected to an IO system yet,
            // and its interface must be on the same subnet as the IO controller interface.
            var ioSystemName = TiaOpennessProjectOperations.GetStringProperty(ios, "Name");
            if (GetPropertyValue(connector, "ConnectedToIoSystem") is { } current)
            {
                if (IsSameIoSystem(current, ios))
                {
                    return new { connected = true, alreadyConnected = true, ioSystem = ioSystemName };
                }

                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    deviceItemPath + " is already connected to the IO system "
                    + TiaOpennessProjectOperations.GetStringProperty(current, "Name") + "; ConnectToIoSystem needs an IoConnector "
                    + "that is not connected to an IO system.",
                    "Disconnect it first with TiaNetworkIoSystem(ioDisconnect), then repeat ioConnect.");
            }

            var ioSubnet = GetPropertyValue(ios, "Subnet");
            if (ioSubnet != null
                && TryGetNodeFromInterface(nif, nodeIndex, out var deviceNode, out _)
                && !IsSameSubnet(GetConnectedSubnetOfNode(deviceNode), ioSubnet))
            {
                var deviceSubnet = GetConnectedSubnetOfNode(deviceNode);
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    deviceItemPath + " is "
                    + (deviceSubnet == null
                        ? "on no subnet"
                        : "on subnet " + TiaOpennessProjectOperations.GetStringProperty(deviceSubnet, "Name"))
                    + ", but the IO system " + ioSystemName + " is on subnet "
                    + TiaOpennessProjectOperations.GetStringProperty(ioSubnet, "Name") + ".",
                    "Connect the IO-device node to that subnet first with TiaNetworkSubnet(nodeConnect), "
                    + "or use TiaNetworkProvision(apply), which does both.");
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(connector, "ConnectToIoSystem", out _, ios))
            {
                return new { connected = true };
            }

            throw new InvalidOperationException("ConnectToIoSystem failed on IoConnector.");
        }

        public static object NetworkIoDisconnect(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex)
        {
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                    deviceKey?.Trim() ?? string.Empty,
                    out var _,
                    out var dh) || string.IsNullOrEmpty(deviceItemPath))
            {
                throw new InvalidOperationException("Device: " + dh);
            }

            if (!TryFindDeviceItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out var di, out var pth))
            {
                throw new InvalidOperationException("DeviceItem not found: " + pth);
            }

            if (GetNetworkInterface(asm, di) is { } nif2 && GetPropertyValue(nif2, "IoConnectors") is IEnumerable ic)
            {
                var c = AsEnumerable(ic).OfType<object>().FirstOrDefault();
                if (c == null)
                {
                    return new { note = "No IoConnectors" };
                }

                if (TiaOpennessProjectOperations.TryInvokeAny(c, "Disconnect", out _, Array.Empty<object>())
                    || TiaOpennessProjectOperations.TryInvokeAny(c, "DisconnectFromIoSystem", out _, Array.Empty<object>()))
                {
                    return new { disconnected = true };
                }
            }

            throw new InvalidOperationException("IoConnector disconnect: no matching method or no connector.");
        }

        public static object NetworkNodeSetProfinetName(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("name (profinet device name) is required.");
            }

            // Node attribute Name is the interface label (e.g. X1); the PROFINET device name is PnDeviceName, writable only
            // after PnDeviceNameAutoGeneration is switched off (set first; JSON order is the write order).
            return NetworkNodeSetAttributes(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                deviceItemPath,
                nodeIndex,
                "{\"PnDeviceNameAutoGeneration\":false,\"PnDeviceName\":" + JsonSerializer.Serialize(name.Trim()) + "}");
        }

        public static object NetworkNodeSetProfinetDeviceNumber(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            int pnDeviceNumber)
        {
            return NetworkNodeSetAttributes(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                deviceItemPath,
                nodeIndex,
                JsonSerializer.Serialize(
                    new Dictionary<string, object>(StringComparer.Ordinal) { { "PnDeviceNumber", pnDeviceNumber } }));
        }

        /// <summary>
        /// Sets one or more IPv4-related node attributes: <c>Address</c>, <c>SubnetMask</c>, and the gateway, which V21
        /// models as <c>UseRouter</c> plus <c>RouterAddress</c> (see <see cref="TiaNetworkProvisionPlanner.TryMapDefaultGateway"/>).
        /// At least one value must be given; an empty <paramref name="defaultGateway"/> or 0.0.0.0 switches the router off.
        /// </summary>
        public static object NetworkNodeSetIpv4(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string address,
            string subnetMask,
            string defaultGateway)
        {
            var o = new JsonObject();
            if (!string.IsNullOrWhiteSpace(address))
            {
                o["Address"] = address.Trim();
            }

            if (!string.IsNullOrWhiteSpace(subnetMask))
            {
                o["SubnetMask"] = subnetMask.Trim();
            }

            if (!TiaNetworkProvisionPlanner.TryMapDefaultGateway(defaultGateway, out var gatewayWrites, out var gatewayError))
            {
                throw new ArgumentException(gatewayError + " Pass an IPv4 address, or 0.0.0.0 to switch the router off.");
            }

            // JSON order is the write order: UseRouter = true must precede RouterAddress.
            foreach (var write in gatewayWrites)
            {
                o[write.Key] = write.Value is bool b ? JsonValue.Create(b) : JsonValue.Create(write.Value.ToString());
            }

            if (o.Count == 0)
            {
                throw new ArgumentException("At least one of address, subnetMask, defaultGateway is required.");
            }

            return NetworkNodeSetAttributes(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                deviceItemPath,
                nodeIndex,
                o.ToJsonString());
        }

        public static object NetworkInterfaceSetItemName(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("newName is required.");
            }

            if (!TryFindDeviceItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out var di, out var h))
            {
                throw new InvalidOperationException("DeviceItem not found. " + h);
            }

            var p = di.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
            if (p is { CanWrite: true })
            {
                p.SetValue(di, newName, null);
                return new { renamed = true, newName };
            }

            throw new InvalidOperationException("DeviceItem.Name is not writable: " + h);
        }

        public static object NetworkValidate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var addrs = new List<string>();
            var issues = new List<string>();
            var discover = NetworkInterfacesDiscover(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var pDiscover = discover.GetType().GetProperty("items", BindingFlags.Instance | BindingFlags.Public);
            if (pDiscover?.GetValue(discover, null) is not IEnumerable list)
            {
                return new { deviceKey, addressCount = 0, issues = new[] { "discover had no items" } };
            }

            foreach (var it in list)
            {
                if (it == null)
                {
                    continue;
                }

                if (ReadDiscoveryRowValue(it, "hasNetworkInterface") is not bool b || !b)
                {
                    continue;
                }

                var path = ReadDiscoveryRowValue(it, "deviceItemPath") as string;
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                var attrObj = NetworkNodeGetAttributes(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, path, 0);
                var pAttr = attrObj.GetType().GetProperty("attributes", BindingFlags.Instance | BindingFlags.Public);
                if (pAttr?.GetValue(attrObj, null) is not IDictionary d)
                {
                    continue;
                }

                string ip = null;
                foreach (DictionaryEntry e in d)
                {
                    if (e.Key is string k && k.Equals("Address", StringComparison.OrdinalIgnoreCase) && e.Value is string s)
                    {
                        ip = s;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(ip))
                {
                    continue;
                }

                if (addrs.Contains(ip, StringComparer.OrdinalIgnoreCase))
                {
                    issues.Add("Duplicate Address: " + ip);
                }
                addrs.Add(ip);
            }

            return new
            {
                deviceKey,
                addressCount = addrs.Count,
                issues
            };
        }

        /// <summary>Reads one field of an interfacesDiscover row (a <c>Dictionary&lt;string, object&gt;</c>, or an object with that property).</summary>
        internal static object ReadDiscoveryRowValue(object row, string key)
        {
            if (row is IDictionary<string, object> dict)
            {
                return dict.TryGetValue(key, out var v) ? v : null;
            }

            return row?.GetType().GetProperty(key, BindingFlags.Instance | BindingFlags.Public)?.GetValue(row, null);
        }

        public static object NetworkExplain(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            if (string.IsNullOrWhiteSpace(deviceItemPath))
            {
                throw new ArgumentException("deviceItemPath is required.");
            }

            if (!TryFindDeviceItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out var di, out var h))
            {
                throw new InvalidOperationException("DeviceItem not found. " + h);
            }

            return new
            {
                deviceItemPath,
                features = DescribeItemFeatures(asm, di)
            };
        }

        private static void WalkForDiscovery(Assembly asm, object device, object _ignored, string _p, string _rootName, List<object> items)
        {
            if (GetPropertyValue(device, "DeviceItems") is not IEnumerable top)
            {
                return;
            }

            foreach (var di in AsEnumerable(top).OfType<object>())
            {
                if (di != null)
                {
                    WalkItemRow(asm, di, null, string.Empty, items);
                }
            }
        }

        private static void WalkItemRow(Assembly asm, object di, object _parent, string pathPrefix, List<object> items)
        {
            var n = TiaOpennessProjectOperations.GetStringProperty(di, "Name") ?? "?";
            var path = DeviceItemPathHelper.BuildChildPath(pathPrefix, n);
            items.Add(BuildInterfaceRow(asm, di, path));

            if (GetPropertyValue(di, "DeviceItems") is IEnumerable dChild)
            {
                foreach (var c in AsEnumerable(dChild).OfType<object>())
                {
                    if (c != null)
                    {
                        WalkItemRow(asm, c, di, path, items);
                    }
                }
            }
        }

        /// <summary>One discovery row: network features, node count, connected subnet and address of the first node.</summary>
        private static Dictionary<string, object> BuildInterfaceRow(Assembly asm, object di, string path)
        {
            var n = TiaOpennessProjectOperations.GetStringProperty(di, "Name") ?? "?";
            var niT = GetFeatureType(asm, "NetworkInterface", "Siemens.Engineering.HW.Features");
            var npT = GetFeatureType(asm, "NetworkPort", "Siemens.Engineering.HW.Features");
            var nif = niT != null ? InvokeGetGenericService(di, niT) : null;
            var np = npT != null ? InvokeGetGenericService(di, npT) : null;
            int nodeCount = 0;
            object firstNode = null;
            if (nif != null && GetPropertyValue(nif, "Nodes") is IEnumerable nodes)
            {
                foreach (var node in AsEnumerable(nodes).OfType<object>())
                {
                    if (node != null)
                    {
                        nodeCount++;
                        firstNode ??= node;
                    }
                }
            }

            var kinds = new List<string>();
            if (nif != null)
            {
                kinds.Add("NetworkInterface");
            }

            if (np != null)
            {
                kinds.Add("NetworkPort");
            }

            string connectedSubnetName = null;
            string address = null;
            if (firstNode != null)
            {
                connectedSubnetName = TryGetConnectedSubnetName(firstNode);
                TryGetNodeAttributeString(firstNode, "Address", out address);
            }

            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["deviceItemPath"] = path,
                ["name"] = n,
                ["typeIdentifier"] = TiaOpennessProjectOperations.GetStringProperty(di, "TypeIdentifier"),
                ["hasNetworkInterface"] = nif != null,
                ["hasNetworkPort"] = np != null,
                ["nodeCount"] = nodeCount,
                ["kinds"] = kinds.ToArray(),
                ["connectedSubnetName"] = connectedSubnetName,
                ["address"] = address,
                ["recommendedForIntegrate"] = false
            };
        }

        private static (object device, object ifRow) ResolveOneInterfaceRow(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            out string hint)
        {
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                    deviceKey?.Trim() ?? string.Empty,
                    out var device,
                    out hint))
            {
                throw new InvalidOperationException("Device not found.");
            }

            if (!TryFindDeviceItemInDevice(device, deviceItemPath, out var di, out var ph))
            {
                throw new InvalidOperationException("DeviceItem not found: " + ph);
            }

            return (device, BuildInterfaceRow(asm, di, deviceItemPath));
        }

        private static object ResolveNode(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            out IReadOnlyList<AttributeInfoRow> infos,
            out string pathHint)
        {
            var node = ResolveNodeFast(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, nodeIndex, out pathHint);
            infos = GetAttributeInfoRowList(node);
            return node;
        }

        /// <summary>
        /// Same lookup as <see cref="ResolveNode"/> but without the <c>GetAttributeInfos</c> round trip.
        /// Callers that only write well-known node attributes do not need the introspection result.
        /// </summary>
        private static object ResolveNodeFast(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            out string pathHint)
        {
            var nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out pathHint);
            if (!TryGetNodeFromInterface(nif, nodeIndex, out var node, out var error))
            {
                throw new InvalidOperationException(error);
            }

            return node;
        }

        /// <summary>Picks one node of an already resolved <c>NetworkInterface</c>; default index 0.</summary>
        private static bool TryGetNodeFromInterface(object networkInterface, int? nodeIndex, out object node, out string error)
        {
            node = null;
            error = null;
            if (GetPropertyValue(networkInterface, "Nodes") is not IEnumerable nodesE)
            {
                error = "NetworkInterface has no Nodes collection.";
                return false;
            }

            var list = AsEnumerable(nodesE).OfType<object>().ToList();
            var ni = nodeIndex.GetValueOrDefault(0);
            if (ni < 0 || ni >= list.Count)
            {
                error = "nodeIndex " + ni + " out of range; node count: " + list.Count;
                return false;
            }

            node = list[ni];
            return true;
        }

        private static object ResolveNetworkInterface(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            out string hint)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey?.Trim() ?? string.Empty, out var device, out hint))
            {
                throw new InvalidOperationException("Device not found: " + (hint ?? deviceKey));
            }

            if (!TryFindDeviceItemInDevice(device, deviceItemPath, out var di, out hint, out var matchedPath))
            {
                throw new InvalidOperationException("DeviceItem not found: " + (hint ?? deviceItemPath));
            }

            if (GetNetworkInterface(asm, di) is { } nif)
            {
                // On success the hint carries the path that resolved (user test: a station-named CPU makes
                // "PLC_1/PROFINET interface_1" and "PROFINET interface_1" different items).
                hint = matchedPath;
                return nif;
            }

            throw new InvalidOperationException("No NetworkInterface service on this DeviceItem: " + (hint ?? deviceItemPath));
        }

        internal static object GetNetworkInterface(Assembly asm, object deviceItem) =>
            GetFeatureType(asm, "NetworkInterface", "Siemens.Engineering.HW.Features") is { } t
                ? InvokeGetGenericService(deviceItem, t)
                : null;

        internal static object GetNetworkPort(Assembly asm, object deviceItem) =>
            GetFeatureType(asm, "NetworkPort", "Siemens.Engineering.HW.Features") is { } t
                ? InvokeGetGenericService(deviceItem, t)
                : null;

        private static object InvokeGetGenericService(object serviceProvider, Type typeArg)
        {
            if (serviceProvider == null)
            {
                return null;
            }

            foreach (var m in serviceProvider.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (m.Name != "GetService" || !m.IsGenericMethodDefinition || m.GetParameters().Length != 0)
                {
                    continue;
                }

                try
                {
                    return m.MakeGenericMethod(typeArg).Invoke(serviceProvider, null);
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is ArgumentException || ex is NotSupportedException)
                {
                    // This provider does not offer the service type; try the next GetService overload.
                }
            }

            return null;
        }

        private static Type GetFeatureType(Assembly asm, string name, string ns1)
        {
            var t = asm.GetType(ns1 + "." + name, false, false);
            if (t != null)
            {
                return t;
            }

            t = asm.GetType("Siemens.Engineering.HW." + name, false, false);
            if (t != null)
            {
                return t;
            }

            foreach (var a in new[] { name, name + "Type" })
            {
                t = asm.GetType(ns1 + "." + a, false, false) ?? asm.GetType("Siemens.Engineering.HW." + a, false, false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        private static bool TryFindDeviceItemInDevice(object device, string path, out object deviceItem, out string hint) =>
            TryFindDeviceItemInDevice(device, path, out deviceItem, out hint, out _);

        /// <summary>As above; <paramref name="matchedPath"/> is the path variant that resolved (with or without station prefix).</summary>
        private static bool TryFindDeviceItemInDevice(object device, string path, out object deviceItem, out string hint, out string matchedPath)
        {
            matchedPath = null;
            deviceItem = null;
            hint = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                hint = "deviceItemPath is empty.";
                return false;
            }

            if (GetPropertyValue(device, "DeviceItems") is not IEnumerable e)
            {
                hint = "no DeviceItems on device";
                return false;
            }

            var deviceName = TiaOpennessProjectOperations.GetStringProperty(device, "Name");
            var candidates = DeviceItemPathHelper.BuildResolutionCandidates(deviceName, path);
            string lastFailHint = null;
            foreach (var candidate in candidates)
            {
                if (TryResolveDeviceItemPathOnTree(e, candidate, out deviceItem, out var failHint))
                {
                    matchedPath = candidate;
                    return true;
                }

                lastFailHint = failHint;
            }

            hint = string.IsNullOrEmpty(lastFailHint)
                ? "no matching path: " + path.Trim()
                : lastFailHint;
            return false;
        }

        private static bool TryResolveDeviceItemPathOnTree(IEnumerable rootLevel, string path, out object deviceItem, out string hint)
        {
            deviceItem = null;
            hint = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                hint = "deviceItemPath is empty.";
                return false;
            }

            var parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                hint = "deviceItemPath is empty.";
                return false;
            }

            for (var i = 0; i < parts.Length; i++)
            {
                parts[i] = parts[i].Trim();
            }

            if (TryMatchDeviceItemPathSegment(rootLevel, parts, 0, out var resolved, out var failHint))
            {
                deviceItem = resolved;
                return true;
            }

            if (TryMatchDeviceItemPathAgainstSlashNames(rootLevel, path.Trim(), out var slashResolved))
            {
                deviceItem = slashResolved;
                return true;
            }

            hint = string.IsNullOrEmpty(failHint) ? "no matching path: " + path : failHint;
            return false;
        }

        /// <summary>
        /// Resolves a path whose element names contain '/' by matching a child name against the head of the
        /// remaining path and recursing on the tail.
        /// </summary>
        internal static bool TryMatchDeviceItemPathAgainstSlashNames(IEnumerable level, string rest, out object deviceItem)
        {
            deviceItem = null;
            if (level is null || string.IsNullOrWhiteSpace(rest))
            {
                return false;
            }

            var remaining = rest.Trim();
            foreach (var child in AsEnumerable(level))
            {
                if (child is null)
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (remaining.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    deviceItem = child;
                    return true;
                }

                if (remaining.Length <= name.Length
                    || !remaining.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var separator = remaining[name.Length];
                if (separator != '/' && separator != '\\')
                {
                    continue;
                }

                if (GetPropertyValue(child, "DeviceItems") is IEnumerable children
                    && TryMatchDeviceItemPathAgainstSlashNames(children, remaining.Substring(name.Length + 1), out deviceItem))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Resolves a device item path when sibling <see cref="DeviceItem" />s may share the same name (try all name matches at each level).</summary>
        /// <remarks>Disambiguate duplicate names: <c>Rack#0</c>, <c>Rack#1</c> (0-based) after the <c>Name#index</c> form under the same parent.</remarks>
        private static bool TryMatchDeviceItemPathSegment(
            IEnumerable level,
            string[] parts,
            int index,
            out object deviceItem,
            out string hint)
        {
            deviceItem = null;
            hint = null;
            if (level is null || index < 0 || index >= parts.Length)
            {
                return false;
            }

            var want = parts[index];
            var searchName = want;
            int? ordinal0 = null;
            var hPos = want.LastIndexOf('#');
            if (hPos > 0 && hPos < want.Length - 1
                && int.TryParse(
                    want.Substring(hPos + 1),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var oi) && oi >= 0)
            {
                searchName = want.Substring(0, hPos).TrimEnd();
                ordinal0 = oi;
            }

            var candidates = new List<object>();
            foreach (var c in AsEnumerable(level).OfType<object>())
            {
                if (c is null)
                {
                    continue;
                }

                if (TiaOpennessProjectOperations.GetStringProperty(c, "Name") is { } n
                    && n.Equals(searchName, StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(c);
                }
            }

            if (candidates.Count == 0)
            {
                hint = "no child named \"" + searchName + "\" in path segment at index " + index;
                return false;
            }

            if (ordinal0.HasValue)
            {
                if (ordinal0.Value >= candidates.Count)
                {
                    hint = "deviceItemPath index " + ordinal0 + " is out of range (found " + candidates.Count + " item(s) named \"" + searchName + "\")";
                    return false;
                }

                var pick = candidates[ordinal0.Value];
                if (index == parts.Length - 1)
                {
                    deviceItem = pick;
                    return true;
                }

                var next1 = GetPropertyValue(pick, "DeviceItems") is IEnumerable d0 ? d0 : Array.Empty<object>();
                if (TryMatchDeviceItemPathSegment(next1, parts, index + 1, out var inner, out var innerHint)
                    && inner != null)
                {
                    deviceItem = inner;
                    return true;
                }

                if (!string.IsNullOrEmpty(innerHint))
                {
                    hint = innerHint;
                }

                return false;
            }

            if (index == parts.Length - 1)
            {
                // Same-name siblings (e.g. rack + DAP): tree order; rename twice, first #0 then remaining name.
                deviceItem = candidates[0];
                return true;
            }

            foreach (var c in candidates)
            {
                var next2 = GetPropertyValue(c, "DeviceItems") is IEnumerable d1 ? d1 : Array.Empty<object>();
                if (TryMatchDeviceItemPathSegment(next2, parts, index + 1, out var inner, out var innerHint)
                    && inner != null)
                {
                    deviceItem = inner;
                    return true;
                }

                if (!string.IsNullOrEmpty(innerHint))
                {
                    hint = innerHint;
                }
            }

            if (string.IsNullOrEmpty(hint))
            {
                hint = "no branch completes path after \"" + want + "\"";
            }

            return false;
        }

        internal static bool TryFindDeviceItem(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            out object deviceItem,
            out string hint)
        {
            var p = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(p, deviceKey?.Trim() ?? string.Empty, out var d, out hint))
            {
                deviceItem = null;
                return false;
            }

            if (!TryFindDeviceItemInDevice(d, deviceItemPath, out deviceItem, out var ih))
            {
                hint = ih;
                return false;
            }

            return true;
        }

        private static IEnumerable AsEnumerable(IEnumerable e)
        {
            if (e == null)
            {
                yield break;
            }

            foreach (var x in e)
            {
                yield return x;
            }
        }

        private static object GetPropertyValue(object o, string n)
        {
            if (o == null)
            {
                return null;
            }

            return o.GetType().GetProperty(n, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);
        }

        private static object NetworkPortsDiscoverOnDevice(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var x = new List<object>();
            var p = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(p, deviceKey?.Trim() ?? string.Empty, out var d, out var h))
            {
                throw new InvalidOperationException("Device: " + h);
            }

            if (GetPropertyValue(d, "DeviceItems") is not IEnumerable t)
            {
                return new { count = 0, items = Array.Empty<object>(), deviceKey, summary = "no DeviceItems: " + h };
            }

            foreach (var c in AsEnumerable(t).OfType<object>())
            {
                WalkPortRow(asm, c, string.Empty, x);
            }

            return new
            {
                count = x.Count,
                deviceKey,
                items = x.ToArray(),
                summary = "ports: " + x.Count
            };
        }

        private static void WalkPortRow(Assembly asm, object di, string pathPrefix, List<object> x)
        {
            var n = TiaOpennessProjectOperations.GetStringProperty(di, "Name") ?? "?";
            var path = string.IsNullOrEmpty(pathPrefix) ? n : pathPrefix + "/" + n;
            if (GetNetworkPort(asm, di) is { } np)
            {
                x.Add(
                    new
                    {
                        deviceItemPath = path
                    });
            }

            if (GetPropertyValue(di, "DeviceItems") is IEnumerable ch)
            {
                foreach (var c in AsEnumerable(ch).OfType<object>())
                {
                    if (c != null)
                    {
                        WalkPortRow(asm, c, path, x);
                    }
                }
            }
        }

        private static bool TryGetNetworkPort(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            out object port,
            out string hint)
        {
            port = null;
            if (!TryFindDeviceItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out var di, out hint))
            {
                return false;
            }

            port = GetNetworkPort(asm, di);
            if (port == null)
            {
                hint = "no NetworkPort on: " + deviceItemPath;
                return false;
            }

            return true;
        }

        private static IReadOnlyList<AttributeInfoRow> GetAttributeInfoRowList(object node) =>
            GetAttributeInfoRows(node) is { } a ? a.OfType<AttributeInfoRow>().ToList() : new List<AttributeInfoRow>();

        private static object[] GetAttributeInfoRows(object node)
        {
            if (TiaOpennessProjectOperations.TryInvokeAny(node, "GetAttributeInfos", out var g, Array.Empty<object>()) && g is IEnumerable e)
            {
                var r = new List<object>();
                foreach (var a in e)
                {
                    if (a == null)
                    {
                        continue;
                    }

                    var t = a.GetType();
                    var n = t.GetProperty("Name", BindingFlags.Instance | BindingFlags.Public)?.GetValue(a, null)?.ToString();
                    if (n == null)
                    {
                        continue;
                    }

                    r.Add(
                        new AttributeInfoRow
                        {
                            name = n,
                            writable = EngineeringAttributeAccess.IsWritable(a) ?? true
                        });
                }

                return r.Cast<object>().ToArray();
            }

            return GetAttributeNameCandidates(node).Select(n => (object)new AttributeInfoRow { name = n, writable = true })
                .ToArray();
        }

        private static IEnumerable<string> GetAttributeNameCandidates(object node)
        {
            var t = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var baseName in new[]
                     {
                         "Name", "Address", "SubnetMask", "UseRouter", "RouterAddress", "ProfinetDeviceName", "UseIsoProtocol"
                     })
            {
                t.Add(baseName);
            }
            foreach (var candidate in ProfinetDeviceNumberAttributeCandidates)
            {
                t.Add(candidate);
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(node, "GetAttributeInfos", out var o, Array.Empty<object>()) && o is IEnumerable e)
            {
                foreach (var a in e)
                {
                    if (a is null)
                    {
                        continue;
                    }

                    var p = a.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                    if (p?.GetValue(a, null) is string s)
                    {
                        t.Add(s);
                    }
                }
            }
            else
            {
            }

            return t;
        }

        private static bool TryResolveProfinetDeviceNumber(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            object node,
            IReadOnlyList<AttributeInfoRow> nodeInfos,
            out int value,
            out object meta)
        {
            // V21: PnDeviceNumber is an IoConnector attribute (read-write); the node and NetworkInterface stay as
            // fallbacks for GSD devices. The IoController number is the controller's own and does not say that the
            // interface is an IO device, so it is not read here.
            var checkedObjectTypes = new List<string>();
            var nif = default(object);
            try
            {
                nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _);
            }
            catch (Exception ex)
            {
                checkedObjectTypes.Add("NetworkInterface (not resolved: " + ex.Message + ")");
                nif = null;
            }

            if (TryResolveProfinetDeviceNumberFromEnumerable(GetPropertyValue(nif, "IoConnectors"), "IoConnector", checkedObjectTypes, out value, out var sourceName))
            {
                meta = new
                {
                    resolved = true,
                    sourceObjectType = "IoConnector",
                    sourceAttributeName = sourceName,
                    checkedObjectTypes = checkedObjectTypes.ToArray()
                };
                return true;
            }

            if (TryResolveProfinetDeviceNumberOnObject(node, nodeInfos, "Node", checkedObjectTypes, out value, out sourceName))
            {
                meta = new
                {
                    resolved = true,
                    sourceObjectType = "Node",
                    sourceAttributeName = sourceName,
                    checkedObjectTypes = checkedObjectTypes.ToArray()
                };
                return true;
            }

            if (TryResolveProfinetDeviceNumberOnObject(nif, GetAttributeInfoRowList(nif), "NetworkInterface", checkedObjectTypes, out value, out sourceName))
            {
                meta = new
                {
                    resolved = true,
                    sourceObjectType = "NetworkInterface",
                    sourceAttributeName = sourceName,
                    checkedObjectTypes = checkedObjectTypes.ToArray()
                };
                return true;
            }

            meta = new
            {
                resolved = false,
                reason = "attribute_not_exposed",
                checkedObjectTypes = checkedObjectTypes.ToArray(),
                candidateAttributes = ProfinetDeviceNumberAttributeCandidates
            };
            value = default;
            return false;
        }

        private static bool TryResolveProfinetDeviceNumberFromEnumerable(
            object collection,
            string label,
            List<string> checkedObjectTypes,
            out int value,
            out string sourceName)
        {
            value = default;
            sourceName = null;
            if (collection is not IEnumerable e)
            {
                return false;
            }

            foreach (var obj in AsEnumerable(e).OfType<object>())
            {
                if (TryResolveProfinetDeviceNumberOnObject(obj, GetAttributeInfoRowList(obj), label, checkedObjectTypes, out value, out sourceName))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryResolveProfinetDeviceNumberOnObject(
            object obj,
            IReadOnlyList<AttributeInfoRow> infos,
            string objectLabel,
            List<string> checkedObjectTypes,
            out int value,
            out string sourceName)
        {
            value = default;
            sourceName = null;
            if (obj == null)
            {
                return false;
            }

            checkedObjectTypes.Add(objectLabel);
            var availableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (infos != null)
            {
                foreach (var info in infos)
                {
                    if (!string.IsNullOrWhiteSpace(info?.name))
                    {
                        availableNames.Add(info.name);
                    }
                }
            }

            foreach (var candidate in ProfinetDeviceNumberAttributeCandidates)
            {
                if (availableNames.Count > 0 && !availableNames.Contains(candidate))
                {
                    continue;
                }

                if (!TryGetAttributeString(obj, candidate, out var raw) || string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var normalized = NormalizeProfinetDeviceNumber(raw);
                if (!normalized.HasValue)
                {
                    continue;
                }

                value = normalized.Value;
                sourceName = candidate;
                return true;
            }

            return false;
        }

        private static bool TryGetAttributeString(object target, string attributeName, out string value)
        {
            value = null;
            if (target == null || string.IsNullOrWhiteSpace(attributeName))
            {
                return false;
            }

            try
            {
                if (TiaOpennessProjectOperations.TryInvokeAny(target, "GetAttribute", out var o, attributeName) && o != null)
                {
                    value = o is string s ? s : o.ToString();
                    return true;
                }
            }
            catch (TargetInvocationException)
            {
                return false;
            }
            catch (NotSupportedException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            return false;
        }

        private static bool TryGetAttributeObject(object target, string attributeName, out object value)
        {
            value = null;
            if (target == null || string.IsNullOrWhiteSpace(attributeName))
            {
                return false;
            }

            try
            {
                if (TiaOpennessProjectOperations.TryInvokeAny(target, "GetAttribute", out var o, attributeName))
                {
                    value = o;
                    return true;
                }
            }
            catch (TargetInvocationException)
            {
                return false;
            }
            catch (NotSupportedException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            return false;
        }

        private static string TryGetConnectedSubnetName(object node)
        {
            if (!TryGetAttributeObject(node, "ConnectedSubnet", out var subnetObj) || subnetObj == null)
            {
                return null;
            }

            return TiaOpennessProjectOperations.GetStringProperty(subnetObj, "Name")
                ?? subnetObj.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public)?.GetValue(subnetObj, null)?.ToString()
                ?? subnetObj.ToString();
        }

        private static int? NormalizeProfinetDeviceNumber(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var s = raw.Trim();
            if (int.TryParse(s, out var direct))
            {
                return direct;
            }

            var digits = new string(s.Where(char.IsDigit).ToArray());
            if (digits.Length > 0 && int.TryParse(digits, out var extracted))
            {
                return extracted;
            }

            return null;
        }

        private sealed class AttributeInfoRow
        {
            public string name { get; set; }
            public bool? writable { get; set; }
        }

        private sealed class IoSystemRow
        {
            public int index { get; set; }
            public string name { get; set; }
            public string type { get; set; }
            public string source { get; set; }
            public object io { get; set; }
        }

        /// <summary>JSON-safe IO system list entry; never carries Openness/COM references.</summary>
        internal sealed class IoSystemListItem
        {
            public int index { get; set; }
            public string name { get; set; }
            public string type { get; set; }
            public string source { get; set; }
        }

        private static IoSystemListItem ToListItem(IoSystemRow row)
        {
            if (row == null)
            {
                throw new ArgumentNullException(nameof(row));
            }

            return new IoSystemListItem
            {
                index = row.index,
                name = row.name,
                type = row.type,
                source = row.source
            };
        }

        private static bool IsAttributeWritable(string name, IReadOnlyList<AttributeInfoRow> infos)
        {
            // Some GSD devices report !Writable in GetAttributeInfos while offline SetAttribute for IP still succeeds.
            if (IsCommonOptimisticNodeAttribute(name))
            {
                return true;
            }

            if (infos == null || infos.Count == 0)
            {
                return true;
            }

            foreach (var a in infos)
            {
                if (a == null)
                {
                    continue;
                }

                if (string.Equals(a.name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return a.writable != false;
                }
            }

            return true;
        }

        private static bool IsCommonOptimisticNodeAttribute(string name) =>
            name.Equals("Address", StringComparison.OrdinalIgnoreCase)
            || name.Equals("SubnetMask", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Converts a JSON value to the node attribute's type: the type from GetAttributeInfos (SupportedTypes), else the
        /// enum type of the current value; other values pass through as plain JSON scalars.
        /// </summary>
        private static bool TryCoerceNodeAttributeValue(
            object node,
            IReadOnlyDictionary<string, TiaOpennessDeviceOperations.DeviceItemAttributeMeta> metaByName,
            string name,
            JsonNode jsonValue,
            out object value,
            out string error)
        {
            error = null;
            Type target = null;
            if (metaByName != null && metaByName.TryGetValue(name, out var meta))
            {
                target = meta?.ClrValueType;
            }

            if (target == null
                && TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "GetAttribute", out var current, out _, name)
                && current is Enum)
            {
                target = current.GetType();
            }

            if (target == null)
            {
                value = TiaOpennessJsonCoercion.JsonNodeToClrValue(jsonValue);
                return true;
            }

            if (TiaOpennessDeviceOperations.TryCoerceJsonNodeToPropertyType(jsonValue, target, out value, out var coerceError))
            {
                return true;
            }

            var underlying = Nullable.GetUnderlyingType(target) ?? target;
            error = "value does not convert to " + underlying.Name
                + (underlying.IsEnum ? " (allowed: " + string.Join(", ", Enum.GetNames(underlying)) + ")" : string.Empty)
                + ": " + (coerceError ?? "coercion failed");
            return false;
        }

        private static bool IsProfinetDeviceNumberAttributeName(string name) =>
            ProfinetDeviceNumberAttributeCandidates.Any(
                c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Writes the PROFINET device number. V21 documents PnDeviceNumber as a read-write IoConnector attribute
        /// ("Accessing attributes of IoConnector"), so the IoConnector comes first; the node and the NetworkInterface
        /// remain fallbacks for GSD devices. The IoController's PnDeviceNumber is the controller's own read-only number
        /// ("Accessing attributes of IoController") and is never written.
        /// </summary>
        private static bool TrySetAttributeOnProfinetDeviceNumberTarget(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            ref object nif,
            object node,
            string attributeName,
            object value,
            out string source,
            out string error)
        {
            source = null;
            error = null;
            if (nif is null)
            {
                nif = ResolveNetworkInterface(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath, out _);
            }

            var errors = new List<string>();
            var connector = nif == null ? null : GetFirstIoConnector(nif);
            if (connector != null)
            {
                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(connector, "SetAttribute", out _, out var connectorError, attributeName, value))
                {
                    source = "IoConnector";
                    return true;
                }

                errors.Add("IoConnector: " + (string.IsNullOrEmpty(connectorError) ? "SetAttribute failed" : connectorError));
            }
            else
            {
                errors.Add("no IoConnector on this interface (it cannot be an IO device)");
            }

            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(node, "SetAttribute", out _, out var nodeError, attributeName, value))
            {
                source = "Node";
                return true;
            }

            errors.Add("Node: " + (string.IsNullOrEmpty(nodeError) ? "SetAttribute failed" : nodeError));
            if (nif != null)
            {
                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(nif, "SetAttribute", out _, out var nifError, attributeName, value))
                {
                    source = "NetworkInterface";
                    return true;
                }

                errors.Add("NetworkInterface: " + (string.IsNullOrEmpty(nifError) ? "SetAttribute failed" : nifError));
            }

            error = string.Join("; ", errors);
            return false;
        }

        private static bool TryGetNodeAttributeString(object node, string n, out string v)
        {
            v = null;
            try
            {
                if (TiaOpennessProjectOperations.TryInvokeAny(node, "GetAttribute", out var o, n) && o != null)
                {
                    v = o is string s ? s : o.ToString();
                    return true;
                }
            }
            catch (TargetInvocationException)
            {
                return false;
            }
            catch (NotSupportedException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            return false;
        }

        private static object ListSubnetsOnProject(object project)
        {
            if (GetPropertyValue(project, "Subnets") is not IEnumerable c)
            {
                return new { count = 0, items = Array.Empty<object>() };
            }

            var r = new List<object>();
            foreach (var s in c)
            {
                if (s is null)
                {
                    continue;
                }

                r.Add(BuildSubnetInfo(s, project));
            }

            return new
            {
                count = r.Count,
                items = r.ToArray()
            };
        }

        private static object BuildSubnetInfo(object s, object project)
        {
            var nodes = new List<object>();
            foreach (var node in AsEnumerable(GetPropertyValue(s, "Nodes") as IEnumerable).OfType<object>())
            {
                TryGetNodeAttributeString(node, "Address", out var address);
                nodes.Add(new
                {
                    owner = TiaOpennessDeviceOperations.DescribeNetworkFeatureOwner(GetPropertyValue(node, "Parent")),
                    node = TiaOpennessProjectOperations.GetStringProperty(node, "Name"),
                    address
                });
            }

            var ioSystems = AsEnumerable(GetPropertyValue(s, "IoSystems") as IEnumerable).OfType<object>()
                .Select(io => TiaOpennessProjectOperations.GetStringProperty(io, "Name"))
                .ToArray();
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(s, "Name"),
                type = s.GetType().FullName,
                netType = GetPropertyValue(s, "NetType")?.ToString(),
                nodeCount = nodes.Count,
                nodes = nodes.ToArray(),
                ioSystems
            };
        }

        /// <summary>Subnet by name or index for the hardware feature operations (MRP and sync domains).</summary>
        internal static bool TryResolveSubnetForFeatures(object project, string key, out object subnet, out string hint) =>
            TryResolveSubnet(project, key, out subnet, out hint);

        private static bool TryResolveSubnet(object project, string key, out object subnet, out string hint)
        {
            subnet = null;
            hint = string.Empty;
            if (string.IsNullOrWhiteSpace(key))
            {
                hint = "empty subnet name/index";
                return false;
            }

            if (GetPropertyValue(project, "Subnets") is not IEnumerable c)
            {
                hint = "Project.Subnets not available";
                return false;
            }

            var n = 0;
            if (int.TryParse(key, out var idx))
            {
                foreach (var o in c)
                {
                    if (n == idx)
                    {
                        subnet = o;
                        return true;
                    }

                    n++;
                }
            }

            var kt = key.Trim();
            foreach (var o in c)
            {
                if (TiaOpennessProjectOperations.GetStringProperty(o, "Name") is { } nm
                    && nm.Equals(kt, StringComparison.OrdinalIgnoreCase))
                {
                    subnet = o;
                    return true;
                }
            }

            hint = "no match";
            return false;
        }

        private static bool TryCreateSubnetByEnum(Assembly asm, object composition, string subnetType, out object created, out string err)
        {
            err = null;
            created = null;
            if (!TryGetSubnetTypeEnum(asm, subnetType, out var en))
            {
                return false;
            }

            if (TiaOpennessProjectOperations.TryInvokeAny(composition, "Create", out created, en) || TiaOpennessProjectOperations.TryInvokeAny(composition, "Create", out created, en, null))
            {
                return true;
            }

            err = "Create(enum) not matched";
            return false;
        }

        private static bool TryGetSubnetTypeEnum(Assembly asm, string s, out object e)
        {
            e = null;
            for (var i = 0; i < 3; i++)
            {
                var t = i switch
                {
                    0 => asm.GetType("Siemens.Engineering.HW.SubnetType", false, false),
                    1 => asm.GetType("Siemens.Engineering.HW.Subnets.SubnetType", false, false),
                    2 => asm.GetType("Siemens.Engineering.HW.Ethernet.SubnetType", false, false),
                    _ => null
                };
                if (t == null || !t.IsEnum)
                {
                    continue;
                }

                foreach (var b in t.GetEnumNames())
                {
                    if (b.Equals(s, StringComparison.OrdinalIgnoreCase))
                    {
                        e = Enum.Parse(t, b);
                        return true;
                    }
                }
            }

            if (s.Equals(ProfinetSubnetKind, StringComparison.OrdinalIgnoreCase)
                && TryGetAnyEnumByName(asm, "Profinet", "PN", "Pronet", "Pn", "ProfinetIo", "PnIo", out e))
            {
                return e != null;
            }

            return e != null;
        }

        private static string ResolveSubnetTypeIdentifier(string subnetType)
        {
            if (string.IsNullOrWhiteSpace(subnetType))
            {
                return EthernetSubnetTypeIdentifier;
            }

            var s = subnetType.Trim();
            if (s.StartsWith("System:Subnet.", StringComparison.OrdinalIgnoreCase))
            {
                return s;
            }

            if (s.Equals(ProfinetSubnetKind, StringComparison.OrdinalIgnoreCase)
                || s.Equals("Pn", StringComparison.OrdinalIgnoreCase)
                || s.Equals("Ethernet", StringComparison.OrdinalIgnoreCase)
                || s.Equals("IndustrialEthernet", StringComparison.OrdinalIgnoreCase))
            {
                return EthernetSubnetTypeIdentifier;
            }

            if (s.Equals("Profibus", StringComparison.OrdinalIgnoreCase))
            {
                return "System:Subnet.Profibus";
            }

            if (s.Equals("Mpi", StringComparison.OrdinalIgnoreCase))
            {
                return "System:Subnet.Mpi";
            }

            if (s.Equals("Asi", StringComparison.OrdinalIgnoreCase))
            {
                return "System:Subnet.Asi";
            }

            return s;
        }

        private static bool TryGetAnyEnumByName(Assembly asm, string a, string b, string c, string d, string eName, string f, out object e)
        {
            e = null;
            var candidates = new[] { a, b, c, d, eName, f };
            foreach (var t in asm.GetTypes())
            {
                if (!t.IsEnum || t.Name.IndexOf("Subnet", StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                foreach (var n in t.GetEnumNames())
                {
                    foreach (var candidate in candidates)
                    {
                        if (!string.IsNullOrEmpty(candidate) && n.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                        {
                            e = Enum.Parse(t, n);
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static void TryFindIoConnectorInDevice(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string startPath,
            out object connector)
        {
            connector = null;
            if (!TryFindDeviceItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, startPath, out var start, out _))
            {
                return;
            }

            if (GetFeatureType(asm, "IoConnector", "Siemens.Engineering.HW.Features") is not { } iocT)
            {
                return;
            }

            var found = new object[1];
            void WalkForConnector(object d)
            {
                if (found[0] != null)
                {
                    return;
                }

                if (InvokeGetGenericService(d, iocT) is { } x)
                {
                    found[0] = x;
                    return;
                }

                if (GetPropertyValue(d, "DeviceItems") is IEnumerable c)
                {
                    foreach (var o in c)
                    {
                        WalkForConnector(o);
                    }
                }
            }

            WalkForConnector(start);
            connector = found[0];
        }

        private static bool TryResolveIoSystem(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            int? nodeIndex,
            string nameOrIndex,
            out object io,
            out string h)
        {
            io = null;
            h = "not resolved";

            if (TryGetDeviceItemForPath(
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey,
                    deviceKey,
                    deviceItemPath,
                    out h) is not { } di)
            {
                return false;
            }

            if (GetNetworkInterface(asm, di) is not { } nif)
            {
                h = "no NetworkInterface on: " + deviceItemPath;
                return false;
            }

            return TryGetIoSystemFromNif(asm, nif, nameOrIndex, out io, out h) && io != null;
        }

        private static object TryGetDeviceItemForPath(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string path,
            out string hint)
        {
            hint = null;
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                    deviceKey?.Trim() ?? string.Empty,
                    out var d,
                    out var dh))
            {
                hint = dh;
                return null;
            }

            if (!TryFindDeviceItemInDevice(d, path, out var di, out hint))
            {
                return null;
            }

            return di;
        }

        private static bool TryGetIoSystemFromNif(Assembly asm, object nif, string nameOrIndex, out object io, out string h)
        {
            h = null;
            io = null;
            if (nif is null)
            {
                h = "no nif";
                return false;
            }

            var rows = ListIoSystemsFromNif(nif);
            if (rows.Count == 0)
            {
                var connected = ListConnectedIoSystemsFromNif(nif);
                h = "the interface owns no IO system (IoController.IoSystem)"
                    + (connected.Count == 0
                        ? string.Empty
                        : "; it is an IO device of " + string.Join(", ", connected.Select(r => r.name))
                          + ", which belongs to another controller interface");
                return false;
            }

            if (string.IsNullOrWhiteSpace(nameOrIndex))
            {
                if (rows.Count == 1)
                {
                    io = rows[0].io;
                    h = "auto-selected single IO system";
                    return true;
                }

                h = "ioSystem is required when multiple exist. available: " + string.Join(", ", rows.Select(r => r.name + "[" + r.index + "]"));
                return false;
            }

            if (int.TryParse(nameOrIndex.Trim(), out var idx))
            {
                var byIndex = rows.FirstOrDefault(r => r.index == idx);
                if (byIndex != null)
                {
                    io = byIndex.io;
                    return true;
                }
            }

            var key = nameOrIndex.Trim();
            var byName = rows.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.name) && r.name.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (byName != null)
            {
                io = byName.io;
                return true;
            }

            h = "no IoSystem match. available: " + string.Join(", ", rows.Select(r => r.name + "[" + r.index + "]"));
            return false;
        }

        private static List<IoSystemRow> ListIoSystemsFromNif(object nif)
        {
            var rows = new List<IoSystemRow>();
            if (nif == null)
            {
                return rows;
            }

            var index = 0;
            if (GetPropertyValue(nif, "IoSystems") is IEnumerable direct)
            {
                foreach (var s in AsEnumerable(direct).OfType<object>())
                {
                    if (s == null)
                    {
                        continue;
                    }

                    rows.Add(new IoSystemRow
                    {
                        index = index++,
                        name = TiaOpennessProjectOperations.GetStringProperty(s, "Name") ?? ("ioSystem_" + (index - 1)),
                        type = s.GetType().FullName,
                        source = "NetworkInterface.IoSystems",
                        io = s
                    });
                }
            }

            if (GetPropertyValue(nif, "IoSystem") is { } nifSingle)
            {
                rows.Add(new IoSystemRow
                {
                    index = index++,
                    name = TiaOpennessProjectOperations.GetStringProperty(nifSingle, "Name") ?? ("ioSystem_" + (index - 1)),
                    type = nifSingle.GetType().FullName,
                    source = "NetworkInterface.IoSystem",
                    io = nifSingle
                });
            }

            AddIoSystemCandidatesFromMembers(nif, "NetworkInterface.*", rows, ref index);

            if (GetPropertyValue(nif, "IoControllers") is IEnumerable ctls)
            {
                foreach (var c in AsEnumerable(ctls).OfType<object>())
                {
                    if (c == null)
                    {
                        continue;
                    }

                    // IoSystems can be null while IoSystem (singular) is set — do not skip the whole controller.
                    if (GetPropertyValue(c, "IoSystems") is IEnumerable fromCtl)
                    {
                        foreach (var s in AsEnumerable(fromCtl).OfType<object>())
                        {
                            if (s == null || rows.Any(r => ReferenceEquals(r.io, s)))
                            {
                                continue;
                            }

                            rows.Add(new IoSystemRow
                            {
                                index = index++,
                                name = TiaOpennessProjectOperations.GetStringProperty(s, "Name") ?? ("ioSystem_" + (index - 1)),
                                type = s.GetType().FullName,
                                source = "IoController.IoSystems",
                                io = s
                            });
                        }
                    }

                    if (GetPropertyValue(c, "IoSystem") is { } singleFromCtl && !rows.Any(r => ReferenceEquals(r.io, singleFromCtl)))
                    {
                        rows.Add(new IoSystemRow
                        {
                            index = index++,
                            name = TiaOpennessProjectOperations.GetStringProperty(singleFromCtl, "Name") ?? ("ioSystem_" + (index - 1)),
                            type = singleFromCtl.GetType().FullName,
                            source = "IoController.IoSystem",
                            io = singleFromCtl
                        });
                    }

                    AddIoSystemCandidatesFromMembers(c, "IoController.*", rows, ref index);
                    TryAddIoSystemViaParameterlessIoSystemGetters(
                        c,
                        "IoController.Get*IoSystem*()",
                        rows,
                        ref index);
                }
            }

            // IoConnectors are deliberately left out: their ConnectedToIoSystem is the upstream system the interface is a
            // device of, not one it owns (see ListConnectedIoSystemsFromNif).
            return DeduplicateIoSystemRows(rows);
        }

        /// <summary>
        /// IO systems the interface is connected to as an IO device (<c>IoConnector.ConnectedToIoSystem</c>, V21
        /// "Get master system or IO system of an interface"). They belong to another controller; owner-side
        /// operations never use them.
        /// </summary>
        private static List<IoSystemRow> ListConnectedIoSystemsFromNif(object nif)
        {
            var rows = new List<IoSystemRow>();
            if (GetPropertyValue(nif, "IoConnectors") is not IEnumerable connectors)
            {
                return rows;
            }

            var index = 0;
            foreach (var connector in AsEnumerable(connectors).OfType<object>())
            {
                if (GetPropertyValue(connector, "ConnectedToIoSystem") is not { } connected
                    || rows.Any(r => ReferenceEquals(r.io, connected) || r.io.Equals(connected)))
                {
                    continue;
                }

                rows.Add(new IoSystemRow
                {
                    index = index++,
                    name = TiaOpennessProjectOperations.GetStringProperty(connected, "Name") ?? ("ioSystem_" + (index - 1)),
                    type = connected.GetType().FullName,
                    source = "IoConnector.ConnectedToIoSystem",
                    io = connected
                });
            }

            return rows;
        }

        private static List<IoSystemRow> DeduplicateIoSystemRows(List<IoSystemRow> rows)
        {
            if (rows == null || rows.Count <= 1)
            {
                return rows ?? new List<IoSystemRow>();
            }

            var seen = new HashSet<object>();
            var unique = new List<IoSystemRow>();
            var idx = 0;
            foreach (var r in rows)
            {
                if (r?.io == null)
                {
                    continue;
                }

                if (!seen.Add(r.io))
                {
                    continue;
                }

                r.index = idx++;
                unique.Add(r);
            }

            return unique;
        }

        private static void TryAddIoSystemViaParameterlessIoSystemGetters(
            object owner,
            string sourcePrefix,
            List<IoSystemRow> rows,
            ref int index)
        {
            if (owner == null)
            {
                return;
            }

            foreach (var m in owner.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (m.GetParameters().Length != 0 || m.Name.IndexOf("IoSystem", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (m.ReturnType == typeof(void) || m.ReturnType == null)
                {
                    continue;
                }

                object value;
                try
                {
                    value = m.Invoke(owner, Array.Empty<object>());
                }
                catch
                {
                    continue;
                }

                AddIoSystemCandidateValue(value, sourcePrefix + "." + m.Name + "()", rows, ref index);
            }
        }

        private static void AddIoSystemCandidatesFromMembers(object owner, string sourcePrefix, List<IoSystemRow> rows, ref int index)
        {
            if (owner == null)
            {
                return;
            }

            var t = owner.GetType();
            foreach (var p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (p.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                if (p.Name.IndexOf("IoSystem", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                object value;
                try
                {
                    value = p.GetValue(owner, null);
                }
                catch
                {
                    continue;
                }

                AddIoSystemCandidateValue(value, sourcePrefix + "." + p.Name, rows, ref index);
            }

            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (m.GetParameters().Length != 0)
                {
                    continue;
                }

                if (!m.Name.StartsWith("Get", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (m.Name.IndexOf("IoSystem", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                object value;
                try
                {
                    value = m.Invoke(owner, null);
                }
                catch
                {
                    continue;
                }

                AddIoSystemCandidateValue(value, sourcePrefix + "." + m.Name + "()", rows, ref index);
            }
        }

        private static void AddIoSystemCandidateValue(object value, string source, List<IoSystemRow> rows, ref int index)
        {
            if (value == null)
            {
                return;
            }

            if (value is IEnumerable e && value is not string)
            {
                foreach (var item in AsEnumerable(e).OfType<object>())
                {
                    AddIoSystemCandidateValue(item, source, rows, ref index);
                }

                return;
            }

            if (rows.Any(r => ReferenceEquals(r.io, value)))
            {
                return;
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(value, "Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                // avoid collecting obvious non-IoSystem objects without name metadata
                var tn = value.GetType().Name;
                if (tn.IndexOf("IoSystem", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return;
                }

                name = "ioSystem_" + index;
            }

            rows.Add(new IoSystemRow
            {
                index = index++,
                name = name,
                type = value.GetType().FullName,
                source = source,
                io = value
            });
        }

        private static bool PickEnumObj(IEnumerable c, string key, out object o, out string h)
        {
            o = null;
            h = null;
            if (c is null)
            {
                return false;
            }

            var n = 0;
            if (int.TryParse(key, out var ix))
            {
                foreach (var e in c)
                {
                    if (n == ix)
                    {
                        o = e;
                        return o != null;
                    }

                    n++;
                }
            }

            if (!string.IsNullOrWhiteSpace(key))
            {
                var kt = key.Trim();
                foreach (var e in c)
                {
                    if (TiaOpennessProjectOperations.GetStringProperty(e, "Name") is { } s && s.Equals(kt, StringComparison.OrdinalIgnoreCase))
                    {
                        o = e;
                        return true;
                    }
                }
            }

            h = "not found in collection";
            return false;
        }

        private static bool HasAny(object composition)
        {
            return composition is IEnumerable items && items.Cast<object>().Any(i => i != null);
        }

        private static object[] DescribeItemFeatures(Assembly asm, object di)
        {
            var r = new List<object>();
            var nif = GetNetworkInterface(asm, di);
            if (nif is { })
            {
                r.Add("NetworkInterface");
            }

            if (GetNetworkPort(asm, di) is { })
            {
                r.Add("NetworkPort");
            }

            // Both are parts of the NetworkInterface (IoControllers, IoConnectors), not services of the DeviceItem.
            if (HasAny(GetPropertyValue(nif, "IoControllers")))
            {
                r.Add("IoController");
            }

            if (HasAny(GetPropertyValue(nif, "IoConnectors")))
            {
                r.Add("IoConnector");
            }

            return r.ToArray();
        }
    }
}