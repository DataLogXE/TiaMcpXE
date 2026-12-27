// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Openness V21 hardware features reached through <c>GetService&lt;T&gt;</c> and HW compositions: generic service
    /// access, hardware identifiers, GSD parameter data, module description update, MRP and sync domains on subnets
    /// (<c>MrpDomainOwner</c>, <c>SyncDomainOwner</c>), MRP instances on interfaces (<c>MrpInstancesOwner</c>), web server and
    /// OPC UA users (<c>WebserverUserManagement</c>, <c>OpcUaUserManagement</c>), Syslog (<c>SysLogConfigurationManager</c>),
    /// CPU protection levels (<c>PlcAccessLevelProvider</c>) and the display password (<c>DisplayProtection</c>).
    /// All bridge methods start with <c>tia.hw.</c> and are dispatched by <see cref="DispatchHardwareFeature"/>.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        internal const string HardwareFeatureMethodPrefix = "tia.hw.";
        private const int FeatureServiceSearchDepth = 2;
        private const int HwIdentifierMaxDepth = 8;

        /// <summary>Entry point for every <c>tia.hw.*</c> bridge method.</summary>
        internal static object DispatchHardwareFeature(
            string method,
            StringLookupArgs args,
            Assembly asm,
            object portal,
            Type portalType)
        {
            // Each case reads its own arguments so the drift tests attribute them to the right operation.
            switch (method)
            {
                case "tia.hw.service.list":
                    return ServiceList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.service.get":
                    return ServiceGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("service", null), "service"));
                case "tia.hw.service.set":
                    return ServiceSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("service", null), "service"),
                        args.Get("propertiesJson", null));
                case "tia.hw.hw_identifier.list":
                    return HwIdentifierList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.gsd_prm_data.get":
                    return GsdPrmDataGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("dataSetNumber"), "dataSetNumber"),
                        args.AsInt("byteOffset") ?? 0,
                        RequiredInt(args.AsInt("length"), "length"));
                case "tia.hw.gsd_prm_data.set":
                    return GsdPrmDataSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("dataSetNumber"), "dataSetNumber"),
                        args.AsInt("byteOffset") ?? 0,
                        Required(args.Get("dataHex", null), "dataHex"));
                case "tia.hw.module_description.update":
                    return ModuleDescriptionUpdate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.object_id.get":
                    return ObjectIdGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.object_id.find":
                    return ObjectIdFind(portal, portalType, args.Get("path", null), Required(args.Get("objectId", null), "objectId"));
                case "tia.hw.app_id.get":
                    return AppId(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        "get", Required(args.Get("key", null), "key"), null);
                case "tia.hw.app_id.set":
                    return AppId(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        "set", Required(args.Get("key", null), "key"), Required(args.Get("value", null), "value"));
                case "tia.hw.app_id.delete":
                    return AppId(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        "delete", Required(args.Get("key", null), "key"), null);
                case "tia.hw.mrp_domain.list":
                    return DomainList(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"), mrp: true);
                case "tia.hw.mrp_domain.create":
                    return DomainCreate(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"), mrp: true);
                case "tia.hw.mrp_domain.set":
                    return DomainSet(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"),
                        args.Get("attributesJson", null),
                        mrp: true);
                case "tia.hw.sync_domain.set":
                    return DomainSet(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"),
                        args.Get("attributesJson", null),
                        mrp: false);
                case "tia.hw.transfer_area.list":
                    return TransferAreaList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.transfer_area.create":
                    return TransferAreaCreate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("name", null), "name"),
                        Required(args.Get("transferAreaType", null), "transferAreaType"),
                        args.AsInt("positionNumber"));
                case "tia.hw.transfer_area.set":
                    return TransferAreaSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("positionNumber"), "positionNumber"),
                        args.AsInt("extendedPositionNumber"),
                        args.Get("propertiesJson", null),
                        args.Get("attributesJson", null));
                case "tia.hw.transfer_area.delete":
                    return TransferAreaDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("positionNumber"), "positionNumber"),
                        args.AsInt("extendedPositionNumber"));
                case "tia.hw.connection.list":
                    return ConnectionList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.connection.create":
                    return ConnectionCreate(portal, portalType, asm, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("connectionType", null), "connectionType"),
                        Required(args.Get("localInterfacePath", null), "localInterfacePath"),
                        args.Get("partnerDevice", null),
                        args.Get("partnerDeviceItemPath", null),
                        args.Get("partnerInterfacePath", null),
                        args.Get("propertiesJson", null));
                case "tia.hw.connection.set":
                    return ConnectionSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("connectionIndex"), "connectionIndex"),
                        args.Get("propertiesJson", null),
                        args.Get("attributesJson", null));
                case "tia.hw.connection.delete":
                    return ConnectionDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("connectionIndex"), "connectionIndex"));
                case "tia.hw.im_port.get":
                    return ImPortGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.im_port.connect":
                    return ImPortConnect(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("partnerDevice", null), "partnerDevice"),
                        Required(args.Get("partnerDeviceItemPath", null), "partnerDeviceItemPath"));
                case "tia.hw.im_port.disconnect":
                    return ImPortDisconnect(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.hardware.compare":
                    return HardwareCompare(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("targetDevice", null), "targetDevice"),
                        args.Get("targetDeviceItemPath", null),
                        args.AsBool("includeIdentical"),
                        args.AsInt("maxDepth"));
                case "tia.hw.system_diagnostics.export":
                    return SystemDiagnosticsSettings(portal, portalType, args.Get("path", null), Required(args.Get("targetPath", null), "targetPath"), import: false);
                case "tia.hw.system_diagnostics.import":
                    return SystemDiagnosticsSettings(portal, portalType, args.Get("path", null), Required(args.Get("sourcePath", null), "sourcePath"), import: true);
                case "tia.hw.table_access.list":
                    return TableAccessList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.table_access.set":
                    return TableAccessSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("tableName", null), "tableName"),
                        args.Get("tableKind", null),
                        Required(args.Get("access", null), "access"));
                case "tia.hw.table_access.delete":
                    return TableAccessDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("tableName", null), "tableName"),
                        args.Get("tableKind", null));
                case "tia.hw.web_pages.generate":
                    return WebPagesGenerate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("htmlDirectory", null),
                        args.Get("defaultHtmlPage", null),
                        args.Get("applicationName", null),
                        args.AsBool("overrideExisting"));
                case "tia.hw.display_logo.set":
                    return DisplayLogoSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("logoPath", null),
                        args.Get("adaptLogo", null));
                case "tia.hw.multicast_transfer_area.create":
                    return MulticastTransferAreaCreate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("name", null), "name"),
                        Required(args.Get("transferAreaType", null), "transferAreaType"),
                        args.AsInt("length"),
                        Required(args.Get("receiverDevice", null), "receiverDevice"),
                        Required(args.Get("receiverDeviceItemPath", null), "receiverDeviceItemPath"));
                case "tia.hw.multicast_transfer_area.delete":
                    return MulticastTransferAreaDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("name", null), "name"));
                case "tia.hw.telecontrol_data_point.list":
                    return TelecontrolDataPointList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.telecontrol_data_point.create":
                    return TelecontrolDataPointCreate(portal, portalType, asm, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("dataPointKind", null), "dataPointKind"),
                        Required(args.Get("plcDevice", null), "plcDevice"),
                        Required(args.Get("plcDeviceItemPath", null), "plcDeviceItemPath"),
                        Required(args.Get("tagTable", null), "tagTable"),
                        Required(args.Get("tagName", null), "tagName"),
                        args.Get("propertiesJson", null));
                case "tia.hw.telecontrol_data_point.delete":
                    return TelecontrolDataPointDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("dataPointIndex"), "dataPointIndex"));
                case "tia.hw.telecontrol_data_point.import":
                    return TelecontrolDataPointImport(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("sourcePath", null), "sourcePath"));
                case "tia.hw.pc_interface.get":
                    return PcInterfaceGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.pc_interface.assign":
                    return PcInterfaceAssign(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("mode", null), "mode"),
                        args.Get("softwarePlcPath", null));
                case "tia.hw.process_image.assign":
                {
                    var remove = args.AsBool("remove");
                    return ProcessImageAssign(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("ioType", null),
                        args.AsInt("addressIndex"),
                        remove ? null : Required(args.Get("plcDevice", null), "plcDevice"),
                        remove ? null : Required(args.Get("plcDeviceItemPath", null), "plcDeviceItemPath"),
                        remove ? null : Required(args.Get("obName", null), "obName"),
                        args.AsInt("processImage"));
                }
                case "tia.hw.channel_tags.get":
                    return ChannelTagsGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.AsInt("channelNumber"),
                        args.Get("channelType", null),
                        args.Get("ioType", null));
                case "tia.hw.address_attributes.get":
                    return AddressAttributesGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("ioType", null),
                        args.AsInt("addressIndex"),
                        args.Get("attributeNames", null));
                case "tia.hw.address_attributes.set":
                    return AddressAttributesSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("ioType", null),
                        args.AsInt("addressIndex"),
                        Required(args.Get("attributesJson", null), "attributesJson"));
                case "tia.hw.channel.get":
                    return ChannelGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.AsInt("channelNumber"),
                        args.Get("channelType", null),
                        args.Get("ioType", null),
                        args.Get("attributeNames", null));
                case "tia.hw.channel.set":
                    return ChannelSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("channelNumber"), "channelNumber"),
                        args.Get("channelType", null),
                        args.Get("ioType", null),
                        Required(args.Get("attributesJson", null), "attributesJson"));
                case "tia.hw.device_item.compile":
                    return DeviceItemCompile(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.feature.export":
                    return FeatureExport(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("exportKind", null), "exportKind"),
                        Required(args.Get("targetPath", null), "targetPath"),
                        args.Get("designation", null),
                        args.Get("description", null),
                        args.Get("password", null));
                case "tia.hw.mrp_domain.delete":
                    return DomainDelete(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"), mrp: true);
                case "tia.hw.mrp_domain.participant_add":
                    return DomainParticipantAdd(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"),
                        args.Get("device", null),
                        args.Get("deviceItemPath", null),
                        mrp: true);
                case "tia.hw.sync_domain.list":
                    return DomainList(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"), mrp: false);
                case "tia.hw.sync_domain.create":
                    return DomainCreate(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"), mrp: false);
                case "tia.hw.sync_domain.delete":
                    return DomainDelete(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"), mrp: false);
                case "tia.hw.sync_domain.participant_add":
                    return DomainParticipantAdd(portal, portalType, args.Get("path", null), Required(args.Get("subnet", null), "subnet"),
                        Required(args.Get("domain", null), "domain"),
                        args.Get("device", null),
                        args.Get("deviceItemPath", null),
                        mrp: false);
                case "tia.hw.mrp_instance.list":
                    return MrpInstanceList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.mrp_instance.set":
                    return MrpInstanceSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.AsInt("instanceIndex") ?? 0,
                        args.Get("attributesJson", null),
                        args.Get("domain", null),
                        args.Get("subnet", null));
                case "tia.hw.webserver_user.list":
                    return WebserverUserList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.webserver_user.create":
                    return WebserverUserCreate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("userName", null), "userName"),
                        Required(args.Get("password", null), "password"),
                        args.Get("permissions", null));
                case "tia.hw.webserver_user.set":
                    return WebserverUserSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("userName", null), "userName"),
                        args.Get("password", null),
                        args.Get("permissions", null),
                        args.Get("newName", null),
                        args.HasArgument("active") ? args.AsBool("active", true) : (bool?)null);
                case "tia.hw.webserver_user.delete":
                    return UserDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("userName", null), "userName"), webserver: true);
                case "tia.hw.opc_ua_user.list":
                    return OpcUaUserList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.opc_ua_user.create":
                    return OpcUaUserCreate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("userName", null), "userName"),
                        Required(args.Get("password", null), "password"));
                case "tia.hw.opc_ua_user.set_password":
                    return OpcUaUserSetPassword(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("userName", null), "userName"),
                        Required(args.Get("password", null), "password"));
                case "tia.hw.opc_ua_user.delete":
                    return UserDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("userName", null), "userName"), webserver: false);
                case "tia.hw.syslog.get":
                    return SyslogGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.syslog.set":
                    return SyslogSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("enabled", null),
                        args.Get("transportProtocol", null));
                case "tia.hw.syslog_server.create":
                    return SyslogServerCreate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("serverAddress", null), "serverAddress"),
                        RequiredInt(args.AsInt("serverPort"), "serverPort"));
                case "tia.hw.syslog_server.delete":
                    return SyslogServerDelete(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("serverAddress", null), "serverAddress"));
                case "tia.hw.access_level.get":
                    return AccessLevelGet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.access_level.set":
                    return AccessLevelSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        args.Get("accessLevel", null),
                        args.Get("passwordsJson", null));
                case "tia.hw.display_password.set":
                    return DisplayPasswordSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("password", null), "password"));
                case "tia.hw.web_application.list":
                    return WebApplicationList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.web_application.default_set":
                    return WebApplicationDefaultSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        Required(args.Get("name", null), "name"));
                case "tia.hw.certificate_service.list":
                    return CertificateServiceList(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null));
                case "tia.hw.certificate_service.create":
                    return CertificateServiceCreate(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("id"), "id"),
                        Required(args.Get("serviceGroupName", null), "serviceGroupName"),
                        args.Get("serviceType", null));
                case "tia.hw.certificate_service.set":
                    return CertificateServiceSet(portal, portalType, args.Get("path", null), args.Get("device", null), args.Get("deviceItemPath", null),
                        RequiredInt(args.AsInt("id"), "id"),
                        args.AsInt("newId"),
                        args.Get("serviceGroupName", null));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown hardware feature method: " + method + ".");
            }
        }

        private static string Required(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required.");
            }

            return value.Trim();
        }

        private static int RequiredInt(int? value, string key)
        {
            return value ?? throw new ArgumentException("args." + key + " is required (integer as string).");
        }

        // ----- owner and service resolution -------------------------------------------------------------------------

        /// <summary>The DeviceItem at <paramref name="deviceItemPath"/>, or the station (<c>Device</c>) when the path is empty.</summary>
        private static object ResolveFeatureOwner(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            out object project,
            out string ownerPath)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            if (dk.Length == 0)
            {
                throw new ArgumentException("args.device is required.");
            }

            project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var dip = (deviceItemPath ?? string.Empty).Trim().Trim('/', '\\');
            if (dip.Length == 0)
            {
                if (!TryFindDeviceInProject(project, dk, out var station, out var hint))
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + dk + ". " + hint, "TiaDevice(list) shows the station names.");
                }

                ownerPath = string.Empty;
                return station;
            }

            if (!TiaOpennessNetworkOperations.TryFindDeviceItem(portal, portalType, projectKey, dk, dip, out var item, out var itemHint))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "DeviceItem not found. " + itemHint, "TiaDevice(getDetails) shows the DeviceItem tree.");
            }

            ownerPath = dip;
            return item;
        }

        private static object FindRegisteredService(object owner, string serviceName)
        {
            return TiaOpennessEngineeringServiceInfos.TryGetServiceByRegisteredType(
                owner,
                t => string.Equals(t.Name, serviceName, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(t.FullName, serviceName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Service <paramref name="serviceName"/> on the owner or, when it is null there, on a descendant DeviceItem
        /// (e.g. OpcUaUserManagement sits on the CPU's OPC UA submodule, DisplayProtection on the display).
        /// </summary>
        private static object RequireServiceNearby(object owner, string ownerPath, string serviceName, out string servicePath)
        {
            var queue = new Queue<KeyValuePair<object, string>>();
            queue.Enqueue(new KeyValuePair<object, string>(owner, ownerPath));
            var depthByPath = new Dictionary<string, int>(StringComparer.Ordinal) { { ownerPath ?? string.Empty, 0 } };
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var service = FindRegisteredService(current.Key, serviceName);
                if (service != null)
                {
                    servicePath = current.Value;
                    return service;
                }

                var depth = depthByPath[current.Value ?? string.Empty];
                if (depth >= FeatureServiceSearchDepth || !(GetPropertyValue(current.Key, "DeviceItems") is IEnumerable children))
                {
                    continue;
                }

                foreach (var child in AsEnumerable(children))
                {
                    var name = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                    var path = DeviceItemPathHelper.BuildChildPath(string.IsNullOrEmpty(current.Value) ? null : current.Value, name);
                    if (!depthByPath.ContainsKey(path))
                    {
                        depthByPath[path] = depth + 1;
                        queue.Enqueue(new KeyValuePair<object, string>(child, path));
                    }
                }
            }

            throw new TiaMcpException(
                McpErrorCodes.OperationNotSupported,
                "Service " + serviceName + " is not available on '" + (string.IsNullOrEmpty(ownerPath) ? "(station)" : ownerPath)
                + "' or its submodules; the device type or firmware does not support it, or the feature is not activated.",
                "Pass the CPU (or module) as deviceItemPath; TiaDeviceItem(serviceList) lists the services of a DeviceItem.");
        }

        private static object RunFeatureWrite(object portal, object project, string description, Func<object> work)
        {
            return RunWithOpennessProjectWriteTransactionIfAny(portal, project, description, work);
        }

        private static object InvokeFeature(object target, string method, params object[] args)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(target, method, out var result, out var err, args))
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, method + " failed: " + (err ?? "method not available") + ".");
            }

            return result;
        }

        private static SecureString ToFeatureSecureString(string password)
        {
            var secure = new SecureString();
            foreach (var c in password ?? string.Empty)
            {
                secure.AppendChar(c);
            }

            secure.MakeReadOnly();
            return secure;
        }

        /// <summary>Parses an enum name (flags as comma list) for the parameter type of <paramref name="method"/>.</summary>
        private static object ParseEnumForMethodParameter(object target, string method, int parameterIndex, string text)
        {
            var mi = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == method && m.GetParameters().Length > parameterIndex && m.GetParameters()[parameterIndex].ParameterType.IsEnum);
            if (mi == null)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, method + " with an enum parameter is not available on " + target.GetType().Name + ".");
            }

            return ParseEnumValue(mi.GetParameters()[parameterIndex].ParameterType, text);
        }

        private static object ParseEnumValue(Type enumType, string text)
        {
            try
            {
                return Enum.Parse(enumType, (text ?? string.Empty).Replace('|', ','), ignoreCase: true);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException(
                    "'" + text + "' is not a valid " + enumType.Name + "; allowed: " + string.Join(", ", Enum.GetNames(enumType)) + ".");
            }
        }

        /// <summary>Scalar public properties of an Openness object (strings, numbers, enums, bools); navigators as counts.</summary>
        private static Dictionary<string, object> ReadScalarProperties(object o)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            if (o == null)
            {
                return map;
            }

            foreach (var p in o.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (p.GetIndexParameters().Length > 0 || p.Name == "Parent")
                {
                    continue;
                }

                object v;
                try
                {
                    v = p.GetValue(o, null);
                }
                catch (TargetInvocationException ex)
                {
                    map[p.Name] = "(error: " + (ex.InnerException?.Message ?? ex.Message) + ")";
                    continue;
                }

                if (v == null || v is string || v.GetType().IsPrimitive || v is decimal || v is DateTime || v is Guid)
                {
                    map[p.Name] = v;
                }
                else if (v is Enum)
                {
                    map[p.Name] = v.ToString();
                }
                else if (v is ICollection collection)
                {
                    map[p.Name] = new { count = collection.Count };
                }
                else if (v is IEnumerable enumerable)
                {
                    map[p.Name] = new { count = AsEnumerable(enumerable).Cast<object>().Count() };
                }
                else
                {
                    map[p.Name] = TiaOpennessProjectOperations.GetStringProperty(v, "Name") ?? v.GetType().Name;
                }
            }

            return map;
        }

        private static JsonObject ParseJsonObjectArg(string json, string argName)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            JsonNode node;
            try
            {
                node = JsonNode.Parse(json);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException || ex is FormatException)
            {
                throw new ArgumentException(argName + " is not valid JSON: " + ex.Message, ex);
            }

            return node as JsonObject ?? throw new ArgumentException(argName + " must be a JSON object.");
        }

        /// <summary>Station/DeviceItem path of a NetworkInterface or NetworkPort, for the network operations.</summary>
        internal static string DescribeNetworkFeatureOwner(object feature)
        {
            return feature == null ? null : DescribeFeatureOwner(feature);
        }

        /// <summary>Path of the DeviceItem owning a feature object (NetworkInterface, NetworkPort) via <c>OwnedBy</c>.</summary>
        private static string DescribeFeatureOwner(object feature)
        {
            var ownedBy = GetPropertyValue(feature, "OwnedBy");
            if (ownedBy == null)
            {
                return TiaOpennessProjectOperations.GetStringProperty(feature, "Name");
            }

            var path = BuildDeviceItemPathToStation(ownedBy, out var station, out _);
            return string.IsNullOrEmpty(station) ? path : station + "/" + path;
        }

        // ----- generic services ------------------------------------------------------------------------------------

        private static object ServiceList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var infos = TiaOpennessEngineeringServiceInfos.TryGetServiceInfosList(owner);
            var types = new List<Type>();
            if (infos != null)
            {
                foreach (var info in infos)
                {
                    if (GetPropertyValue(info, "Type") is Type type)
                    {
                        types.Add(type);
                    }
                }
            }

            var rows = types
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .Select(t => (object)new { service = t.Name, ns = t.Namespace, available = InvokeGetServiceAny(owner, t) != null })
                .ToArray();
            return new
            {
                device = deviceKey,
                deviceItemPath = ownerPath,
                count = rows.Length,
                services = rows,
                note = "available=false: the service is registered for the type but not supported by this item (e.g. feature off or firmware too old)."
            };
        }

        private static object ServiceGet(object portal, Type portalType, string projectKey, string deviceKey, string dip, string serviceName)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var service = RequireServiceNearby(owner, ownerPath, serviceName, out var servicePath);
            // A service's dynamic attributes are those of its owning DeviceItem (TiaDeviceItem(getDetails)); only the
            // modeled service properties are specific to the service.
            return new
            {
                device = deviceKey,
                deviceItemPath = servicePath,
                service = service.GetType().Name,
                properties = ReadScalarProperties(service)
            };
        }

        private static object ServiceSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string serviceName,
            string propertiesJson)
        {
            var props = ParseJsonObjectArg(propertiesJson, "propertiesJson");
            if (props == null || props.Count == 0)
            {
                throw new ArgumentException(
                    "Provide propertiesJson with at least one entry; DeviceItem attributes are written with TiaDeviceItem(setDetails).");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set service " + serviceName, () =>
            {
                var service = RequireServiceNearby(owner, ownerPath, serviceName, out var servicePath);
                var propertyResults = ApplyDeviceItemPropertyWrites(service, props);
                return new
                {
                    device = deviceKey,
                    deviceItemPath = servicePath,
                    service = service.GetType().Name,
                    propertyResults,
                    properties = ReadScalarProperties(service)
                };
            });
        }

        // ----- hardware identifiers, GSD, module description -------------------------------------------------------

        private static object HwIdentifierList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var rows = new List<object>();
            void walk(object item, string path, int depth)
            {
                if (GetPropertyValue(item, "HwIdentifiers") is IEnumerable ids)
                {
                    foreach (var id in AsEnumerable(ids))
                    {
                        rows.Add(new
                        {
                            deviceItemPath = path,
                            identifier = GetPropertyValue(id, "Identifier")
                        });
                    }
                }

                if (depth >= HwIdentifierMaxDepth || !(GetPropertyValue(item, "DeviceItems") is IEnumerable children))
                {
                    return;
                }

                foreach (var child in AsEnumerable(children))
                {
                    var name = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                    walk(child, DeviceItemPathHelper.BuildChildPath(string.IsNullOrEmpty(path) ? null : path, name), depth + 1);
                }
            }

            walk(owner, ownerPath, 0);
            return new { device = deviceKey, deviceItemPath = ownerPath, count = rows.Count, items = rows.ToArray() };
        }

        private static object GsdPrmDataGet(object portal, Type portalType, string projectKey, string deviceKey, string dip, int dataSet, int offset, int length)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var gsd = RequireOwnService(owner, ownerPath, "GsdDeviceItem");
            var bytes = InvokeFeature(gsd, "GetPrmData", dataSet, offset, length) as byte[] ?? Array.Empty<byte>();
            return new
            {
                device = deviceKey,
                deviceItemPath = ownerPath,
                gsd = ReadScalarProperties(gsd),
                dataSetNumber = dataSet,
                byteOffset = offset,
                length = bytes.Length,
                dataHex = BitConverter.ToString(bytes).Replace("-", " ")
            };
        }

        private static object GsdPrmDataSet(object portal, Type portalType, string projectKey, string deviceKey, string dip, int dataSet, int offset, string dataHex)
        {
            var bytes = ParseHexBytes(dataHex);
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set GSD parameter data", () =>
            {
                var gsd = RequireOwnService(owner, ownerPath, "GsdDeviceItem");
                InvokeFeature(gsd, "SetPrmData", dataSet, offset, (IEnumerable<byte>)bytes);
                var readBack = InvokeFeature(gsd, "GetPrmData", dataSet, offset, bytes.Length) as byte[] ?? Array.Empty<byte>();
                return new
                {
                    device = deviceKey,
                    deviceItemPath = ownerPath,
                    dataSetNumber = dataSet,
                    byteOffset = offset,
                    written = bytes.Length,
                    readBackHex = BitConverter.ToString(readBack).Replace("-", " ")
                };
            });
        }

        /// <summary>Parses hex bytes such as <c>01 0A ff</c>, <c>01-0A-FF</c> or <c>010AFF</c>.</summary>
        internal static byte[] ParseHexBytes(string text)
        {
            var compact = new string((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '-' && c != ',').ToArray());
            if (compact.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                compact = compact.Substring(2);
            }

            if (compact.Length == 0 || compact.Length % 2 != 0)
            {
                throw new ArgumentException("dataHex needs an even number of hex digits (e.g. 01 0A FF).");
            }

            var bytes = new byte[compact.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                if (!byte.TryParse(compact.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                {
                    throw new ArgumentException("dataHex contains a non-hex pair: '" + compact.Substring(i * 2, 2) + "'.");
                }
            }

            return bytes;
        }

        private static object RequireOwnService(object owner, string ownerPath, string serviceName)
        {
            return FindRegisteredService(owner, serviceName)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Service " + serviceName + " is not available on '" + (string.IsNullOrEmpty(ownerPath) ? "(station)" : ownerPath) + "'.",
                    serviceName == "GsdDeviceItem"
                        ? "Only DeviceItems of GSD/GSDML devices carry PRM data; check isGsd in TiaDevice(getDetails)."
                        : "TiaDeviceItem(serviceList) lists the services of a DeviceItem.");
        }

        private static object ModuleDescriptionUpdate(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Update module description", () =>
            {
                var updater = RequireOwnService(owner, ownerPath, "ModuleDescriptionUpdater");
                if (!(GetPropertyValue(updater, "CanUpdate") is bool can) || !can)
                {
                    return new { device = deviceKey, deviceItemPath = ownerPath, canUpdate = false, updated = false };
                }

                var updated = InvokeFeature(updater, "UpdateModuleDescription") is bool b && b;
                return new { device = deviceKey, deviceItemPath = ownerPath, canUpdate = true, updated };
            });
        }

        /// <summary>
        /// Identifier of a station or DeviceItem that stays valid across TIA sessions (manual "Identifying cross session
        /// object for Hardware &amp; Software": ObjectIdentifierProvider.GetIdentifier on the project service).
        /// </summary>
        private static object ObjectIdGet(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            var provider = RequireOwnService(project, "(project)", "ObjectIdentifierProvider");
            var id = Convert.ToString(InvokeFeature(provider, "GetIdentifier", owner), CultureInfo.InvariantCulture);
            return new { device = deviceKey, deviceItemPath = ownerPath, objectType = PublicTypeName(owner), objectId = id };
        }

        /// <summary>Openness type name without the internal Impl suffix (DeviceItemImpl is reported as DeviceItem).</summary>
        internal static string PublicTypeName(object o)
        {
            var name = o.GetType().Name;
            return name.EndsWith("Impl", StringComparison.Ordinal) ? name.Substring(0, name.Length - 4) : name;
        }

        /// <summary>The engineering object of an identifier from <see cref="ObjectIdGet"/> (ObjectIdentifierProvider.Find).</summary>
        private static object ObjectIdFind(object portal, Type portalType, string projectKey, string objectId)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var provider = RequireOwnService(project, "(project)", "ObjectIdentifierProvider");
            var found = InvokeFeature(provider, "Find", objectId.Trim());
            if (found == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "No object with this identifier in the project.",
                    "Identifiers come from TiaDeviceItem(objectIdGet) of this project.");
            }

            var names = new List<string>();
            for (var node = found; node != null && names.Count < 12; node = GetPropertyValue(node, "Parent"))
            {
                var typeName = node.GetType().Name;
                if (typeName == "Project")
                {
                    break;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(node, "Name");
                if (!string.IsNullOrEmpty(name) && typeName != "DeviceItemComposition" && typeName != "DeviceComposition")
                {
                    names.Insert(0, name);
                }
            }

            return new { found = true, objectType = PublicTypeName(found), name = TiaOpennessProjectOperations.GetStringProperty(found, "Name"), path = string.Join("/", names) };
        }

        /// <summary>
        /// Application IDs of a station or DeviceItem (manual "Set / Get / Remove App ID on device and device items"):
        /// key-value pairs of the CustomIdentityProvider service, at most 64 per object and 128 characters per key or value.
        /// </summary>
        private static object AppId(object portal, Type portalType, string projectKey, string deviceKey, string dip, string action, string key, string value)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            if (action == "get")
            {
                var provider = RequireOwnService(owner, ownerPath, "CustomIdentityProvider");
                try
                {
                    // Live check V21: Get of a key that was removed returns an empty string instead of throwing.
                    var read = Convert.ToString(InvokeFeature(provider, "Get", key), CultureInfo.InvariantCulture);
                    var found = !string.IsNullOrEmpty(read);
                    return new { device = deviceKey, deviceItemPath = ownerPath, key, value = found ? read : null, found };
                }
                catch (Exception ex) when (IsCustomIdentityNotFound(ex))
                {
                    return new { device = deviceKey, deviceItemPath = ownerPath, key, value = (string)null, found = false };
                }
            }

            return RunFeatureWrite(portal, project, action == "set" ? "Set application ID" : "Remove application ID", () =>
            {
                var provider = RequireOwnService(owner, ownerPath, "CustomIdentityProvider");
                if (action == "set")
                {
                    InvokeFeature(provider, "Set", key, value);
                    return (object)new { device = deviceKey, deviceItemPath = ownerPath, key, value, set = true };
                }

                try
                {
                    InvokeFeature(provider, "Remove", key);
                    return new { device = deviceKey, deviceItemPath = ownerPath, key, deleted = true };
                }
                catch (Exception ex) when (IsCustomIdentityNotFound(ex)
                    || ex.Message.IndexOf("Unable to remove value associated", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "No application ID with key '" + key + "' on this object.", "TiaDeviceItem(appIdGet) reads one key.");
                }
            });
        }

        private static bool IsCustomIdentityNotFound(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                if (e.GetType().Name == "CustomIdentityNotFoundException")
                {
                    return true;
                }
            }

            return false;
        }

        // ----- MRP and sync domains --------------------------------------------------------------------------------

        private static object RequireDomainComposition(object project, string subnetKey, bool mrp, out object subnet)
        {
            if (!TiaOpennessNetworkOperations.TryResolveSubnetForFeatures(project, subnetKey, out subnet, out var hint))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Subnet not found: " + subnetKey + ". " + hint, "TiaNetworkSubnet(list) shows the subnets.");
            }

            var ownerName = mrp ? "MrpDomainOwner" : "SyncDomainOwner";
            var owner = FindRegisteredService(subnet, ownerName)
                ?? throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    ownerName + " is not available on subnet '" + subnetKey + "'; MRP and sync domains exist on PROFINET/Ethernet subnets only.");
            return GetPropertyValue(owner, mrp ? "MrpDomains" : "SyncDomains")
                ?? throw new TiaMcpException(McpErrorCodes.OpennessError, ownerName + " has no domain composition.");
        }

        private static object DescribeDomain(object domain)
        {
            var participants = new List<string>();
            if (GetPropertyValue(domain, "DomainParticipants") is IEnumerable ps)
            {
                foreach (var p in AsEnumerable(ps))
                {
                    participants.Add(DescribeFeatureOwner(p));
                }
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(domain, "Name"),
                properties = ReadScalarProperties(domain),
                attributes = CollectDeviceItemDynamicAttributes(domain),
                participants = participants.ToArray()
            };
        }

        private static object DomainList(object portal, Type portalType, string projectKey, string subnetKey, bool mrp)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var domains = RequireDomainComposition(project, subnetKey, mrp, out _) as IEnumerable;
            var items = domains == null ? Array.Empty<object>() : AsEnumerable(domains).Cast<object>().Select(DescribeDomain).ToArray();
            return new { subnet = subnetKey, count = items.Length, items };
        }

        private static object DomainCreate(object portal, Type portalType, string projectKey, string subnetKey, string domainName, bool mrp)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            return RunFeatureWrite(portal, project, "Create domain " + domainName, () =>
            {
                var domains = RequireDomainComposition(project, subnetKey, mrp, out _);
                var created = InvokeFeature(domains, "Create", domainName);
                return new { created = true, subnet = subnetKey, domain = DescribeDomain(created) };
            });
        }

        private static object RequireDomain(object domains, string domainName, string subnetKey)
        {
            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(domains, "Find", out var found, out _, domainName) && found != null)
            {
                return found;
            }

            throw new TiaMcpException(McpErrorCodes.NotFound, "Domain '" + domainName + "' not found on subnet '" + subnetKey + "'.", "List the domains of the subnet first.");
        }

        private static object DomainDelete(object portal, Type portalType, string projectKey, string subnetKey, string domainName, bool mrp)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            return RunFeatureWrite(portal, project, "Delete domain " + domainName, () =>
            {
                var domain = RequireDomain(RequireDomainComposition(project, subnetKey, mrp, out _), domainName, subnetKey);
                InvokeFeature(domain, "Delete");
                return new { deleted = true, subnet = subnetKey, domain = domainName };
            });
        }

        private static object DomainSet(object portal, Type portalType, string projectKey, string subnetKey, string domainName, string attributesJson, bool mrp)
        {
            var attrs = ParseJsonObjectArg(attributesJson, "attributesJson");
            if (attrs == null || attrs.Count == 0)
            {
                throw new ArgumentException("Provide attributesJson with at least one entry, e.g. {\"IsDefault\":true}.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            return RunFeatureWrite(portal, project, "Set domain " + domainName, () =>
            {
                var domain = RequireDomain(RequireDomainComposition(project, subnetKey, mrp, out _), domainName, subnetKey);
                var attributeResults = ApplyDeviceItemAttributeWrites(domain, attrs);
                return new { subnet = subnetKey, attributeResults, domain = DescribeDomain(domain) };
            });
        }

        private static object DomainParticipantAdd(
            object portal,
            Type portalType,
            string projectKey,
            string subnetKey,
            string domainName,
            string deviceKey,
            string dip,
            bool mrp)
        {
            if (string.IsNullOrWhiteSpace(dip))
            {
                throw new ArgumentException("args.deviceItemPath (the PROFINET interface) is required.");
            }

            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            return RunFeatureWrite(portal, project, "Add domain participant", () =>
            {
                var domain = RequireDomain(RequireDomainComposition(project, subnetKey, mrp, out _), domainName, subnetKey);
                var nif = FindRegisteredService(item, "NetworkInterface")
                    ?? throw new TiaMcpException(McpErrorCodes.InvalidArgument, "'" + itemPath + "' is not a network interface.", "TiaNetwork(interfacesDiscover) lists the interfaces.");
                InvokeFeature(GetPropertyValue(domain, "DomainParticipants"), "Add", nif);
                return new { added = true, subnet = subnetKey, domain = DescribeDomain(domain) };
            });
        }

        // ----- compile ---------------------------------------------------------------------------------------------

        /// <summary>Compiles one DeviceItem (a CPU compiles hardware and software) via its ICompilable service.</summary>
        private static object DeviceItemCompile(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var compilable = RequireOwnService(owner, ownerPath, "ICompilable");
            var result = TiaOpennessProjectOperations.CompileViaICompilable(compilable);
            return new
            {
                device = deviceKey,
                deviceItemPath = ownerPath,
                state = result.State,
                errorCount = result.ErrorCount,
                warningCount = result.WarningCount,
                summary = result.Summary,
                messages = result.Messages,
                diagnoses = result.Diagnoses,
                hint = result.Hint
            };
        }

        // ----- exports ---------------------------------------------------------------------------------------------

        private static object FeatureExport(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string exportKind,
            string targetPath,
            string designation,
            string description,
            string password)
        {
            var file = new System.IO.FileInfo(System.IO.Path.GetFullPath(targetPath));
            if (file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file already exists: " + file.FullName + ".", "Choose a new targetPath; existing files are not overwritten.");
            }

            file.Directory?.Create();
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            var kind = (exportKind ?? string.Empty).Trim();
            string api;
            switch (kind.ToLowerInvariant())
            {
                case "gsdml":
                    InvokeFeature(RequireOwnService(owner, ownerPath, "GsdExportProvider"), "Export", file, designation ?? string.Empty, description ?? string.Empty);
                    api = "GsdExportProvider.Export(FileInfo, designation, description)";
                    break;
                case "opcuanodeset":
                    InvokeFeature(RequireHardwareUtility(project, "OpcUaExportProvider"), "Export", owner, file);
                    api = "OpcUaExportProvider.Export(DeviceItem, FileInfo)";
                    break;
                case "psc":
                    var station = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, null, out _, out _);
                    var psc = RequireHardwareUtility(project, "CardReaderPscProvider");
                    if (string.IsNullOrEmpty(password))
                    {
                        InvokeFeature(psc, "Export", station, file);
                    }
                    else
                    {
                        InvokeFeature(psc, "Export", station, file, ToFeatureSecureString(password));
                    }

                    api = "CardReaderPscProvider.Export(Device, FileInfo" + (string.IsNullOrEmpty(password) ? ")" : ", password)");
                    break;
                case "resourceassignment":
                    InvokeFeature(RequireServiceNearby(owner, ownerPath, "ResourceAssignment", out _), "Export", file);
                    api = "ResourceAssignment.Export(FileInfo)";
                    break;
                case "telecontroldatapoints":
                    InvokeFeature(RequireServiceNearby(owner, ownerPath, "TelecontrolManagement", out _), "ExportDataPoints", file);
                    api = "TelecontrolManagement.ExportDataPoints(FileInfo)";
                    break;
                default:
                    throw new ArgumentException("exportKind must be gsdml, opcUaNodeset, psc, resourceAssignment or telecontrolDataPoints.");
            }

            var written = file.Directory == null
                ? Array.Empty<string>()
                : file.Directory.GetFiles().Where(f => f.LastWriteTimeUtc >= DateTime.UtcNow.AddMinutes(-5)).Select(f => f.FullName).ToArray();
            return new { exported = true, exportKind = kind, api, device = deviceKey, deviceItemPath = ownerPath, targetPath = file.FullName, filesWritten = written };
        }

        /// <summary>A utility from <c>Project.HwUtilities</c> (HardwareUtilityComposition) by type name, e.g. OpcUaExportProvider.</summary>
        private static object RequireHardwareUtility(object project, string typeName)
        {
            if (GetPropertyValue(project, "HwUtilities") is IEnumerable utilities)
            {
                foreach (var utility in AsEnumerable(utilities))
                {
                    if (utility != null && string.Equals(utility.GetType().Name, typeName, StringComparison.Ordinal))
                    {
                        return utility;
                    }
                }

                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(utilities, "Find", out var found, out _, typeName) && found != null)
                {
                    return found;
                }
            }

            throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Project.HwUtilities has no " + typeName + " in this TIA Portal version.");
        }

        // ----- MRP instances ---------------------------------------------------------------------------------------

        /// <summary>
        /// The MrpInstances of an interface with several rings (MrpInstancesOwner), or null for a normal interface
        /// whose single MRP role is the interface attribute MediaRedundancyRole.
        /// </summary>
        private static IList<object> TryGetMrpInstances(object item, string itemPath)
        {
            if (FindRegisteredService(item, "NetworkInterface") == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "'" + itemPath + "' is not a network interface.",
                    "TiaNetwork(interfacesDiscover) lists the interfaces.");
            }

            var owner = FindRegisteredService(item, "MrpInstancesOwner");
            if (owner == null)
            {
                return null;
            }

            return GetPropertyValue(owner, "MrpInstances") is IEnumerable instances
                ? AsEnumerable(instances).Cast<object>().ToList()
                : new List<object>();
        }

        private static object DescribeMrpInstance(object instance, int index)
        {
            return new
            {
                index,
                name = TiaOpennessProjectOperations.GetStringProperty(instance, "Name"),
                connectedMrpDomain = TiaOpennessProjectOperations.GetStringProperty(GetPropertyValue(instance, "ConnectedMrpDomain"), "Name"),
                ringPort1 = DescribeFeatureOwner(GetPropertyValue(instance, "RingPort1")),
                ringPort2 = DescribeFeatureOwner(GetPropertyValue(instance, "RingPort2")),
                attributes = CollectDeviceItemDynamicAttributes(instance)
            };
        }

        /// <summary>Single-ring view of a normal interface: its MRP attributes and the MRP domain listing it as participant.</summary>
        private static object DescribeInterfaceMrp(object item)
        {
            var nif = FindRegisteredService(item, "NetworkInterface");
            string domainName = null;
            var nodes = GetPropertyValue(nif, "Nodes") as IEnumerable;
            var subnet = nodes == null ? null : AsEnumerable(nodes).Cast<object>().Select(n => GetPropertyValue(n, "ConnectedSubnet")).FirstOrDefault(s => s != null);
            var domainOwner = subnet == null ? null : FindRegisteredService(subnet, "MrpDomainOwner");
            if (GetPropertyValue(domainOwner, "MrpDomains") is IEnumerable domains)
            {
                foreach (var domain in AsEnumerable(domains))
                {
                    if (GetPropertyValue(domain, "DomainParticipants") is IEnumerable participants
                        && AsEnumerable(participants).Cast<object>().Any(p => Equals(p, nif)))
                    {
                        domainName = TiaOpennessProjectOperations.GetStringProperty(domain, "Name");
                        break;
                    }
                }
            }

            return new
            {
                index = 0,
                name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                connectedMrpDomain = domainName,
                subnet = TiaOpennessProjectOperations.GetStringProperty(subnet, "Name"),
                attributes = CollectDeviceItemDynamicAttributes(item)
                    .Where(a => a.GetType().GetProperty("name")?.GetValue(a, null) is string n
                                && (n.IndexOf("Redundancy", StringComparison.OrdinalIgnoreCase) >= 0 || n.StartsWith("Mrp", StringComparison.OrdinalIgnoreCase)))
                    .ToArray()
            };
        }

        private static object MrpInstanceList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var itemPath);
            var instances = TryGetMrpInstances(item, itemPath);
            return new
            {
                device = deviceKey,
                deviceItemPath = itemPath,
                multipleInstances = instances != null,
                count = instances?.Count ?? 1,
                items = instances == null
                    ? new[] { DescribeInterfaceMrp(item) }
                    : instances.Select((inst, i) => DescribeMrpInstance(inst, i)).ToArray()
            };
        }

        private static object MrpInstanceSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            int index,
            string attributesJson,
            string domainName,
            string subnetKey)
        {
            var attrs = ParseJsonObjectArg(attributesJson, "attributesJson");
            if ((attrs == null || attrs.Count == 0) && string.IsNullOrWhiteSpace(domainName))
            {
                throw new ArgumentException("Provide attributesJson (e.g. {\"MediaRedundancyRole\":\"Manager\"}) and/or domain with subnet.");
            }

            var item = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var itemPath);
            return RunFeatureWrite(portal, project, "Set MRP instance", () =>
            {
                var instances = TryGetMrpInstances(item, itemPath);
                var count = instances?.Count ?? 1;
                if (index < 0 || index >= count)
                {
                    throw new ArgumentException("instanceIndex " + index + " is out of range; the interface has " + count + " MRP instance(s).");
                }

                // A normal interface carries its single MRP role as its own attribute (MediaRedundancyRole).
                var target = instances == null ? item : instances[index];
                var domainResult = (object)null;
                if (!string.IsNullOrWhiteSpace(domainName))
                {
                    if (string.IsNullOrWhiteSpace(subnetKey))
                    {
                        throw new ArgumentException("args.subnet is required with domain.");
                    }

                    var domain = RequireDomain(RequireDomainComposition(project, subnetKey, mrp: true, out _), domainName.Trim(), subnetKey);
                    var prop = instances == null ? null : target.GetType().GetProperty("ConnectedMrpDomain", BindingFlags.Instance | BindingFlags.Public);
                    if (prop?.CanWrite == true)
                    {
                        prop.SetValue(target, domain, null);
                        domainResult = new { name = "ConnectedMrpDomain", ok = true, value = domainName.Trim() };
                    }
                    else
                    {
                        var nif = instances == null ? FindRegisteredService(item, "NetworkInterface") : GetPropertyValue(target, "Interface");
                        InvokeFeature(GetPropertyValue(domain, "DomainParticipants"), "Add", nif);
                        domainResult = new { name = "DomainParticipants.Add", ok = true, value = domainName.Trim() };
                    }
                }

                var attributeResults = ApplyDeviceItemAttributeWrites(target, attrs);
                return new
                {
                    device = deviceKey,
                    deviceItemPath = itemPath,
                    multipleInstances = instances != null,
                    domainResult,
                    attributeResults,
                    instance = instances == null ? DescribeInterfaceMrp(item) : DescribeMrpInstance(target, index)
                };
            });
        }

        // ----- web server and OPC UA users -------------------------------------------------------------------------

        private static object UserComposition(object owner, string ownerPath, bool webserver, out string servicePath)
        {
            var service = RequireServiceNearby(owner, ownerPath, webserver ? "WebserverUserManagement" : "OpcUaUserManagement", out servicePath);
            return GetPropertyValue(service, webserver ? "WebserverUsers" : "OpcUaUsers")
                ?? throw new TiaMcpException(McpErrorCodes.OpennessError, "User composition not available.");
        }

        private static object RequireUser(object users, string userName)
        {
            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(users, "Find", out var user, out _, userName) && user != null)
            {
                return user;
            }

            throw new TiaMcpException(McpErrorCodes.NotFound, "User '" + userName + "' not found.", "List the users first.");
        }

        private static object DescribeUser(object user)
        {
            return new
            {
                userName = TiaOpennessProjectOperations.GetStringProperty(user, "UserName"),
                permissions = GetPropertyValue(user, "Permissions") is Enum perm ? FormatEnumFlags(perm) : null,
                active = GetPropertyValue(user, "Active") as bool?
            };
        }

        /// <summary>
        /// Names of the set bits of a bit-mask enum; WebserverUserPermissions has no [Flags] attribute, so ToString
        /// prints a number for combinations.
        /// </summary>
        internal static string FormatEnumFlags(Enum value)
        {
            var raw = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (raw == 0 || Enum.IsDefined(value.GetType(), value))
            {
                return value.ToString();
            }

            var names = new List<string>();
            var rest = raw;
            foreach (var member in Enum.GetValues(value.GetType()).Cast<Enum>())
            {
                var bit = Convert.ToInt64(member, CultureInfo.InvariantCulture);
                if (bit != 0 && (bit & (bit - 1)) == 0 && (raw & bit) == bit)
                {
                    names.Add(member.ToString());
                    rest &= ~bit;
                }
            }

            if (rest != 0)
            {
                names.Add(rest.ToString(CultureInfo.InvariantCulture));
            }

            return string.Join(", ", names);
        }

        private static object WebserverUserList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var items = FeatureItems(WebserverUsersOf(owner, ownerPath, out var servicePath, out var fixedUsers)).Select(DescribeUser).ToArray();
            return new { device = deviceKey, deviceItemPath = servicePath, fixedUsers, count = items.Length, items };
        }

        private static object WebserverUserCreate(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string userName,
            string password,
            string permissions)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Create web server user", () =>
            {
                var users = UserComposition(owner, ownerPath, webserver: true, out var servicePath);
                var perm = ParseEnumForMethodParameter(users, "Create", 1, string.IsNullOrWhiteSpace(permissions) ? "None" : permissions);
                var user = InvokeFeature(users, "Create", userName, perm, ToFeatureSecureString(password));
                return new { created = true, device = deviceKey, deviceItemPath = servicePath, user = DescribeUser(user) };
            });
        }

        private static object WebserverUserSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string userName,
            string password,
            string permissions,
            string newName,
            bool? active)
        {
            if (string.IsNullOrWhiteSpace(password) && string.IsNullOrWhiteSpace(permissions) && string.IsNullOrWhiteSpace(newName) && active == null)
            {
                throw new ArgumentException("Provide password, permissions, newName and/or active.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set web server user", () =>
            {
                var user = RequireUser(WebserverUsersOf(owner, ownerPath, out var servicePath, out var fixedUsers), userName);
                if (!fixedUsers && (active != null || !string.IsNullOrWhiteSpace(newName)))
                {
                    throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "newName and active exist only for the fixed web server users of SIWAREX modules.",
                        "Delete the CPU user and create it again: TiaProjectSecurity(webserverUserDelete), TiaProjectSecurity(webserverUserCreate).");
                }

                if (active.HasValue)
                {
                    WriteFeatureProperty(user, "Active", active.Value);
                }

                if (!string.IsNullOrWhiteSpace(newName))
                {
                    WriteFeatureProperty(user, "UserName", newName.Trim());
                }

                if (!string.IsNullOrWhiteSpace(permissions))
                {
                    var prop = user.GetType().GetProperty("Permissions", BindingFlags.Instance | BindingFlags.Public);
                    WriteFeatureProperty(user, "Permissions", ParseEnumValue(prop.PropertyType, permissions));
                }

                if (!string.IsNullOrWhiteSpace(password))
                {
                    InvokeFeature(user, "SetPassword", ToFeatureSecureString(password));
                }

                return new { updated = true, device = deviceKey, deviceItemPath = servicePath, passwordChanged = !string.IsNullOrWhiteSpace(password), user = DescribeUser(user) };
            });
        }

        private static object UserDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, string userName, bool webserver)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Delete user", () =>
            {
                var user = RequireUser(UserComposition(owner, ownerPath, webserver, out var servicePath), userName);
                InvokeFeature(user, "Delete");
                return new { deleted = true, device = deviceKey, deviceItemPath = servicePath, userName };
            });
        }

        private static object OpcUaUserList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var users = UserComposition(owner, ownerPath, webserver: false, out var servicePath) as IEnumerable;
            var items = users == null
                ? Array.Empty<object>()
                : AsEnumerable(users).Cast<object>().Select(u => (object)new { userName = TiaOpennessProjectOperations.GetStringProperty(u, "UserName") }).ToArray();
            return new { device = deviceKey, deviceItemPath = servicePath, count = items.Length, items };
        }

        private static object OpcUaUserCreate(object portal, Type portalType, string projectKey, string deviceKey, string dip, string userName, string password)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Create OPC UA user", () =>
            {
                var users = UserComposition(owner, ownerPath, webserver: false, out var servicePath);
                InvokeFeature(users, "Create", userName, ToFeatureSecureString(password));
                return new { created = true, device = deviceKey, deviceItemPath = servicePath, userName };
            });
        }

        private static object OpcUaUserSetPassword(object portal, Type portalType, string projectKey, string deviceKey, string dip, string userName, string password)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set OPC UA user password", () =>
            {
                var user = RequireUser(UserComposition(owner, ownerPath, webserver: false, out var servicePath), userName);
                InvokeFeature(user, "SetPassword", ToFeatureSecureString(password));
                return new { updated = true, device = deviceKey, deviceItemPath = servicePath, userName };
            });
        }

        // ----- Syslog ----------------------------------------------------------------------------------------------

        private static object DescribeSyslog(object service, string servicePath, string deviceKey)
        {
            var servers = new List<object>();
            if (GetPropertyValue(service, "SysLogServerConfiguration") is IEnumerable list)
            {
                foreach (var s in AsEnumerable(list))
                {
                    servers.Add(new
                    {
                        serverAddress = TiaOpennessProjectOperations.GetStringProperty(s, "SysLogServerAddress"),
                        serverPort = GetPropertyValue(s, "SysLogServerPort")
                    });
                }
            }

            return new
            {
                device = deviceKey,
                deviceItemPath = servicePath,
                enabled = GetPropertyValue(service, "EnableSystemLogging"),
                transportProtocol = GetPropertyValue(service, "TransportProtocol")?.ToString(),
                servers = servers.ToArray()
            };
        }

        private static object SyslogGet(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var service = RequireServiceNearby(owner, ownerPath, "SysLogConfigurationManager", out var servicePath);
            return DescribeSyslog(service, servicePath, deviceKey);
        }

        private static object SyslogSet(object portal, Type portalType, string projectKey, string deviceKey, string dip, string enabled, string transportProtocol)
        {
            if (string.IsNullOrWhiteSpace(enabled) && string.IsNullOrWhiteSpace(transportProtocol))
            {
                throw new ArgumentException("Provide enabled and/or transportProtocol.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set Syslog configuration", () =>
            {
                var service = RequireServiceNearby(owner, ownerPath, "SysLogConfigurationManager", out var servicePath);
                if (!string.IsNullOrWhiteSpace(enabled))
                {
                    if (!bool.TryParse(enabled.Trim(), out var on))
                    {
                        throw new ArgumentException("enabled must be true or false.");
                    }

                    service.GetType().GetProperty("EnableSystemLogging").SetValue(service, on, null);
                }

                if (!string.IsNullOrWhiteSpace(transportProtocol))
                {
                    var prop = service.GetType().GetProperty("TransportProtocol");
                    prop.SetValue(service, ParseEnumValue(prop.PropertyType, transportProtocol), null);
                }

                return DescribeSyslog(service, servicePath, deviceKey);
            });
        }

        private static object SyslogServerCreate(object portal, Type portalType, string projectKey, string deviceKey, string dip, string address, int port)
        {
            if (port < 0 || port > ushort.MaxValue)
            {
                throw new ArgumentException("serverPort must be 0..65535.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Create Syslog server", () =>
            {
                var service = RequireServiceNearby(owner, ownerPath, "SysLogConfigurationManager", out var servicePath);
                InvokeFeature(GetPropertyValue(service, "SysLogServerConfiguration"), "Create", address, (ushort)port);
                return DescribeSyslog(service, servicePath, deviceKey);
            });
        }

        private static object SyslogServerDelete(object portal, Type portalType, string projectKey, string deviceKey, string dip, string address)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Delete Syslog server", () =>
            {
                var service = RequireServiceNearby(owner, ownerPath, "SysLogConfigurationManager", out var servicePath);
                var servers = GetPropertyValue(service, "SysLogServerConfiguration");
                if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(servers, "Find", out var server, out _, address) || server == null)
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "Syslog server '" + address + "' not found.", "TiaProjectSecurity(syslogGet) lists the servers.");
                }

                InvokeFeature(server, "Delete");
                return DescribeSyslog(service, servicePath, deviceKey);
            });
        }

        // ----- CPU protection level and display password -----------------------------------------------------------

        /// <summary>
        /// PlcAccessLevelProvider of the CPU. CPU firmware V4.x has no protection levels any more (UMAC users and roles
        /// replace them), so a missing service is reported with the UMAC tools instead of a generic "not available".
        /// </summary>
        private static object RequireAccessLevelProvider(object owner, string ownerPath, out string servicePath)
        {
            try
            {
                return RequireServiceNearby(owner, ownerPath, "PlcAccessLevelProvider", out servicePath);
            }
            catch (TiaMcpException ex) when (ex.Code == McpErrorCodes.OperationNotSupported)
            {
                var typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(owner, "TypeIdentifier") ?? string.Empty;
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "The CPU '" + (string.IsNullOrEmpty(ownerPath) ? "(station)" : ownerPath) + "' has no protection levels"
                    + (typeIdentifier.Length == 0 ? string.Empty : " (" + typeIdentifier + ")")
                    + ". On S7-1500 firmware V4.x access protection is configured with user management (UMAC) instead.",
                    "Use TiaUmacUser(usersList), TiaUmacUser(userAdd) and TiaUmacUser(userRoleAssign) (e.g. role PLCFAdministrator "
                    + "for Full access including fail-safe); see tia-mcp://docs/umac. For older firmware pass the CPU as deviceItemPath.",
                    ex);
            }
        }


        /// <summary>
        /// PlcProtectionAccessLevel of the CPU item, or null when the CPU has no protection levels (firmware with UMAC).
        /// </summary>
        internal static string TryReadAccessLevel(object cpuItem)
        {
            object provider;
            try
            {
                provider = RequireServiceNearby(cpuItem, string.Empty, "PlcAccessLevelProvider", out _);
            }
            catch (TiaMcpException ex) when (ex.Code == McpErrorCodes.OperationNotSupported)
            {
                return null;
            }

            return provider?.GetType().GetProperty("PlcProtectionAccessLevel")?.GetValue(provider, null)?.ToString();
        }

        private static object AccessLevelGet(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var provider = RequireAccessLevelProvider(owner, ownerPath, out var servicePath);
            var levelProp = provider.GetType().GetProperty("PlcProtectionAccessLevel");
            return new
            {
                device = deviceKey,
                deviceItemPath = servicePath,
                accessLevel = levelProp?.GetValue(provider, null)?.ToString(),
                allowedLevels = levelProp == null
                    ? Array.Empty<string>()
                    : Enum.GetNames(levelProp.PropertyType).Where(n => !IsReservedAccessLevel(n)).ToArray()
            };
        }

        /// <summary>
        /// PlcProtectionAccessLevel.None exists only for enum initialization; the V21 manual says it must not be set by the
        /// Openness user, so it is neither listed nor accepted.
        /// </summary>
        internal static bool IsReservedAccessLevel(string levelName)
        {
            return string.Equals((levelName ?? string.Empty).Trim(), "None", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// How strict a PlcProtectionAccessLevel is (0 = no protection, 4 = no access); -1 for unknown names.
        /// </summary>
        internal static int AccessLevelStrictness(string levelName)
        {
            switch ((levelName ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "FULLACCESSINCLUDINGFAILSAFE":
                    return 0;
                case "FULLACCESS":
                    return 1;
                case "READACCESS":
                    return 2;
                case "HMIACCESS":
                    return 3;
                case "NOACCESS":
                    return 4;
                default:
                    return -1;
            }
        }

        /// <summary>
        /// V21: passwords can only be set or reset for levels higher than the configured access level. A stricter target
        /// level is therefore set before the passwords, a looser one after them (the resets of the looser level's passwords
        /// still run while the stricter level is active).
        /// </summary>
        internal static bool ShouldSetAccessLevelBeforePasswords(string currentLevel, string targetLevel)
        {
            var current = AccessLevelStrictness(currentLevel);
            var target = AccessLevelStrictness(targetLevel);
            return current >= 0 && target >= 0 && target > current;
        }

        private static void SetAccessLevelPassword(object provider, object level, string password)
        {
            try
            {
                InvokeFeature(provider, "SetPassword", level, ToFeatureSecureString(password));
            }
            catch (TiaMcpException ex)
            {
                throw new TiaMcpException(ex.Code, ex.Message,
                    "TIA Portal gives no reason here; the usual one is a password that breaks the password policy of the project (length, "
                    + "digits, special characters): TiaProjectSecurity(passwordPolicyGet) shows the rules.");
            }
        }

        private static object AccessLevelSet(object portal, Type portalType, string projectKey, string deviceKey, string dip, string accessLevel, string passwordsJson)
        {
            var passwords = ParseJsonObjectArg(passwordsJson, "passwordsJson");
            if (string.IsNullOrWhiteSpace(accessLevel) && (passwords == null || passwords.Count == 0))
            {
                throw new ArgumentException("Provide accessLevel and/or passwordsJson.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set CPU protection level", () =>
            {
                var provider = RequireAccessLevelProvider(owner, ownerPath, out var servicePath);
                var levelProp = provider.GetType().GetProperty("PlcProtectionAccessLevel");
                if (levelProp == null)
                {
                    throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PlcAccessLevelProvider has no PlcProtectionAccessLevel property.");
                }

                object targetLevel = null;
                if (!string.IsNullOrWhiteSpace(accessLevel))
                {
                    if (IsReservedAccessLevel(accessLevel))
                    {
                        throw new ArgumentException("accessLevel 'None' is reserved for enum initialization and must not be set; use FullAccess, ReadAccess, HMIAccess, NoAccess or FullAccessIncludingFailsafe.");
                    }

                    targetLevel = ParseEnumValue(levelProp.PropertyType, accessLevel);
                }

                var previousLevel = levelProp.GetValue(provider, null)?.ToString();
                var levelFirst = targetLevel != null && ShouldSetAccessLevelBeforePasswords(previousLevel, targetLevel.ToString());
                if (levelFirst)
                {
                    levelProp.SetValue(provider, targetLevel, null);
                }

                var results = new List<object>();
                if (passwords != null)
                {
                    foreach (var pair in passwords)
                    {
                        if (IsReservedAccessLevel(pair.Key))
                        {
                            throw new ArgumentException("passwordsJson: level 'None' has no password; use FullAccess, ReadAccess or HMIAccess.");
                        }

                        var level = ParseEnumValue(levelProp.PropertyType, pair.Key);
                        var pw = pair.Value?.ToString();
                        if (string.IsNullOrEmpty(pw))
                        {
                            InvokeFeature(provider, "ResetPassword", level);
                            results.Add(new { level = level.ToString(), action = "reset" });
                        }
                        else
                        {
                            SetAccessLevelPassword(provider, level, pw);
                            results.Add(new { level = level.ToString(), action = "set" });
                        }
                    }
                }

                if (targetLevel != null && !levelFirst)
                {
                    levelProp.SetValue(provider, targetLevel, null);
                }

                return new
                {
                    device = deviceKey,
                    deviceItemPath = servicePath,
                    previousAccessLevel = previousLevel,
                    accessLevel = levelProp.GetValue(provider, null)?.ToString(),
                    levelSetBeforePasswords = targetLevel == null ? (bool?)null : levelFirst,
                    passwordResults = results.ToArray()
                };
            });
        }

        private const int DisplayPasswordMaxLength = 8;

        private static object DisplayPasswordSet(object portal, Type portalType, string projectKey, string deviceKey, string dip, string password)
        {
            // Both limits checked before TIA is called (live test: a model needed three calls to learn them).
            if (password.Length > DisplayPasswordMaxLength || !System.Text.RegularExpressions.Regex.IsMatch(password, "^[A-Za-z0-9]+$"))
            {
                throw new ArgumentException(
                    "The CPU display password needs 1 to " + DisplayPasswordMaxLength + " letters or digits; special characters "
                    + "are rejected by TIA Portal.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set display password", () =>
            {
                var protection = RequireServiceNearby(owner, ownerPath, "DisplayProtection", out var servicePath);

                // SetPassword throws "authentication is disabled" until the display item's DisplayProtection attribute is on.
                var display = GetPropertyValue(protection, "OwnedBy");
                var protectionEnabled = false;
                if (display != null
                    && TiaOpennessProjectOperations.TryInvokeAnyCatching(display, "GetAttribute", out var current, out _, "DisplayProtection")
                    && current is bool on
                    && !on)
                {
                    InvokeFeature(display, "SetAttribute", "DisplayProtection", true);
                    protectionEnabled = true;
                }

                InvokeFeature(protection, "SetPassword", ToFeatureSecureString(password));
                return new { updated = true, device = deviceKey, deviceItemPath = servicePath, displayProtectionEnabled = protectionEnabled };
            });
        }
    }
}
