// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Device and DeviceUserGroup tree access via TIA Openness (reflection). See system manual section 7.15
    /// (devices). Device creation lives in <c>TiaOpennessDeviceCreateOperations</c> partial; hardware
    /// catalog lookup in <c>TiaOpennessHardwareCatalogOperations</c> partial.
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        internal const string UnassignedPathLabel = "Unassigned devices";

        /// <summary>Path label for <c>Project.UngroupedDevicesGroup.Devices</c> (TIA: Ungrouped devices).</summary>
        internal const string UngroupedDevicesPathLabel = "Ungrouped devices";

        /// <summary><see cref="ListDevices"/> HMI when station <c>Device</c> Openness <c>TypeIdentifier</c> contains <c>OrderNumber:6AV2</c> (case-insensitive).</summary>
        private const string ClassificationHmi = "HMI";

        public static object ListDevices(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var items = new List<object>();
            var devicesAtProject = GetPropertyValue(project, "Devices") as IEnumerable;
            if (devicesAtProject != null)
            {
                foreach (var dev in AsEnumerable(devicesAtProject))
                {
                    if (dev == null)
                    {
                        continue;
                    }

                    items.Add(BuildDeviceEntry(dev, UnassignedPathLabel, project));
                }
            }

            if (TryGetUngroupedProjectDevicesEnumerable(project, out var ungrouped) && ungrouped != null)
            {
                foreach (var dev in AsEnumerable(ungrouped))
                {
                    if (dev == null)
                    {
                        continue;
                    }

                    items.Add(BuildDeviceEntry(dev, UngroupedDevicesPathLabel, project));
                }
            }

            var root = GetDeviceGroupsRoot(project, out _);
            if (root != null)
            {
                var topGroups = GetChildDeviceUserGroupsEnumerable(root, isCompositionRoot: true);
                if (topGroups != null)
                {
                    foreach (var g in AsEnumerable(topGroups))
                    {
                        if (g == null)
                        {
                            continue;
                        }

                        CollectDevicesUnderGroup(g, TiaOpennessProjectOperations.GetStringProperty(g, "Name") ?? "?", project, items);
                    }
                }
            }

            return new
            {
                count = items.Count,
                items,
                summary = items.Count == 0
                    ? "No devices in project (0)."
                    : "Devices (with parent path): " + items.Count
            };
        }

        /// <summary>Mandatory <c>Device</c> fields (7.15.1) plus <c>DeviceItem</c> tree; separate from <see cref="ListDevices"/>.</summary>
        public static object GetDeviceDetails(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            int? maxDepth)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device.get_details.");
            }

            var d = maxDepth is >= 0 and < 32 ? maxDepth.Value : 6;
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey + ". " + hint);
            }

            var asm = tiaPortalType.Assembly;
            var deviceItems = d == 0 ? new object[0] : ListTopLevelDeviceItemTrees(device, d, project);
            var names = DescribeStationNames(device, asm);
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? "?",
                headItemName = names.HeadItemName,
                softwareName = names.SoftwareName,
                softwareOwnerItemName = names.SoftwareOwnerItemName,
                typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(device, "TypeIdentifier"),
                typeName = GetModeledOrAttributeString(device, "TypeName"),
                isGsd = TryGetNullableBoolProperty(device, "IsGsd"),
                softwareKind = TryResolveDeviceSoftwareKind(device, asm),
                maxDepth = d,
                structureNote = deviceItems.Length > 1
                    ? "Openness lists the modules plugged in a rack as siblings of the rack or rail (Rack_0 / Rail_0 has childCount 0); "
                      + "positionNumber is the slot. Use deviceItemPath <module name> (e.g. DI_1) in TiaDeviceItem operations."
                    : null,
                serverModuleNotice = DescribeEt200SpServerModuleProblem(device),
                deviceItems
            };
        }

        /// <summary>
        /// One <c>DeviceItem</c>: Openness dynamic attributes via <c>GetAttributeInfos</c>/<c>GetAttribute</c> plus modeled scalar fields
        /// (may overlap attribute names — see MCP tool description). Bridge: <c>tia.project.device_item.get_details</c>.
        /// </summary>
        public static object GetDeviceItemDetails(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string attributeNames = null)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device_item.get_details.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.get_details.");
            }

            if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                    tiaPortalInstance,
                    tiaPortalType,
                    projectKey,
                    dk,
                    dip,
                    out var deviceItem,
                    out var resolveHint))
            {
                throw new InvalidOperationException("DeviceItem not found. " + resolveHint);
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var selected = PlcObjectSelection.ParseList(attributeNames);
            var attributeRows = CollectDeviceItemDynamicAttributes(deviceItem, selected.Count > 0 ? selected : null);
            var properties = BuildModeledDeviceItemPropertyBag(deviceItem, project);
            var summary =
                "DeviceItem dynamic attributes: "
                + attributeRows.Count
                + "; modeled properties bag attached (may duplicate attribute names).";

            return new
            {
                deviceKey = dk,
                deviceItemPath = dip,
                attributes = attributeRows,
                properties,
                summary
            };
        }

        /// <summary>
        /// Applies Openness <c>SetAttribute</c> plus a filtered set of CLR properties on one <c>DeviceItem</c>.
        /// Bridge: <c>tia.project.device_item.set_details</c>.
        /// </summary>
        public static object SetDeviceItemDetails(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string attributesJson,
            string propertiesJson)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device_item.set_details.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.set_details.");
            }

            JsonObject attrsRoot = null;
            JsonObject propsRoot = null;

            if (!string.IsNullOrWhiteSpace(attributesJson))
            {
                JsonNode parsedAttrs;
                try
                {
                    parsedAttrs = JsonNode.Parse(attributesJson);
                }
                catch (Exception ex)
                {
                    throw new ArgumentException("attributesJson is not valid JSON: " + ex.Message, ex);
                }

                if (parsedAttrs is not JsonObject ao)
                {
                    throw new ArgumentException("attributesJson must be a JSON object.");
                }

                attrsRoot = ao;
            }

            if (!string.IsNullOrWhiteSpace(propertiesJson))
            {
                JsonNode parsedProps;
                try
                {
                    parsedProps = JsonNode.Parse(propertiesJson);
                }
                catch (Exception ex)
                {
                    throw new ArgumentException("propertiesJson is not valid JSON: " + ex.Message, ex);
                }

                if (parsedProps is not JsonObject po)
                {
                    throw new ArgumentException("propertiesJson must be a JSON object.");
                }

                propsRoot = po;
            }

            if ((attrsRoot == null || attrsRoot.Count == 0) && (propsRoot == null || propsRoot.Count == 0))
            {
                throw new ArgumentException(
                    "Provide at least one non-empty JSON object in attributesJson or propertiesJson for tia.project.device_item.set_details.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "DeviceItem set_details",
                () =>
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance,
                            tiaPortalType,
                            projectKey,
                            dk,
                            dip,
                            out var deviceItem,
                            out var resolveHint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + resolveHint);
                    }

                    var rejected = false;
                    var attributeResults = ApplyDeviceItemAttributeWrites(deviceItem, attrsRoot, ref rejected);
                    var propertyResults = ApplyDeviceItemPropertyWrites(deviceItem, propsRoot, ref rejected);

                    var attrOk = attributeResults.Count(static x => ResultRowIsOk(x));
                    var attrFail = attributeResults.Count - attrOk;
                    var propOk = propertyResults.Count(static x => ResultRowIsOk(x));
                    var propFail = propertyResults.Count - propOk;

                    var summary =
                        "Attributes ok/fail: "
                        + attrOk
                        + "/"
                        + attrFail
                        + "; properties ok/fail: "
                        + propOk
                        + "/"
                        + propFail
                        + ".";

                    return new
                    {
                        deviceKey = dk,
                        deviceItemPath = dip,
                        attributeResults,
                        propertyResults,
                        summary
                    };
                });
        }

        internal static bool ResultRowIsOk(object row)
        {
            if (row == null)
            {
                return false;
            }

            foreach (var p in row.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(p.Name, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return p.GetValue(row, null) is true;
            }

            return false;
        }

        internal sealed class DeviceItemAttributeMeta
        {
            internal bool? Writable;
            internal Type ClrValueType;
        }

        /// <summary>
        /// Row error for writes skipped after TIA rejected an earlier one inside an open undo transaction: V21 refuses
        /// <c>CommitOnDispose</c> after such a failure and rolls back every change of the transaction, so further writes
        /// would only be discarded too (the transaction then reports the rollback with these rows).
        /// </summary>
        internal const string WriteSkippedAfterRejectedWrite =
            "not attempted: TIA rejected an earlier write of this call inside the undo transaction; after such a failure TIA Portal refuses the commit and rolls back all changes of the call";

        /// <summary>True when a TIA-rejected write inside the active undo transaction makes further writes pointless.</summary>
        private static bool WritesAreDiscarded(bool rejected)
        {
            return rejected && TiaOpennessExclusiveAccess.IsTransactionActive;
        }

        private static List<object> ApplyDeviceItemAttributeWrites(object deviceItem, JsonObject attrsRoot)
        {
            var rejected = false;
            return ApplyDeviceItemAttributeWrites(deviceItem, attrsRoot, ref rejected);
        }

        /// <summary>
        /// Writes attributes per row. Rows that fail checks before the call (not writable per GetAttributeInfos, value not
        /// convertible) do not touch TIA; after the first SetAttribute that TIA rejects, <paramref name="rejected"/> is set and
        /// the remaining rows are skipped while an undo transaction is active.
        /// </summary>
        internal static List<object> ApplyDeviceItemAttributeWrites(object deviceItem, JsonObject attrsRoot, ref bool rejected)
        {
            var results = new List<object>();
            if (deviceItem == null || attrsRoot == null || attrsRoot.Count == 0)
            {
                return results;
            }

            var metaByName = BuildDeviceItemAttributeMetaMap(deviceItem);

            foreach (var pair in attrsRoot)
            {
                var name = pair.Key;
                if (string.IsNullOrEmpty(name) || pair.Value is null)
                {
                    continue;
                }

                if (WritesAreDiscarded(rejected))
                {
                    results.Add(new { name, ok = false, value = (object)null, error = WriteSkippedAfterRejectedWrite });
                    continue;
                }

                metaByName.TryGetValue(name, out var meta);
                if (meta != null && meta.Writable == false)
                {
                    results.Add(
                        new
                        {
                            name,
                            ok = false,
                            value = (object)null,
                            error = "not writable (GetAttributeInfos.Writable is false)"
                        });
                    continue;
                }

                Type clrTarget = meta?.ClrValueType;
                if (clrTarget == null && string.Equals(name, "PotentialGroup", StringComparison.OrdinalIgnoreCase))
                {
                    clrTarget = TryResolvePotentialGroupEnumType(deviceItem) ?? typeof(ulong);
                }

                // Enum attributes (e.g. MediaRedundancyRole) reject strings; take the enum type from the current value.
                if (clrTarget == null
                    && TiaOpennessProjectOperations.TryInvokeAnyCatching(deviceItem, "GetAttribute", out var currentValue, out _, name)
                    && currentValue is Enum)
                {
                    clrTarget = currentValue.GetType();
                }

                object value;
                if (ModuleAttributes.Contains(name))
                {
                    var module = TiaOpennessJsonCoercion.JsonNodeToClrValue(pair.Value)?.ToString();
                    value = string.IsNullOrWhiteSpace(module) ? null : FindStationModule(deviceItem, module);
                    if (value == null && !string.IsNullOrWhiteSpace(module))
                    {
                        results.Add(new { name, ok = false, value = (object)module, error = "no module with this name or DeviceItem path in the station" });
                        continue;
                    }
                }
                else if (clrTarget != null)
                {
                    if (!TryCoerceJsonNodeToPropertyType(pair.Value, clrTarget, out value, out var coerceErr))
                    {
                        results.Add(new { name, ok = false, value = (object)null, error = coerceErr ?? "coercion failed" });
                        continue;
                    }
                }
                else
                {
                    value = TiaOpennessJsonCoercion.JsonNodeToClrValue(pair.Value);
                }

                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(deviceItem, "SetAttribute", out _, out var err, name, value))
                {
                    results.Add(new { name, ok = true, value = ModuleValueForJson(value), error = (string)null });
                }
                else
                {
                    rejected = rejected || !string.IsNullOrEmpty(err);
                    results.Add(
                        new
                        {
                            name,
                            ok = false,
                            value = ModuleValueForJson(value),
                            error = string.IsNullOrEmpty(err) ? "SetAttribute(string,object) failed" : err
                        });
                }
            }

            return results;
        }

        internal static Dictionary<string, DeviceItemAttributeMeta> BuildDeviceItemAttributeMetaMap(object deviceItem)
        {
            var map = new Dictionary<string, DeviceItemAttributeMeta>(StringComparer.OrdinalIgnoreCase);
            if (deviceItem == null)
            {
                return map;
            }

            var t = deviceItem.GetType();
            var infosM = t.GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (infosM == null)
            {
                return map;
            }

            object infosEnum;
            try
            {
                infosEnum = infosM.Invoke(deviceItem, null);
            }
            catch (TargetInvocationException)
            {
                return map;
            }

            if (infosEnum is not IEnumerable en)
            {
                return map;
            }

            foreach (var info in en)
            {
                if (info == null)
                {
                    continue;
                }

                var infoT = info.GetType();
                var nameProp = infoT.GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                var n = nameProp?.GetValue(info, null) as string;
                if (string.IsNullOrWhiteSpace(n))
                {
                    continue;
                }

                var writable = EngineeringAttributeAccess.IsWritable(info);

                map[n] = new DeviceItemAttributeMeta
                {
                    Writable = writable,
                    ClrValueType = TryExtractClrValueTypeFromOpennessAttributeInfo(info)
                };
            }

            return map;
        }

        private static bool IsReasonableOpennessAttributeClrType(Type clrType)
        {
            if (clrType == null)
            {
                return false;
            }

            var nt = Nullable.GetUnderlyingType(clrType) ?? clrType;
            return nt.IsEnum || nt.IsPrimitive || nt == typeof(decimal);
        }

        /// <summary>
        /// Siemens Openness <c>AttributeInfo</c> shapes vary by TIA version; probe public properties whose value is <see cref="Type"/>.
        /// </summary>
        private static Type TryExtractClrValueTypeFromOpennessAttributeInfo(object info)
        {
            if (info == null)
            {
                return null;
            }

            foreach (var propName in new[]
                     {
                         "ValueType",
                         "DataType",
                         "Type",
                         "ClrType",
                         "DotNetType",
                         "ManagedType"
                     })
            {
                var p = info.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                if (p == null || p.PropertyType != typeof(Type))
                {
                    continue;
                }

                if (p.GetValue(info, null) is Type clr && IsReasonableOpennessAttributeClrType(clr))
                {
                    return clr;
                }
            }

            // V21 EngineeringAttributeInfo exposes the value type as SupportedTypes (IEnumerable<Type>).
            return EngineeringAttributeAccess.SupportedTypes(info).FirstOrDefault(IsReasonableOpennessAttributeClrType);
        }

        private static Type TryResolvePotentialGroupEnumType(object deviceItem)
        {
            const string fullName = "Siemens.Engineering.HW.Features.PotentialGroup";
            var tried = new HashSet<Assembly>();

            Type ProbeAsm(Assembly asm)
            {
                if (asm == null || !tried.Add(asm))
                {
                    return null;
                }

                var rt = asm.GetType(fullName, false, false);
                return rt != null && rt.IsEnum ? rt : null;
            }

            var hit = ProbeAsm(deviceItem?.GetType()?.Assembly);
            if (hit != null)
            {
                return hit;
            }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var an = asm.GetName().Name ?? "";
                if (an.IndexOf("Siemens.Engineering", StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                hit = ProbeAsm(asm);
                if (hit != null)
                {
                    return hit;
                }
            }

            return null;
        }

        private static readonly HashSet<string> DeviceItemPropertyWriteDenylist =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "DeviceItems",
                "Items",
                "Parent",
                "Device",
                "Project",
                "EngineeringProject"
            };

        private static List<object> ApplyDeviceItemPropertyWrites(object deviceItem, JsonObject propsRoot)
        {
            var rejected = false;
            return ApplyDeviceItemPropertyWrites(deviceItem, propsRoot, ref rejected);
        }

        /// <summary>Writes modeled properties per row; same rejection rule as <see cref="ApplyDeviceItemAttributeWrites(object, JsonObject, ref bool)"/>.</summary>
        private static List<object> ApplyDeviceItemPropertyWrites(object deviceItem, JsonObject propsRoot, ref bool rejected)
        {
            var results = new List<object>();
            if (deviceItem == null || propsRoot == null || propsRoot.Count == 0)
            {
                return results;
            }

            foreach (var pair in propsRoot)
            {
                var propName = pair.Key;
                if (string.IsNullOrEmpty(propName) || pair.Value is null)
                {
                    continue;
                }

                if (WritesAreDiscarded(rejected))
                {
                    results.Add(new { name = propName, ok = false, value = (object)null, error = WriteSkippedAfterRejectedWrite });
                    continue;
                }

                if (DeviceItemPropertyWriteDenylist.Contains(propName))
                {
                    results.Add(
                        new
                        {
                            name = propName,
                            ok = false,
                            value = (object)null,
                            error = "property name blocked (navigation/composition)"
                        });
                    continue;
                }

                if (string.Equals(propName, "Name", StringComparison.OrdinalIgnoreCase))
                {
                    var nameStr = TiaOpennessJsonCoercion.JsonNodeToClrValue(pair.Value)?.ToString();
                    if (TiaOpennessProjectOperations.TryRenameEngineeringObject(deviceItem, nameStr, out var nameErr))
                    {
                        results.Add(new { name = propName, ok = true, value = (object)nameStr?.Trim(), error = (string)null });
                    }
                    else
                    {
                        rejected = true;
                        results.Add(new { name = propName, ok = false, value = (object)null, error = nameErr ?? "Set Name failed" });
                    }

                    continue;
                }

                var pi = deviceItem.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                if (pi == null)
                {
                    results.Add(new { name = propName, ok = false, value = (object)null, error = "property not found" });
                    continue;
                }

                if (!pi.CanWrite || pi.GetSetMethod(nonPublic: false) == null)
                {
                    results.Add(new { name = propName, ok = false, value = (object)null, error = "property has no public setter" });
                    continue;
                }

                if (!IsSupportedScalarSetterPropertyType(pi.PropertyType))
                {
                    results.Add(
                        new
                        {
                            name = propName,
                            ok = false,
                            value = (object)null,
                            error = "property type not supported for generic JSON write (use Openness attributes or a specialized tool)"
                        });
                    continue;
                }

                if (!TryCoerceJsonNodeToPropertyType(pair.Value, pi.PropertyType, out var coerced, out var coerceErr))
                {
                    results.Add(new { name = propName, ok = false, value = (object)null, error = coerceErr ?? "coercion failed" });
                    continue;
                }

                try
                {
                    pi.SetValue(deviceItem, coerced, null);
                    results.Add(new { name = propName, ok = true, value = coerced, error = (string)null });
                }
                catch (TargetInvocationException tex)
                {
                    rejected = true;
                    results.Add(
                        new
                        {
                            name = propName,
                            ok = false,
                            value = coerced,
                            error = tex.InnerException?.Message ?? tex.Message
                        });
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    results.Add(new { name = propName, ok = false, value = coerced, error = ex.Message });
                }
            }

            return results;
        }

        private static bool IsSupportedScalarSetterPropertyType(Type propertyType)
        {
            if (propertyType == null)
            {
                return false;
            }

            var t = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (t.IsEnum)
            {
                return true;
            }

            if (t == typeof(string))
            {
                return true;
            }

            if (t == typeof(decimal) || t == typeof(DateTime))
            {
                return true;
            }

            return t.IsPrimitive;
        }

        internal static bool TryCoerceJsonNodeToPropertyType(
            JsonNode node,
            Type propertyType,
            out object coerced,
            out string error)
        {
            coerced = null;
            error = null;
            if (propertyType == null)
            {
                error = "property type is null";
                return false;
            }

            var target = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            var raw = TiaOpennessJsonCoercion.JsonNodeToClrValue(node);

            if (raw == null && Nullable.GetUnderlyingType(propertyType) != null)
            {
                coerced = null;
                return true;
            }

            if (raw == null && !target.IsClass && Nullable.GetUnderlyingType(propertyType) == null)
            {
                error = "null is not valid for non-nullable value type";
                return false;
            }

            try
            {
                if (target.IsEnum)
                {
                    if (raw is string s)
                    {
                        coerced = Enum.Parse(target, s, true);
                        return true;
                    }

                    var ut = Enum.GetUnderlyingType(target);
                    var num = Convert.ChangeType(raw, ut, CultureInfo.InvariantCulture);
                    coerced = Enum.ToObject(target, num);
                    return true;
                }

                if (target == typeof(string))
                {
                    coerced = raw?.ToString();
                    return true;
                }

                if (target == typeof(DateTime))
                {
                    if (raw is DateTime dt)
                    {
                        coerced = dt;
                        return true;
                    }

                    var ds = raw.ToString();
                    if (DateTime.TryParse(ds, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                    {
                        coerced = parsed;
                        return true;
                    }

                    error = "invalid DateTime string";
                    return false;
                }

                coerced = Convert.ChangeType(raw, target, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                coerced = null;
                return false;
            }
        }

        /// <summary>
        /// Attributes whose GetAttribute ended the TIA Portal V21 process (SharedDeviceAssignmentTarget on the PROFINET
        /// interface of a GSD device that is on no IO system, reproduced live); they are listed but never read.
        /// </summary>
        private static readonly HashSet<string> CrashingAttributes = new HashSet<string>(StringComparer.Ordinal)
        {
            "SharedDeviceAssignmentTarget"
        };

        private const string CrashingAttributeNote =
            "not read: GetAttribute of this attribute ended TIA Portal V21 (shared-device target of an interface on no IO system); "
            + "check the shared-device assignment in TIA Portal";

        /// <param name="onlyNames">When set, only these attributes are read (others are not touched), in this order.</param>
        internal static List<object> CollectDeviceItemDynamicAttributes(object deviceItem, IReadOnlyList<string> onlyNames = null)
        {
            var rows = new List<object>();
            if (deviceItem == null)
            {
                return rows;
            }

            var t = deviceItem.GetType();
            var infosM = t.GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (infosM == null)
            {
                return rows;
            }

            object infosEnum;
            try
            {
                infosEnum = infosM.Invoke(deviceItem, null);
            }
            catch (TargetInvocationException ex)
            {
                rows.Add(
                    new
                    {
                        name = "(GetAttributeInfos)",
                        writable = (bool?)null,
                        value = (object)null,
                        error = ex.InnerException?.Message ?? ex.Message
                    });
                return rows;
            }

            if (infosEnum is not IEnumerable en)
            {
                return rows;
            }

            var getAttr = t.GetMethod(
                "GetAttribute",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (getAttr == null)
            {
                return rows;
            }

            var infos = new List<(string Name, object Info)>();
            foreach (var info in en)
            {
                if (info == null)
                {
                    continue;
                }

                var nameProp = info.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                var n = nameProp?.GetValue(info, null) as string;
                if (!string.IsNullOrWhiteSpace(n))
                {
                    infos.Add((n, info));
                }
            }

            if (onlyNames != null)
            {
                var byName = infos
                    .GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                var picked = new List<(string Name, object Info)>();
                foreach (var wanted in onlyNames)
                {
                    if (byName.TryGetValue(wanted, out var hit))
                    {
                        picked.Add(hit);
                    }
                    else
                    {
                        rows.Add(
                            new
                            {
                                name = wanted,
                                writable = (bool?)null,
                                value = (object)null,
                                error = "Not an attribute of this DeviceItem (GetAttributeInfos)."
                            });
                    }
                }

                infos = picked;
            }

            foreach (var (n, info) in infos)
            {
                var writable = EngineeringAttributeAccess.IsWritable(info);
                if (CrashingAttributes.Contains(n))
                {
                    rows.Add(new { name = n, writable, value = (object)null, error = CrashingAttributeNote });
                    continue;
                }

                try
                {
                    var raw = getAttr.Invoke(deviceItem, new object[] { n });
                    rows.Add(
                        new
                        {
                            name = n,
                            writable,
                            value = SerializeOpennessValueForJson(raw),
                            error = (string)null
                        });
                }
                catch (TargetInvocationException tex)
                {
                    rows.Add(
                        new
                        {
                            name = n,
                            writable,
                            value = (object)null,
                            error = tex.InnerException?.Message ?? tex.Message
                        });
                }
            }

            return rows;
        }

        private static object SerializeOpennessValueForJson(object raw)
        {
            if (raw == null)
            {
                return null;
            }

            switch (raw)
            {
                case string s:
                    return s;
                case bool b:
                    return b;
                case byte or sbyte or short or ushort or int or uint or long or ulong:
                    return Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                case float or double or decimal:
                    return Convert.ToDecimal(raw, CultureInfo.InvariantCulture);
                case DateTime dt:
                    return dt.ToString("o", CultureInfo.InvariantCulture);
                case Enum e:
                    return e.ToString();
                default:
                    if (IsModule(raw))
                    {
                        return DescribeHardwareObjectPath(raw);
                    }

                    // E.g. the OB of a hardware interrupt: its name says more than the type name.
                    return raw.GetType().Name == "OB"
                        ? TiaOpennessProjectOperations.GetStringProperty(raw, "Name") ?? raw.ToString()
                        : raw.ToString();
            }
        }

        private static object BuildModeledDeviceItemPropertyBag(object node, object project)
        {
            if (node == null)
            {
                return null;
            }

            int? positionNumber = null;
            if (TryGetDeviceItemPositionNumber(node, out var posNum))
            {
                positionNumber = posNum;
            }

            string classification = null;
            var cp = node.GetType().GetProperty("Classification", BindingFlags.Instance | BindingFlags.Public);
            if (cp != null)
            {
                try
                {
                    var cv = cp.GetValue(node, null);
                    classification = cv?.ToString();
                }
                catch (TargetInvocationException)
                {
                    classification = null;
                }
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(node, "Name"),
                typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(node, "TypeIdentifier"),
                typeName = GetModeledOrAttributeString(node, "TypeName"),
                orderNumber = GetModeledOrAttributeString(node, "OrderNumber"),
                firmwareVersion = GetModeledOrAttributeString(node, "FirmwareVersion"),
                author = GetModeledOrAttributeString(node, "Author"),
                comment = GetModeledOrAttributeString(node, "Comment"),
                plantDesignation = GetModeledOrAttributeString(node, "PlantDesignation"),
                locationIdentifier = GetModeledOrAttributeString(node, "LocationIdentifier"),
                label = GetModeledOrAttributeString(node, "Label"),
                isPlugged = TryGetNullableBoolProperty(node, "IsPlugged"),
                isBuiltIn = TryGetNullableBoolProperty(node, "IsBuiltIn"),
                positionNumber,
                classification,
                typeInfo = TryGetDeviceTypeInfo(node, project),
                interfaceOperatingMode = TryDeviceItemEnumOrStringProperty(node, "InterfaceOperatingMode"),
                interfaceType = TryDeviceItemEnumOrStringProperty(node, "InterfaceType")
            };
        }

        private static string TryDeviceItemEnumOrStringProperty(object node, string propertyName)
        {
            if (node == null || string.IsNullOrEmpty(propertyName))
            {
                return null;
            }

            var p = node.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return null;
            }

            try
            {
                var v = p.GetValue(node, null);
                return v?.ToString();
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        public static object ListDeviceGroups(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var items = new List<object>();
            var root = GetDeviceGroupsRoot(project, out var rootHint);
            if (root == null)
            {
                return new
                {
                    count = 0,
                    items,
                    propertyHint = rootHint,
                    summary = "No DeviceGroups composition on project (" + (rootHint ?? "none") + ")."
                };
            }

            var topGroups = GetChildDeviceUserGroupsEnumerable(root, isCompositionRoot: true);
            if (topGroups != null)
            {
                foreach (var g in AsEnumerable(topGroups))
                {
                    if (g == null)
                    {
                        continue;
                    }

                    WalkDeviceGroups(g, string.Empty, items);
                }
            }

            return new
            {
                count = items.Count,
                items,
                summary = items.Count == 0
                    ? "No device user groups (0)."
                    : "Device user groups: " + items.Count
            };
        }

        public static object DeleteDevice(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device is required (name or path/name in tree).", nameof(deviceKey));
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey + ". " + hint);
            }

            if (!TiaOpennessProjectOperations.TryDeleteObject(device, out var deleteHint))
            {
                throw new InvalidOperationException("Delete on device not supported. " + deleteHint);
            }

            return new
            {
                deleted = true,
                key = deviceKey
            };
        }

        internal static object RunWithOpennessProjectWriteTransactionIfAny(
            object tiaPortal,
            object project,
            string undoDescription,
            Func<object> work)
        {
            return TiaOpennessExclusiveAccess.RunInProjectTransaction(tiaPortal, project, undoDescription, work);
        }

        private static bool TryGetUngroupedDevicesCompositionObject(object project, out object devicesComposition)
        {
            devicesComposition = null;
            if (project == null)
            {
                return false;
            }

            foreach (var prop in new[] { "UngroupedDevicesGroup", "UngroupedDeviceGroup" })
            {
                var grp = GetPropertyValue(project, prop);
                if (grp == null)
                {
                    continue;
                }

                var d = GetPropertyValue(grp, "Devices");
                if (d != null)
                {
                    devicesComposition = d;
                    return true;
                }
            }

            return false;
        }

        public static object CreateDeviceUserGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string newGroupName,
            string parentGroupPath)
        {
            if (string.IsNullOrWhiteSpace(newGroupName))
            {
                throw new ArgumentException("args.name is required for the new group.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var name = newGroupName.Trim();
            if (string.IsNullOrEmpty(parentGroupPath))
            {
                var root = GetDeviceGroupsRoot(project, out var h);
                if (root == null)
                {
                    throw new InvalidOperationException("No DeviceGroups on project. " + h);
                }

                if (!TiaOpennessProjectOperations.TryCreateGroupInComposition(root, name, out var group, out var cHint))
                {
                    throw new InvalidOperationException("Create group on root failed. " + cHint);
                }

                return new
                {
                    created = true,
                    parentPath = "",
                    name = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? name
                };
            }

            if (!TryFindDeviceUserGroupByPath(project, parentGroupPath.Trim(), out var parent, out var ph))
            {
                throw new InvalidOperationException("Parent group not found: " + parentGroupPath + ". " + ph);
            }

            var childGroups = GetPropertyValue(parent, "Groups") ?? GetPropertyValue(parent, "DeviceUserGroups");
            if (childGroups == null)
            {
                throw new InvalidOperationException("Parent group has no Groups composition.");
            }

            if (!TiaOpennessProjectOperations.TryCreateGroupInComposition(childGroups, name, out var g2, out var c2))
            {
                throw new InvalidOperationException("Create sub-group failed. " + c2);
            }

            return new
            {
                created = true,
                parentPath = parentGroupPath.Trim(),
                name = TiaOpennessProjectOperations.GetStringProperty(g2, "Name") ?? name
            };
        }

        public static object DeleteDeviceUserGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string groupPathOrName)
        {
            if (string.IsNullOrWhiteSpace(groupPathOrName))
            {
                throw new ArgumentException("args.groupPath (or name) is required to identify the group.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryFindDeviceUserGroupByPath(project, groupPathOrName.Trim(), out var group, out var gh))
            {
                throw new InvalidOperationException("Device user group not found: " + groupPathOrName + ". " + gh);
            }

            if (!TiaOpennessProjectOperations.TryDeleteObject(group, out var dh))
            {
                throw new InvalidOperationException("Delete on group not supported. " + dh);
            }

            return new
            {
                deleted = true,
                key = groupPathOrName
            };
        }

        /// <summary>Renames a <c>DeviceUserGroup</c> if Openness exposes a writable <c>Name</c> (or <c>set_Name</c> / <c>Rename</c>).</summary>
        public static object RenameDeviceUserGroup(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string groupPathOrName,
            string newName)
        {
            if (string.IsNullOrWhiteSpace(groupPathOrName))
            {
                throw new ArgumentException("args.groupPath (or name) is required to identify the group.");
            }

            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("args.newName is required.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TryFindDeviceUserGroupByPath(project, groupPathOrName.Trim(), out var group, out var gh))
            {
                throw new InvalidOperationException("Device user group not found: " + groupPathOrName + ". " + gh);
            }

            var trimmed = newName.Trim();
            var oldResolved = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? groupPathOrName.Trim();

            if (!TiaOpennessProjectOperations.TryRenameEngineeringObject(group, trimmed, out var renameErr))
            {
                throw new InvalidOperationException(
                    "Device user group rename failed: " + renameErr
                    + " (no public writable Name and no set_Name/Rename).");
            }

            return new
            {
                renamed = true,
                oldName = oldResolved,
                newName = trimmed
            };
        }

        internal const string RenameScopeBoth = "both";
        internal const string RenameScopeStationOnly = "stationOnly";
        internal const string RenameScopeDeviceOnly = "deviceOnly";

        /// <summary>
        /// Renames a <c>Device</c> station together with its head DeviceItem (scope both, the default), only one of them
        /// (stationOnly, deviceOnly), or a <c>DeviceItem</c> under it when <paramref name="deviceItemPath"/> is non-empty.
        /// </summary>
        public static object RenameDevice(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string newName,
            string deviceItemPath,
            string softwareName = null,
            string renameScope = null)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device.rename.");
            }

            var scope = new[] { RenameScopeBoth, RenameScopeStationOnly, RenameScopeDeviceOnly }
                .FirstOrDefault(s => string.Equals(s, (renameScope ?? RenameScopeBoth).Trim(), StringComparison.OrdinalIgnoreCase));
            if (scope == null)
            {
                throw new ArgumentException("args.scope must be both, stationOnly or deviceOnly.");
            }

            if (!string.IsNullOrWhiteSpace(softwareName))
            {
                return RenameDeviceSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey.Trim(), softwareName.Trim());
            }

            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("args.newName (or softwareName) is required for tia.project.device.rename.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            var dip = (deviceItemPath ?? string.Empty).Trim();

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "Rename device",
                () =>
                {
                    if (string.IsNullOrEmpty(dip))
                    {
                        if (!TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
                        {
                            throw new InvalidOperationException("Device not found: " + deviceKey + ". " + hint);
                        }

                        var oldName = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? deviceKey.Trim();
                        var hasHeadItem = TryFindHeadDeviceItem(device, out var headItem, out var headItemClassification);
                        var headItemOldName = hasHeadItem
                            ? TiaOpennessProjectOperations.GetStringProperty(headItem, "Name") ?? "?"
                            : null;
                        var trimmedNew = newName.Trim();
                        var renameStation = scope != RenameScopeDeviceOnly;
                        var renameHead = scope != RenameScopeStationOnly;
                        if (scope == RenameScopeDeviceOnly && !hasHeadItem)
                        {
                            throw new InvalidOperationException("Station '" + oldName + "' has no head DeviceItem (CPU, IM, HMI) to rename.");
                        }

                        var notes = new List<string>();
                        if (renameStation
                            && !TiaOpennessProjectOperations.TryRenameEngineeringObject(device, trimmedNew, out var err))
                        {
                            throw new InvalidOperationException("Rename Device failed: " + (err ?? "?"));
                        }

                        if (hasHeadItem)
                        {
                            // TIA renames an HMI panel item together with its station; rename (or restore) what still differs.
                            var wantedHeadName = renameHead ? trimmedNew : headItemOldName;
                            var headItemCurrentName = TiaOpennessProjectOperations.GetStringProperty(headItem, "Name") ?? "?";
                            if (!string.Equals(headItemCurrentName.Trim(), wantedHeadName, StringComparison.Ordinal)
                                && !TiaOpennessProjectOperations.TryRenameEngineeringObject(headItem, wantedHeadName, out var errItem))
                            {
                                if (renameHead)
                                {
                                    throw new InvalidOperationException(
                                        "Rename head DeviceItem '" + headItemOldName + "' failed: " + (errItem ?? "?"));
                                }

                                notes.Add("TIA renamed the head DeviceItem with the station and it could not be restored: " + errItem);
                            }
                        }

                        if (!renameStation)
                        {
                            var stationNow = TiaOpennessProjectOperations.GetStringProperty(device, "Name");
                            if (!string.Equals(stationNow, oldName, StringComparison.Ordinal)
                                && !TiaOpennessProjectOperations.TryRenameEngineeringObject(device, oldName, out var errStation))
                            {
                                notes.Add("TIA renamed the station with its head DeviceItem and it could not be restored: " + errStation);
                            }
                        }

                        // Unified HMI: the software follows its own runtime DeviceItem (HMI_RT_n), not the panel; rename it along.
                        if (renameHead
                            && TryFindSoftwareOwner(device, tiaPortalType.Assembly, out var swOwner, out var software)
                            && !ReferenceEquals(swOwner, headItem)
                            && !string.Equals(TiaOpennessProjectOperations.GetStringProperty(software, "Name"), trimmedNew, StringComparison.Ordinal)
                            && !TiaOpennessProjectOperations.TryRenameEngineeringObject(swOwner, trimmedNew, out var errSw))
                        {
                            notes.Add("The software keeps its name (DeviceItem '"
                                      + TiaOpennessProjectOperations.GetStringProperty(swOwner, "Name") + "'): " + errSw);
                        }

                        var names = DescribeStationNames(device, tiaPortalType.Assembly);

                        return new
                        {
                            renamed = true,
                            scope,
                            target = "Device",
                            oldName,
                            stationName = names.StationName,
                            headItemClassification,
                            headItemOldName,
                            headItemName = names.HeadItemName,
                            softwareKind = names.SoftwareKind,
                            softwareName = names.SoftwareName,
                            notes = notes.Count == 0 ? null : notes
                        };
                    }

                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance,
                            tiaPortalType,
                            projectKey,
                            deviceKey,
                            dip,
                            out var deviceItem,
                            out var itemHint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + itemHint);
                    }

                    var oldItemName = TiaOpennessProjectOperations.GetStringProperty(deviceItem, "Name") ?? "?";
                    if (!TiaOpennessProjectOperations.TryRenameEngineeringObject(deviceItem, newName, out var err2))
                    {
                        throw new InvalidOperationException("Rename DeviceItem failed: " + (err2 ?? "?"));
                    }

                    return new
                    {
                        renamed = true,
                        oldName = oldItemName,
                        newName = newName.Trim(),
                        target = "DeviceItem",
                        deviceItemPath = dip
                    };
                });
        }

        /// <summary>
        /// Gives a station created from a master copy the requested name: the station, its head DeviceItem (CPU, panel) and
        /// the software owner (Unified runtime item), as TiaDevice(rename) does with scope both. Devices.CreateFrom has no
        /// name overload, so TIA names the copy itself (PLC_2 instead of newName PLC_3).
        /// Returns notes for parts that kept another name.
        /// </summary>
        internal static List<string> RenameCreatedStation(object device, string newName)
        {
            var notes = new List<string>();
            var trimmed = newName.Trim();
            if (!string.Equals(TiaOpennessProjectOperations.GetStringProperty(device, "Name"), trimmed, StringComparison.Ordinal)
                && !TiaOpennessProjectOperations.TryRenameEngineeringObject(device, trimmed, out var err))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "The station was created as '" + TiaOpennessProjectOperations.GetStringProperty(device, "Name")
                    + "' but could not be renamed to '" + trimmed + "': " + err,
                    "Rename it with TiaDevice(rename).");
            }

            if (TryFindHeadDeviceItem(device, out var headItem, out _)
                && !string.Equals(TiaOpennessProjectOperations.GetStringProperty(headItem, "Name"), trimmed, StringComparison.Ordinal)
                && !TiaOpennessProjectOperations.TryRenameEngineeringObject(headItem, trimmed, out var headErr))
            {
                notes.Add("The head DeviceItem keeps the name '" + TiaOpennessProjectOperations.GetStringProperty(headItem, "Name") + "': " + headErr);
            }

            if (TryFindSoftwareOwner(device, null, out var owner, out var software)
                && !ReferenceEquals(owner, headItem)
                && !string.Equals(TiaOpennessProjectOperations.GetStringProperty(software, "Name"), trimmed, StringComparison.Ordinal)
                && !TiaOpennessProjectOperations.TryRenameEngineeringObject(owner, trimmed, out var swErr))
            {
                notes.Add("The software keeps the name '" + TiaOpennessProjectOperations.GetStringProperty(software, "Name") + "': " + swErr);
            }

            return notes;
        }

        /// <summary>
        /// Renames the software of a station (PlcSoftware or Unified HmiSoftware). Tries the software object itself first
        /// (<c>Name</c>, <c>SetAttribute("Name")</c>); when Openness refuses, renames the DeviceItem that owns the
        /// <c>SoftwareContainer</c>, whose name the software follows.
        /// </summary>
        private static object RenameDeviceSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string softwareName)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);
            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "Rename device software",
                () =>
                {
                    if (!TryFindDeviceInProject(project, deviceKey, out var device, out var hint))
                    {
                        throw new InvalidOperationException("Device not found: " + deviceKey + ". " + hint);
                    }

                    if (!TryFindSoftwareOwner(device, tiaPortalType.Assembly, out var owner, out var software))
                    {
                        throw new InvalidOperationException(
                            "Device '" + deviceKey + "' has no software (no DeviceItem with SoftwareContainer.Software).");
                    }

                    var oldSoftwareName = TiaOpennessProjectOperations.GetStringProperty(software, "Name");
                    var oldOwnerName = TiaOpennessProjectOperations.GetStringProperty(owner, "Name");
                    string method;
                    string softwareError = null;
                    if (TiaOpennessProjectOperations.TryRenameEngineeringObject(software, softwareName, out var swErr))
                    {
                        method = "software";
                    }
                    else
                    {
                        softwareError = swErr;
                        if (!TiaOpennessProjectOperations.TryRenameEngineeringObject(owner, softwareName, out var ownerErr))
                        {
                            throw new InvalidOperationException(
                                "Rename software failed. Software object: " + (swErr ?? "?") + " Owner DeviceItem '"
                                + oldOwnerName + "': " + (ownerErr ?? "?"));
                        }

                        method = "ownerDeviceItem";
                    }

                    return new
                    {
                        renamed = true,
                        target = "Software",
                        softwareKind = software.GetType().Name,
                        method,
                        softwareError,
                        oldName = oldSoftwareName,
                        newName = TiaOpennessProjectOperations.GetStringProperty(software, "Name"),
                        ownerDeviceItemOldName = oldOwnerName,
                        ownerDeviceItemName = TiaOpennessProjectOperations.GetStringProperty(owner, "Name")
                    };
                });
        }

        private static void CollectDevicesUnderGroup(
            object group,
            string pathToThisGroup,
            object project,
            List<object> items)
        {
            if (group == null)
            {
                return;
            }

            var displayPath = string.IsNullOrEmpty(pathToThisGroup)
                ? TiaOpennessProjectOperations.GetStringProperty(group, "Name")
                : pathToThisGroup;

            var subDevices = GetPropertyValue(group, "Devices") as IEnumerable;
            if (subDevices != null)
            {
                foreach (var dev in AsEnumerable(subDevices))
                {
                    if (dev == null)
                    {
                        continue;
                    }

                    items.Add(BuildDeviceEntry(dev, displayPath, project));
                }
            }

            var childGroups = GetChildDeviceUserGroupsEnumerable(group, isCompositionRoot: false);
            if (childGroups == null)
            {
                return;
            }

            foreach (var child in AsEnumerable(childGroups))
            {
                if (child == null)
                {
                    continue;
                }

                // pathToThisGroup already ends with this group's name; a nested group appends only its own name.
                var childName = TiaOpennessProjectOperations.GetStringProperty(child, "Name") ?? "?";
                CollectDevicesUnderGroup(child, displayPath + "/" + childName, project, items);
            }
        }

        private static object BuildDeviceEntry(object dev, string parentPath, object project)
        {
            var name = TiaOpennessProjectOperations.GetStringProperty(dev, "Name");
            var typeInfo = TryGetDeviceTypeInfo(dev, project);
            GetDeviceStationClassificationPayload(dev, out var classification, out _);
            var names = DescribeStationNames(dev, null);
            return new
            {
                name = name ?? "?",
                path = parentPath ?? UnassignedPathLabel,
                typeInfo,
                classification,
                headItemName = names.HeadItemName,
                softwareKind = names.SoftwareKind,
                softwareName = names.SoftwareName
            };
        }

        /// <summary>
        /// First match: HMI when <c>Device.TypeIdentifier</c> contains <c>OrderNumber:6AV2</c> (case-insensitive), otherwise the same check on each top-level <c>Device.DeviceItems</c> entry (Unified panels often only expose MLFB here).
        /// Then first <c>DeviceItem</c> in depth-first preorder under those roots with a valid
        /// <c>Classification</c> token (first comma segment that is not empty/None).
        /// <paramref name="displayName"/> is the matching object's <c>Name</c> (trimmed, or null if unset).
        /// Traversal stops once a match is found.
        /// </summary>
        private static void GetDeviceStationClassificationPayload(
            object device,
            out string classification,
            out string displayName)
        {
            classification = null;
            displayName = null;
            if (device == null)
            {
                return;
            }

            if (TryClassifyHmiFromDeviceStationTypeIdentifier(device, out classification, out displayName))
            {
                return;
            }

            var top = GetPropertyValue(device, "DeviceItems") as IEnumerable;
            if (top == null)
            {
                return;
            }

            foreach (var item in AsEnumerable(top))
            {
                // Unified PN / Comfort panels often expose MLFB ...6AV2... on root DeviceItems only,
                // while Station TypeIdentifier stays null until Openness resolves it differently.
                if (TryClassifyHmiFromDeviceStationTypeIdentifier(item, out classification, out displayName))
                {
                    return;
                }

                if (TryFindFirstClassifiedDeviceItemDepthFirst(item, out _, out classification, out displayName))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// HMI when <paramref name="deviceStation"/> exposes Openness <c>TypeIdentifier</c> containing <c>OrderNumber:6AV2</c> (case-insensitive).
        /// Call with station <c>Device</c> or a top/root <c>DeviceItem</c> (Unified HMI panels often expose the MLFB only on modules).
        /// Uses <see cref="TryGetOpennessIdentificationText"/> for string or <see cref="object.ToString"/> on the property value.
        /// </summary>
        private static bool TryClassifyHmiFromDeviceStationTypeIdentifier(
            object deviceStation,
            out string classification,
            out string displayName)
        {
            classification = null;
            displayName = null;
            if (deviceStation == null)
            {
                return false;
            }

            var typeId = TryGetOpennessIdentificationText(deviceStation, "TypeIdentifier");
            if (string.IsNullOrEmpty(typeId)
                || typeId.IndexOf("OrderNumber:6AV2", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            classification = ClassificationHmi;
            var itemName = TiaOpennessProjectOperations.GetStringProperty(deviceStation, "Name");
            displayName = string.IsNullOrWhiteSpace(itemName) ? null : itemName.Trim();
            return true;
        }

        private static string TryGetOpennessIdentificationText(object o, string propertyName)
        {
            if (o == null || string.IsNullOrEmpty(propertyName))
            {
                return null;
            }

            var p = o.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return null;
            }

            object v;
            try
            {
                v = p.GetValue(o, null);
            }
            catch (TargetInvocationException)
            {
                return null;
            }

            if (v == null)
            {
                return null;
            }

            if (v is string s)
            {
                return s;
            }

            return v.ToString();
        }

        private static bool TryFindFirstClassifiedDeviceItemDepthFirst(
            object node,
            out object matchedDeviceItem,
            out string classification,
            out string displayName)
        {
            matchedDeviceItem = null;
            classification = null;
            displayName = null;
            if (node == null)
            {
                return false;
            }

            if (TryExtractFirstClassificationFromDeviceItem(node, out classification, out displayName))
            {
                matchedDeviceItem = node;
                return true;
            }

            var children = GetPropertyValue(node, "DeviceItems") as IEnumerable;
            if (children == null)
            {
                return false;
            }

            foreach (var c in AsEnumerable(children))
            {
                if (TryFindFirstClassifiedDeviceItemDepthFirst(c, out matchedDeviceItem, out classification, out displayName))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// First <c>DeviceItem</c> under station <paramref name="device"/> with valid Openness <c>Classification</c>
        /// (same rules as <see cref="TryExtractFirstClassificationFromDeviceItem"/>), depth-first preorder per top-level root.
        /// Does not apply HMI <c>TypeIdentifier</c> heuristics on roots.
        /// </summary>
        private static bool TryFindFirstClassifiedDeviceItemUnderDeviceStation(
            object device,
            out object matchedDeviceItem,
            out string classification,
            out string displayName)
        {
            matchedDeviceItem = null;
            classification = null;
            displayName = null;
            if (device == null)
            {
                return false;
            }

            var top = GetPropertyValue(device, "DeviceItems") as IEnumerable;
            if (top == null)
            {
                return false;
            }

            foreach (var root in AsEnumerable(top))
            {
                if (TryFindFirstClassifiedDeviceItemDepthFirst(root, out matchedDeviceItem, out classification, out displayName))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// If <paramref name="deviceItem"/> has at least one valid classification token, sets
        /// <paramref name="classification"/> to the first such token and <paramref name="displayName"/> to trimmed <c>Name</c> or null.
        /// </summary>
        private static bool TryExtractFirstClassificationFromDeviceItem(
            object deviceItem,
            out string classification,
            out string displayName)
        {
            classification = null;
            displayName = null;
            if (deviceItem == null)
            {
                return false;
            }

            var p = deviceItem.GetType().GetProperty("Classification", BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return false;
            }

            object current;
            try
            {
                current = p.GetValue(deviceItem, null);
            }
            catch (TargetInvocationException)
            {
                return false;
            }

            if (current == null)
            {
                return false;
            }

            var s = current.ToString();
            if (string.IsNullOrWhiteSpace(s))
            {
                return false;
            }

            foreach (var part in s.Split(','))
            {
                var t = part.Trim();
                if (t.Length == 0 || string.Equals(t, "None", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                classification = t;
                var itemName = TiaOpennessProjectOperations.GetStringProperty(deviceItem, "Name");
                displayName = string.IsNullOrWhiteSpace(itemName) ? null : itemName.Trim();
                return true;
            }

            return false;
        }

        private static string TryGetDeviceTypeInfo(object device, object project)
        {
            if (device == null)
            {
                return null;
            }

            // A Unified HMI station has no TypeIdentifier of its own; its panel item carries the catalog type
            // (typeInfo showed the station name).
            var t = TiaOpennessProjectOperations.GetStringProperty(device, "TypeIdentifier")
                ?? GetModeledOrAttributeString(device, "OrderNumber")
                ?? (TryFindHeadDeviceItem(device, out var headItem, out _)
                    ? TiaOpennessProjectOperations.GetStringProperty(headItem, "TypeIdentifier")
                    : null)
                ?? TiaOpennessProjectOperations.GetStringProperty(device, "Name");

            if (!string.IsNullOrEmpty(t))
            {
                return t;
            }

            var tProp = device.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
            if (tProp == null)
            {
                return null;
            }

            var typeObj = tProp.GetValue(device, null);
            if (typeObj == null)
            {
                return null;
            }

            return TiaOpennessProjectOperations.GetStringProperty(typeObj, "Name")
                ?? TiaOpennessProjectOperations.GetStringProperty(typeObj, "Identifier")
                ?? typeObj.ToString();
        }

        private static void WalkDeviceGroups(object group, string parentPath, List<object> items)
        {
            if (group == null)
            {
                return;
            }

            var n = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? "?";
            var path = string.IsNullOrEmpty(parentPath) ? n : parentPath + "/" + n;
            items.Add(
                new
                {
                    name = n,
                    path,
                    parentPath = parentPath
                });
            var children = GetChildDeviceUserGroupsEnumerable(group, isCompositionRoot: false);
            if (children == null)
            {
                return;
            }

            foreach (var child in AsEnumerable(children))
            {
                if (child == null)
                {
                    continue;
                }

                WalkDeviceGroups(child, path, items);
            }
        }

        /// <summary>
        /// TIA V21: <c>DeviceUserGroupComposition</c> is often enumerable as a whole (like foreach on <c>DeviceGroups</c> in the docs);
        /// <c>Groups</c> on that composition can be empty while <c>Create</c> still appends. Nested <c>DeviceUserGroup</c>
        /// children continue to use <c>Groups</c> (and optional name variants).
        /// </summary>
        private static IEnumerable GetChildDeviceUserGroupsEnumerable(object node, bool isCompositionRoot)
        {
            if (node == null)
            {
                return null;
            }

            if (isCompositionRoot && node is IEnumerable asEnumerable && node is not string)
            {
                return asEnumerable;
            }

            var g = GetPropertyValue(node, "Groups") as IEnumerable;
            if (g != null)
            {
                return g;
            }

            return GetPropertyValue(node, "DeviceUserGroups") as IEnumerable;
        }

        internal static object GetDeviceGroupsRoot(object project, out string propertyHint)
        {
            propertyHint = null;
            if (project == null)
            {
                return null;
            }

            foreach (var name in new[] { "DeviceGroups", "DeviceUserGroups" })
            {
                var p = project.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                if (p != null)
                {
                    var v = p.GetValue(project, null);
                    if (v != null)
                    {
                        propertyHint = name;
                        return v;
                    }
                }
            }

            propertyHint = "Tried: DeviceGroups, DeviceUserGroups";
            return null;
        }

        internal static object GetPropertyValue(object o, string propertyName)
        {
            if (o == null)
            {
                return null;
            }

            var p = o.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            return p?.GetValue(o, null);
        }

        private static IEnumerable AsEnumerable(IEnumerable e)
        {
            foreach (var x in e)
            {
                yield return x;
            }
        }

        internal static bool TryFindDeviceUserGroupByPath(object project, string path, out object group, out string hint)
        {
            group = null;
            hint = string.Empty;
            var root = GetDeviceGroupsRoot(project, out var rh);
            if (root == null)
            {
                hint = rh ?? "no DeviceGroups";
                return false;
            }

            var parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                hint = "empty path";
                return false;
            }

            var currentEnumerable = GetChildDeviceUserGroupsEnumerable(root, isCompositionRoot: true);
            if (currentEnumerable == null)
            {
                hint = "root device user groups not enumerable";
                return false;
            }

            for (var i = 0; i < parts.Length; i++)
            {
                var want = parts[i].Trim();
                object match = null;
                foreach (var candidate in AsEnumerable(currentEnumerable))
                {
                    if (candidate == null)
                    {
                        continue;
                    }

                    var n = TiaOpennessProjectOperations.GetStringProperty(candidate, "Name");
                    if (n != null && string.Equals(n, want, StringComparison.OrdinalIgnoreCase))
                    {
                        match = candidate;
                        break;
                    }
                }

                if (match == null)
                {
                    hint = "no group named \"" + want + "\" at level " + i;
                    return false;
                }

                if (i == parts.Length - 1)
                {
                    group = match;
                    return true;
                }

                currentEnumerable = GetChildDeviceUserGroupsEnumerable(match, isCompositionRoot: false);
                if (currentEnumerable == null)
                {
                    hint = "intermediate has no child group collection";
                    return false;
                }
            }

            return false;
        }

        /// <summary>Used by project library master copy flows; same matching rules as list/delete device.</summary>
        internal static bool TryFindDeviceInProject(object project, string key, out object device, out string hint)
        {
            device = null;
            if (string.IsNullOrWhiteSpace(key))
            {
                hint = "empty device key";
                return false;
            }

            var keyTrim = key.Trim();

            // 1) Exact name match (TIA device names may contain '/' e.g. "S7-1500/ET200MP-Station_1")
            if (FindDeviceInFlatDevices(GetPropertyValue(project, "Devices") as IEnumerable, keyTrim, out device))
            {
                hint = "Project.Devices (exact name)";
                return true;
            }

            if (TryGetUngroupedProjectDevicesEnumerable(project, out var uDevs) && FindDeviceInFlatDevices(uDevs, keyTrim, out device))
            {
                hint = "UngroupedDevicesGroup.Devices (exact name)";
                return true;
            }

            if (GetDeviceGroupsRoot(project, out _) is object rootExact)
            {
                var topExact = GetChildDeviceUserGroupsEnumerable(rootExact, isCompositionRoot: true);
                if (topExact != null
                    && FindDeviceByNameInGroupTree(AsEnumerable(topExact), keyTrim, out device, out var wExact))
                {
                    hint = wExact;
                    return true;
                }
            }

            // 2) Explicit groupPath/device (last segment = device name) when a parent path is intended
            if (keyTrim.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                var lastSlash = Math.Max(keyTrim.LastIndexOf('/'), keyTrim.LastIndexOf('\\'));
                var pathPart = keyTrim.Substring(0, lastSlash).Trim();
                var namePart = keyTrim.Substring(lastSlash + 1).Trim();
                if (string.IsNullOrEmpty(namePart))
                {
                    hint = "invalid path/name in device key";
                    return false;
                }

                if (string.IsNullOrEmpty(pathPart))
                {
                    if (FindDeviceInFlatDevices(GetPropertyValue(project, "Devices") as IEnumerable, namePart, out device))
                    {
                        hint = "found under Project.Devices (trailing name after separator)";
                        return true;
                    }
                }
                else if (PathsEqualUngrouped(pathPart) && TryGetUngroupedProjectDevicesEnumerable(project, out var u) && FindDeviceInFlatDevices(u, namePart, out device))
                {
                    hint = "found under Ungrouped devices (path + name)";
                    return true;
                }
                else if (TryFindDeviceUserGroupByPath(project, pathPart, out var g, out _))
                {
                    var de = GetPropertyValue(g, "Devices") as IEnumerable;
                    if (FindDeviceInFlatDevices(de, namePart, out device))
                    {
                        hint = "found in group " + pathPart;
                        return true;
                    }
                }
            }

            hint = DescribeNonStationKey(project, keyTrim)
                   ?? "searched Project.Devices, UngroupedDevicesGroup, and device user group tree.";
            return false;
        }

        /// <summary>
        /// When <paramref name="key"/> is not a station but the head DeviceItem (CPU, IM, HMI) or software name of one,
        /// says which station it belongs to; station and PLC names differ in TIA.
        /// </summary>
        private static string DescribeNonStationKey(object project, string key)
        {
            foreach (var (dev, _) in EnumerateAllProjectDevices(project))
            {
                var names = DescribeStationNames(dev, null);
                string role = null;
                if (string.Equals(names.SoftwareName, key, StringComparison.OrdinalIgnoreCase))
                {
                    role = names.SoftwareKind == "PlcSoftware" ? "the PLC software" : "the " + names.SoftwareKind;
                }
                else if (string.Equals(names.HeadItemName, key, StringComparison.OrdinalIgnoreCase))
                {
                    role = "the " + (names.Classification ?? "head") + " DeviceItem";
                }

                if (role != null)
                {
                    return "'" + key + "' is not a station name; it is " + role + " of station '" + names.StationName
                           + "'. Pass the station name as device (TiaDevice(list) name).";
                }
            }

            return null;
        }

        private static bool PathsEqualUngrouped(string pathPart)
        {
            if (string.IsNullOrWhiteSpace(pathPart))
            {
                return false;
            }

            return string.Equals(pathPart.Trim(), UngroupedDevicesPathLabel, StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryGetUngroupedProjectDevicesEnumerable(object project, out IEnumerable devices)
        {
            devices = null;
            if (project == null)
            {
                return false;
            }

            foreach (var prop in new[] { "UngroupedDevicesGroup", "UngroupedDeviceGroup" })
            {
                var grp = GetPropertyValue(project, prop);
                if (grp == null)
                {
                    continue;
                }

                if (GetPropertyValue(grp, "Devices") is IEnumerable e)
                {
                    devices = e;
                    return true;
                }
            }

            return false;
        }

        private static bool FindDeviceInFlatDevices(IEnumerable devices, string name, out object device)
        {
            device = null;
            if (devices == null)
            {
                return false;
            }

            foreach (var d in AsEnumerable(devices))
            {
                if (d == null)
                {
                    continue;
                }

                var n = TiaOpennessProjectOperations.GetStringProperty(d, "Name");
                if (n != null && string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                {
                    device = d;
                    return true;
                }
            }

            return false;
        }

        private static bool FindDeviceByNameInGroupTree(
            IEnumerable groupEnumerable,
            string name,
            out object device,
            out string hint)
        {
            device = null;
            hint = string.Empty;
            foreach (var g in AsEnumerable(groupEnumerable))
            {
                if (g == null)
                {
                    continue;
                }

                var de = GetPropertyValue(g, "Devices") as IEnumerable;
                if (FindDeviceInFlatDevices(de, name, out device))
                {
                    hint = "first match in device groups with name: " + name;
                    return true;
                }

                var nested = GetChildDeviceUserGroupsEnumerable(g, isCompositionRoot: false);
                if (nested != null && FindDeviceByNameInGroupTree(nested, name, out device, out var inner))
                {
                    hint = inner;
                    return true;
                }
            }

            return false;
        }

        private static object[] ListTopLevelDeviceItemTrees(object device, int maxDepth, object project)
        {
            if (maxDepth < 1)
            {
                return Array.Empty<object>();
            }

            var top = new List<object>();
            if (GetPropertyValue(device, "DeviceItems") is IEnumerable di)
            {
                foreach (var c in AsEnumerable(di))
                {
                    if (c == null)
                    {
                        continue;
                    }

                    var sub = BuildDeviceItemSubTree(c, 1, maxDepth, project);
                    if (sub != null)
                    {
                        top.Add(sub);
                    }
                }
            }

            return top.ToArray();
        }

        private static object BuildDeviceItemSubTree(object node, int depth, int maxDepth, object project)
        {
            if (node == null || depth > maxDepth)
            {
                return null;
            }

            var name = TiaOpennessProjectOperations.GetStringProperty(node, "Name");
            var items = new List<object>();
            var childCount = 0;
            if (GetPropertyValue(node, "DeviceItems") is IEnumerable dChild)
            {
                foreach (var c in AsEnumerable(dChild))
                {
                    if (c == null)
                    {
                        continue;
                    }

                    // Count children below maxDepth too, so a cut-off item does not look empty.
                    childCount++;
                    if (depth >= maxDepth)
                    {
                        continue;
                    }

                    var sub = BuildDeviceItemSubTree(c, depth + 1, maxDepth, project);
                    if (sub != null)
                    {
                        items.Add(sub);
                    }
                }
            }

            int? positionNumber = null;
            if (TryGetDeviceItemPositionNumber(node, out var posNum))
            {
                positionNumber = posNum;
            }

            return new
            {
                name = name ?? "?",
                depth,
                positionNumber,
                typeIdentifier = TiaOpennessProjectOperations.GetStringProperty(node, "TypeIdentifier"),
                typeName = GetModeledOrAttributeString(node, "TypeName"),
                typeInfo = TryGetDeviceTypeInfo(node, project),
                childCount,
                deviceItems = items.ToArray()
            };
        }

        /// <summary>
        /// A string that is a modeled CLR property on some Openness objects and a dynamic attribute on others: in V21
        /// <c>DeviceItem</c> exposes TypeName, OrderNumber, FirmwareVersion, Author, Comment and similar only through
        /// <c>GetAttribute</c>. Null when the object has neither (e.g. OrderNumber on a non-head module).
        /// </summary>
        internal static string GetModeledOrAttributeString(object o, string name)
        {
            if (o == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            if (o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public) != null)
            {
                return TiaOpennessProjectOperations.GetStringProperty(o, name);
            }

            return TiaOpennessProjectOperations.TryInvokeAnyCatching(o, "GetAttribute", out var value, out _, name)
                ? value as string
                : null;
        }

        private static bool? TryGetNullableBoolProperty(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null || p.PropertyType != typeof(bool))
            {
                return null;
            }

            return (bool)p.GetValue(o, null);
        }

        private static string TryResolveDeviceSoftwareKind(object device, Assembly asm)
        {
            if (device == null || asm == null)
            {
                return null;
            }

            var plcT = TiaOpennessPlcSoftwareOperations.FindPlcSoftwareType(asm, device);
            if (plcT != null
                && (InvokeGetGenericService(device, plcT) != null
                    || WalkDeviceItemsForService(device, plcT) != null
                    || TryResolveSoftwareFromDeviceViaSoftwareContainer(device, plcT, asm) != null))
            {
                return "PlcSoftware";
            }

            var hmiSwT = ResolveHmiSoftwareOpennessType(asm);
            if (hmiSwT != null
                && (InvokeGetGenericService(device, hmiSwT) != null
                    || WalkDeviceItemsForService(device, hmiSwT) != null
                    || TryResolveSoftwareFromDeviceViaSoftwareContainer(device, hmiSwT, asm) != null))
            {
                return "HmiSoftware";
            }

            var h1 = asm.GetType("Siemens.Engineering.HW.Features.HmiTarget", false, false);
            var h2 = asm.GetType("Siemens.Engineering.HmiTarget", false, false);
            foreach (var h in new[] { h1, h2 })
            {
                if (h != null && (InvokeGetGenericService(device, h) != null || WalkDeviceItemsForService(device, h) != null))
                {
                    return "HmiTarget";
                }
            }

            return null;
        }

        /// <summary>
        /// Collect every <c>PlcSoftware</c> reachable under the device station (direct services and via
        /// <c>SoftwareContainer.Software</c>). Stations can expose multiple software modules; probing only the first one
        /// can miss fail-safe PLC software elsewhere in the subtree.
        /// </summary>
        internal static List<object> CollectPlcSoftwareUnderDeviceStation(object deviceRoot, Type plcSoftwareType, Assembly opennessPrimaryAssembly)
        {
            var results = new List<object>();
            if (deviceRoot == null || plcSoftwareType == null)
            {
                return results;
            }

            Type containerType = null;
            if (opennessPrimaryAssembly != null)
            {
                containerType = opennessPrimaryAssembly.GetType(SoftwareContainerTypeNameWellKnown, false, false);
            }

            bool AddDistinct(object sw)
            {
                if (sw == null || !plcSoftwareType.IsInstanceOfType(sw))
                {
                    return false;
                }

                for (var i = 0; i < results.Count; i++)
                {
                    if (ReferenceEquals(results[i], sw))
                    {
                        return false;
                    }
                }

                results.Add(sw);
                return true;
            }

            void Visit(object node)
            {
                if (node == null)
                {
                    return;
                }

                var direct = InvokeGetServiceAny(node, plcSoftwareType);
                if (direct != null)
                {
                    AddDistinct(direct);
                }

                if (containerType != null)
                {
                    var container = InvokeGetServiceAny(node, containerType);
                    if (container != null)
                    {
                        var software = GetPropertyValue(container, "Software");
                        AddDistinct(software);
                    }
                }

                if (GetPropertyValue(node, "DeviceItems") is IEnumerable di)
                {
                    foreach (var c in AsEnumerable(di))
                    {
                        Visit(c);
                    }
                }
            }

            Visit(deviceRoot);
            return results;
        }

        internal static object WalkDeviceItemsForService(object o, Type serviceType)
        {
            var t = InvokeGetServiceAny(o, serviceType);
            if (t != null)
            {
                return t;
            }

            if (GetPropertyValue(o, "DeviceItems") is not IEnumerable di)
            {
                return null;
            }

            foreach (var c in AsEnumerable(di))
            {
                if (c == null)
                {
                    continue;
                }

                t = WalkDeviceItemsForService(c, serviceType);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }

        private const string SoftwareContainerTypeNameWellKnown = "Siemens.Engineering.HW.Features.SoftwareContainer";

        /// <summary>
        /// S7-1500 (and similar) stations usually attach <c>PlcSoftware</c> as
        /// <c>DeviceItem.GetService&lt;SoftwareContainer&gt;.Software</c>, not as <c>GetService&lt;PlcSoftware&gt;</c> on the hardware node.
        /// </summary>
        internal static object TryResolvePlcSoftwareFromDeviceViaSoftwareContainer(object device, Type plcSoftwareType, Assembly opennessPrimaryAssembly)
        {
            return TryResolveSoftwareFromDeviceViaSoftwareContainer(device, plcSoftwareType, opennessPrimaryAssembly);
        }

        /// <summary>
        /// Resolves software attached via <c>DeviceItem.GetService&lt;SoftwareContainer&gt;.Software</c> (Unified HMI, S7-1500 PLC, …).
        /// </summary>
        internal static object TryResolveSoftwareFromDeviceViaSoftwareContainer(object device, Type softwareType, Assembly opennessPrimaryAssembly)
        {
            if (device == null || softwareType == null || opennessPrimaryAssembly == null)
            {
                return null;
            }

            var containerType = opennessPrimaryAssembly.GetType(SoftwareContainerTypeNameWellKnown, false, false);
            if (containerType == null)
            {
                return null;
            }

            object Visit(object node)
            {
                var container = InvokeGetServiceAny(node, containerType);
                if (container != null)
                {
                    var software = GetPropertyValue(container, "Software");
                    if (software != null)
                    {
                        var rt = software.GetType();
                        if (string.Equals(rt.FullName, softwareType.FullName, StringComparison.Ordinal)
                            || softwareType.IsInstanceOfType(software))
                        {
                            return software;
                        }
                    }
                }

                if (GetPropertyValue(node, "DeviceItems") is not IEnumerable di)
                {
                    return null;
                }

                foreach (var c in AsEnumerable(di))
                {
                    if (c == null)
                    {
                        continue;
                    }

                    var found = Visit(c);
                    if (found != null)
                    {
                        return found;
                    }
                }

                return null;
            }

            return Visit(device);
        }

        /// <summary>
        /// First <c>DeviceItem</c> under <paramref name="device"/> whose <c>SoftwareContainer.Software</c> is set
        /// (the CPU for PlcSoftware, the runtime item such as <c>HMI_RT_1</c> for Unified HmiSoftware).
        /// </summary>
        internal static bool TryFindSoftwareOwner(
            object device,
            Assembly opennessPrimaryAssembly,
            out object ownerDeviceItem,
            out object software)
        {
            ownerDeviceItem = null;
            software = null;
            var containerType = opennessPrimaryAssembly?.GetType(SoftwareContainerTypeNameWellKnown, false, false)
                ?? device?.GetType().Assembly.GetType(SoftwareContainerTypeNameWellKnown, false, false);
            if (device == null || containerType == null)
            {
                return false;
            }

            var pending = new Stack<object>();
            if (GetPropertyValue(device, "DeviceItems") is IEnumerable top)
            {
                foreach (var root in AsEnumerable(top).Cast<object>().Reverse())
                {
                    pending.Push(root);
                }
            }

            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node == null)
                {
                    continue;
                }

                var container = InvokeGetServiceAny(node, containerType);
                var sw = container == null ? null : GetPropertyValue(container, "Software");
                if (sw != null)
                {
                    ownerDeviceItem = node;
                    software = sw;
                    return true;
                }

                if (GetPropertyValue(node, "DeviceItems") is IEnumerable children)
                {
                    foreach (var c in AsEnumerable(children).Cast<object>().Reverse())
                    {
                        pending.Push(c);
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Head DeviceItem of a station, the item TIA shows as the device in the project tree: the HMI panel item
        /// (MLFB 6AV2), else the first DeviceItem with a valid Classification (CPU, head module).
        /// </summary>
        internal static bool TryFindHeadDeviceItem(object device, out object headItem, out string classification)
        {
            headItem = null;
            classification = null;
            if (GetPropertyValue(device, "DeviceItems") is IEnumerable top)
            {
                foreach (var item in AsEnumerable(top))
                {
                    if (TryClassifyHmiFromDeviceStationTypeIdentifier(item, out classification, out _))
                    {
                        headItem = item;
                        return true;
                    }
                }
            }

            return TryFindFirstClassifiedDeviceItemUnderDeviceStation(device, out headItem, out classification, out _);
        }

        /// <summary>
        /// Names that identify a station: station (<c>Device.Name</c>), head DeviceItem, and the software with the
        /// DeviceItem that owns it. PlcSoftware and HmiSoftware names are read-only and follow the owner's name.
        /// </summary>
        private static StationNames DescribeStationNames(object device, Assembly opennessPrimaryAssembly)
        {
            var names = new StationNames
            {
                StationName = TiaOpennessProjectOperations.GetStringProperty(device, "Name")
            };
            if (TryFindHeadDeviceItem(device, out var head, out var classification))
            {
                names.HeadItem = head;
                names.HeadItemName = TiaOpennessProjectOperations.GetStringProperty(head, "Name");
                names.Classification = classification;
            }

            if (TryFindSoftwareOwner(device, opennessPrimaryAssembly, out var owner, out var software))
            {
                names.SoftwareKind = software.GetType().Name;
                names.SoftwareName = TiaOpennessProjectOperations.GetStringProperty(software, "Name");
                names.SoftwareOwnerItemName = TiaOpennessProjectOperations.GetStringProperty(owner, "Name");
            }

            return names;
        }

        private sealed class StationNames
        {
            public string StationName;
            public object HeadItem;
            public string HeadItemName;
            public string Classification;
            public string SoftwareKind;
            public string SoftwareName;
            public string SoftwareOwnerItemName;
        }

        internal static Type ResolveHmiSoftwareOpennessType(Assembly primaryAssembly)
        {
            const string fullName = "Siemens.Engineering.HmiUnified.HmiSoftware";
            var t = primaryAssembly?.GetType(fullName, false, false);
            if (t != null)
            {
                return t;
            }

            var unifiedAsm = TiaOpennessInstallPaths.TryLoadWinCCUnifiedAssembly();
            return unifiedAsm?.GetType(fullName, false, false);
        }

        internal static object InvokeGetGenericService(object serviceProvider, Type typeArg)
        {
            if (serviceProvider == null || typeArg == null)
            {
                return null;
            }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var m in serviceProvider.GetType().GetMethods(flags))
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

        /// <summary>
        /// True for <c>GetService(Type)</c> including Siemens Openness explicit
        /// <c>System.IServiceProvider.GetService</c> (<see cref="MemberInfo.Name"/> is interface-qualified, not <c>GetService</c>).
        /// </summary>
        private static bool IsNonGenericSingleTypeArgGetServiceMethod(MethodInfo m)
        {
            if (m == null)
            {
                return false;
            }

            var n = m.Name ?? string.Empty;
            if (string.Equals(n, "GetService", StringComparison.Ordinal))
            {
                return true;
            }

            var idx = n.LastIndexOf('.');
            return idx >= 0 && string.Equals(n.Substring(idx + 1), "GetService", StringComparison.Ordinal);
        }

        /// <summary>
        /// Resolves <c>GetService(Type)</c> when parameterless generic <c>GetService&lt;T&gt;</c> is missing or returns null.
        /// Matches public and explicit-interface <c>GetService(Type)</c> (see <see cref="IsNonGenericSingleTypeArgGetServiceMethod"/>).
        /// </summary>
        internal static object InvokeGetNonGenericTypeService(object serviceProvider, Type typeArg)
        {
            if (serviceProvider == null || typeArg == null)
            {
                return null;
            }

            try
            {
                var gsm = typeof(IServiceProvider).GetMethod(
                    "GetService",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { typeof(Type) },
                    null);
                if (gsm != null)
                {
                    var direct = gsm.Invoke(serviceProvider, new object[] { typeArg });
                    if (direct != null)
                    {
                        return direct;
                    }
                }
            }
            catch
            {
                // ignored — fallback below
            }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var m in serviceProvider.GetType().GetMethods(flags))
            {
                if (m.IsGenericMethodDefinition)
                {
                    continue;
                }

                var ps = m.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(Type))
                {
                    continue;
                }

                if (!IsNonGenericSingleTypeArgGetServiceMethod(m))
                {
                    continue;
                }

                try
                {
                    return m.Invoke(serviceProvider, new object[] { typeArg });
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is ArgumentException || ex is NotSupportedException)
                {
                    // This provider does not offer the service type; try the next GetService overload.
                }
            }

            return null;
        }

        /// <summary>Try generic <c>GetService&lt;T&gt;</c>, then <c>GetService(Type)</c>.</summary>
        internal static object InvokeGetServiceAny(object serviceProvider, Type typeArg)
        {
            var r = InvokeGetGenericService(serviceProvider, typeArg);
            if (r != null)
            {
                return r;
            }

            return InvokeGetNonGenericTypeService(serviceProvider, typeArg);
        }
    }
}
