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
    /// Openness V21 links between hardware objects: transfer areas of I-device and PN/PN coupler interfaces
    /// (<c>NetworkInterface.TransferAreas</c>), communication connections (<c>CommunicationManagement.Connections</c>,
    /// <c>ConnectionComposition.Create&lt;T&gt;(Node, DeviceItem, Node)</c>), extension rack connections (<c>ImConnection</c>),
    /// hardware comparison (<c>HardwareObject.CompareTo</c>) and system diagnostics settings
    /// (<c>Project.GetService&lt;SystemdiagnosticsSettingsDataProvider&gt;</c>).
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private const int CompareMaxRows = 2000;

        private static readonly Dictionary<string, string> ConnectionTypeNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["S7"] = "S7Connection",
            ["TCP"] = "TcpConnection",
            ["UDP"] = "UdpConnection",
            ["ISOonTCP"] = "IsoOnTcpConnection",
            ["ISO"] = "IsoConnection",
            ["FDL"] = "FdlConnection",
            ["PtP"] = "PtpConnection"
        };

        // ----- transfer areas --------------------------------------------------------------------------------------

        private static object RequireNetworkInterfaceFeature(object item, string itemPath)
        {
            return FindRegisteredService(item, "NetworkInterface")
                ?? throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "'" + itemPath + "' is not a network interface.",
                    "TiaNetwork(interfacesDiscover) lists the interfaces.");
        }

        private static object[] DescribeAddresses(object composition)
        {
            if (!(composition is IEnumerable addresses))
            {
                return Array.Empty<object>();
            }

            return AsEnumerable(addresses).Cast<object>().Select(a => (object)new
            {
                ioType = GetPropertyValue(a, "IoType")?.ToString(),
                startAddress = GetPropertyValue(a, "StartAddress"),
                length = GetPropertyValue(a, "Length")
            }).ToArray();
        }

        private static object DescribeTransferArea(object area)
        {
            var rules = GetPropertyValue(area, "TransferAreaMappingRules") as IEnumerable;
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(area, "Name"),
                type = GetPropertyValue(area, "Type")?.ToString(),
                direction = GetPropertyValue(area, "Direction")?.ToString(),
                positionNumber = GetPropertyValue(area, "PositionNumber"),
                extendedPositionNumber = GetPropertyValue(area, "ExtendedPositionNumber"),
                localToPartnerLength = GetPropertyValue(area, "LocalToPartnerLength"),
                partnerToLocalLength = GetPropertyValue(area, "PartnerToLocalLength"),
                localAddresses = DescribeAddresses(GetPropertyValue(area, "LocalAddresses")),
                partnerAddresses = DescribeAddresses(GetPropertyValue(area, "PartnerAddresses")),
                mappingRules = rules == null
                    ? Array.Empty<object>()
                    : AsEnumerable(rules).Cast<object>().Select(r => (object)new
                    {
                        target = r == null ? null : BuildDeviceItemPathToStation(GetPropertyValue(r, "Target"), out _, out _),
                        ioType = GetPropertyValue(r, "IoType")?.ToString(),
                        begin = GetPropertyValue(r, "Begin"),
                        end = GetPropertyValue(r, "End"),
                        offset = GetPropertyValue(r, "Offset")
                    }).ToArray()
            };
        }

        private static object TransferAreaList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var itemPath);
            var nif = RequireNetworkInterfaceFeature(item, itemPath);
            var areas = GetPropertyValue(nif, "TransferAreas") is IEnumerable list
                ? AsEnumerable(list).Cast<object>().Select(DescribeTransferArea).ToArray()
                : Array.Empty<object>();
            var multicast = GetPropertyValue(nif, "MulticastableTransferAreas") is IEnumerable mlist
                ? AsEnumerable(mlist).Cast<object>().Select(m => (object)new
                {
                    name = TiaOpennessProjectOperations.GetStringProperty(m, "Name"),
                    type = GetPropertyValue(m, "Type")?.ToString(),
                    direction = GetPropertyValue(m, "Direction")?.ToString(),
                    dataLength = GetPropertyValue(m, "DataLength"),
                    comment = TiaOpennessProjectOperations.GetStringProperty(m, "Comment")
                }).ToArray()
                : Array.Empty<object>();
            return new
            {
                device = deviceKey,
                deviceItemPath = itemPath,
                interfaceOperatingMode = GetPropertyValue(nif, "InterfaceOperatingMode")?.ToString(),
                count = areas.Length,
                items = areas,
                multicastableTransferAreas = multicast
            };
        }

        private static object RequireTransferArea(object nif, int position, int? extendedPosition)
        {
            var areas = GetPropertyValue(nif, "TransferAreas");
            var ok = extendedPosition.HasValue
                ? TiaOpennessProjectOperations.TryInvokeAnyCatching(areas, "Find", out var found, out _, position, extendedPosition.Value)
                : TiaOpennessProjectOperations.TryInvokeAnyCatching(areas, "Find", out found, out _, position);
            if (ok && found != null)
            {
                return found;
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "No transfer area at positionNumber " + position + (extendedPosition.HasValue ? "/" + extendedPosition.Value : string.Empty) + ".",
                "TiaNetworkNode(transferAreaList) shows the positions.");
        }

        private static object TransferAreaCreate(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string name,
            string type,
            int? position)
        {
            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            return RunFeatureWrite(portal, project, "Create transfer area", () =>
            {
                var areas = GetPropertyValue(RequireNetworkInterfaceFeature(item, itemPath), "TransferAreas")
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "'" + itemPath + "' has no transfer areas (I-device or PN/PN coupler interfaces only).");
                var typeValue = ParseEnumForMethodParameter(areas, "Create", 1, type);
                var created = position.HasValue
                    ? InvokeFeature(areas, "Create", name, typeValue, position.Value)
                    : InvokeFeature(areas, "Create", name, typeValue);
                return new { created = true, device = deviceKey, deviceItemPath = itemPath, transferArea = DescribeTransferArea(created) };
            });
        }

        private static object TransferAreaSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            int position,
            int? extendedPosition,
            string propertiesJson,
            string attributesJson)
        {
            var props = ParseJsonObjectArg(propertiesJson, "propertiesJson");
            var attrs = ParseJsonObjectArg(attributesJson, "attributesJson");
            if ((props == null || props.Count == 0) && (attrs == null || attrs.Count == 0))
            {
                throw new ArgumentException("Provide propertiesJson (Name, LocalToPartnerLength, PartnerToLocalLength, Direction) and/or attributesJson (Comment, UpdateAlarm, ...).");
            }

            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            return RunFeatureWrite(portal, project, "Set transfer area", () =>
            {
                var area = RequireTransferArea(RequireNetworkInterfaceFeature(item, itemPath), position, extendedPosition);
                var rejected = false;
                var propertyResults = ApplyDeviceItemPropertyWrites(area, props, ref rejected);
                var attributeResults = ApplyDeviceItemAttributeWrites(area, attrs, ref rejected);
                return new
                {
                    device = deviceKey,
                    deviceItemPath = itemPath,
                    propertyResults,
                    attributeResults,
                    transferArea = DescribeTransferArea(area),
                    notTaken = PropertiesNotTaken(area, props)
                };
            });
        }

        /// <summary>
        /// Properties TIA Portal accepted without an error but did not keep, e.g. PartnerToLocalLength on an area with
        /// direction LocalToPartner; null when every one has its value.
        /// </summary>
        private static string[] PropertiesNotTaken(object area, JsonObject props)
        {
            var kept = (props ?? new JsonObject())
                .Where(p => p.Value != null)
                .Select(p => new { p.Key, Wanted = p.Value.ToString(), Now = GetPropertyValue(area, p.Key)?.ToString() })
                .Where(p => p.Now != null && !string.Equals(p.Wanted, p.Now, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Key + " is still " + p.Now + " (requested " + p.Wanted + "); it may not apply to the direction of this area")
                .ToArray();
            return kept.Length == 0 ? null : kept;
        }

        private static object TransferAreaDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, int position, int? extendedPosition)
        {
            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            return RunFeatureWrite(portal, project, "Delete transfer area", () =>
            {
                var area = RequireTransferArea(RequireNetworkInterfaceFeature(item, itemPath), position, extendedPosition);
                var name = TiaOpennessProjectOperations.GetStringProperty(area, "Name");
                InvokeFeature(area, "Delete");
                return new { deleted = true, device = deviceKey, deviceItemPath = itemPath, positionNumber = position, name };
            });
        }

        // ----- communication connections ---------------------------------------------------------------------------

        private static object RequireConnections(object owner, string ownerPath, out string servicePath)
        {
            var management = RequireServiceNearby(owner, ownerPath, "CommunicationManagement", out servicePath);
            return GetPropertyValue(management, "Connections")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "CommunicationManagement on '" + servicePath + "' has no Connections.");
        }

        private static string DescribeHardwareObjectPath(object hardwareObject)
        {
            if (hardwareObject == null)
            {
                return null;
            }

            var path = BuildDeviceItemPathToStation(hardwareObject, out var station, out _);
            return string.IsNullOrEmpty(station) ? path : station + "/" + path;
        }

        /// <summary>Path of the interface owning a Node (Node.Parent is the NetworkInterface feature).</summary>
        private static string DescribeNodeInterface(object node)
        {
            return node == null ? null : DescribeFeatureOwner(GetPropertyValue(node, "Parent")) ?? TiaOpennessProjectOperations.GetStringProperty(node, "Name");
        }

        private static object DescribeConnection(object connection, int index)
        {
            var properties = ReadScalarProperties(connection);
            foreach (var navigation in new[] { "LocalInterface", "PartnerInterface", "LocalTarget", "PartnerTarget" })
            {
                properties.Remove(navigation);
            }

            return new
            {
                index,
                kind = connection.GetType().Name,
                localTarget = DescribeHardwareObjectPath(GetPropertyValue(connection, "LocalTarget")),
                localInterface = DescribeNodeInterface(GetPropertyValue(connection, "LocalInterface")),
                partnerTarget = DescribeHardwareObjectPath(GetPropertyValue(connection, "PartnerTarget")),
                partnerInterface = DescribeNodeInterface(GetPropertyValue(connection, "PartnerInterface")),
                properties
            };
        }

        private static object ConnectionList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var connections = RequireConnections(owner, ownerPath, out var servicePath) as IEnumerable;
            var items = connections == null
                ? Array.Empty<object>()
                : AsEnumerable(connections).Cast<object>().Select((c, i) => DescribeConnection(c, i)).ToArray();
            return new { device = deviceKey, deviceItemPath = servicePath, count = items.Length, items };
        }

        private static object FirstNodeOfInterface(object interfaceItem, string itemPath)
        {
            var nif = RequireNetworkInterfaceFeature(interfaceItem, itemPath);
            return GetPropertyValue(nif, "Nodes") is IEnumerable nodes
                ? AsEnumerable(nodes).Cast<object>().FirstOrDefault()
                    ?? throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Interface '" + itemPath + "' has no node.")
                : throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Interface '" + itemPath + "' has no node.");
        }

        private static object ConnectionCreate(
            object portal,
            Type portalType,
            Assembly asm,
            string projectKey,
            string deviceKey,
            string dip,
            string connectionType,
            string localInterfacePath,
            string partnerDevice,
            string partnerDeviceItemPath,
            string partnerInterfacePath,
            string propertiesJson)
        {
            if (!ConnectionTypeNames.TryGetValue((connectionType ?? string.Empty).Trim(), out var typeName))
            {
                throw new ArgumentException("connectionType must be one of " + string.Join(", ", ConnectionTypeNames.Keys) + ".");
            }

            var props = ParseJsonObjectArg(propertiesJson, "propertiesJson");
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            var localInterface = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, localInterfacePath, out _, out var localPath);
            object partnerTarget = null;
            object partnerNode = null;
            if (!string.IsNullOrWhiteSpace(partnerDevice))
            {
                if (string.IsNullOrWhiteSpace(partnerDeviceItemPath))
                {
                    throw new ArgumentException("args.partnerDeviceItemPath (the partner CPU) is required with partnerDevice.");
                }

                partnerTarget =ResolveFeatureOwner(portal, portalType, projectKey, partnerDevice, partnerDeviceItemPath, out _, out _);
                if (!string.IsNullOrWhiteSpace(partnerInterfacePath))
                {
                    var partnerInterface = ResolveFeatureOwner(portal, portalType, projectKey, partnerDevice, partnerInterfacePath, out _, out var partnerPath);
                    partnerNode = FirstNodeOfInterface(partnerInterface, partnerPath);
                }
            }

            return RunFeatureWrite(portal, project, "Create " + typeName, () =>
            {
                var connections = RequireConnections(owner, ownerPath, out var servicePath);
                var connectionClrType = asm.GetType("Siemens.Engineering.HW.CommunicationConnections." + typeName, throwOnError: false)
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, typeName + " is not available in this Openness version.");
                var create = connections.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetParameters().Length == 3)
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "ConnectionComposition.Create<T>(Node, DeviceItem, Node) not found.");
                object created;
                try
                {
                    created = create.MakeGenericMethod(connectionClrType).Invoke(
                        connections,
                        new[] { FirstNodeOfInterface(localInterface, localPath), partnerTarget, partnerNode });
                }
                catch (TargetInvocationException ex)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OpennessError,
                        "Create<" + typeName + "> failed: " + (TiaOpennessExceptionClassifier.Unwrap(ex)?.Message ?? ex.Message),
                        "Local and partner interfaces must be on the same subnet; omit partnerDevice for an unspecified connection.");
                }

                var propertyResults = ApplyDeviceItemPropertyWrites(created, props);

                // Equals of Openness wrappers is not reliable across collections; match the connection by kind and ID.
                var createdId = TiaOpennessProjectOperations.GetStringProperty(created, "LocalConnectionId");
                var index = connections is IEnumerable all
                    ? AsEnumerable(all).Cast<object>().ToList().FindIndex(c =>
                        c.GetType() == created.GetType()
                        && string.Equals(TiaOpennessProjectOperations.GetStringProperty(c, "LocalConnectionId"), createdId, StringComparison.Ordinal))
                    : -1;
                return new { created = true, device = deviceKey, deviceItemPath = servicePath, propertyResults, connection = DescribeConnection(created, index) };
            });
        }

        private static object RequireConnection(object connections, int index)
        {
            var list = connections is IEnumerable all ? AsEnumerable(all).Cast<object>().ToList() : new List<object>();
            if (index < 0 || index >= list.Count)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "No connection at index " + index + "; the CPU has " + list.Count + ".", "TiaNetwork(connectionList) shows the indexes.");
            }

            return list[index];
        }

        private static object ConnectionSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            int index,
            string propertiesJson,
            string attributesJson)
        {
            var props = ParseJsonObjectArg(propertiesJson, "propertiesJson");
            var attrs = ParseJsonObjectArg(attributesJson, "attributesJson");
            if ((props == null || props.Count == 0) && (attrs == null || attrs.Count == 0))
            {
                throw new ArgumentException("Provide propertiesJson and/or attributesJson.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set connection", () =>
            {
                var connection = RequireConnection(RequireConnections(owner, ownerPath, out var servicePath), index);
                var rejected = false;
                var propertyResults = ApplyDeviceItemPropertyWrites(connection, props, ref rejected);
                var attributeResults = ApplyDeviceItemAttributeWrites(connection, attrs, ref rejected);
                return new { device = deviceKey, deviceItemPath = servicePath, propertyResults, attributeResults, connection = DescribeConnection(connection, index) };
            });
        }

        private static object ConnectionDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, int index)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Delete connection", () =>
            {
                var connection = RequireConnection(RequireConnections(owner, ownerPath, out var servicePath), index);
                var described = DescribeConnection(connection, index);
                InvokeFeature(connection, "Delete");
                return new { deleted = true, device = deviceKey, deviceItemPath = servicePath, connection = described };
            });
        }

        // ----- extension rack (IM) connections ---------------------------------------------------------------------

        private static object ImPortGet(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var port = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var portPath);
            var im = RequireOwnService(port, portPath, "ImConnection");
            TiaOpennessProjectOperations.TryInvokeAnyCatching(im, "GetPartnerPort", out var partner, out _);
            return new { device = deviceKey, deviceItemPath = portPath, connected = partner != null, partnerPort = DescribeHardwareObjectPath(partner) };
        }

        private static object ImPortConnect(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string partnerDevice,
            string partnerDeviceItemPath)
        {
            var port = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var portPath);
            var partner = ResolveFeatureOwner(portal, portalType, projectKey, partnerDevice, partnerDeviceItemPath, out _, out _);
            return RunFeatureWrite(portal, project, "Connect extension rack", () =>
            {
                var im = RequireOwnService(port, portPath, "ImConnection");
                InvokeFeature(im, "Connect", partner);
                TiaOpennessProjectOperations.TryInvokeAnyCatching(im, "GetPartnerPort", out var current, out _);
                return new { connected = true, device = deviceKey, deviceItemPath = portPath, partnerPort = DescribeHardwareObjectPath(current) };
            });
        }

        private static object ImPortDisconnect(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var port = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var portPath);
            return RunFeatureWrite(portal, project, "Disconnect extension rack", () =>
            {
                var im = RequireOwnService(port, portPath, "ImConnection");
                InvokeFeature(im, "Disconnect");
                return new { disconnected = true, device = deviceKey, deviceItemPath = portPath };
            });
        }

        // ----- hardware compare ------------------------------------------------------------------------------------

        private static object HardwareCompare(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string targetDevice,
            string targetDeviceItemPath,
            bool includeIdentical,
            int? maxDepth)
        {
            var left = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var leftPath);
            var right = ResolveFeatureOwner(portal, portalType, projectKey, targetDevice, targetDeviceItemPath, out _, out var rightPath);
            object result;
            try
            {
                result = InvokeFeature(left, "CompareTo", right);
            }
            catch (TiaMcpException ex) when (string.IsNullOrWhiteSpace(dip) && ex.Message.IndexOf("is not supported", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, ex.Message,
                    "TIA Portal cannot compare these stations as a whole: pass deviceItemPath and targetDeviceItemPath (e.g. the two CPUs) and "
                    + "compare module by module; TiaDevice(getDetails) shows the paths.");
            }

            var root = GetPropertyValue(result, "RootElement");
            var rows = new List<object>();
            FlattenHardwareCompare(root, string.Empty, 0, maxDepth is > 0 and <= 30 ? maxDepth.Value : 8, includeIdentical, rows);
            return new
            {
                device = deviceKey,
                deviceItemPath = leftPath,
                targetDevice,
                targetDeviceItemPath = rightPath,
                rootState = GetPropertyValue(root, "ComparisonResult")?.ToString(),
                count = rows.Count,
                truncated = rows.Count >= CompareMaxRows,
                elements = rows.ToArray()
            };
        }

        /// <summary>Flattens a CompareResultElement tree into path rows; identical subtrees are skipped unless requested.</summary>
        private static void FlattenHardwareCompare(object element, string path, int depth, int maxDepth, bool includeIdentical, List<object> rows)
        {
            if (element == null || rows.Count >= CompareMaxRows)
            {
                return;
            }

            var state = GetPropertyValue(element, "ComparisonResult")?.ToString();
            var left = TiaOpennessProjectOperations.GetStringProperty(element, "LeftName");
            var right = TiaOpennessProjectOperations.GetStringProperty(element, "RightName");
            var label = TiaOpennessPlcSoftwareOperations.CompareElementLabel(state, left, right);
            var current = depth == 0 ? string.Empty : (string.IsNullOrEmpty(path) ? label : path + "/" + label);
            var identical = IsIdenticalCompareState(state);
            if (depth > 0 && (includeIdentical || !identical))
            {
                rows.Add(new { path = current, state, left, right, detail = TiaOpennessProjectOperations.GetStringProperty(element, "DetailedInformation") });
            }

            if (depth >= maxDepth || (identical && !includeIdentical) || !(GetPropertyValue(element, "Elements") is IEnumerable children))
            {
                return;
            }

            foreach (var child in AsEnumerable(children))
            {
                FlattenHardwareCompare(child, current, depth + 1, maxDepth, includeIdentical, rows);
            }
        }

        /// <summary>CompareResultState values that mean "no difference" (ObjectsIdentical, FolderContentsIdentical, CompareIrrelevant).</summary>
        internal static bool IsIdenticalCompareState(string state)
        {
            return state != null && (state.EndsWith("Identical", StringComparison.Ordinal) || state == "CompareIrrelevant");
        }

        // ----- system diagnostics settings -------------------------------------------------------------------------

        private static object SystemDiagnosticsSettings(object portal, Type portalType, string projectKey, string filePath, bool import)
        {
            var file = new System.IO.FileInfo(System.IO.Path.GetFullPath(filePath));
            if (import && !file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Settings file not found: " + file.FullName + ".");
            }

            if (!import)
            {
                if (file.Exists)
                {
                    throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file already exists: " + file.FullName + ".", "Choose a new targetPath; existing files are not overwritten.");
                }

                file.Directory?.Create();
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            Func<object> work = () =>
            {
                var provider = FindRegisteredService(project, "SystemdiagnosticsSettingsDataProvider")
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no SystemdiagnosticsSettingsDataProvider.");
                var result = InvokeFeature(provider, import ? "Import" : "Export", file);
                var state = GetPropertyValue(result, "State")?.ToString();
                return new { import, path = file.FullName, state, ok = state == "Success" || state == "Warning" };
            };
            return import ? RunFeatureWrite(portal, project, "Import system diagnostics settings", work) : work();
        }
    }
}
