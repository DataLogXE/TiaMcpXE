// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Openness V21 I/O services that link hardware to PLC software: process image partition to OB assignment
    /// (<c>ProcessImageProvider</c> on an Address) and the PLC tags linked to an I/O channel (<c>PlcTagProvider</c> on a Channel).
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private static object ProcessImageAssign(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            string ioType,
            int? addressIndex,
            string plcDevice,
            string plcDeviceItemPath,
            string obName,
            int? processImage)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            var address = SelectAddress(owner, ownerPath, ioType, addressIndex, out var selectedIndex);

            // V21 help "Accessing attributes of an address object" calls AssignProcessImageToOrganizationBlock on the Address;
            // older builds expose it through the ProcessImageProvider service only.
            var assignTarget = address.GetType().GetMethod("AssignProcessImageToOrganizationBlock") != null
                ? address
                : FindRegisteredService(address, "ProcessImageProvider")
                    ?? throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "The address of '" + ownerPath + "' offers no ProcessImageProvider; only addresses in a process image partition can be assigned.");

            // obName null removes the assignment (AssignProcessImageToOrganizationBlock(null), args.remove).
            object ob = null;
            if (obName != null)
            {
                var cpu = ResolveFeatureOwner(portal, portalType, projectKey, plcDevice, plcDeviceItemPath, out _, out var cpuPath);
                var software = RequirePlcSoftwareOf(cpu, cpuPath);
                ob = FindInPlcGroupTree(GetPropertyValue(software, "BlockGroup"), "Blocks", obName)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Block not found in PLC '" + cpuPath + "': " + obName + ".", "TiaPlcSoftware(list, block) shows the OBs.");
                if (!string.Equals(ob.GetType().Name, "OB", StringComparison.Ordinal))
                {
                    throw new ArgumentException("'" + obName + "' is a " + ob.GetType().Name + ", not an organization block.");
                }
            }

            return RunFeatureWrite(portal, project, ob == null ? "Remove process image OB assignment" : "Assign process image to OB", () =>
            {
                if (processImage.HasValue)
                {
                    InvokeFeature(address, "SetAttribute", "ProcessImage", processImage.Value);
                }

                InvokeFeature(assignTarget, "AssignProcessImageToOrganizationBlock", ob);
                return new
                {
                    assigned = ob != null,
                    deviceItemPath = ownerPath,
                    addressIndex = selectedIndex,
                    ioType = GetPropertyValue(address, "IoType")?.ToString(),
                    startAddress = GetPropertyValue(address, "StartAddress"),
                    processImage = TryReadAttribute(address, "ProcessImage"),
                    organizationBlock = obName
                };
            });
        }

        private static object ChannelTagsGet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            int? channelNumber,
            string channelType,
            string ioType)
        {
            var module = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var modulePath);
            var owner = ResolveChannelOwner(module, modulePath, out var ownerPath);
            var rows = new List<object>();
            foreach (var channel in FilterChannels(ReadChannels(owner), channelNumber, channelType, ioType))
            {
                var number = GetPropertyValue(channel, "Number");
                var type = GetPropertyValue(channel, "Type")?.ToString();
                var io = GetPropertyValue(channel, "IoType")?.ToString();
                var provider = FindRegisteredService(channel, "PlcTagProvider");
                var tags = new List<object>();
                if (provider != null && InvokeFeature(provider, "GetLinkedTags") is IEnumerable linked)
                {
                    foreach (var tag in AsEnumerable(linked))
                    {
                        tags.Add(new
                        {
                            name = TiaOpennessProjectOperations.GetStringProperty(tag, "Name"),
                            tagTable = TiaOpennessProjectOperations.GetStringProperty(GetPropertyValue(tag, "Parent"), "Name"),
                            dataType = GetPropertyValue(tag, "DataTypeName")?.ToString(),
                            logicalAddress = GetPropertyValue(tag, "LogicalAddress")?.ToString()
                        });
                    }
                }

                rows.Add(new { number, type, ioType = io, linkedTagsSupported = provider != null, tags = tags.ToArray() });
            }

            return new
            {
                deviceItemPath = ownerPath,
                requestedDeviceItemPath = ReferenceEquals(owner, module) ? null : modulePath,
                count = rows.Count,
                items = rows.ToArray()
            };
        }

        /// <summary>
        /// Dynamic attributes of the matching channels of one module (Channel.GetAttributeInfos/GetAttribute), e.g. the
        /// measurement type and range of an AI channel or the operating mode of a TM Count channel.
        /// </summary>
        private static object ChannelGet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            int? channelNumber,
            string channelType,
            string ioType,
            string attributeNames)
        {
            var module = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var modulePath);
            var owner = ResolveChannelOwner(module, modulePath, out var ownerPath);
            var selected = PlcObjectSelection.ParseList(attributeNames);
            var rows = new List<object>();
            foreach (var channel in FilterChannels(ReadChannels(owner), channelNumber, channelType, ioType))
            {
                var attributes = CollectDeviceItemDynamicAttributes(channel, selected.Count > 0 ? selected : null);
                rows.Add(new
                {
                    number = GetPropertyValue(channel, "Number"),
                    type = GetPropertyValue(channel, "Type")?.ToString(),
                    ioType = GetPropertyValue(channel, "IoType")?.ToString(),
                    attributeCount = attributes.Count,
                    attributes
                });
            }

            return new
            {
                deviceItemPath = ownerPath,
                requestedDeviceItemPath = ReferenceEquals(owner, module) ? null : modulePath,
                count = rows.Count,
                items = rows.ToArray()
            };
        }

        /// <summary>Writes dynamic attributes of exactly one channel (SetAttribute, typed via GetAttributeInfos).</summary>
        private static object ChannelSet(
            object portal,
            Type portalType,
            string projectKey,
            string deviceKey,
            string dip,
            int channelNumber,
            string channelType,
            string ioType,
            string attributesJson)
        {
            JsonObject attributes;
            try
            {
                attributes = JsonNode.Parse(attributesJson) as JsonObject;
            }
            catch (Exception ex)
            {
                throw new ArgumentException("attributesJson is not valid JSON: " + ex.Message, ex);
            }

            if (attributes == null || attributes.Count == 0)
            {
                throw new ArgumentException("attributesJson must be a non-empty JSON object of attribute names (from channelGet) and values.");
            }

            var module = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var modulePath);
            var owner = ResolveChannelOwner(module, modulePath, out var ownerPath);
            var matches = FilterChannels(ReadChannels(owner), channelNumber, channelType, ioType).ToList();
            if (matches.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "'" + ownerPath + "' has no channel " + channelNumber + (string.IsNullOrWhiteSpace(channelType) ? string.Empty : " of type " + channelType)
                    + (string.IsNullOrWhiteSpace(ioType) ? string.Empty : " (" + ioType + ")") + ".",
                    "TiaDeviceItem(channelList) lists the channels with number, type and ioType.");
            }

            if (matches.Count > 1)
            {
                throw new ArgumentException(
                    "Channel " + channelNumber + " of '" + ownerPath + "' is not unique ("
                    + string.Join(", ", matches.Select(c => GetPropertyValue(c, "Type") + " " + GetPropertyValue(c, "IoType")))
                    + "); pass channelType and ioType.");
            }

            var channel = matches[0];
            return RunFeatureWrite(portal, project, "Set channel attributes", () =>
            {
                var rejected = false;
                var results = ApplyDeviceItemAttributeWrites(channel, attributes, ref rejected);
                return new
                {
                    deviceItemPath = ownerPath,
                    number = GetPropertyValue(channel, "Number"),
                    type = GetPropertyValue(channel, "Type")?.ToString(),
                    ioType = GetPropertyValue(channel, "IoType")?.ToString(),
                    attributeResults = results,
                    summary = "Attributes ok/fail: " + results.Count(ResultRowIsOk) + "/" + results.Count(r => !ResultRowIsOk(r)) + "."
                };
            });
        }

        private static IEnumerable<object> FilterChannels(IEnumerable<object> channels, int? channelNumber, string channelType, string ioType)
        {
            foreach (var channel in channels)
            {
                if (channelNumber.HasValue && !Equals(Convert.ToInt32(GetPropertyValue(channel, "Number")), channelNumber.Value))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(channelType)
                    && !string.Equals(GetPropertyValue(channel, "Type")?.ToString(), channelType.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(ioType)
                    && !string.Equals(GetPropertyValue(channel, "IoType")?.ToString(), ioType.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return channel;
            }
        }

        private static List<object> ReadChannels(object item)
        {
            return (GetPropertyValue(item, "Channels") as IEnumerable)?.Cast<object>().Where(c => c != null).ToList() ?? new List<object>();
        }

        /// <summary>
        /// The DeviceItem that carries the channels: the module itself, or its only submodule with channels (live test pump,:
        /// the channels of an ET 200SP DI_16 sit on DI_16/DI_16). Several candidates or none fail with the paths.
        /// </summary>
        private static object ResolveChannelOwner(object module, string modulePath, out string ownerPath)
        {
            ownerPath = modulePath;
            if (ReadChannels(module).Count > 0)
            {
                return module;
            }

            var candidates = new List<(object Item, string Path)>();
            CollectChannelOwners(module, modulePath, 0, candidates);
            if (candidates.Count == 1)
            {
                ownerPath = candidates[0].Path;
                TiaMcpCallContext.AddNotice("'" + modulePath + "' has no channels itself; read them from its submodule '" + ownerPath + "'.");
                return candidates[0].Item;
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "'" + modulePath + "' has no I/O channels"
                + (candidates.Count == 0 ? "." : "; several submodules carry channels: " + string.Join(", ", candidates.Select(c => c.Path)) + "."),
                candidates.Count == 0
                    ? "TiaDeviceItem(channelList) shows the modules with channels."
                    : "Repeat the call with one of these paths as deviceItemPath.");
        }

        private static void CollectChannelOwners(object item, string path, int depth, List<(object Item, string Path)> candidates)
        {
            if (depth >= 4 || !(GetPropertyValue(item, "DeviceItems") is IEnumerable children))
            {
                return;
            }

            foreach (var child in AsEnumerable(children))
            {
                var childPath = path + "/" + TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                if (ReadChannels(child).Count > 0)
                {
                    candidates.Add((child, childPath));
                }
                else
                {
                    CollectChannelOwners(child, childPath, depth + 1, candidates);
                }
            }
        }

        /// <summary>
        /// Dynamic attributes of one Address of a DeviceItem (V21 "Accessing attributes of an address object": IsochronousMode,
        /// ProcessImage, InterruptObNumber, StartAddress).
        /// </summary>
        private static object AddressAttributesGet(
            object portal, Type portalType, string projectKey, string deviceKey, string dip, string ioType, int? addressIndex, string attributeNames)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var address = SelectAddress(owner, ownerPath, ioType, addressIndex, out var selectedIndex);
            var selected = PlcObjectSelection.ParseList(attributeNames);
            return new
            {
                deviceItemPath = ownerPath,
                addressIndex = selectedIndex,
                ioType = GetPropertyValue(address, "IoType")?.ToString(),
                startAddress = GetPropertyValue(address, "StartAddress"),
                attributes = CollectDeviceItemDynamicAttributes(address, selected.Count > 0 ? selected : null)
            };
        }

        private static object AddressAttributesSet(
            object portal, Type portalType, string projectKey, string deviceKey, string dip, string ioType, int? addressIndex, string attributesJson)
        {
            JsonObject attributes;
            try
            {
                attributes = JsonNode.Parse(attributesJson) as JsonObject;
            }
            catch (Exception ex)
            {
                throw new ArgumentException("attributesJson is not valid JSON: " + ex.Message, ex);
            }

            if (attributes == null || attributes.Count == 0)
            {
                throw new ArgumentException("attributesJson must be a non-empty JSON object, e.g. {\"IsochronousMode\":true}.");
            }

            if (attributes.ContainsKey("StartAddress"))
            {
                throw new ArgumentException("StartAddress is set with TiaDeviceItem(addressSetStart), which checks overlaps; remove it from attributesJson.");
            }

            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            var address = SelectAddress(owner, ownerPath, ioType, addressIndex, out var selectedIndex);
            return RunFeatureWrite(portal, project, "Set address attributes", () =>
            {
                var rejected = false;
                var results = ApplyDeviceItemAttributeWrites(address, attributes, ref rejected);
                return new
                {
                    deviceItemPath = ownerPath,
                    addressIndex = selectedIndex,
                    ioType = GetPropertyValue(address, "IoType")?.ToString(),
                    attributeResults = results,
                    summary = "Attributes ok/fail: " + results.Count(ResultRowIsOk) + "/" + results.Count(r => !ResultRowIsOk(r)) + "."
                };
            });
        }

        /// <summary>One Address row of a DeviceItem: filtered by ioType, then addressIndex or the only remaining row.</summary>
        private static object SelectAddress(object owner, string ownerPath, string ioType, int? addressIndex, out int selectedIndex)
        {
            var rows = (GetPropertyValue(owner, "Addresses") as IEnumerable)?.Cast<object>()
                .Where(a => string.IsNullOrWhiteSpace(ioType)
                    || string.Equals(GetPropertyValue(a, "IoType")?.ToString(), ioType.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList() ?? new List<object>();
            if (rows.Count == 0)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "'" + ownerPath + "' carries no matching I/O address.", "TiaDeviceItem(addressList) shows which submodules carry addresses.");
            }

            if (addressIndex.HasValue)
            {
                if (addressIndex.Value < 0 || addressIndex.Value >= rows.Count)
                {
                    throw new ArgumentException("addressIndex " + addressIndex.Value + " is out of range; " + rows.Count + " matching address rows.");
                }

                selectedIndex = addressIndex.Value;
                return rows[selectedIndex];
            }

            if (rows.Count > 1)
            {
                throw new ArgumentException(
                    "'" + ownerPath + "' has " + rows.Count + " address rows (" + string.Join(", ", rows.Select(a => GetPropertyValue(a, "IoType") + " " + GetPropertyValue(a, "StartAddress")))
                    + "); pass ioType or addressIndex.");
            }

            selectedIndex = 0;
            return rows[0];
        }

        private static object TryReadAttribute(object o, string attribute)
        {
            return TiaOpennessProjectOperations.TryInvokeAnyCatching(o, "GetAttribute", out var value, out _, attribute) ? value : null;
        }
    }
}
