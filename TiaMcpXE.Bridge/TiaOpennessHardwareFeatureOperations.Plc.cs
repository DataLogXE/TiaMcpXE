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
    /// Openness V21 CPU and module features that reference PLC software or files: web server watch/force table access
    /// (<c>WatchAndForceTableAccessManager</c>), user-defined web page blocks (<c>WebserverUserDefinedPages.GenerateBlocks</c>),
    /// front panel logo (<c>FrontPanelDisplay</c>), multicastable transfer areas, Telecontrol data points
    /// (<c>TelecontrolManagement</c>) and PC station interface assignment (<c>PcInterfaceAssignment</c>).
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private const int PlcGroupSearchDepth = 12;

        private static readonly Dictionary<string, string> TelecontrolDataPointTypeNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Dnp3"] = "TelecontrolDnp3DataPoint",
            ["Iec"] = "TelecontrolIecDataPoint",
            ["St7"] = "TelecontrolSt7DataPoint",
            ["Wdc"] = "TelecontrolWdcDataPoint"
        };

        // ----- PLC software navigation -----------------------------------------------------------------------------

        private static object RequirePlcSoftwareOf(object cpu, string cpuPath)
        {
            var container = FindRegisteredService(cpu, "SoftwareContainer");
            return GetPropertyValue(container, "Software")
                ?? throw new TiaMcpException(McpErrorCodes.NoPlcSoftware, "'" + cpuPath + "' carries no PLC software; pass the CPU DeviceItem.");
        }

        /// <summary>Finds an object by Name in <paramref name="collectionName"/> of a PLC group and its subgroups (Groups).</summary>
        private static object FindInPlcGroupTree(object group, string collectionName, string name, int depth = 0)
        {
            if (group == null || depth > PlcGroupSearchDepth)
            {
                return null;
            }

            if (GetPropertyValue(group, collectionName) is IEnumerable items)
            {
                foreach (var item in AsEnumerable(items))
                {
                    if (string.Equals(TiaOpennessProjectOperations.GetStringProperty(item, "Name"), name, StringComparison.Ordinal))
                    {
                        return item;
                    }
                }
            }

            if (GetPropertyValue(group, "Groups") is IEnumerable groups)
            {
                foreach (var sub in AsEnumerable(groups))
                {
                    var found = FindInPlcGroupTree(sub, collectionName, name, depth + 1);
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }

        // ----- web server watch/force table access -----------------------------------------------------------------

        private static object RuleComposition(object manager, bool force)
        {
            // Openness spells the navigators WatchtableAccessRules / ForcetableAccessRules.
            return GetPropertyValue(manager, force ? "ForcetableAccessRules" : "WatchtableAccessRules")
                ?? GetPropertyValue(manager, force ? "ForceTableAccessRules" : "WatchTableAccessRules")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "WatchAndForceTableAccessManager has no " + (force ? "force" : "watch") + " table rules.");
        }

        private static object[] DescribeAccessRules(object rules, bool force)
        {
            return rules is IEnumerable list
                ? AsEnumerable(list).Cast<object>().Select(r => (object)new
                {
                    tableKind = force ? "force" : "watch",
                    table = TiaOpennessProjectOperations.GetStringProperty(GetPropertyValue(r, force ? "ForceTable" : "WatchTable"), "Name"),
                    access = GetPropertyValue(r, "Access")?.ToString()
                }).ToArray()
                : Array.Empty<object>();
        }

        private static object TableAccessList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var manager = RequireOwnService(owner, ownerPath, "WatchAndForceTableAccessManager");
            var items = DescribeAccessRules(RuleComposition(manager, false), false).Concat(DescribeAccessRules(RuleComposition(manager, true), true)).ToArray();
            return new { device = deviceKey, deviceItemPath = ownerPath, count = items.Length, items };
        }

        private static object ResolvePlcTable(object owner, string ownerPath, string tableName, bool force)
        {
            // The display submodule shares the CPU's software; walk up to the item carrying PLC software.
            var cpu = owner;
            object software = null;
            for (var i = 0; i < 3 && cpu != null && software == null; i++)
            {
                software = GetPropertyValue(FindRegisteredService(cpu, "SoftwareContainer"), "Software");
                if (software == null)
                {
                    cpu = GetPropertyValue(cpu, "Parent");
                }
            }

            var root = GetPropertyValue(software ?? RequirePlcSoftwareOf(owner, ownerPath), "WatchAndForceTableGroup")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PLC software has no WatchAndForceTableGroup.");
            return FindInPlcGroupTree(root, force ? "ForceTables" : "WatchTables", tableName)
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    (force ? "Force" : "Watch") + " table not found: " + tableName + ".",
                    "TiaPlcSoftware(list, watchTable) shows the tables.");
        }

        private static object TableAccessSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string tableName,
            string tableKind,
            string access)
        {
            var force = string.Equals((tableKind ?? "watch").Trim(), "force", StringComparison.OrdinalIgnoreCase);
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set table access", () =>
            {
                var rules = RuleComposition(RequireOwnService(owner, ownerPath, "WatchAndForceTableAccessManager"), force);
                var table = ResolvePlcTable(owner, ownerPath, tableName, force);
                var accessValue = ParseEnumForMethodParameter(rules, "Create", 1, access);
                var created = false;
                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(rules, "Find", out var rule, out _, table) && rule != null)
                {
                    rule.GetType().GetProperty("Access").SetValue(rule, accessValue, null);
                }
                else
                {
                    InvokeFeature(rules, "Create", table, accessValue);
                    created = true;
                }

                return new { device = deviceKey, deviceItemPath = ownerPath, created, items = DescribeAccessRules(rules, force) };
            });
        }

        private static object TableAccessDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, string tableName, string tableKind)
        {
            var force = string.Equals((tableKind ?? "watch").Trim(), "force", StringComparison.OrdinalIgnoreCase);
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Delete table access", () =>
            {
                var rules = RuleComposition(RequireOwnService(owner, ownerPath, "WatchAndForceTableAccessManager"), force);
                var table = ResolvePlcTable(owner, ownerPath, tableName, force);
                if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(rules, "Find", out var rule, out _, table) || rule == null)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "No access rule for table " + tableName + ".", "TiaProjectSecurity(webserverTableAccessList) lists the rules.");
                }

                InvokeFeature(rule, "Delete");
                return new { deleted = true, device = deviceKey, deviceItemPath = ownerPath, table = tableName, tableKind = force ? "force" : "watch" };
            });
        }

        // ----- user-defined web pages ------------------------------------------------------------------------------

        private static object WebPagesGenerate(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string htmlDirectory,
            string defaultHtmlPage,
            string applicationName,
            bool overrideExisting)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Generate web page blocks", () =>
            {
                var pages = RequireOwnService(owner, ownerPath, "WebserverUserDefinedPages");
                var options = ParseEnumForMethodParameter(pages, "GenerateBlocks", 0, overrideExisting ? "Override" : "None");
                object blocks;
                if (string.IsNullOrWhiteSpace(htmlDirectory))
                {
                    blocks = InvokeFeature(pages, "GenerateBlocks", options);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(defaultHtmlPage))
                    {
                        throw new ArgumentException("args.defaultHtmlPage is required with htmlDirectory.");
                    }

                    // TIA takes only a full path here; a plain file name means a page of htmlDirectory.
                    blocks = InvokeFeature(
                        pages,
                        "GenerateBlocks",
                        new System.IO.DirectoryInfo(htmlDirectory),
                        new System.IO.FileInfo(System.IO.Path.Combine(System.IO.Path.GetFullPath(htmlDirectory), defaultHtmlPage.Trim())),
                        applicationName ?? string.Empty,
                        options);
                }

                var names = blocks is IEnumerable list
                    ? AsEnumerable(list).Cast<object>().Select(b => TiaOpennessProjectOperations.GetStringProperty(b, "Name")).ToArray()
                    : Array.Empty<string>();
                return new { generated = true, device = deviceKey, deviceItemPath = ownerPath, count = names.Length, blocks = names };
            });
        }

        // ----- front panel logo ------------------------------------------------------------------------------------

        private static object DisplayLogoSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string logoPath,
            string adaptLogo)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set display logo", () =>
            {
                var display = RequireServiceNearby(owner, ownerPath, "FrontPanelDisplay", out var servicePath);
                if (!string.IsNullOrWhiteSpace(logoPath))
                {
                    var file = new System.IO.FileInfo(System.IO.Path.GetFullPath(logoPath));
                    if (!file.Exists)
                    {
                        throw new TiaMcpException(McpErrorCodes.NotFound, "Logo file not found: " + file.FullName + ".");
                    }

                    display.GetType().GetProperty("UserDefinedLogoActivated")?.SetValue(display, true, null);
                    InvokeFeature(display, "SetUserDefinedLogo", file);
                }

                if (!string.IsNullOrWhiteSpace(adaptLogo))
                {
                    display.GetType().GetProperty("AdaptLogoActivated").SetValue(display, bool.Parse(adaptLogo.Trim()), null);
                }

                return new { device = deviceKey, deviceItemPath = servicePath, properties = ReadScalarProperties(display) };
            });
        }

        // ----- multicastable transfer areas ------------------------------------------------------------------------

        private static object MulticastTransferAreaCreate(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string name,
            string type,
            int? length,
            string receiverDevice,
            string receiverDeviceItemPath)
        {
            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            var receiverItem = ResolveFeatureOwner(portal, portalType, projectKey, receiverDevice, receiverDeviceItemPath, out _, out var receiverPath);
            return RunFeatureWrite(portal, project, "Create multicastable transfer area", () =>
            {
                var nif = RequireNetworkInterfaceFeature(item, itemPath);
                var receiver = RequireNetworkInterfaceFeature(receiverItem, receiverPath);
                var areas = GetPropertyValue(nif, "MulticastableTransferAreas")
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "'" + itemPath + "' has no multicastable transfer areas.");
                var typeValue = ParseEnumForMethodParameter(areas, "Create", 1, type);

                // Create(receiver interface, type, name[, length]) on the sender interface (CCDX, type DDX).
                var created = length.HasValue
                    ? InvokeFeature(areas, "Create", receiver, typeValue, name, length.Value)
                    : InvokeFeature(areas, "Create", receiver, typeValue, name);
                return new
                {
                    created = true,
                    device = deviceKey,
                    deviceItemPath = itemPath,
                    name = TiaOpennessProjectOperations.GetStringProperty(created, "Name"),
                    type = GetPropertyValue(created, "Type")?.ToString(),
                    dataLength = GetPropertyValue(created, "DataLength")
                };
            });
        }

        private static object MulticastTransferAreaDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, string name)
        {
            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            return RunFeatureWrite(portal, project, "Delete multicastable transfer area", () =>
            {
                var areas = GetPropertyValue(RequireNetworkInterfaceFeature(item, itemPath), "MulticastableTransferAreas") as IEnumerable;
                var area = areas == null
                    ? null
                    : AsEnumerable(areas).Cast<object>().FirstOrDefault(a => string.Equals(TiaOpennessProjectOperations.GetStringProperty(a, "Name"), name, StringComparison.Ordinal));
                if (area == null)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Multicastable transfer area not found: " + name + ".", "TiaNetworkNode(transferAreaList) lists them.");
                }

                InvokeFeature(area, "Delete");
                return new { deleted = true, device = deviceKey, deviceItemPath = itemPath, name };
            });
        }

        // ----- Telecontrol data points -----------------------------------------------------------------------------

        private static object DescribeDataPoint(object point, int index)
        {
            return new { index, kind = point.GetType().Name, properties = ReadScalarProperties(point) };
        }

        private static object TelecontrolDataPointList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var points = GetPropertyValue(RequireOwnService(owner, ownerPath, "TelecontrolManagement"), "TelecontrolDataPoints") as IEnumerable;
            var items = points == null ? Array.Empty<object>() : AsEnumerable(points).Cast<object>().Select((p, i) => DescribeDataPoint(p, i)).ToArray();
            return new { device = deviceKey, deviceItemPath = ownerPath, count = items.Length, items };
        }

        private static object TelecontrolDataPointCreate(
            object portal,
            Type portalType,
            Assembly asm,
            string projectKey,
            string deviceKey,
            string dip,
            string dataPointKind,
            string plcDevice,
            string plcDeviceItemPath,
            string tagTable,
            string tagName,
            string propertiesJson)
        {
            if (!TelecontrolDataPointTypeNames.TryGetValue((dataPointKind ?? string.Empty).Trim(), out var typeName))
            {
                throw new ArgumentException("dataPointKind must be Dnp3, Iec, St7 or Wdc (matching the protocol of the telecontrol device).");
            }

            var props = ParseJsonObjectArg(propertiesJson, "propertiesJson");
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);

            // Guard: in V21, Create<T> crashed TIA Portal on a CP whose telecontrol communication was not enabled.
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(owner, "GetAttribute", out var telecontrolActive, out _, "TelecontrolCommunicationActive")
                || !(telecontrolActive is bool active) || !active)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Telecontrol communication is not enabled on '" + ownerPath + "'; creating a data point there crashed TIA Portal V21.",
                    "Enable it first: TiaDeviceItem(setDetails) with attributesJson {\"TelecontrolCommunicationActive\":true}, then configure the protocol.");
            }

            object tag = null;
            if (!string.IsNullOrWhiteSpace(tagName))
            {
                if (string.IsNullOrWhiteSpace(plcDevice) || string.IsNullOrWhiteSpace(plcDeviceItemPath) || string.IsNullOrWhiteSpace(tagTable))
                {
                    throw new ArgumentException("plcDevice, plcDeviceItemPath and tagTable are required with tagName.");
                }

                var cpu = ResolveFeatureOwner(portal, portalType, projectKey, plcDevice, plcDeviceItemPath, out _, out var cpuPath);
                var table = FindInPlcGroupTree(GetPropertyValue(RequirePlcSoftwareOf(cpu, cpuPath), "TagTableGroup"), "TagTables", tagTable)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Tag table not found: " + tagTable + ".");
                tag = GetPropertyValue(table, "Tags") is IEnumerable tags
                    ? AsEnumerable(tags).Cast<object>().FirstOrDefault(t => string.Equals(TiaOpennessProjectOperations.GetStringProperty(t, "Name"), tagName, StringComparison.Ordinal))
                    : null;
                if (tag == null)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Tag not found in " + tagTable + ": " + tagName + ".");
                }
            }

            return RunFeatureWrite(portal, project, "Create telecontrol data point", () =>
            {
                var points = GetPropertyValue(RequireOwnService(owner, ownerPath, "TelecontrolManagement"), "TelecontrolDataPoints")
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "TelecontrolManagement has no data points.");
                var pointType = asm.GetType("Siemens.Engineering.HW." + typeName, throwOnError: false)
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, typeName + " is not available in this Openness version.");
                var create = points.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "TelecontrolDataPointComposition.Create<T>(tag) not found.");
                object created;
                try
                {
                    created = create.MakeGenericMethod(pointType).Invoke(points, new[] { tag });
                }
                catch (TargetInvocationException ex)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OpennessError,
                        "Create<" + typeName + "> failed: " + (TiaOpennessExceptionClassifier.Unwrap(ex)?.Message ?? ex.Message),
                        "The data point kind must match the protocol configured on the telecontrol device.");
                }

                var propertyResults = ApplyDeviceItemPropertyWrites(created, props);
                var index = points is IEnumerable all ? AsEnumerable(all).Cast<object>().Count() - 1 : -1;
                return new { created = true, device = deviceKey, deviceItemPath = ownerPath, propertyResults, dataPoint = DescribeDataPoint(created, index) };
            });
        }

        private static object TelecontrolDataPointDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, int index)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Delete telecontrol data point", () =>
            {
                var points = GetPropertyValue(RequireOwnService(owner, ownerPath, "TelecontrolManagement"), "TelecontrolDataPoints") as IEnumerable;
                var list = points == null ? new List<object>() : AsEnumerable(points).Cast<object>().ToList();
                if (index < 0 || index >= list.Count)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "No data point at index " + index + "; the device has " + list.Count + ".");
                }

                var described = DescribeDataPoint(list[index], index);
                InvokeFeature(list[index], "Delete");
                return new { deleted = true, device = deviceKey, deviceItemPath = ownerPath, dataPoint = described };
            });
        }

        private static object TelecontrolDataPointImport(object portal, Type portalType, string projectKey, string deviceKey, string dip, string sourcePath)
        {
            var file = new System.IO.FileInfo(System.IO.Path.GetFullPath(sourcePath));
            if (!file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "CSV file not found: " + file.FullName + ".");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Import telecontrol data points", () =>
            {
                var management = RequireOwnService(owner, ownerPath, "TelecontrolManagement");
                InvokeFeature(management, "ImportDataPoints", file);
                var count = GetPropertyValue(management, "TelecontrolDataPoints") is IEnumerable points ? AsEnumerable(points).Cast<object>().Count() : 0;
                return new { imported = true, device = deviceKey, deviceItemPath = ownerPath, sourcePath = file.FullName, dataPointCount = count };
            });
        }

        // ----- PC station interface assignment ---------------------------------------------------------------------

        private static object PcInterfaceGet(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var assignment = RequireOwnService(owner, ownerPath, "PcInterfaceAssignment");
            TiaOpennessProjectOperations.TryInvokeAnyCatching(assignment, "GetAvailableIPCExpansions", out var expansions, out _);
            return new
            {
                device = deviceKey,
                deviceItemPath = ownerPath,
                mode = GetPropertyValue(assignment, "PcInterfaceAssignmentMode")?.ToString(),
                hardwareResource = GetPropertyValue(assignment, "HardwareResource")?.ToString(),
                ipcExpansion = TiaOpennessProjectOperations.GetStringProperty(assignment, "IpcExpansion"),
                softwarePlc = DescribeHardwareObjectPath(GetPropertyValue(assignment, "SoftwarePlc")),
                availableIpcExpansions = expansions is IEnumerable list ? AsEnumerable(list).Cast<object>().Select(e => e?.ToString()).ToArray() : Array.Empty<string>()
            };
        }

        private static object PcInterfaceAssign(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string mode,
            string softwarePlcPath)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            object softwarePlc = null;
            if (!string.IsNullOrWhiteSpace(softwarePlcPath))
            {
                softwarePlc = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, softwarePlcPath, out _, out _);
            }

            RunFeatureWrite(portal, project, "Assign PC interface", () =>
            {
                var assignment = RequireOwnService(owner, ownerPath, "PcInterfaceAssignment");
                var modeValue = ParseEnumForMethodParameter(assignment, "AssignInterface", 0, mode);
                if (softwarePlc == null)
                {
                    InvokeFeature(assignment, "AssignInterface", modeValue);
                }
                else
                {
                    InvokeFeature(assignment, "AssignInterface", modeValue, softwarePlc);
                }

                return null;
            });

            // AssignInterface rebuilds the interface item; it cannot be resolved again inside the same transaction, and a
            // failing read there would roll the assignment back. Read the new state afterwards: an interface assigned to a
            // software controller moves below it (e.g. PLC_1/PROFINET onboard_2).
            var trimmed = (dip ?? string.Empty).Trim().TrimEnd('/', '\\');
            var itemName = trimmed.Substring(trimmed.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            var candidates = new List<string> { dip, itemName };
            if (!string.IsNullOrWhiteSpace(softwarePlcPath))
            {
                candidates.Insert(1, softwarePlcPath.Trim().TrimEnd('/', '\\') + "/" + itemName);
            }

            string lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var state = PcInterfaceGet(portal, portalType, projectKey, deviceKey, candidate);
                    var modeNow = state.GetType().GetProperty("mode")?.GetValue(state, null)?.ToString();
                    return string.Equals(modeNow, mode?.Trim(), StringComparison.OrdinalIgnoreCase)
                        ? state
                        : new
                        {
                            assigned = false,
                            requestedMode = mode?.Trim(),
                            state,
                            note = "TIA Portal accepted the call without an error, but the interface has mode " + (modeNow ?? "unknown")
                                + ": this interface cannot take the requested mode."
                        };
                }
                catch (TiaMcpException ex)
                {
                    lastError = ex.Message;
                }
            }

            return new { assigned = true, device = deviceKey, deviceItemPath = dip, mode, note = "Assigned; reading the new state failed: " + lastError };
        }
    }
}
