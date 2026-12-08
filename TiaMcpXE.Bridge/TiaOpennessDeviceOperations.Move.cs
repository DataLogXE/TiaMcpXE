// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TiaDevice(move): moving a station between the project root, the system folder Ungrouped devices and device user
    /// groups. Openness V21 has no move API (Device.Parent is read-only, DeviceComposition implements IList.Add/Insert
    /// only explicitly and rejects them, Device offers Delete and ShowInEditor). Strategy direct tries the non-destructive
    /// reparent paths and reports each Openness answer; strategy copyDelete copies the station through a temporary
    /// project library master copy into the target, deletes the original, restores names, links, attributes and
    /// I/O addresses, and verifies the result against a snapshot inside one undo transaction (rolled back on any mismatch).
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private const string MoveTransactionName = "TiaMcp: move device (copy)";

        public static object MoveDevice(
            object tiaPortalInstance,
            Type tiaPortalType,
            Assembly opennessAssembly,
            string projectKey,
            string deviceKey,
            string targetGroup,
            string strategyRaw,
            bool dryRun)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device.move.");
            }

            var strategy = DeviceMovePlanner.ParseStrategy(strategyRaw);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var findHint))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + deviceKey + ". " + findHint);
            }

            var targetComp = ResolveMoveTargetComposition(project, targetGroup, out var targetLabel);
            var stationName = TiaOpennessProjectOperations.GetStringProperty(device, "Name");
            var sourceLabel = DescribeDeviceContainer(device);
            if (Equals(GetPropertyValue(device, "Parent"), GetPropertyValue(targetComp, "Parent")))
            {
                return new
                {
                    moved = false,
                    device = stationName,
                    from = sourceLabel,
                    target = targetLabel,
                    note = "The station is already in the target folder."
                };
            }

            if (strategy == DeviceMovePlanner.StrategyDirect)
            {
                return RunWithOpennessProjectWriteTransactionIfAny(
                    tiaPortalInstance,
                    project,
                    "TiaMcp: move device",
                    () => MoveDeviceDirect(project, device, targetComp, opennessAssembly, stationName, sourceLabel, targetLabel));
            }

            var snapshot = CaptureMoveSnapshot(device, opennessAssembly);
            var plan = BuildMovePlan(snapshot, sourceLabel, targetLabel);
            if (dryRun)
            {
                return new
                {
                    moved = false,
                    dryRun = true,
                    strategy,
                    device = stationName,
                    from = sourceLabel,
                    target = targetLabel,
                    canMove = snapshot.Blockers.Count == 0,
                    plan
                };
            }

            if (snapshot.Blockers.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Station '" + stationName + "' cannot be moved by copy: " + string.Join(" ", snapshot.Blockers),
                    "Drag the station into the target folder in the TIA project tree; Openness V21 offers no move API.",
                    details: plan);
            }

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                MoveTransactionName,
                () => MoveDeviceByCopy(project, device, targetComp, snapshot, opennessAssembly, sourceLabel, targetLabel));
        }

        // ----- target resolution -----------------------------------------------------------------------------------

        /// <summary>
        /// Devices composition of the move target: empty, '/', '.' or 'Unassigned devices' = project root
        /// (<c>Project.Devices</c>), 'Ungrouped devices' = <c>Project.UngroupedDevicesGroup.Devices</c>, otherwise a
        /// device user group path such as Line1/Pumps.
        /// </summary>
        private static object ResolveMoveTargetComposition(object project, string targetGroup, out string label)
        {
            var t = (targetGroup ?? string.Empty).Trim().Trim('/');
            if (t.Length == 0 || t == "." || string.Equals(t, UnassignedPathLabel, StringComparison.OrdinalIgnoreCase))
            {
                label = UnassignedPathLabel;
                return GetPropertyValue(project, "Devices")
                       ?? throw new TiaMcpException(McpErrorCodes.OpennessError, "Project.Devices is not available.");
            }

            if (PathsEqualUngrouped(t)
                || string.Equals(t, "UngroupedDevices", StringComparison.OrdinalIgnoreCase)
                || string.Equals(t, "UngroupedDevicesGroup", StringComparison.OrdinalIgnoreCase))
            {
                label = UngroupedDevicesPathLabel;
                return TryGetUngroupedDevicesCompositionObject(project, out var ungrouped)
                    ? ungrouped
                    : throw new TiaMcpException(McpErrorCodes.OpennessError, "Project.UngroupedDevicesGroup.Devices is not available.");
            }

            if (!TryFindDeviceUserGroupByPath(project, t, out var group, out var hint))
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Device user group not found: " + t + ". " + hint,
                    "Pass a path from TiaDevice(groupList) (e.g. Line1/Pumps), 'Ungrouped devices', or leave targetGroup empty for "
                    + "the project root; create a missing group with TiaDevice(groupCreate).");
            }

            label = t;
            return GetPropertyValue(group, "Devices")
                   ?? throw new TiaMcpException(McpErrorCodes.OpennessError, "Device user group '" + t + "' has no Devices composition.");
        }

        /// <summary>Folder of a station: its device user group path, 'Ungrouped devices', or 'Unassigned devices' (project root).</summary>
        private static string DescribeDeviceContainer(object device)
        {
            var names = new List<string>();
            var parent = GetPropertyValue(device, "Parent");
            while (parent != null && parent.GetType().Name.IndexOf("DeviceUserGroup", StringComparison.Ordinal) >= 0)
            {
                names.Insert(0, TiaOpennessProjectOperations.GetStringProperty(parent, "Name") ?? "?");
                parent = GetPropertyValue(parent, "Parent");
            }

            if (names.Count > 0)
            {
                return string.Join("/", names);
            }

            var direct = GetPropertyValue(device, "Parent");
            return direct != null && direct.GetType().Name.IndexOf("DeviceSystemGroup", StringComparison.Ordinal) >= 0
                ? UngroupedDevicesPathLabel
                : UnassignedPathLabel;
        }

        // ----- strategy direct -------------------------------------------------------------------------------------

        /// <summary>
        /// Tries every non-destructive reparent path Openness could accept and reports each answer: a writable
        /// <c>Device.Parent</c>, <c>SetAttribute("Parent")</c>, and <c>IList.Add</c> / <c>IList.Insert</c> on the target
        /// composition. The source is never touched before the target accepted the station.
        /// </summary>
        private static object MoveDeviceDirect(
            object project,
            object device,
            object targetComp,
            Assembly opennessAssembly,
            string stationName,
            string sourceLabel,
            string targetLabel)
        {
            var targetParent = GetPropertyValue(targetComp, "Parent");
            var attempts = new List<object>();

            var parentProperty = device.GetType().GetProperty("Parent", BindingFlags.Instance | BindingFlags.Public);
            attempts.Add(new
            {
                attempt = "Device.Parent setter",
                ok = false,
                message = parentProperty == null ? "Device has no Parent property." : parentProperty.CanWrite ? "writable" : "Device.Parent is read-only."
            });
            if (parentProperty is { CanWrite: true } && TryReparentAttempt(() => parentProperty.SetValue(device, targetParent, null), attempts, "Device.Parent = target", device, targetComp))
            {
                return DirectMoveResult(stationName, sourceLabel, targetLabel, "Device.Parent", attempts);
            }

            if (TryReparentAttempt(
                    () => InvokeOrThrow(device, "SetAttribute", "Parent", targetParent),
                    attempts,
                    "Device.SetAttribute(\"Parent\", target)",
                    device,
                    targetComp))
            {
                return DirectMoveResult(stationName, sourceLabel, targetLabel, "SetAttribute(Parent)", attempts);
            }

            if (targetComp is IList list)
            {
                if (TryReparentAttempt(() => list.Add(device), attempts, "IList.Add(device) on the target Devices", device, targetComp))
                {
                    return DirectMoveResult(stationName, sourceLabel, targetLabel, "IList.Add", attempts);
                }

                if (TryReparentAttempt(() => list.Insert(list.Count, device), attempts, "IList.Insert(count, device) on the target Devices", device, targetComp))
                {
                    return DirectMoveResult(stationName, sourceLabel, targetLabel, "IList.Insert", attempts);
                }
            }

            var invocations = TryListInvocationNames(device);
            var snapshot = CaptureMoveSnapshot(device, opennessAssembly);
            return new
            {
                moved = false,
                notSupportedByOpenness = true,
                device = stationName,
                from = sourceLabel,
                target = targetLabel,
                reason = "Openness V21 offers no API that moves a station between folders: Device.Parent is read-only, "
                         + "DeviceComposition has only Create, CreateWithItem, CreateFrom and Find (IList.Add/Insert are rejected), "
                         + "Device has only Delete and ShowInEditor.",
                attempts,
                deviceInvocations = invocations,
                copyDeletePlan = BuildMovePlan(snapshot, sourceLabel, targetLabel),
                userAction = snapshot.Blockers.Count == 0
                    ? "Run TiaDevice(move) with strategy copyDelete and dryRun true to review the copy plan, then without dryRun; or drag the station in the TIA project tree."
                    : "Drag the station into the target folder in the TIA project tree (copyDelete is blocked for this station, see copyDeletePlan.blockers)."
            };
        }

        private static object DirectMoveResult(string stationName, string sourceLabel, string targetLabel, string method, List<object> attempts)
        {
            return new
            {
                moved = true,
                strategy = DeviceMovePlanner.StrategyDirect,
                method,
                device = stationName,
                from = sourceLabel,
                target = targetLabel,
                attempts
            };
        }

        /// <summary>Runs one reparent attempt; true only when the station afterwards really is in the target composition.</summary>
        private static bool TryReparentAttempt(Action attempt, List<object> attempts, string label, object device, object targetComp)
        {
            try
            {
                attempt();
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                attempts.Add(new { attempt = label, ok = false, error = inner.GetType().Name, message = inner.Message });
                return false;
            }

            var moved = Equals(GetPropertyValue(device, "Parent"), GetPropertyValue(targetComp, "Parent"));
            attempts.Add(new
            {
                attempt = label,
                ok = moved,
                message = moved ? "accepted; the station is in the target folder" : "returned without error, but the station did not change its folder"
            });
            return moved;
        }

        private static void InvokeOrThrow(object target, string methodName, params object[] args)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAny(target, methodName, out _, args))
            {
                throw new MissingMethodException(target.GetType().Name, methodName);
            }
        }

        /// <summary>Names from <c>IEngineeringObject.GetInvocationInfos</c>; empty when the object exposes none.</summary>
        private static string[] TryListInvocationNames(object engineeringObject)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(engineeringObject, "GetInvocationInfos", out var infos, out _)
                || infos is not IEnumerable rows)
            {
                return Array.Empty<string>();
            }

            return rows.Cast<object>()
                .Select(r => TiaOpennessProjectOperations.GetStringProperty(r, "Name"))
                .Where(n => !string.IsNullOrEmpty(n))
                .ToArray();
        }

        // ----- snapshot --------------------------------------------------------------------------------------------

        private sealed class MoveSnapshot
        {
            public string StationName;
            public string SoftwareKind;
            public string SoftwareName;
            public readonly List<string> Blockers = new List<string>();
            public readonly List<MoveItem> Items = new List<MoveItem>();
            public readonly List<MoveAddress> Addresses = new List<MoveAddress>();
            public readonly List<MoveLinkOwner> Nodes = new List<MoveLinkOwner>();
            public readonly List<MoveLinkOwner> Connectors = new List<MoveLinkOwner>();
            public readonly List<MovePort> Ports = new List<MovePort>();
            public int UnreadableAttributeCount;

            public MoveItem Item(string key) => Items.FirstOrDefault(i => i.Key == key);
        }

        private sealed class MoveItem
        {
            public string Key;
            public string Path;
            public string Name;
            public object DeviceItem;
            public string[] HwIds;
        }

        private sealed class MoveAddress
        {
            public string ItemKey;
            public int Index;
            public string IoType;
            public int StartAddress;
            public object Address;
        }

        /// <summary>A node (link = subnet) or IO connector (link = IO system) with its comparable attributes.</summary>
        private sealed class MoveLinkOwner
        {
            public string ItemKey;
            public int Index;
            public object Owner;
            public object Link;
            public string LinkName;
            public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, object> RawValues = new Dictionary<string, object>(StringComparer.Ordinal);
        }

        private sealed class MovePort
        {
            public string ItemKey;
            public object Port;
            public readonly List<MovePortPartner> Partners = new List<MovePortPartner>();
        }

        private sealed class MovePortPartner
        {
            public object Port;
            public string Label;
            /// <summary>Item key when the partner port belongs to the same station (its object dies with the original).</summary>
            public string InternalKey;
        }

        private static MoveSnapshot CaptureMoveSnapshot(object device, Assembly asm)
        {
            var s = new MoveSnapshot { StationName = TiaOpennessProjectOperations.GetStringProperty(device, "Name") };
            if (TryFindSoftwareOwner(device, asm, out var owner, out var software))
            {
                s.SoftwareKind = software.GetType().Name;
                s.SoftwareName = TiaOpennessProjectOperations.GetStringProperty(software, "Name");
                s.Blockers.Add("The station has " + s.SoftwareKind + " '" + s.SoftwareName + "' (DeviceItem '"
                               + TiaOpennessProjectOperations.GetStringProperty(owner, "Name")
                               + "'); references to it from other stations (HMI connections and tags, IO devices, communication) "
                               + "cannot be restored faithfully on a copy.");
            }

            WalkMoveItems(GetPropertyValue(device, "DeviceItems") as IEnumerable, new List<int>(), string.Empty, s, asm);

            var ownPorts = s.Ports.ToList();
            foreach (var port in s.Ports)
            {
                foreach (var partner in port.Partners)
                {
                    partner.InternalKey = ownPorts.FirstOrDefault(p => Equals(p.Port, partner.Port))?.ItemKey;
                }
            }

            return s;
        }

        private static void WalkMoveItems(IEnumerable items, List<int> indexPath, string parentPath, MoveSnapshot s, Assembly asm)
        {
            if (items == null)
            {
                return;
            }

            var index = 0;
            foreach (var item in items)
            {
                if (item == null)
                {
                    index++;
                    continue;
                }

                var keyPath = new List<int>(indexPath) { index };
                var key = DeviceMovePlanner.ItemKey(keyPath);
                var name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? string.Empty;
                var path = string.IsNullOrEmpty(parentPath) ? name : parentPath + "/" + name;
                s.Items.Add(new MoveItem { Key = key, Path = path, Name = name, DeviceItem = item, HwIds = ReadHwIds(item) });
                CaptureMoveItemLinks(item, key, path, s, asm);
                WalkMoveItems(GetPropertyValue(item, "DeviceItems") as IEnumerable, keyPath, path, s, asm);
                index++;
            }
        }

        private static void CaptureMoveItemLinks(object item, string key, string path, MoveSnapshot s, Assembly asm)
        {
            var addresses = GetAddressObjects(item);
            for (var i = 0; i < addresses.Count; i++)
            {
                if (TryReadAddressRow(addresses[i], out var ioType, out var start, out var lengthBits) && start >= 0 && lengthBits > 0)
                {
                    s.Addresses.Add(new MoveAddress { ItemKey = key, Index = i, IoType = ioType, StartAddress = start, Address = addresses[i] });
                }
            }

            var nif = TiaOpennessNetworkOperations.GetNetworkInterface(asm, item);
            if (nif != null)
            {
                var nodeIndex = 0;
                foreach (var node in Enumerate(GetPropertyValue(nif, "Nodes")))
                {
                    var subnet = GetPropertyValue(node, "ConnectedSubnet");
                    s.Nodes.Add(CaptureLinkOwner(node, key, nodeIndex++, subnet, s));
                }

                var connectorIndex = 0;
                foreach (var connector in Enumerate(GetPropertyValue(nif, "IoConnectors")))
                {
                    var ioSystem = GetPropertyValue(connector, "ConnectedToIoSystem");
                    s.Connectors.Add(CaptureLinkOwner(connector, key, connectorIndex++, ioSystem, s));
                }

                foreach (var controller in Enumerate(GetPropertyValue(nif, "IoControllers")))
                {
                    var ioSystem = GetPropertyValue(controller, "IoSystem");
                    if (ioSystem != null)
                    {
                        var connected = Enumerate(GetPropertyValue(ioSystem, "ConnectedIoDevices")).Count();
                        s.Blockers.Add("Interface '" + path + "' is IO controller of IO system '"
                                       + TiaOpennessProjectOperations.GetStringProperty(ioSystem, "Name") + "' with " + connected
                                       + " IO device(s); a copy would get its own IO system and the IO devices would lose their controller.");
                    }
                }
            }

            var port = TiaOpennessNetworkOperations.GetNetworkPort(asm, item);
            if (port != null)
            {
                var row = new MovePort { ItemKey = key, Port = port };
                foreach (var partner in Enumerate(GetPropertyValue(port, "ConnectedPorts")))
                {
                    row.Partners.Add(new MovePortPartner { Port = partner, Label = DescribeNetworkFeatureOwner(partner) });
                }

                s.Ports.Add(row);
            }
        }

        private static MoveLinkOwner CaptureLinkOwner(object owner, string key, int index, object link, MoveSnapshot s)
        {
            var row = new MoveLinkOwner
            {
                ItemKey = key,
                Index = index,
                Owner = owner,
                Link = link,
                LinkName = TiaOpennessProjectOperations.GetStringProperty(link, "Name")
            };
            s.UnreadableAttributeCount += ReadComparableAttributes(owner, row.Values, row.RawValues);
            return row;
        }

        /// <summary>Reads every attribute listed by <c>GetAttributeInfos</c> whose value is comparable; returns the count of unreadable ones.</summary>
        private static int ReadComparableAttributes(object owner, Dictionary<string, string> values, Dictionary<string, object> raw)
        {
            var unreadable = 0;
            foreach (var name in ReadAttributeNames(owner, writableOnly: false))
            {
                if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(owner, "GetAttribute", out var value, out _, name))
                {
                    unreadable++;
                    continue;
                }

                var text = DeviceMovePlanner.ComparableValue(value);
                if (text != null)
                {
                    values[name] = text;
                    raw[name] = value;
                }
            }

            return unreadable;
        }

        private static List<string> ReadAttributeNames(object owner, bool writableOnly)
        {
            var names = new List<string>();
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(owner, "GetAttributeInfos", out var infos, out _)
                || infos is not IEnumerable rows)
            {
                return names;
            }

            foreach (var info in rows)
            {
                var name = TiaOpennessProjectOperations.GetStringProperty(info, "Name");
                if (string.IsNullOrEmpty(name) || (writableOnly && EngineeringAttributeAccess.IsWritable(info) != true))
                {
                    continue;
                }

                names.Add(name);
            }

            return names;
        }

        private static string[] ReadHwIds(object item)
        {
            return Enumerate(GetPropertyValue(item, "HwIdentifiers"))
                .Select(h => GetPropertyValue(h, "Identifier")?.ToString())
                .Where(v => v != null)
                .ToArray();
        }

        private static IEnumerable<object> Enumerate(object composition)
        {
            return composition is IEnumerable e ? e.Cast<object>().Where(x => x != null) : Enumerable.Empty<object>();
        }

        private static object BuildMovePlan(MoveSnapshot s, string sourceLabel, string targetLabel)
        {
            return new
            {
                station = s.StationName,
                from = sourceLabel,
                target = targetLabel,
                softwareKind = s.SoftwareKind,
                canMove = s.Blockers.Count == 0,
                blockers = s.Blockers,
                steps = new[]
                {
                    "create a temporary master copy of the station in the project library (MasterCopyComposition.Create)",
                    "create the copy in the target folder (DeviceComposition.CreateFrom) and delete the temporary master copy",
                    "delete the original station",
                    "restore names, subnet / IO system / port links, node and IO connector attributes and I/O start addresses",
                    "verify the copy against the snapshot; any difference rolls the whole undo transaction back"
                },
                restores = new
                {
                    deviceItems = s.Items.Count,
                    subnetLinks = s.Nodes.Where(n => n.Link != null).Select(n => s.Item(n.ItemKey)?.Path + " -> " + n.LinkName).ToArray(),
                    ioSystemLinks = s.Connectors.Where(c => c.Link != null).Select(c => s.Item(c.ItemKey)?.Path + " -> " + c.LinkName).ToArray(),
                    portLinks = s.Ports.SelectMany(p => p.Partners.Select(x => s.Item(p.ItemKey)?.Path + " -> " + x.Label)).ToArray(),
                    addressRows = s.Addresses.Count
                },
                restored = DeviceMovePlanner.RestoredLinks,
                notCarriedOver = DeviceMovePlanner.NotCarriedOver
            };
        }

        // ----- strategy copyDelete ---------------------------------------------------------------------------------

        private static object MoveDeviceByCopy(
            object project,
            object device,
            object targetComp,
            MoveSnapshot old,
            Assembly asm,
            string sourceLabel,
            string targetLabel)
        {
            if (!TiaOpennessExclusiveAccess.IsTransactionActive)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "TIA did not open an undo transaction; strategy copyDelete only runs inside one so that a failed restore can be "
                    + "rolled back. Nothing was changed.",
                    "Retry; if it persists, drag the station in the TIA project tree.");
            }

            var notes = new List<string>();
            var masterCopies = GetPropertyValue(GetPropertyValue(GetPropertyValue(project, "ProjectLibrary"), "MasterCopyFolder"), "MasterCopies")
                ?? throw new TiaMcpException(McpErrorCodes.OpennessError, "Project library master copies are not available.");
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(masterCopies, "Create", out var masterCopy, out var mcError, device) || masterCopy == null)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, "MasterCopyComposition.Create(station) failed: " + mcError);
            }

            object copy;
            string createError;
            try
            {
                if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(targetComp, "CreateFrom", out copy, out createError, masterCopy) || copy == null)
                {
                    throw new TiaMcpException(McpErrorCodes.OpennessError, "DeviceComposition.CreateFrom(master copy) in '" + targetLabel + "' failed: " + createError);
                }
            }
            finally
            {
                if (!TiaOpennessProjectOperations.TryDeleteObject(masterCopy, out var mcDeleteHint))
                {
                    notes.Add("The temporary master copy could not be deleted from the project library (" + mcDeleteHint + ").");
                }
            }

            var copyName = TiaOpennessProjectOperations.GetStringProperty(copy, "Name");
            var compare = CompareMovedStation(device, copy);
            var created = CaptureMoveSnapshot(copy, asm);
            if (created.Items.Count != old.Items.Count)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotConsistent,
                    "The copy has " + created.Items.Count + " DeviceItems, the original " + old.Items.Count + "; the move is rolled back.");
            }

            if (!TiaOpennessProjectOperations.TryDeleteObject(device, out var deleteHint))
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, "Deleting the original station failed (" + deleteHint + "); the move is rolled back.");
            }

            var restore = new List<object>();
            RestoreNames(copy, old, created, restore);
            var current = CaptureMoveSnapshot(copy, asm);
            RestoreSubnetLinks(old, current, restore);
            RestoreIoSystemLinks(old, current, restore);
            RestorePortLinks(old, current, restore);
            RestoreLinkOwnerAttributes(old.Nodes, current.Nodes, "nodeAttribute", current, restore);
            RestoreLinkOwnerAttributes(old.Connectors, current.Connectors, "ioConnectorAttribute", current, restore);
            RestoreAddresses(old, current, restore);

            var final = CaptureMoveSnapshot(copy, asm);
            var mismatches = VerifyMovedStation(old, final);

            // Test switch for the live rollback check: TIA_MCP_TEST_MOVE_ROLLBACK=1 in the UI environment injects one mismatch.
            if (string.Equals(Environment.GetEnvironmentVariable("TIA_MCP_TEST_MOVE_ROLLBACK"), "1", StringComparison.Ordinal))
            {
                mismatches.Add(new { check = "testRollback", expected = "TIA_MCP_TEST_MOVE_ROLLBACK unset", actual = "1" });
            }

            if (mismatches.Count > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotConsistent,
                    "The copy differs from the original after the restore (" + mismatches.Count + " difference(s)); the undo transaction "
                    + "is rolled back and the project is unchanged.",
                    "Drag the station in the TIA project tree instead.",
                    details: new { mismatches, restore });
            }

            var hwIdChanges = old.Items
                .Select(o => new { item = o, now = final.Item(o.Key) })
                .Where(x => x.now != null && !x.item.HwIds.SequenceEqual(x.now.HwIds))
                .Select(x => (object)new { deviceItem = x.item.Path, before = x.item.HwIds, after = x.now.HwIds })
                .ToArray();
            if (hwIdChanges.Length > 0)
            {
                notes.Add("Hardware identifiers changed; recompile the IO controller so its system constants follow.");
            }

            return new
            {
                moved = true,
                strategy = DeviceMovePlanner.StrategyCopyDelete,
                device = TiaOpennessProjectOperations.GetStringProperty(copy, "Name"),
                from = sourceLabel,
                target = targetLabel,
                transaction = MoveTransactionName,
                copyCreatedAs = copyName,
                hardwareCompare = compare,
                restoredCount = restore.Count,
                restored = restore,
                verified = new
                {
                    deviceItems = final.Items.Count,
                    subnetLinks = final.Nodes.Count(n => n.Link != null),
                    ioSystemLinks = final.Connectors.Count(c => c.Link != null),
                    portLinks = final.Ports.Sum(p => p.Partners.Count),
                    addressRows = final.Addresses.Count
                },
                hwIdChanges,
                notCarriedOver = DeviceMovePlanner.NotCarriedOver,
                notes = notes.Count == 0 ? null : notes
            };
        }

        /// <summary>Offline hardware compare of original and copy (HardwareObject.CompareTo); informational, differing rows only.</summary>
        private static object CompareMovedStation(object original, object copy)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(original, "CompareTo", out var result, out var error, copy) || result == null)
            {
                return new { available = false, error = error ?? "HardwareObject.CompareTo returned no result for this pair." };
            }

            var root = GetPropertyValue(result, "RootElement");
            var rows = new List<object>();
            FlattenHardwareCompare(root, string.Empty, 0, 12, false, rows);
            return new
            {
                available = true,
                rootState = GetPropertyValue(root, "ComparisonResult")?.ToString(),
                differingCount = rows.Count,
                differing = rows.Take(50).ToArray()
            };
        }

        private static void RestoreNames(object copy, MoveSnapshot old, MoveSnapshot created, List<object> restore)
        {
            var copyName = TiaOpennessProjectOperations.GetStringProperty(copy, "Name");
            if (!string.Equals(copyName, old.StationName, StringComparison.Ordinal))
            {
                if (!TiaOpennessProjectOperations.TryRenameEngineeringObject(copy, old.StationName, out var err))
                {
                    throw new TiaMcpException(McpErrorCodes.OpennessError, "Renaming the copy '" + copyName + "' to '" + old.StationName + "' failed: " + err);
                }

                restore.Add(new { restore = "stationName", from = copyName, to = old.StationName });
            }

            foreach (var item in old.Items)
            {
                var now = created.Item(item.Key);
                var nowName = TiaOpennessProjectOperations.GetStringProperty(now?.DeviceItem, "Name");
                if (now == null || string.Equals(nowName, item.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                if (TiaOpennessProjectOperations.TryRenameEngineeringObject(now.DeviceItem, item.Name, out var err))
                {
                    restore.Add(new { restore = "deviceItemName", deviceItem = item.Path, from = nowName, to = item.Name });
                }
                else
                {
                    restore.Add(new { restore = "deviceItemName", deviceItem = item.Path, from = nowName, to = item.Name, error = err });
                }
            }
        }

        private static void RestoreSubnetLinks(MoveSnapshot old, MoveSnapshot current, List<object> restore)
        {
            foreach (var o in old.Nodes)
            {
                var now = current.Nodes.FirstOrDefault(n => n.ItemKey == o.ItemKey && n.Index == o.Index);
                if (now == null || Equals(now.Link, o.Link))
                {
                    continue;
                }

                var path = old.Item(o.ItemKey)?.Path;
                if (now.Link != null)
                {
                    TiaOpennessProjectOperations.TryInvokeAnyCatching(now.Owner, "DisconnectFromSubnet", out _, out var disconnectError);
                    restore.Add(new { restore = "subnetDisconnect", deviceItem = path, subnet = now.LinkName, error = disconnectError });
                }

                if (o.Link != null)
                {
                    TiaOpennessProjectOperations.TryInvokeAnyCatching(now.Owner, "ConnectToSubnet", out _, out var connectError, o.Link);
                    restore.Add(new { restore = "subnetConnect", deviceItem = path, subnet = o.LinkName, error = connectError });
                }
            }
        }

        private static void RestoreIoSystemLinks(MoveSnapshot old, MoveSnapshot current, List<object> restore)
        {
            foreach (var o in old.Connectors)
            {
                var now = current.Connectors.FirstOrDefault(c => c.ItemKey == o.ItemKey && c.Index == o.Index);
                if (now == null || Equals(now.Link, o.Link))
                {
                    continue;
                }

                var path = old.Item(o.ItemKey)?.Path;
                if (now.Link != null)
                {
                    TiaOpennessProjectOperations.TryInvokeAnyCatching(now.Owner, "DisconnectFromIoSystem", out _, out var disconnectError);
                    restore.Add(new { restore = "ioSystemDisconnect", deviceItem = path, ioSystem = now.LinkName, error = disconnectError });
                }

                if (o.Link != null)
                {
                    TiaOpennessProjectOperations.TryInvokeAnyCatching(now.Owner, "ConnectToIoSystem", out _, out var connectError, o.Link);
                    restore.Add(new { restore = "ioSystemConnect", deviceItem = path, ioSystem = o.LinkName, error = connectError });
                }
            }
        }

        private static void RestorePortLinks(MoveSnapshot old, MoveSnapshot current, List<object> restore)
        {
            foreach (var o in old.Ports)
            {
                var now = current.Ports.FirstOrDefault(p => p.ItemKey == o.ItemKey);
                if (now == null)
                {
                    continue;
                }

                foreach (var partner in o.Partners)
                {
                    var target = partner.InternalKey != null
                        ? current.Ports.FirstOrDefault(p => p.ItemKey == partner.InternalKey)?.Port
                        : partner.Port;
                    if (target == null || now.Partners.Any(p => Equals(p.Port, target)))
                    {
                        continue;
                    }

                    TiaOpennessProjectOperations.TryInvokeAnyCatching(now.Port, "ConnectToPort", out _, out var error, target);
                    restore.Add(new { restore = "portConnect", deviceItem = old.Item(o.ItemKey)?.Path, partner = partner.Label, error });
                }
            }
        }

        /// <summary>
        /// Writes back every node or IO connector attribute that differs from the original. Several passes, because one
        /// write can unlock another (PnDeviceNameAutoGeneration false makes PnDeviceName writable).
        /// </summary>
        private static void RestoreLinkOwnerAttributes(
            List<MoveLinkOwner> oldRows,
            List<MoveLinkOwner> currentRows,
            string kind,
            MoveSnapshot current,
            List<object> restore)
        {
            foreach (var o in oldRows)
            {
                var now = currentRows.FirstOrDefault(r => r.ItemKey == o.ItemKey && r.Index == o.Index);
                if (now == null)
                {
                    continue;
                }

                var path = current.Item(o.ItemKey)?.Path;
                var lastErrors = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var pass = 0; pass < 3; pass++)
                {
                    var values = new Dictionary<string, string>(StringComparer.Ordinal);
                    ReadComparableAttributes(now.Owner, values, new Dictionary<string, object>(StringComparer.Ordinal));
                    var diffs = DeviceMovePlanner.DiffAttributes(o.Values, values).Where(d => o.RawValues.ContainsKey(d.Name)).ToList();
                    if (diffs.Count == 0)
                    {
                        break;
                    }

                    var writable = new HashSet<string>(ReadAttributeNames(now.Owner, writableOnly: true), StringComparer.Ordinal);
                    var wrote = false;
                    foreach (var name in DeviceMovePlanner.OrderAttributeWrites(diffs.Select(d => d.Name)))
                    {
                        if (!writable.Contains(name))
                        {
                            continue;
                        }

                        var diff = diffs.First(d => d.Name == name);
                        if (TiaOpennessProjectOperations.TryInvokeAnyCatching(now.Owner, "SetAttribute", out _, out var error, name, o.RawValues[name]))
                        {
                            restore.Add(new { restore = kind, deviceItem = path, attribute = name, from = diff.Actual, to = diff.Expected });
                            lastErrors.Remove(name);
                            wrote = true;
                        }
                        else
                        {
                            lastErrors[name] = error;
                        }
                    }

                    if (!wrote)
                    {
                        break;
                    }
                }

                foreach (var e in lastErrors)
                {
                    restore.Add(new { restore = kind, deviceItem = path, attribute = e.Key, error = e.Value });
                }
            }
        }

        private static void RestoreAddresses(MoveSnapshot old, MoveSnapshot current, List<object> restore)
        {
            var pending = old.Addresses.ToList();
            for (var pass = 0; pass < 2 && pending.Count > 0; pass++)
            {
                var failed = new List<(MoveAddress Row, string Error)>();
                foreach (var o in pending)
                {
                    var now = current.Addresses.FirstOrDefault(a => a.ItemKey == o.ItemKey && a.Index == o.Index);
                    if (now == null)
                    {
                        continue;
                    }

                    var start = TryReadAddressInt(now.Address, StartAddressAttributeName);
                    if (start == o.StartAddress)
                    {
                        continue;
                    }

                    if (TrySetAddressStartAddress(now.Address, o.StartAddress, out _, out var error))
                    {
                        restore.Add(new { restore = "startAddress", deviceItem = old.Item(o.ItemKey)?.Path, ioType = o.IoType, from = start, to = o.StartAddress });
                    }
                    else
                    {
                        failed.Add((o, error));
                    }
                }

                pending = failed.Select(f => f.Row).ToList();
                if (pass == 1)
                {
                    foreach (var f in failed)
                    {
                        restore.Add(new { restore = "startAddress", deviceItem = old.Item(f.Row.ItemKey)?.Path, ioType = f.Row.IoType, to = f.Row.StartAddress, error = f.Error });
                    }
                }
            }
        }

        /// <summary>Every snapshot fact of the original that the copy does not match after the restore.</summary>
        private static List<object> VerifyMovedStation(MoveSnapshot old, MoveSnapshot now)
        {
            var mismatches = new List<object>();
            if (!string.Equals(old.StationName, now.StationName, StringComparison.Ordinal))
            {
                mismatches.Add(new { check = "stationName", expected = old.StationName, actual = now.StationName });
            }

            foreach (var o in old.Items)
            {
                var n = now.Item(o.Key);
                if (n == null || !string.Equals(o.Name, n.Name, StringComparison.Ordinal))
                {
                    mismatches.Add(new { check = "deviceItemName", deviceItem = o.Path, expected = o.Name, actual = n?.Name });
                }
            }

            VerifyLinkOwners(old.Nodes, now.Nodes, "subnet", old, mismatches);
            VerifyLinkOwners(old.Connectors, now.Connectors, "ioSystem", old, mismatches);

            foreach (var o in old.Ports)
            {
                var n = now.Ports.FirstOrDefault(p => p.ItemKey == o.ItemKey);
                var expected = o.Partners.Select(p => p.InternalKey != null ? "internal:" + p.InternalKey : p.Label).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                var actual = (n?.Partners ?? new List<MovePortPartner>()).Select(p => p.InternalKey != null ? "internal:" + p.InternalKey : p.Label).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (!expected.SequenceEqual(actual))
                {
                    mismatches.Add(new { check = "portLinks", deviceItem = old.Item(o.ItemKey)?.Path, expected, actual });
                }
            }

            foreach (var o in old.Addresses)
            {
                var n = now.Addresses.FirstOrDefault(a => a.ItemKey == o.ItemKey && a.Index == o.Index);
                if (n == null || n.StartAddress != o.StartAddress || !string.Equals(n.IoType, o.IoType, StringComparison.Ordinal))
                {
                    mismatches.Add(new { check = "startAddress", deviceItem = old.Item(o.ItemKey)?.Path, ioType = o.IoType, expected = o.StartAddress, actual = n?.StartAddress });
                }
            }

            return mismatches;
        }

        private static void VerifyLinkOwners(List<MoveLinkOwner> oldRows, List<MoveLinkOwner> nowRows, string linkKind, MoveSnapshot old, List<object> mismatches)
        {
            foreach (var o in oldRows)
            {
                var n = nowRows.FirstOrDefault(r => r.ItemKey == o.ItemKey && r.Index == o.Index);
                var path = old.Item(o.ItemKey)?.Path;
                if (n == null)
                {
                    mismatches.Add(new { check = linkKind, deviceItem = path, expected = o.LinkName, actual = (string)null });
                    continue;
                }

                if (!Equals(o.Link, n.Link))
                {
                    mismatches.Add(new { check = linkKind, deviceItem = path, expected = o.LinkName, actual = n.LinkName });
                }

                foreach (var d in DeviceMovePlanner.DiffAttributes(o.Values, n.Values))
                {
                    mismatches.Add(new { check = linkKind + "OwnerAttribute", deviceItem = path, attribute = d.Name, expected = d.Expected, actual = d.Actual });
                }
            }
        }
    }
}
