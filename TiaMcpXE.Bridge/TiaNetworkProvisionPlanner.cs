// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One station that can take part in a provisioning run, decoupled from Openness so the planner
    /// stays unit testable. <see cref="DeviceItemPath"/> is null when interface detection was ambiguous.
    /// </summary>
    public sealed class NetworkProvisionCandidate
    {
        public NetworkProvisionCandidate(
            string deviceKey,
            string deviceName,
            string deviceItemPath,
            string currentAddress,
            string currentSubnetName,
            string currentIoSystemName,
            string detectionHint = null,
            object tag = null,
            int? currentPnDeviceNumber = null,
            bool? ioSystemConnected = null)
        {
            DeviceKey = deviceKey ?? string.Empty;
            DeviceName = string.IsNullOrEmpty(deviceName) ? DeviceKey : deviceName;
            DeviceItemPath = string.IsNullOrWhiteSpace(deviceItemPath) ? null : deviceItemPath.Trim();
            CurrentAddress = currentAddress ?? string.Empty;
            CurrentSubnetName = currentSubnetName ?? string.Empty;
            CurrentIoSystemName = currentIoSystemName ?? string.Empty;
            CurrentPnDeviceNumber = currentPnDeviceNumber;
            IoSystemConnected = ioSystemConnected;
            DetectionHint = detectionHint;
            Tag = tag;
        }

        /// <summary>Station key as accepted by device lookups, including a group path when the station is grouped.</summary>
        public string DeviceKey { get; }

        /// <summary>Plain station name; drives the natural sort order of the plan.</summary>
        public string DeviceName { get; }

        /// <summary>Interface DeviceItem path, or null when it could not be detected unambiguously.</summary>
        public string DeviceItemPath { get; }

        public string CurrentAddress { get; }

        public string CurrentSubnetName { get; }

        public string CurrentIoSystemName { get; }

        /// <summary>Current PROFINET device number when readable from the IoConnector or node.</summary>
        public int? CurrentPnDeviceNumber { get; }

        /// <summary>
        /// Connection state read from <c>IoConnector.ConnectedToIoSystem</c>; null when the caller could not read it.
        /// </summary>
        public bool? IoSystemConnected { get; }

        /// <summary>
        /// True when the station is already attached to an IO system: the IO system name is known, or
        /// <see cref="IoSystemConnected"/> says so. Only when the connection state is unknown does a PN number
        /// count as a sign of a connection.
        /// </summary>
        public bool IsIoSystemConnected =>
            !string.IsNullOrEmpty(CurrentIoSystemName)
            || (IoSystemConnected ?? CurrentPnDeviceNumber.HasValue);

        /// <summary>Explains a null <see cref="DeviceItemPath"/> (no interface, or several candidates).</summary>
        public string DetectionHint { get; }

        /// <summary>Opaque payload the caller uses to map a step back to its Openness objects.</summary>
        public object Tag { get; }
    }

    /// <summary>Per-device values from <c>devicesJson</c>; every field is optional and wins over the automatic assignment.</summary>
    public sealed class NetworkProvisionOverride
    {
        public NetworkProvisionOverride(
            string deviceKey,
            string deviceItemPath,
            string address,
            string profinetName,
            int? pnDeviceNumber)
        {
            DeviceKey = deviceKey ?? string.Empty;
            DeviceItemPath = string.IsNullOrWhiteSpace(deviceItemPath) ? null : deviceItemPath.Trim();
            Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
            ProfinetName = string.IsNullOrWhiteSpace(profinetName) ? null : profinetName.Trim();
            PnDeviceNumber = pnDeviceNumber;
        }

        public string DeviceKey { get; }

        public string DeviceItemPath { get; }

        public string Address { get; }

        public string ProfinetName { get; }

        public int? PnDeviceNumber { get; }
    }

    /// <summary>One planned station: the target values plus which of the three write steps are still needed.</summary>
    public sealed class NetworkProvisionPlanStep
    {
        public NetworkProvisionPlanStep(
            NetworkProvisionCandidate candidate,
            string deviceItemPath,
            string targetAddress,
            string subnetMask,
            string defaultGateway,
            string profinetName,
            int? pnDeviceNumber,
            bool addressIsExplicit,
            bool connectSubnet,
            bool writeAddress,
            bool connectIoSystem)
        {
            Candidate = candidate;
            DeviceItemPath = deviceItemPath;
            TargetAddress = targetAddress;
            SubnetMask = subnetMask;
            DefaultGateway = defaultGateway;
            ProfinetName = profinetName;
            PnDeviceNumber = pnDeviceNumber;
            AddressIsExplicit = addressIsExplicit;
            ConnectSubnet = connectSubnet;
            WriteAddress = writeAddress;
            ConnectIoSystem = connectIoSystem;
        }

        public NetworkProvisionCandidate Candidate { get; }

        public string DeviceItemPath { get; }

        public string TargetAddress { get; }

        public string SubnetMask { get; }

        public string DefaultGateway { get; }

        public string ProfinetName { get; }

        public int? PnDeviceNumber { get; }

        /// <summary>True when the address came from <c>devicesJson</c> instead of the automatic counter.</summary>
        public bool AddressIsExplicit { get; }

        public bool ConnectSubnet { get; }

        public bool WriteAddress { get; }

        public bool ConnectIoSystem { get; }

        /// <summary>False when the station already matches the target state and nothing has to be written.</summary>
        public bool HasWork =>
            ConnectSubnet || WriteAddress || ConnectIoSystem
            || !string.IsNullOrEmpty(ProfinetName) || PnDeviceNumber.HasValue;
    }

    /// <summary>Outcome of <see cref="TiaNetworkProvisionPlanner.Plan"/>.</summary>
    public sealed class NetworkProvisionPlanResult
    {
        public NetworkProvisionPlanResult(
            List<NetworkProvisionPlanStep> steps,
            List<string> conflicts,
            string nextAddress)
        {
            Steps = steps ?? new List<NetworkProvisionPlanStep>();
            Conflicts = conflicts ?? new List<string>();
            NextAddress = nextAddress;
        }

        /// <summary>All selected stations in write order, including those that need no change.</summary>
        public List<NetworkProvisionPlanStep> Steps { get; }

        /// <summary>Human readable problems; a non-empty list means the plan must not be written.</summary>
        public List<string> Conflicts { get; }

        /// <summary>First address after the automatically assigned range, for a follow-up run.</summary>
        public string NextAddress { get; }

        public bool HasConflicts => Conflicts.Count > 0;
    }

    /// <summary>
    /// Computes the target subnet, IPv4 address, and IO-system membership for a batch of PROFINET stations.
    /// Deliberately free of Openness types so the assignment rules run without TIA Portal.
    /// </summary>
    public static class TiaNetworkProvisionPlanner
    {
        /// <summary>Parses a dotted IPv4 address into its 32-bit value.</summary>
        public static bool TryParseIpv4(string raw, out uint value, out string error)
        {
            value = 0;
            error = null;
            var text = (raw ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                error = "IPv4 address is empty.";
                return false;
            }

            var parts = text.Split('.');
            if (parts.Length != 4)
            {
                error = "IPv4 address must have four dot separated octets, got: " + text;
                return false;
            }

            uint accumulated = 0;
            foreach (var part in parts)
            {
                if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var octet))
                {
                    error = "IPv4 octet is not a number in 0..255: " + text;
                    return false;
                }

                accumulated = (accumulated << 8) | octet;
            }

            value = accumulated;
            return true;
        }

        /// <summary>Formats a 32-bit value as a dotted IPv4 address.</summary>
        public static string FormatIpv4(uint value)
        {
            return ((value >> 24) & 0xFF).ToString(CultureInfo.InvariantCulture)
                + "." + ((value >> 16) & 0xFF).ToString(CultureInfo.InvariantCulture)
                + "." + ((value >> 8) & 0xFF).ToString(CultureInfo.InvariantCulture)
                + "." + (value & 0xFF).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Derives a PROFINET device number from the last octet of a dotted IPv4 address.</summary>
        /// <summary>
        /// Maps a gateway argument to the node attributes V21 documents for it ("Accessing attributes of a node"):
        /// there is no DefaultGateway attribute; the gateway is <c>UseRouter</c> (bool) plus <c>RouterAddress</c>,
        /// and RouterAddress is writable only while UseRouter is true. Null means "leave unchanged" (no writes);
        /// an empty value or 0.0.0.0 switches the router off; any other valid IPv4 address writes UseRouter = true
        /// first, then RouterAddress.
        /// </summary>
        public static bool TryMapDefaultGateway(
            string defaultGateway,
            out List<KeyValuePair<string, object>> writes,
            out string error)
        {
            writes = new List<KeyValuePair<string, object>>();
            error = null;
            if (defaultGateway == null)
            {
                return true;
            }

            var trimmed = defaultGateway.Trim();
            if (trimmed.Length == 0)
            {
                writes.Add(new KeyValuePair<string, object>("UseRouter", false));
                return true;
            }

            if (!TryParseIpv4(trimmed, out var value, out var parseError))
            {
                error = "defaultGateway: " + parseError;
                return false;
            }

            if (value == 0)
            {
                writes.Add(new KeyValuePair<string, object>("UseRouter", false));
                return true;
            }

            writes.Add(new KeyValuePair<string, object>("UseRouter", true));
            writes.Add(new KeyValuePair<string, object>("RouterAddress", FormatIpv4(value)));
            return true;
        }

        public static bool TryComputePnFromIpOctet(string address, out int pnDeviceNumber, out string error)
        {
            pnDeviceNumber = 0;
            error = null;
            if (!TryParseIpv4(address, out _, out error))
            {
                return false;
            }

            var parts = address.Trim().Split('.');
            if (!int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out pnDeviceNumber))
            {
                error = "Last IPv4 octet is not a number: " + address;
                return false;
            }

            if (pnDeviceNumber < 0 || pnDeviceNumber > 65535)
            {
                error = "PROFINET device number must be 0..65535, got " + pnDeviceNumber + " from " + address + ".";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Compares station names so digit runs sort numerically: <c>Drive_2</c> comes before <c>Drive_10</c>.
        /// Plain ordinal order would interleave the drives and hand out addresses in the wrong sequence.
        /// </summary>
        public static int CompareDeviceNames(string a, string b)
        {
            a = a ?? string.Empty;
            b = b ?? string.Empty;

            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    var startA = i;
                    var startB = j;
                    while (i < a.Length && char.IsDigit(a[i]))
                    {
                        i++;
                    }

                    while (j < b.Length && char.IsDigit(b[j]))
                    {
                        j++;
                    }

                    var numberA = a.Substring(startA, i - startA).TrimStart('0');
                    var numberB = b.Substring(startB, j - startB).TrimStart('0');
                    if (numberA.Length != numberB.Length)
                    {
                        return numberA.Length - numberB.Length;
                    }

                    var digits = string.CompareOrdinal(numberA, numberB);
                    if (digits != 0)
                    {
                        return digits;
                    }

                    continue;
                }

                var chars = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (chars != 0)
                {
                    return chars;
                }

                i++;
                j++;
            }

            return (a.Length - i) - (b.Length - j);
        }

        /// <summary>
        /// Parses the optional <c>devicesJson</c> argument: an array of objects with the keys
        /// <c>device</c>, <c>deviceItemPath</c>, <c>address</c>, <c>profinetName</c>, and <c>pnDeviceNumber</c>.
        /// </summary>
        public static bool TryParseOverrides(
            string devicesJson,
            out List<NetworkProvisionOverride> overrides,
            out string error)
        {
            overrides = new List<NetworkProvisionOverride>();
            error = null;
            if (string.IsNullOrWhiteSpace(devicesJson))
            {
                return true;
            }

            JsonNode root;
            try
            {
                root = JsonNode.Parse(devicesJson);
            }
            catch (JsonException ex)
            {
                error = "devicesJson is not valid JSON: " + ex.Message;
                return false;
            }

            if (root is not JsonArray array)
            {
                error = "devicesJson must be a JSON array of objects, e.g. "
                    + "[{\"device\":\"Drive_1\",\"address\":\"198.18.10.40\"}].";
                return false;
            }

            for (var index = 0; index < array.Count; index++)
            {
                if (array[index] is not JsonObject entry)
                {
                    error = "devicesJson[" + index + "] is not a JSON object.";
                    return false;
                }

                var deviceKey = ReadString(entry, "device");
                if (string.IsNullOrWhiteSpace(deviceKey))
                {
                    error = "devicesJson[" + index + "] is missing the 'device' key.";
                    return false;
                }

                int? pnDeviceNumber = null;
                var pnRaw = ReadString(entry, "pnDeviceNumber");
                if (!string.IsNullOrWhiteSpace(pnRaw))
                {
                    if (!int.TryParse(pnRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    {
                        error = "devicesJson[" + index + "].pnDeviceNumber is not an integer: " + pnRaw;
                        return false;
                    }

                    pnDeviceNumber = parsed;
                }

                overrides.Add(new NetworkProvisionOverride(
                    deviceKey.Trim(),
                    ReadString(entry, "deviceItemPath"),
                    ReadString(entry, "address"),
                    ReadString(entry, "profinetName"),
                    pnDeviceNumber));
            }

            return true;
        }

        private static string ReadString(JsonObject entry, string key)
        {
            if (!entry.TryGetPropertyValue(key, out var node) || node is null)
            {
                return null;
            }

            return node is JsonValue value && value.TryGetValue<string>(out var text)
                ? text
                : node.ToString();
        }

        /// <summary>
        /// Builds the provisioning plan. Stations are ordered naturally by name, then addresses are handed
        /// out from <paramref name="startAddress"/> upwards, skipping addresses claimed explicitly through
        /// <paramref name="overrides"/>, addresses other nodes already hold on the target subnet
        /// (<paramref name="occupiedAddresses"/>: address to owner, e.g. an HMI panel) as well as the network and
        /// broadcast address of the mask. An explicit address that another node holds is a conflict.
        /// </summary>
        public static NetworkProvisionPlanResult Plan(
            IEnumerable<NetworkProvisionCandidate> candidates,
            string startAddress,
            string subnetMask,
            string defaultGateway,
            string targetSubnetName,
            string targetIoSystemName,
            IEnumerable<NetworkProvisionOverride> overrides,
            bool skipExisting,
            IReadOnlyDictionary<string, string> occupiedAddresses = null)
        {
            if (candidates == null)
            {
                throw new ArgumentNullException(nameof(candidates));
            }

            var conflicts = new List<string>();
            var ordered = new List<NetworkProvisionCandidate>();
            foreach (var candidate in candidates)
            {
                if (candidate != null)
                {
                    ordered.Add(candidate);
                }
            }

            ordered.Sort((a, b) =>
            {
                var byName = CompareDeviceNames(a.DeviceName, b.DeviceName);
                return byName != 0 ? byName : CompareDeviceNames(a.DeviceKey, b.DeviceKey);
            });

            if (ordered.Count == 0)
            {
                conflicts.Add(
                    "No stations selected. Check deviceFilter or devicesJson, and confirm the stations exist "
                    + "with TiaDevice(list).");
                return new NetworkProvisionPlanResult(new List<NetworkProvisionPlanStep>(), conflicts, null);
            }

            var overrideMap = BuildOverrideMap(overrides, ordered, conflicts);
            var mask = ParseOptionalMask(subnetMask, conflicts);
            if (!TryMapDefaultGateway(defaultGateway, out _, out var gatewayError))
            {
                conflicts.Add(gatewayError + " Pass a valid IPv4 address, or 0.0.0.0 to switch the router off.");
            }

            var reserved = CollectExplicitAddresses(ordered, overrideMap, mask, conflicts);
            var occupied = NormalizeOccupied(occupiedAddresses);
            reserved.UnionWith(occupied.Keys);

            var hasCursor = false;
            uint cursor = 0;
            if (!string.IsNullOrWhiteSpace(startAddress))
            {
                if (TryParseIpv4(startAddress, out cursor, out var startError))
                {
                    hasCursor = true;
                }
                else
                {
                    conflicts.Add("startAddress: " + startError);
                }
            }

            // Pinned to the subnet of the start address so the counter can never roll into a neighbouring range.
            var autoRange = hasCursor && mask.HasValue
                ? AddressRange.Of(cursor, mask.Value)
                : AddressRange.Unbounded;

            var steps = new List<NetworkProvisionPlanStep>(ordered.Count);
            var assigned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var candidate in ordered)
            {
                overrideMap.TryGetValue(candidate.DeviceKey, out var entry);
                var deviceItemPath = entry?.DeviceItemPath ?? candidate.DeviceItemPath;
                if (string.IsNullOrEmpty(deviceItemPath))
                {
                    conflicts.Add(
                        candidate.DeviceKey + ": no network interface detected"
                        + (string.IsNullOrEmpty(candidate.DetectionHint) ? string.Empty : " (" + candidate.DetectionHint + ")")
                        + ". Run TiaNetwork(interfacesDiscover) and pass deviceItemPath in devicesJson.");
                    continue;
                }

                var explicitAddress = entry?.Address;
                string targetAddress;
                if (!string.IsNullOrEmpty(explicitAddress))
                {
                    targetAddress = explicitAddress;
                    if (TryParseIpv4(explicitAddress, out var explicitValue, out _)
                        && occupied.TryGetValue(FormatIpv4(explicitValue), out var holder))
                    {
                        conflicts.Add(
                            candidate.DeviceKey + ": address " + explicitAddress + " is already used by " + holder
                            + " on " + (string.IsNullOrEmpty(targetSubnetName) ? "the subnet" : targetSubnetName)
                            + ". Choose another address or leave it out and set startAddress.");
                    }
                }
                else if (!hasCursor)
                {
                    conflicts.Add(
                        candidate.DeviceKey + ": no address. Set startAddress for automatic assignment "
                        + "or add an 'address' entry for this station in devicesJson.");
                    continue;
                }
                else if (TryTakeNextAddress(ref cursor, autoRange, reserved, out targetAddress, out var takeError))
                {
                    reserved.Add(targetAddress);
                }
                else
                {
                    conflicts.Add(candidate.DeviceKey + ": " + takeError);
                    continue;
                }

                if (assigned.TryGetValue(targetAddress, out var owner))
                {
                    conflicts.Add(
                        "Duplicate IPv4 address " + targetAddress + " for " + owner
                        + " and " + candidate.DeviceKey + ".");
                }
                else
                {
                    assigned[targetAddress] = candidate.DeviceKey;
                }

                var connectSubnet = !string.IsNullOrEmpty(targetSubnetName)
                    && !string.Equals(candidate.CurrentSubnetName, targetSubnetName, StringComparison.OrdinalIgnoreCase);
                var writeAddress = !string.Equals(candidate.CurrentAddress, targetAddress, StringComparison.OrdinalIgnoreCase);
                var connectIoSystem = !string.IsNullOrEmpty(targetIoSystemName)
                    && (!candidate.IsIoSystemConnected
                        || (!string.IsNullOrEmpty(candidate.CurrentIoSystemName)
                            && !string.Equals(
                                candidate.CurrentIoSystemName,
                                targetIoSystemName,
                                StringComparison.OrdinalIgnoreCase)));

                steps.Add(new NetworkProvisionPlanStep(
                    candidate,
                    deviceItemPath,
                    targetAddress,
                    subnetMask,
                    defaultGateway,
                    entry?.ProfinetName,
                    entry?.PnDeviceNumber,
                    !string.IsNullOrEmpty(explicitAddress),
                    connectSubnet,
                    writeAddress,
                    connectIoSystem));
            }

            return new NetworkProvisionPlanResult(
                steps,
                conflicts,
                hasCursor ? FormatIpv4(cursor) : null);
        }

        private static Dictionary<string, NetworkProvisionOverride> BuildOverrideMap(
            IEnumerable<NetworkProvisionOverride> overrides,
            List<NetworkProvisionCandidate> candidates,
            List<string> conflicts)
        {
            var map = new Dictionary<string, NetworkProvisionOverride>(StringComparer.OrdinalIgnoreCase);
            if (overrides == null)
            {
                return map;
            }

            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                known.Add(candidate.DeviceKey);
            }

            foreach (var entry in overrides)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.DeviceKey))
                {
                    continue;
                }

                if (!known.Contains(entry.DeviceKey))
                {
                    conflicts.Add(
                        "devicesJson references unknown station '" + entry.DeviceKey
                        + "'. Use the exact key from TiaDevice(list), including the group path.");
                    continue;
                }

                if (map.ContainsKey(entry.DeviceKey))
                {
                    conflicts.Add("devicesJson lists station '" + entry.DeviceKey + "' more than once.");
                    continue;
                }

                map[entry.DeviceKey] = entry;
            }

            return map;
        }

        /// <summary>The usable window of one IPv4 subnet; <see cref="Unbounded"/> applies when no mask was given.</summary>
        private struct AddressRange
        {
            public bool IsBounded;
            public uint Mask;
            public uint Network;
            public uint Broadcast;

            public static AddressRange Unbounded => new AddressRange { IsBounded = false, Broadcast = uint.MaxValue };

            public static AddressRange Of(uint address, uint mask)
            {
                var network = address & mask;
                return new AddressRange
                {
                    IsBounded = true,
                    Mask = mask,
                    Network = network,
                    Broadcast = network | ~mask
                };
            }

            /// <summary>True for the network and broadcast address, which must never be handed to a station.</summary>
            public bool IsReservedByProtocol(uint address)
            {
                return IsBounded && (address == Network || address == Broadcast);
            }

            public bool Contains(uint address)
            {
                return !IsBounded || (address >= Network && address <= Broadcast);
            }

            public string Describe()
            {
                return FormatIpv4(Network) + "/" + FormatIpv4(Mask);
            }
        }

        private static uint? ParseOptionalMask(string subnetMask, List<string> conflicts)
        {
            if (string.IsNullOrWhiteSpace(subnetMask))
            {
                return null;
            }

            if (!TryParseIpv4(subnetMask, out var maskValue, out var maskError))
            {
                conflicts.Add("subnetMask: " + maskError);
                return null;
            }

            return maskValue;
        }

        /// <summary>
        /// The next address after <paramref name="address"/> in its subnet (mask default 255.255.255.0) that is not in
        /// <paramref name="used"/>, wrapping once to the start of the range; null when the range is full or the input is
        /// not IPv4. Network and broadcast address are never returned.
        /// </summary>
        public static string FindFreeAddress(string address, string subnetMask, IEnumerable<string> used)
        {
            if (!TryParseIpv4(address, out var start, out _))
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(subnetMask) || !TryParseIpv4(subnetMask, out var mask, out _) || mask == 0)
            {
                mask = 0xFFFFFF00;
            }

            var taken = new HashSet<uint>();
            foreach (var u in used ?? Enumerable.Empty<string>())
            {
                if (TryParseIpv4(u, out var value, out _))
                {
                    taken.Add(value);
                }
            }

            var range = AddressRange.Of(start, mask);
            var size = (ulong)range.Broadcast - range.Network + 1;
            var cursor = start;
            for (ulong step = 0; step < size; step++)
            {
                cursor = cursor >= range.Broadcast ? range.Network : cursor + 1;
                if (!range.IsReservedByProtocol(cursor) && !taken.Contains(cursor) && cursor != start)
                {
                    return FormatIpv4(cursor);
                }
            }

            return null;
        }

        /// <summary>Occupied addresses keyed by their canonical IPv4 form; unparsable entries are ignored.</summary>
        private static Dictionary<string, string> NormalizeOccupied(IReadOnlyDictionary<string, string> occupiedAddresses)
        {
            var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (occupiedAddresses == null)
            {
                return normalized;
            }

            foreach (var pair in occupiedAddresses)
            {
                if (TryParseIpv4(pair.Key, out var value, out _))
                {
                    var key = FormatIpv4(value);
                    if (!normalized.ContainsKey(key))
                    {
                        normalized[key] = string.IsNullOrWhiteSpace(pair.Value) ? "another node" : pair.Value;
                    }
                }
            }

            return normalized;
        }

        private static HashSet<string> CollectExplicitAddresses(
            List<NetworkProvisionCandidate> candidates,
            Dictionary<string, NetworkProvisionOverride> overrideMap,
            uint? mask,
            List<string> conflicts)
        {
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                if (!overrideMap.TryGetValue(candidate.DeviceKey, out var entry)
                    || string.IsNullOrEmpty(entry.Address))
                {
                    continue;
                }

                if (!TryParseIpv4(entry.Address, out var value, out var error))
                {
                    conflicts.Add("devicesJson address for '" + candidate.DeviceKey + "': " + error);
                    continue;
                }

                if (mask.HasValue)
                {
                    var range = AddressRange.Of(value, mask.Value);
                    if (range.IsReservedByProtocol(value))
                    {
                        conflicts.Add(
                            "devicesJson address for '" + candidate.DeviceKey + "' is the "
                            + (value == range.Network ? "network" : "broadcast") + " address of "
                            + range.Describe() + ".");
                    }
                }

                reserved.Add(FormatIpv4(value));
            }

            return reserved;
        }

        /// <summary>
        /// Advances the automatic counter to the next usable address: already claimed addresses as well as
        /// the network and broadcast address of the mask are skipped.
        /// </summary>
        private static bool TryTakeNextAddress(
            ref uint cursor,
            AddressRange range,
            HashSet<string> reserved,
            out string address,
            out string error)
        {
            address = null;
            error = null;

            while (true)
            {
                if (!range.Contains(cursor))
                {
                    error = "the automatic address range leaves the subnet " + range.Describe()
                        + ". Choose a lower startAddress or a wider subnetMask.";
                    return false;
                }

                var candidate = FormatIpv4(cursor);
                var usable = !range.IsReservedByProtocol(cursor) && !reserved.Contains(candidate);

                if (cursor == uint.MaxValue)
                {
                    if (usable)
                    {
                        // The cursor stays at the maximum so a following station reports the overflow.
                        address = candidate;
                        return true;
                    }

                    error = "the automatic address range ran past 255.255.255.255.";
                    return false;
                }

                cursor++;
                if (usable)
                {
                    address = candidate;
                    return true;
                }
            }
        }
    }
}
