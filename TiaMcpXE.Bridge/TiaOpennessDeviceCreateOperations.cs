// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Device creation logic for <see cref="TiaOpennessDeviceOperations"/>: resolves a hardware type
    /// (catalog, clone, full type identifier) and tries the Openness create overloads
    /// (<c>CreateWithItem</c>, <c>Create</c>, <c>CreateDevice</c>) on the right Devices composition.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        public static object CreateDevice(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceTypeCatalog,
            string deviceTypeName,
            string newDeviceName,
            string parentGroupPath,
            string cloneTypeFromDevice,
            string deviceItemName)
        {
            if (string.IsNullOrWhiteSpace(newDeviceName))
            {
                throw new ArgumentException("args.name (or deviceName) is required.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            // V21 creates stations from a type identifier string (DeviceComposition.CreateWithItem(string, string, string));
            // HardwareCatalog.Find returns CatalogEntry lists whose TypeIdentifier is that string, so deviceTypeCatalog is
            // no longer needed to look a type up.
            _ = deviceTypeCatalog;
            string effectiveTypeName;
            var findHint = string.Empty;
            if (!string.IsNullOrWhiteSpace(cloneTypeFromDevice)
                && TryResolveCloneHeadTypeIdentifier(project, cloneTypeFromDevice.Trim(), out var cloneTypeId, out var cloneHint))
            {
                // Device.TypeIdentifier is a station type (System:Device.S71500) that CreateWithItem rejects; the head
                // module's OrderNumber:…/V… identifier creates the same station type.
                effectiveTypeName = PrepareDeviceTypeNameForCreate(cloneTypeId, out _);
                findHint = cloneHint;
            }
            else if (!string.IsNullOrWhiteSpace(cloneTypeFromDevice))
            {
                effectiveTypeName = TryResolveTypeIdentifierFromExistingDevice(
                    project,
                    tiaPortalInstance,
                    cloneTypeFromDevice.Trim(),
                    out findHint);
                if (effectiveTypeName == null)
                {
                    throw new InvalidOperationException("Could not get device type from existing device. " + findHint);
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(deviceTypeName))
                {
                    throw new ArgumentException("args.deviceType (or typeIdentifier, or orderNumber + firmwareVersion) is required unless cloneTypeFromDevice is set.");
                }

                effectiveTypeName = PrepareDeviceTypeNameForCreate(deviceTypeName, out var useDirectTypeId);
                if (useDirectTypeId)
                {
                    findHint = "full hardware type id after normalization (no HardwareCatalog.Find).";
                }
                else
                {
                    var resolved = ResolveCatalogTypeIdentifier(tiaPortalInstance, effectiveTypeName, null, null, out var catalogFindHint);
                    if (resolved == null)
                    {
                        throw new InvalidOperationException(
                            "HardwareCatalog.Find could not resolve '" + effectiveTypeName + "' to one creatable type. " + catalogFindHint
                            + " For reliable creation, use the full TIA type string from TiaDevice(typeSearch) in deviceType, e.g. OrderNumber:6ES7515-2AM01-0AB0/V2.8, or use cloneTypeFromDevice to copy an existing device type.");
                    }

                    effectiveTypeName = resolved;
                    findHint = "HardwareCatalog: " + catalogFindHint;
                }
            }

            // Refuse before Openness; CreateWithItem without an item name ended TIA Portal.
            if (HardwareTypeIdentifier.IsUnifiedPcRuntime(deviceTypeName) || HardwareTypeIdentifier.IsUnifiedPcRuntime(effectiveTypeName))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    HardwareTypeIdentifier.UnifiedPcRuntimeNotCreatable,
                    HardwareTypeIdentifier.UnifiedPcRuntimeWorkaround);
            }

            var devicesParent = ResolveDevicesCompositionForDeviceCreate(project, parentGroupPath, out var parentLabel);
            if (devicesParent == null)
            {
                throw new InvalidOperationException("Could not resolve a Devices collection for the target parent. parentGroup=" + (parentGroupPath ?? ""));
            }

            var typeIdForStringCreate = effectiveTypeName ?? string.Empty;

            // Like the "Device name" of the TIA "Add new device" dialog: the head DeviceItem (CPU, IM, HMI) gets the
            // device name, so the PLC software (which follows the CPU name) is not left as PLC_1.
            var deviceItem = string.IsNullOrWhiteSpace(deviceItemName)
                ? newDeviceName.Trim()
                : deviceItemName.Trim();

            // An HMI type copied from the catalog is tried first exactly as given (its order number may contain
            // a space, e.g. OrderNumber:6AV2 155-xxxxx-xxxx/21.0.1.0 for WinCC Unified PC RT) before the catalog lookup
            // below replaces it.
            object device = null;
            var createHint = string.Empty;
            var givenTypeId = deviceTypeName?.Trim();
            if (string.IsNullOrWhiteSpace(cloneTypeFromDevice)
                && !string.IsNullOrEmpty(givenTypeId)
                && givenTypeId.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase)
                && LooksLikeHmiOrPanelOrderType(givenTypeId)
                && TryCreateDeviceOnDevicesComposition(devicesParent, newDeviceName.Trim(), givenTypeId, deviceItem, out device, out createHint))
            {
                typeIdForStringCreate = givenTypeId;
            }

            // HMI firmware is often guessed: keep the given type when the catalog lists it, otherwise take the catalog's
            // entry for the same order number.
            if (device == null
                && LooksLikeHmiOrPanelOrderType(typeIdForStringCreate)
                && TryResolveTypeIdFromOrderString(
                    tiaPortalInstance,
                    typeIdForStringCreate,
                    typeIdForStringCreate,
                    null,
                    out var preTypeId,
                    out var preHint)
                && !string.Equals(preTypeId, typeIdForStringCreate, StringComparison.OrdinalIgnoreCase))
            {
                typeIdForStringCreate = preTypeId;
                findHint = preHint;
            }

            // Only HMI types fall back to another catalog firmware after a failed create; for every other type a
            // firmware the catalog does not offer stays an error, so firmwareTryList probing moves to its next candidate.
            if (device == null
                && !TryCreateDeviceOnDevicesComposition(
                    devicesParent,
                    newDeviceName.Trim(),
                    typeIdForStringCreate,
                    deviceItem,
                    out device,
                    out createHint)
                && LooksLikeHmiOrPanelOrderType(typeIdForStringCreate)
                && TryResolveTypeIdFromOrderString(
                    tiaPortalInstance,
                    typeIdForStringCreate,
                    null,
                    typeIdForStringCreate,
                    out var resolvedTypeId,
                    out var catalogHint))
            {
                findHint = string.IsNullOrEmpty(catalogHint) ? findHint : catalogHint;
                typeIdForStringCreate = resolvedTypeId;
                if (!TryCreateDeviceOnDevicesComposition(
                        devicesParent,
                        newDeviceName.Trim(),
                        typeIdForStringCreate,
                        deviceItem,
                        out device,
                        out createHint))
                {
                    ThrowDeviceCreateCompositionFailed(
                        createHint,
                        typeIdForStringCreate,
                        deviceItem,
                        newDeviceName.Trim());
                }
            }
            else if (device == null)
            {
                ThrowDeviceCreateCompositionFailed(
                    createHint,
                    typeIdForStringCreate,
                    deviceItem,
                    newDeviceName.Trim());
            }

            var nameNotes = EnforceCreatedDeviceNames(device, newDeviceName.Trim(), deviceItem);
            var names = DescribeStationNames(device, tiaPortalType.Assembly);
            var securityPrerequisites = DescribeCpuSecurityPrerequisites(
                tiaPortalType.Assembly, project, device, names.StationName ?? newDeviceName.Trim())
                ?? DescribeUnifiedPanelSecurityPrerequisites(
                    names.SoftwareKind,
                    typeIdForStringCreate,
                    tiaPortalType.Assembly.GetName().Version?.Major ?? 0,
                    names.StationName ?? newDeviceName.Trim());
            return new
            {
                created = true,
                parentPath = parentLabel,
                name = names.StationName ?? newDeviceName,
                headItemName = names.HeadItemName,
                softwareKind = names.SoftwareKind,
                softwareName = names.SoftwareName,
                nameNotes = nameNotes.Count == 0 ? null : nameNotes,
                typeFind = findHint,
                securityPrerequisites
            };
        }

        /// <summary>
        /// A new CPU with current firmware comes with "Protect confidential PLC configuration data" on without a password
        /// and without a UMAC user that has Full access, and does not compile until both are set (user test, CPU 1514SP
        /// FW V4.1). Returns missing/options for such a CPU, null for a station without CPU or with nothing missing.
        /// </summary>
        private static Dictionary<string, object> DescribeCpuSecurityPrerequisites(
            Assembly asm, object project, object device, string stationName)
        {
            PlcSecurityFacts facts;
            try
            {
                facts = TiaOpennessPlcSecurityProbe.ProbeStation(asm, project, device, stationName);
                if (facts != null)
                {
                    // A CPU that was just created has no protection level passwords yet.
                    facts.AccessLevelPasswordsUnset = true;
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                TiaMcpCallContext.AddNotice("CPU security settings of '" + stationName + "' not readable: " + ex.Message);
                return null;
            }

            var missing = PlcSecurityGuidancePlanner.Missing(facts);
            if (missing.Count == 0)
            {
                return null;
            }

            TiaMcpCallContext.AddNotice("The new CPU does not compile until its security settings are configured; see "
                + "securityPrerequisites (master secret, UMAC user with Full access, protection level password).");
            return McpGuidance.Build(
                missing,
                PlcSecurityGuidancePlanner.Options(facts),
                PlcSecurityGuidancePlanner.Context(facts),
                new[]
                {
                    "Ask the user which option of securityPrerequisites.options applies and run its operations before "
                    + "compiling, downloading or TiaNetwork(hmiConnectionIntegrate)."
                });
        }

        /// <summary>
        /// A WinCC Unified Comfort Panel (6AV2 128-...) in TIA Portal V21 does not compile until the user enters the secure
        /// transfer password in TIA (HMI device > Runtime settings); Openness V21 has no property for it. Reported at
        /// creation so an agent can ask the user early (live test: the blocker surfaced about 90 calls
        /// later at the first compile). Null for other devices and versions.
        /// </summary>
        internal static Dictionary<string, object> DescribeUnifiedPanelSecurityPrerequisites(
            string softwareKind, string typeIdentifier, int opennessMajorVersion, string stationName)
        {
            if (!string.Equals(softwareKind, "HmiSoftware", StringComparison.Ordinal)
                || opennessMajorVersion < 21
                || (typeIdentifier ?? string.Empty).Replace(" ", string.Empty).IndexOf("6AV2128", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return null;
            }

            TiaMcpCallContext.AddNotice("The new WinCC Unified panel does not compile until the user enters its transfer password "
                + "in TIA Portal; see securityPrerequisites.");
            return McpGuidance.Build(
                new[]
                {
                    "HMI '" + stationName + "': the secure transfer password (Runtime settings) is empty; TIA Portal V21 reports "
                    + "two compile errors (password security concept, confirmation) until it is set, and Openness V21 offers no "
                    + "property to set it."
                },
                new[]
                {
                    new McpGuidanceOption(
                        "userInTia",
                        "Ask the user to enter the password and its confirmation in TIA Portal (HMI device > Runtime settings; at "
                        + "least 8 characters with upper and lower case letters, a digit and a special character); everything else "
                        + "can be built meanwhile. See " + McpServerInstructions.HmiUnifiedRuntimeSettingsResourceUri + "."),
                    new McpGuidanceOption(
                        "testOnly",
                        "Lowers security: the panel is created again from a template whose encrypted transfer is switched off, so "
                        + "the transfer to the panel is unencrypted. Only for test projects, and only when the user agrees. Needs the "
                        + "template library (" + (File.Exists(DefaultUnifiedTemplateLibraryPath(opennessMajorVersion)) ? "found" : "not built yet")
                        + " at " + DefaultUnifiedTemplateLibraryPath(opennessMajorVersion) + "); run it before anything is built on the panel.",
                        new McpGuidanceCall("TiaDevice", "delete", McpGuidance.Args(("device", stationName))),
                        new McpGuidanceCall(
                            "TiaDevice",
                            "create",
                            McpGuidance.Args(("name", stationName), ("deviceType", typeIdentifier), ("transferTemplate", DefaultTemplateKeyword))))
                },
                new { device = stationName, typeIdentifier },
                new[] { "Tell the user now, so the password is set before the final TiaProject(compile)." });
        }

        /// <summary>
        /// <c>CreateWithItem</c> overloads differ in which name goes to the station and which to the head DeviceItem
        /// (an ET 200SP once came back as station PLC_1); set both explicitly after creation.
        /// </summary>
        private static List<string> EnforceCreatedDeviceNames(object device, string stationName, string headItemName)
        {
            var notes = new List<string>();
            var currentStation = TiaOpennessProjectOperations.GetStringProperty(device, "Name");
            if (!string.Equals(currentStation, stationName, StringComparison.Ordinal))
            {
                if (TiaOpennessProjectOperations.TryRenameEngineeringObject(device, stationName, out var err))
                {
                    notes.Add("Station renamed from '" + currentStation + "' to '" + stationName + "'.");
                }
                else
                {
                    notes.Add("Station keeps '" + currentStation + "': " + err);
                }
            }

            if (TryFindHeadDeviceItem(device, out var head, out _))
            {
                var currentHead = TiaOpennessProjectOperations.GetStringProperty(head, "Name");
                if (!string.Equals(currentHead, headItemName, StringComparison.Ordinal))
                {
                    if (TiaOpennessProjectOperations.TryRenameEngineeringObject(head, headItemName, out var err))
                    {
                        notes.Add("Head DeviceItem renamed from '" + currentHead + "' to '" + headItemName + "'.");
                    }
                    else
                    {
                        notes.Add("Head DeviceItem keeps '" + currentHead + "': " + err);
                    }
                }
            }

            // Unified HMI: the software follows its own runtime DeviceItem (HMI_RT_n), not the panel; name it alike too.
            if (TryFindSoftwareOwner(device, null, out var owner, out var software)
                && !ReferenceEquals(owner, head)
                && !string.Equals(TiaOpennessProjectOperations.GetStringProperty(software, "Name"), headItemName, StringComparison.Ordinal))
            {
                var currentOwner = TiaOpennessProjectOperations.GetStringProperty(owner, "Name");
                if (TiaOpennessProjectOperations.TryRenameEngineeringObject(owner, headItemName, out var err))
                {
                    notes.Add("Software DeviceItem renamed from '" + currentOwner + "' to '" + headItemName + "'.");
                }
                else
                {
                    notes.Add("Software keeps '" + currentOwner + "': " + err);
                }
            }

            return notes;
        }

        /// <summary>
        /// Head module type identifier (CPU, head module, else first versioned OrderNumber item) of an existing station,
        /// read from its top two DeviceItem levels.
        /// </summary>
        private static bool TryResolveCloneHeadTypeIdentifier(object project, string existingDeviceName, out string typeIdentifier, out string hint)
        {
            typeIdentifier = null;
            hint = string.Empty;
            if (!TryFindDeviceInProject(project, existingDeviceName, out var dev, out var findDev))
            {
                hint = findDev;
                return false;
            }

            var items = new List<KeyValuePair<string, string>>();
            void collect(object parent, int depth)
            {
                if (depth > 2 || !(GetPropertyValue(parent, "DeviceItems") is IEnumerable children))
                {
                    return;
                }

                foreach (var child in AsEnumerable(children))
                {
                    items.Add(new KeyValuePair<string, string>(
                        TiaOpennessProjectOperations.GetStringProperty(child, "TypeIdentifier"),
                        GetPropertyValue(child, "Classification")?.ToString()));
                    collect(child, depth + 1);
                }
            }

            collect(dev, 1);
            typeIdentifier = HardwareTypeIdentifier.SelectCloneHeadTypeIdentifier(items);
            if (typeIdentifier == null)
            {
                hint = "No versioned OrderNumber type identifier in the device tree of '" + existingDeviceName + "'.";
                return false;
            }

            hint = "cloned head module type " + typeIdentifier + " from device '" + existingDeviceName + "'.";
            return true;
        }

        /// <summary>
        /// Fallback of cloneTypeFromDevice when no head module carries a versioned type identifier: the OrderNumber
        /// attribute (dynamic in V21, head modules only) of the station tree, looked up with HardwareCatalog.Find; the
        /// item's FirmwareVersion is preferred when the catalog lists it.
        /// </summary>
        private static string TryResolveTypeIdentifierFromExistingDevice(
            object project,
            object tiaPortalInstance,
            string existingDeviceName,
            out string hint)
        {
            hint = string.Empty;
            if (!TryFindDeviceInProject(project, existingDeviceName, out var dev, out var findDev))
            {
                hint = findDev;
                return null;
            }

            if (!TryGetFirstOrderNumberInDeviceTree(dev, 0, out var order, out var firmware))
            {
                hint = "No versioned TypeIdentifier and no OrderNumber in the device tree of '" + existingDeviceName + "' to look up.";
                return null;
            }

            var compactOrder = order.Replace(" ", string.Empty).Replace("\t", string.Empty);
            var fw = (firmware ?? string.Empty).Trim();
            var preferred = fw.Length == 0
                ? null
                : "OrderNumber:" + compactOrder + "/" + (fw.StartsWith("V", StringComparison.OrdinalIgnoreCase) ? fw : "V" + fw);
            var typeId = ResolveCatalogTypeIdentifier(tiaPortalInstance, order, preferred, null, out var catalogHint);
            hint = "HardwareCatalog from OrderNumber " + order + " of device '" + existingDeviceName + "': " + catalogHint;
            return typeId;
        }

        private static bool LooksLikeHmiOrPanelOrderType(string typeIdOrMlfb)
        {
            if (string.IsNullOrWhiteSpace(typeIdOrMlfb))
            {
                return false;
            }

            if (typeIdOrMlfb.IndexOf("6AV2", StringComparison.OrdinalIgnoreCase) >= 0
                || typeIdOrMlfb.IndexOf("6AV6", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return typeIdOrMlfb.IndexOf("6AV1", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Resolves an <c>OrderNumber:…/V…</c> type id through <c>HardwareCatalog.Find</c> on its MLFB, then on the MLFB
        /// without its last segment: keeps <paramref name="preferred"/> when the catalog lists it and never returns
        /// <paramref name="exclude"/> (the type that just failed, e.g. after a wrong HMI firmware guess).
        /// </summary>
        private static bool TryResolveTypeIdFromOrderString(
            object tiaPortalInstance,
            string typeIdForStringCreate,
            string preferred,
            string exclude,
            out string resolvedTypeId,
            out string catalogHint)
        {
            resolvedTypeId = null;
            catalogHint = null;
            if (string.IsNullOrWhiteSpace(typeIdForStringCreate)
                || !typeIdForStringCreate.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var sub = typeIdForStringCreate.Substring("OrderNumber:".Length);
            var slash = sub.IndexOf('/');
            if (slash > 0)
            {
                sub = sub.Substring(0, slash);
            }

            sub = sub.Replace(" ", string.Empty).Replace("\t", string.Empty);
            if (string.IsNullOrEmpty(sub))
            {
                return false;
            }

            var candidates = new List<string> { sub };
            var li = sub.LastIndexOf('-');
            if (li > 0)
            {
                candidates.Add(sub.Substring(0, li));
            }

            var hints = new List<string>();
            foreach (var c in candidates)
            {
                var tid = ResolveCatalogTypeIdentifier(tiaPortalInstance, c, preferred, exclude, out var h);
                hints.Add(h);
                if (string.IsNullOrEmpty(tid))
                {
                    continue;
                }

                resolvedTypeId = tid;
                catalogHint = "HardwareCatalog from order number " + c + ": " + h;
                return true;
            }

            catalogHint = string.Join(" ", hints);
            return false;
        }

        /// <summary>First OrderNumber attribute in the tree (head modules only) with the same item's FirmwareVersion.</summary>
        private static bool TryGetFirstOrderNumberInDeviceTree(object node, int depth, out string orderNumber, out string firmwareVersion)
        {
            orderNumber = null;
            firmwareVersion = null;
            if (node == null || depth > 32)
            {
                return false;
            }

            var o = GetModeledOrAttributeString(node, "OrderNumber");
            if (!string.IsNullOrWhiteSpace(o))
            {
                orderNumber = o.Trim();
                firmwareVersion = GetModeledOrAttributeString(node, "FirmwareVersion");
                return true;
            }

            if (!(GetPropertyValue(node, "DeviceItems") is IEnumerable items))
            {
                return false;
            }

            foreach (var item in AsEnumerable(items))
            {
                if (item != null && TryGetFirstOrderNumberInDeviceTree(item, depth + 1, out orderNumber, out firmwareVersion))
                {
                    return true;
                }
            }

            return false;
        }

        private static object ResolveDevicesCompositionForDeviceCreate(
            object project,
            string parentGroupPath,
            out string parentLabel)
        {
            parentLabel = UnassignedPathLabel;
            if (string.IsNullOrWhiteSpace(parentGroupPath))
            {
                return GetPropertyValue(project, "Devices");
            }

            if (!TryFindDeviceUserGroupByPath(project, parentGroupPath.Trim(), out var g, out _))
            {
                return null;
            }

            parentLabel = parentGroupPath.Trim();
            return GetPropertyValue(g, "Devices");
        }

        /// <summary>
        /// Produces a stable string for <c>CreateWithItem</c> / catalog Find: normalizes <c>6ES7 …</c> order numbers, requires firmware where applicable.
        /// <paramref name="useDirectTypeId"/> is true when <c>CreateWithItem</c> with a type string (no <c>Find</c>) should be used.
        /// </summary>
        private static string PrepareDeviceTypeNameForCreate(string raw, out bool useDirectTypeId)
        {
            useDirectTypeId = false;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return raw;
            }

            var t = raw.Trim();
            if (t.StartsWith("GSD:", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("System:", StringComparison.OrdinalIgnoreCase))
            {
                useDirectTypeId = true;
                return t;
            }

            if (t.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                var sub = t.Substring("OrderNumber:".Length);
                if (sub.IndexOf('/') < 0 && sub.IndexOf("xxx", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // PC types (e.g. 6ES7647-8Bxxx-xxxx, an IPC227E) stand in the catalog without a firmware segment.
                    useDirectTypeId = true;
                    return t;
                }

                if (sub.IndexOf('/') < 0)
                {
                    throw new ArgumentException(
                        "A Siemens order-number type id must include the hardware-catalog firmware segment (e.g. /V2.8). "
                        + "In TIA, pick the device in the hardware catalog and use the same full type string, for example: OrderNumber:6ES7515-2AM01-0AB0/V2.8. "
                        + "You can also pass orderNumber and firmwareVersion together, or TiaDevice(typeSearch) with a short query to resolve one match.");
                }

                var sli = sub.IndexOf('/');
                var mlfbPart = sub.Substring(0, sli).Replace(" ", string.Empty).Replace("\t", string.Empty);
                useDirectTypeId = true;
                return "OrderNumber:" + mlfbPart + sub.Substring(sli);
            }

            if (t.Length >= 4 && t.StartsWith("6ES7", StringComparison.OrdinalIgnoreCase))
            {
                if (t.IndexOf('/') < 0)
                {
                    throw new ArgumentException(
                        "Bare order numbers require a catalog firmware part after the MLFB, e.g. 6ES7515-2AM01-0AB0/V2.8 or set deviceType to a full OrderNumber:…/V… string, or set orderNumber and firmwareVersion.");
                }

                var sli0 = t.IndexOf('/');
                var mlfb0 = t.Substring(0, sli0).Replace(" ", string.Empty).Replace("\t", string.Empty);
                useDirectTypeId = true;
                return "OrderNumber:" + mlfb0 + t.Substring(sli0);
            }

            return t;
        }

        private static void ThrowDeviceCreateCompositionFailed(
            string createHint,
            string typeIdForStringCreate,
            string deviceItem,
            string newName)
        {
            var extra = FormatDeviceCreateTroubleshootingHint(deviceItem, newName, createHint);
            var license = FindMissingLicenseMessage(createHint);
            if (license != null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "TIA Portal refused to create '" + typeIdForStringCreate + "': " + license,
                    LicenseMissingHint);
            }

            if (IsHintNoHardwareObjectInCatalog(createHint))
            {
                throw new DeviceCreateFailureException(
                    "No supported Create* method on Devices composition succeeded. " + createHint + extra,
                    "HARDWARE_TYPE_NOT_IN_CATALOG",
                    typeIdForStringCreate ?? string.Empty,
                    "Wrong or missing /V firmware segment, a different MLFB generation, or the device is not in the installed HSP. Use TiaDevice(typeSearch), paste the full OrderNumber:…/V… from the TIA catalog, or pass firmwareTryList (comma-separated) with orderNumber.");
            }

            throw new InvalidOperationException(
                "No supported Create* method on Devices composition succeeded. " + createHint + extra);
        }

        internal const string LicenseMissingHint =
            "The type identifier is valid, but TIA Portal needs the named license to configure it; activate it in the "
            + "Automation License Manager, then restart TIA Portal (it reads licenses at startup; TiaInstance(start) or the "
            + "user) and retry. Do not retry before that: the same call fails again.";

        /// <summary>
        /// Returns the Openness sentence reporting a missing license (e.g. "Necessary license 'WinCC Unified' is missing."),
        /// or null; such a failure must not be reported as an unknown catalog type.
        /// </summary>
        internal static string FindMissingLicenseMessage(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            var i = text.IndexOf("license", StringComparison.OrdinalIgnoreCase);
            if (i < 0 || text.IndexOf("missing", i, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return null;
            }

            var start = Math.Max(text.LastIndexOfAny(new[] { '\n', ']' }, i) + 1, 0);
            var end = text.IndexOf('.', i);
            var sentence = (end < 0 ? text.Substring(start) : text.Substring(start, end - start + 1)).Trim();
            return sentence.Length == 0 ? null : sentence;
        }

        private static bool IsHintNoHardwareObjectInCatalog(string createHint)
        {
            if (string.IsNullOrEmpty(createHint))
            {
                return false;
            }

            return createHint.IndexOf("No hardware object", StringComparison.Ordinal) >= 0
                || createHint.IndexOf("TypeIdentifer", StringComparison.Ordinal) >= 0;
        }

        private static string FormatDeviceCreateTroubleshootingHint(string deviceItem, string newDeviceName, string createHint)
        {
            var s = (createHint ?? string.Empty) + (newDeviceName ?? string.Empty);
            if (s.IndexOf("Invalid", StringComparison.Ordinal) >= 0
                && s.IndexOf("Name", StringComparison.Ordinal) >= 0
                && (s.IndexOf("PLC", StringComparison.Ordinal) >= 0
                    || (!string.IsNullOrEmpty(deviceItem) && s.IndexOf(deviceItem, StringComparison.Ordinal) >= 0)))
            {
                return " If the conflict involves device or PLC name: set a different `deviceItem` (e.g. PLC_2) for additional devices, and ensure `name` is unique, or remove the conflicting device in TIA.";
            }

            if (!string.IsNullOrEmpty(createHint) && createHint.IndexOf("No hardware object", StringComparison.Ordinal) >= 0)
            {
                return " Pick an OrderNumber:…/V… string that is installed in your TIA version (from the hardware catalog or TiaDevice(typeSearch)).";
            }

            return string.Empty;
        }

        private static IReadOnlyList<string> ExpandHmiTypeIdentifierStringCandidates(string typeId)
        {
            if (string.IsNullOrEmpty(typeId) || !LooksLikeHmiOrPanelOrderType(typeId)
                || !typeId.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                return new[] { typeId };
            }

            var list = new List<string> { typeId };
            if (typeId.IndexOf("/V", StringComparison.Ordinal) >= 0)
            {
                var noV = typeId.Replace("/V", "/");
                if (!list.Contains(noV))
                {
                    list.Add(noV);
                }
            }
            else
            {
                var li = typeId.LastIndexOf('/');
                if (li > 0 && li < typeId.Length - 1)
                {
                    var after = typeId.Substring(li + 1);
                    if (after.Length > 0
                        && char.IsDigit(after[0])
                        && !after.StartsWith("V", StringComparison.OrdinalIgnoreCase))
                    {
                        var withV = typeId.Substring(0, li + 1) + "V" + after;
                        if (!list.Contains(withV))
                        {
                            list.Add(withV);
                        }
                    }
                }
            }

            return list;
        }

        /// <summary>Both CreateWithItem argument orders usually fail with the same message; keep each message once.</summary>
        internal static void RemoveDuplicateAttempts(List<string> attempts)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            attempts.RemoveAll(a => !seen.Add(a ?? string.Empty));
        }

        private static bool TryCreateDeviceOnDevicesComposition(
            object devicesComposition,
            string newName,
            string typeIdentifierString,
            string deviceItemName,
            out object device,
            out string hint)
        {
            device = null;
            var attempts = new List<string>();
            if (devicesComposition == null)
            {
                hint = "null composition";
                return false;
            }

            if (!string.IsNullOrEmpty(typeIdentifierString) && !string.IsNullOrEmpty(deviceItemName))
            {
                foreach (var tid in ExpandHmiTypeIdentifierStringCandidates(typeIdentifierString))
                {
                    if (string.IsNullOrEmpty(tid))
                    {
                        continue;
                    }

                    string err;
                    if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                            devicesComposition,
                            "CreateWithItem",
                            out device,
                            out err,
                            tid,
                            deviceItemName,
                            newName)
                        && device != null)
                    {
                        hint = "CreateWithItem(typeId, deviceItemName, newDeviceName) ok; tried=" + tid + " " + string.Join("; ", attempts);
                        return true;
                    }

                    if (!string.IsNullOrEmpty(err))
                    {
                        attempts.Add("[" + tid + "] " + err);
                    }
                    else
                    {
                        attempts.Add("[" + tid + "] CreateWithItem(typeId, deviceItemName, newDeviceName) not applicable or no match");
                    }

                    if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                            devicesComposition,
                            "CreateWithItem",
                            out device,
                            out err,
                            tid,
                            newName,
                            deviceItemName)
                        && device != null)
                    {
                        hint = "CreateWithItem(typeId, newDeviceName, deviceItemName) ok; tried=" + tid + " " + string.Join("; ", attempts);
                        return true;
                    }

                    if (!string.IsNullOrEmpty(err))
                    {
                        attempts.Add("[" + tid + "] " + err);
                    }
                    else
                    {
                        attempts.Add("[" + tid + "] CreateWithItem(typeId, newDeviceName, deviceItemName) not applicable or no match");
                    }

                    if (!LooksLikeHmiOrPanelOrderType(tid))
                    {
                        continue;
                    }

                    if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                            devicesComposition,
                            "CreateWithItem",
                            out device,
                            out err,
                            tid,
                            newName)
                        && device != null)
                    {
                        hint = "CreateWithItem(typeId, newDeviceName) 2-arg (HMI) ok; tried=" + tid + " " + string.Join("; ", attempts);
                        return true;
                    }

                    if (!string.IsNullOrEmpty(err))
                    {
                        attempts.Add("[" + tid + "] " + err);
                    }
                    else
                    {
                        attempts.Add("[" + tid + "] CreateWithItem(typeId, newDeviceName) 2-arg not applicable or no match");
                    }

                    // No CreateWithItem(typeId, null, name) attempt: for WinCC Unified PC RT it ended TIA Portal V21
                    // ("disposed object TiaPortal", live).
                }

                RemoveDuplicateAttempts(attempts);
            }

            hint = attempts.Count == 0 ? "No type identifier or device item name to create from." : string.Join(" ", attempts);
            return false;
        }
    }
}
