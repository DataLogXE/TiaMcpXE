// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Safety offline program (F) administration via <c>Siemens.Engineering.Safety.SafetyAdministration</c> (reflection).
    /// Resolution order: <c>PlcSoftware.GetService&lt;SafetyAdministration&gt;</c> when present;
    /// otherwise <c>PlcSafetyUnit.GetService&lt;SafetyAdministration&gt;</c> via <c>PlcUnitProvider</c> / <c>SafetyUnits</c>.
    /// </summary>
    internal static partial class TiaOpennessSafetyAdministrationOperations
    {
        private const string PlcSoftwareTypeNameWellKnown = "Siemens.Engineering.SW.PlcSoftware";

        private const string PlcUnitProviderTypeName = "Siemens.Engineering.SW.Units.PlcUnitProvider";

        private const string SafetyAdministrationTypeName = "Siemens.Engineering.Safety.SafetyAdministration";

        private const string IEngineeringServiceProviderTypeName = "Siemens.Engineering.IEngineeringServiceProvider";

        private const string DeviceItemClassificationsTypeName = "Siemens.Engineering.HW.DeviceItemClassifications";

        private const string DeviceItemClassificationCpuName = "CPU";

        public static object IsSafetyOfflineProgramPasswordSet(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName)
        {
            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            var v = ReadBoolProperty(admin, "IsSafetyOfflineProgramPasswordSet");
            return new { isSafetyOfflineProgramPasswordSet = v };
        }

        /// <summary>F-runtime groups of the safety program (SafetyAdministration.RuntimeGroups) with their main safety block.</summary>
        public static object ListSafetyRuntimeGroups(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName)
        {
            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            return DescribeSafetyRuntimeGroups(admin);
        }

        private static object DescribeSafetyRuntimeGroups(object admin)
        {
            var groups = new List<object>();
            if (GetPublicPropertyValue(admin, "RuntimeGroups") is IEnumerable composition)
            {
                foreach (var g in composition)
                {
                    var main = GetPublicPropertyValue(g, "MainSafetyBlockName") as string;
                    groups.Add(new
                    {
                        name = GetPublicPropertyValue(g, "Name") as string,
                        mainSafetyBlock = main,
                        mainSafetyBlockInstanceDb = GetPublicPropertyValue(g, "MainSafetyBlockIDbName") as string,
                        fob = GetPublicPropertyValue(g, "FOBName") as string,
                        fobEventClass = GetPublicPropertyValue(g, "FOBEventClass") as string,
                        // MaximumCycleTime and WarnCycleTime are microseconds (TIA shows 120000 as 120 ms).
                        maximumCycleTimeUs = GetPublicPropertyValue(g, "MaximumCycleTime"),
                        warnCycleTimeUs = GetPublicPropertyValue(g, "WarnCycleTime"),
                        infoDb = GetPublicPropertyValue(g, "InfoDbName") as string,
                        preProcessing = GetPublicPropertyValue(g, "PreProcessingName") as string,
                        postProcessing = GetPublicPropertyValue(g, "PostProcessingName") as string,
                        hint = string.IsNullOrEmpty(main)
                            ? "No main safety block assigned; the F-program does not compile. Openness V21 offers no setter: assign it in TIA (Safety Administration > F-runtime group)."
                            : null
                    });
                }
            }

            // Program signatures (SafetyAdministration.ProgramSignatures.Signatures): the collective F-signature changes with
            // every compile of the safety program, so it shows whether the safety program was compiled. The value 0 means the
            // F-signature does not exist or is no longer valid (manual "SafetySignatureProvider"), so it is marked missing.
            var signatures = new List<object>();
            var provider = GetPublicPropertyValue(admin, "ProgramSignatures");
            if (provider != null && GetPublicPropertyValue(provider, "Signatures") is IEnumerable signatureItems)
            {
                foreach (var s in signatureItems)
                {
                    var value = GetPublicPropertyValue(s, "Value");
                    signatures.Add(new
                    {
                        type = GetPublicPropertyValue(s, "Type")?.ToString(),
                        value = value is ulong u ? "0x" + u.ToString("X8", CultureInfo.InvariantCulture) : value?.ToString(),
                        missing = IsMissingSignature(value) ? (bool?)true : null
                    });
                }
            }

            return new { count = groups.Count, runtimeGroups = groups.ToArray(), signatures = signatures.ToArray() };
        }

        /// <summary>True for an F-signature value of 0: the signature does not exist or is no longer valid.</summary>
        internal static bool IsMissingSignature(object value)
        {
            switch (value)
            {
                case ulong u:
                    return u == 0;
                case uint i:
                    return i == 0;
                case long l:
                    return l == 0;
                case int n:
                    return n == 0;
                default:
                    return false;
            }
        }

        public static object IsLoggedOnToSafetyOfflineProgram(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName)
        {
            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            var v = ReadBoolProperty(admin, "IsLoggedOnToSafetyOfflineProgram");
            return new { isLoggedOnToSafetyOfflineProgram = v };
        }

        public static object SetSafetyOfflineProgramPassword(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName,
            string newPassword)
        {
            if (string.IsNullOrEmpty(newPassword))
            {
                throw new ArgumentException("args.password is required for SetSafetyOfflineProgramPassword.", nameof(newPassword));
            }

            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            InvokeVoidSecureString(admin, "SetSafetyOfflineProgramPassword", newPassword);
            return IsSafetyOfflineProgramPasswordSet(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
        }

        public static object RevokeSafetyOfflineProgramPassword(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName,
            string currentPassword)
        {
            if (string.IsNullOrEmpty(currentPassword))
            {
                throw new ArgumentException("args.password is required for RevokeSafetyOfflineProgramPassword.", nameof(currentPassword));
            }

            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            InvokeVoidSecureString(admin, "RevokeSafetyOfflineProgramPassword", currentPassword);
            return IsSafetyOfflineProgramPasswordSet(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
        }

        public static object LoginToSafetyOfflineProgram(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName,
            string currentPassword)
        {
            if (string.IsNullOrEmpty(currentPassword))
            {
                throw new ArgumentException("args.password is required for LoginToSafetyOfflineProgram.", nameof(currentPassword));
            }

            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            InvokeVoidSecureString(admin, "LoginToSafetyOfflineProgram", currentPassword);
            return IsLoggedOnToSafetyOfflineProgram(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
        }

        public static object LogoffFromSafetyOfflineProgram(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName)
        {
            var admin = ResolveSafetyAdministration(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
            InvokeVoidParameterless(admin, "LogoffFromSafetyOfflineProgram");
            return IsLoggedOnToSafetyOfflineProgram(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName);
        }

        private static object ResolveSafetyAdministration(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName)
        {
            return ResolveSafetyAdministrationCore(
                asm,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                safetyUnitName,
                throwWhenNotFailSafe: true);
        }

        /// <summary>
        /// Like <see cref="ListSafetyRuntimeGroups"/>, but returns null when the device has no safety program (standard CPU,
        /// HMI, distributed I/O). That is the normal case for most stations, so background checks skip it without the long
        /// diagnosis the explicit safety operations report. Unknown devices and missing Openness types still throw.
        /// </summary>
        internal static object TryListSafetyRuntimeGroups(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var admin = ResolveSafetyAdministrationCore(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                deviceKey,
                null,
                throwWhenNotFailSafe: false);
            return admin == null ? null : DescribeSafetyRuntimeGroups(admin);
        }

        /// <summary>
        /// Resolves the SafetyAdministration of a station. When the station has none (no fail-safe CPU), it throws a
        /// diagnosis for <paramref name="throwWhenNotFailSafe"/> and returns null otherwise.
        /// </summary>
        private static object ResolveSafetyAdministrationCore(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string safetyUnitName,
            bool throwWhenNotFailSafe)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device is required (PLC station name or key).", nameof(deviceKey));
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new InvalidOperationException(hint ?? "Device not found: " + deviceKey.Trim());
            }

            var safetyAdministrationType = ResolveOpennessReflectTypePreferLoadedFromContext(device, asm, SafetyAdministrationTypeName);
            if (safetyAdministrationType == null)
            {
                throw new InvalidOperationException(
                    "Type not found: " + SafetyAdministrationTypeName + " (Openness Siemens.Engineering.Safety.dll).");
            }

            // Siemens-documented path: SafetyAdministration is a service of the CPU DeviceItem (Classification == CPU).
            // See Siemens TIA Openness sample repo (V20) — siemens/tia-portal-openness-code-snippets, file PLC/SafetySnippets.cs:
            //   var cpu = plc.DeviceItems.Single(x => x.Classification == DeviceItemClassifications.CPU);
            //   var safetyAdmin = cpu.GetService<SafetyAdministration>;
            var cpuDeviceItems = CollectCpuDeviceItems(device, asm);
            foreach (var cpu in cpuDeviceItems)
            {
                var admin = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, safetyAdministrationType);
                if (admin != null)
                {
                    return admin;
                }
            }

            var plcSoftwareType = ResolveOpennessReflectTypePreferLoadedFromContext(device, asm, PlcSoftwareTypeNameWellKnown);
            if (plcSoftwareType == null)
            {
                throw new InvalidOperationException(
                    "Type not found: "
                    + PlcSoftwareTypeNameWellKnown
                    + " (referenced Openness assemblies and net48 Siemens.Engineering.* companions).");
            }

            var plcSoftwareCandidates =
                TiaOpennessDeviceOperations.CollectPlcSoftwareUnderDeviceStation(device, plcSoftwareType, asm);
            if (plcSoftwareCandidates.Count == 0 && cpuDeviceItems.Count == 0)
            {
                if (!throwWhenNotFailSafe)
                {
                    return null;
                }

                throw new InvalidOperationException(
                    "Neither CPU DeviceItem (Classification == DeviceItemClassifications.CPU) nor PlcSoftware was found under device: "
                    + deviceKey.Trim()
                    + ". Ensure the station name from the TIA project tree is used, not only the catalog CPU designation.");
            }

            InvalidOperationException lastProbeInner = null;
            foreach (var plcSoftware in plcSoftwareCandidates)
            {
                object admin;
                try
                {
                    admin = TryResolveSafetyAdministrationForSinglePlcSoftware(
                        asm,
                        plcSoftware,
                        safetyUnitName,
                        out var probeInner);
                    lastProbeInner = probeInner ?? lastProbeInner;
                }
                catch (ArgumentException)
                {
                    throw;
                }

                if (admin != null)
                {
                    return admin;
                }
            }

            if (!throwWhenNotFailSafe)
            {
                return null;
            }

            var tail = lastProbeInner != null ? lastProbeInner.Message : string.Empty;
            var cpuHint = string.Empty;
            if (cpuDeviceItems.Count > 0)
            {
                try
                {
                    var diag = TryFormatOpennessEngineeringServiceInfoTypes(cpuDeviceItems[0]);
                    if (diag.Length > 0)
                    {
                        cpuHint =
                            " CPU DeviceItem registered engineering services (IEngineeringServiceProvider.GetServiceInfos): "
                            + diag
                            + ".";
                    }
                }
                catch
                {
                    // ignored
                }
            }
            else
            {
                cpuHint = " No CPU DeviceItem (Classification == CPU) was found under the station; cannot probe per Siemens-documented path.";
            }

            var infosHint = string.Empty;
            if (plcSoftwareCandidates.Count > 0)
            {
                try
                {
                    var diag = TryFormatOpennessEngineeringServiceInfoTypes(plcSoftwareCandidates[0]);
                    if (diag.Length > 0)
                    {
                        infosHint =
                            " First PlcSoftware registered engineering services (IEngineeringServiceProvider.GetServiceInfos): "
                            + diag
                            + ".";
                    }
                }
                catch
                {
                    // ignored
                }
            }

            throw new InvalidOperationException(
                "SafetyAdministration is not available on this PLC (device "
                + deviceKey.Trim()
                + ", probed "
                + cpuDeviceItems.Count
                + " CPU DeviceItem(s) and "
                + plcSoftwareCandidates.Count
                + " PlcSoftware subtree(s)): cpuDeviceItem.GetService<SafetyAdministration>() returned null, "
                + "PlcSoftware.GetService<SafetyAdministration>() returned null, and resolving via PlcSafetyUnit failed"
                + (tail.Length > 0 ? ": " + tail : string.Empty)
                + cpuHint
                + infosHint
                + ". Per Siemens TIA Openness sample (siemens/tia-portal-openness-code-snippets, PLC/SafetySnippets.cs) "
                + "the documented path is cpu.GetService<SafetyAdministration>() on the DeviceItem with "
                + "Classification == DeviceItemClassifications.CPU. Verify the station has fail-safe programming enabled and that the F-CPU is the matching DeviceItem.",
                lastProbeInner);
        }

        /// <summary>
        /// Walks <paramref name="device"/>'s <c>DeviceItems</c> tree and returns every <c>DeviceItem</c> with
        /// <c>Classification == DeviceItemClassifications.CPU</c>. Documented Openness service provider for
        /// <c>SafetyAdministration</c>; do not collapse to the first hit (S7-1500H/R-Stations expose two CPUs).
        /// </summary>
        internal static List<object> CollectCpuDeviceItems(object device, Assembly asm)
        {
            var results = new List<object>();
            if (device == null)
            {
                return results;
            }

            var classificationsType =
                ResolveOpennessReflectTypePreferLoadedFromContext(device, asm, DeviceItemClassificationsTypeName);
            object cpuValue = null;
            if (classificationsType != null && classificationsType.IsEnum)
            {
                try
                {
                    cpuValue = Enum.Parse(classificationsType, DeviceItemClassificationCpuName, ignoreCase: false);
                }
                catch
                {
                    cpuValue = null;
                }
            }

            void Visit(object node)
            {
                if (node == null)
                {
                    return;
                }

                if (IsDeviceItemClassifiedAsCpu(node, cpuValue))
                {
                    for (var i = 0; i < results.Count; i++)
                    {
                        if (ReferenceEquals(results[i], node))
                        {
                            return;
                        }
                    }

                    results.Add(node);
                }

                var children = TiaOpennessDeviceOperations.GetPropertyValue(node, "DeviceItems") as IEnumerable;
                if (children == null)
                {
                    return;
                }

                foreach (var c in children)
                {
                    Visit(c);
                }
            }

            Visit(device);
            return results;
        }

        private static bool IsDeviceItemClassifiedAsCpu(object node, object cpuEnumValue)
        {
            if (node == null)
            {
                return false;
            }

            var p = node.GetType().GetProperty("Classification", BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return false;
            }

            object current;
            try
            {
                current = p.GetValue(node, null);
            }
            catch (TargetInvocationException)
            {
                return false;
            }

            if (current == null)
            {
                return false;
            }

            if (cpuEnumValue != null)
            {
                try
                {
                    if (current.Equals(cpuEnumValue))
                    {
                        return true;
                    }
                }
                catch
                {
                    // ignored — fall through to name-based comparison
                }
            }

            return string.Equals(current.ToString(), DeviceItemClassificationCpuName, StringComparison.Ordinal);
        }

        private static object TryResolveSafetyAdministrationForSinglePlcSoftware(
            Assembly asm,
            object plcSoftware,
            string safetyUnitName,
            out InvalidOperationException lastInnerProbe)
        {
            lastInnerProbe = null;

            var adminType = ResolveOpennessReflectTypePreferLoadedFromContext(plcSoftware, asm, SafetyAdministrationTypeName);
            if (adminType == null)
            {
                lastInnerProbe = new InvalidOperationException(
                    "Type not found: " + SafetyAdministrationTypeName + " (Openness Siemens.Engineering.Safety.dll).");
                return null;
            }

            var admin = TiaOpennessDeviceOperations.InvokeGetServiceAny(plcSoftware, adminType);
            if (admin != null)
            {
                return admin;
            }

            admin = TryResolveSafetyAdministrationViaServiceInfoCatalog(plcSoftware);
            if (admin != null)
            {
                return admin;
            }

            admin = TryResolveSafetyAdministrationViaUnitCandidateServices(plcSoftware, asm, adminType, safetyUnitName);
            if (admin != null)
            {
                return admin;
            }

            try
            {
                var safetyUnit = ResolvePlcSafetyUnit(asm, plcSoftware, safetyUnitName);
                return TiaOpennessEngineeringGetService.Invoke(safetyUnit, adminType);
            }
            catch (ArgumentException)
            {
                throw;
            }
            catch (InvalidOperationException ex)
            {
                lastInnerProbe = ex;
                return null;
            }
        }

        /// <summary>
        /// Enumerate <c>IEngineeringServiceProvider.GetServiceInfos</c> (explicit on <c>PlcSoftware</c> in V21).
        /// </summary>
        private static IList TryInvokeGetServiceInfosList(object serviceProvider)
        {
            if (serviceProvider == null)
            {
                return null;
            }

            try
            {
                var ifaceType = serviceProvider.GetType().GetInterface(IEngineeringServiceProviderTypeName, false);
                if (ifaceType == null)
                {
                    return null;
                }

                var m = ifaceType.GetMethod(
                    "GetServiceInfos",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
                if (m == null)
                {
                    return null;
                }

                return m.Invoke(serviceProvider, null) as IList;
            }
            catch
            {
                return null;
            }
        }

        private static string TryFormatOpennessEngineeringServiceInfoTypes(object plcSoftware)
        {
            var infos = TryInvokeGetServiceInfosList(plcSoftware);
            if (infos == null || infos.Count == 0)
            {
                return string.Empty;
            }

            var parts = new List<string>(Math.Min(infos.Count, 32));
            for (var i = 0; i < infos.Count && parts.Count < 32; i++)
            {
                object item = null;
                try
                {
                    item = infos[i];
                }
                catch
                {
                    continue;
                }

                if (item == null)
                {
                    continue;
                }

                Type catalogType = null;
                try
                {
                    var p = item.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
                    catalogType = p?.GetValue(item, null) as Type;
                }
                catch
                {
                    continue;
                }

                if (catalogType != null && !string.IsNullOrEmpty(catalogType.FullName))
                {
                    parts.Add(catalogType.FullName);
                }
            }

            return parts.Count == 0 ? string.Empty : string.Join("; ", parts);
        }

        /// <summary>
        /// Match <c>EngineeringServiceInfo.Type</c> against <c>SafetyAdministration</c> and resolve with that <see cref="Type"/> identity.
        /// </summary>
        private static object TryResolveSafetyAdministrationViaServiceInfoCatalog(object plcSoftware)
        {
            var infos = TryInvokeGetServiceInfosList(plcSoftware);
            if (infos == null)
            {
                return null;
            }

            var candidateTypes = new List<Type>();
            for (var i = 0; i < infos.Count; i++)
            {
                object item = null;
                try
                {
                    item = infos[i];
                }
                catch
                {
                    continue;
                }

                if (item == null)
                {
                    continue;
                }

                Type catalogType = null;
                try
                {
                    var p = item.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
                    catalogType = p?.GetValue(item, null) as Type;
                }
                catch
                {
                    continue;
                }

                if (catalogType == null || string.IsNullOrEmpty(catalogType.FullName))
                {
                    continue;
                }

                if (catalogType.FullName.EndsWith(".SafetyAdministration", StringComparison.Ordinal)
                    || string.Equals(catalogType.FullName, SafetyAdministrationTypeName, StringComparison.Ordinal))
                {
                    candidateTypes.Add(catalogType);
                }
            }

            for (var t = 0; t < candidateTypes.Count; t++)
            {
                var ct = candidateTypes[t];
                var svc = TiaOpennessDeviceOperations.InvokeGetServiceAny(plcSoftware, ct);
                if (svc != null)
                {
                    return svc;
                }
            }

            return null;
        }

        private static Type TryResolveTypeByReferencedGraph(Assembly seed, string fullTypeName)
        {
            if (seed == null || string.IsNullOrWhiteSpace(fullTypeName))
            {
                return null;
            }

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var q = new Queue<Assembly>();
            q.Enqueue(seed);
            while (q.Count > 0)
            {
                var a = q.Dequeue();
                var marker = a.FullName ?? a.GetName().Name ?? string.Empty;
                if (marker.Length == 0 || !visited.Add(marker))
                {
                    continue;
                }

                Type t = null;
                try
                {
                    t = a.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
                }
                catch
                {
                    // ignored
                }

                if (t != null)
                {
                    return t;
                }

                AssemblyName[] refs;
                try
                {
                    refs = a.GetReferencedAssemblies();
                }
                catch
                {
                    continue;
                }

                foreach (var an in refs)
                {
                    try
                    {
                        q.Enqueue(Assembly.Load(an));
                    }
                    catch
                    {
                        // ignored — optional Openness satellites
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Prefer Openness satellite types reachable via <see cref="Assembly.Load(AssemblyName)"/> from a live object's
        /// assembly graph and already-loaded Siemens.* assemblies before <see cref="Assembly.LoadFrom"/> (fallback in
        /// <see cref="ResolveOpennessReflectType"/>). A second <see cref="Assembly.LoadFrom"/> breaks
        /// <c>GetService&lt;T&gt;</c> binding against live Openness instances.
        /// </summary>
        private static Type ResolveOpennessReflectTypePreferLoadedFromContext(
            object contextObject,
            Assembly opennessPrimaryAssembly,
            string fullTypeName)
        {
            if (contextObject != null && !string.IsNullOrWhiteSpace(fullTypeName))
            {
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var q = new Queue<Assembly>();
                try
                {
                    q.Enqueue(contextObject.GetType().Assembly);
                }
                catch
                {
                    // ignored
                }

                while (q.Count > 0)
                {
                    var a = q.Dequeue();
                    var marker = a.FullName ?? a.GetName().Name ?? string.Empty;
                    if (marker.Length == 0 || !visited.Add(marker))
                    {
                        continue;
                    }

                    Type t = null;
                    try
                    {
                        t = a.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
                    }
                    catch
                    {
                        // ignored
                    }

                    if (t != null)
                    {
                        return t;
                    }

                    AssemblyName[] refs;
                    try
                    {
                        refs = a.GetReferencedAssemblies();
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (var an in refs)
                    {
                        try
                        {
                            q.Enqueue(Assembly.Load(an));
                        }
                        catch
                        {
                            // ignored
                        }
                    }
                }

                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        var n = a.GetName().Name;
                        if (string.IsNullOrEmpty(n)
                            || !n.StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var t = a.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
                        if (t != null)
                        {
                            return t;
                        }
                    }
                    catch
                    {
                        // ignored
                    }
                }
            }

            return ResolveOpennessReflectType(opennessPrimaryAssembly, contextObject, fullTypeName);
        }

        /// <summary>
        /// TIA V21+ often loads <c>Siemens.Engineering.Base.dll</c> only; SW types live in sibling assemblies
        /// (e.g. <c>Siemens.Engineering.Step7.dll</c>, Safety types in <c>Siemens.Engineering.Safety.dll</c>).
        /// </summary>
        private static Type ResolveOpennessReflectType(Assembly primaryAssembly, object typeResolutionHint, string fullTypeName)
        {
            if (primaryAssembly == null || string.IsNullOrWhiteSpace(fullTypeName))
            {
                return null;
            }

            var t = primaryAssembly.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
            if (t != null)
            {
                return t;
            }

            if (typeResolutionHint != null)
            {
                t = TryResolveTypeByReferencedGraph(typeResolutionHint.GetType().Assembly, fullTypeName);
                if (t != null)
                {
                    return t;
                }
            }

            // Types already loaded in the AppDomain (same load context as TIA).
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var n = a.GetName().Name;
                    if (string.IsNullOrEmpty(n)
                        || !n.StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    t = a.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
                    if (t != null)
                    {
                        return t;
                    }
                }
                catch
                {
                    // ignored
                }
            }

            var dir = Path.GetDirectoryName(primaryAssembly.Location);
            if (string.IsNullOrWhiteSpace(dir))
            {
                return null;
            }

            dir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var primaryFull = Path.GetFullPath(primaryAssembly.Location);

            foreach (var fileName in new[]
                     {
                         "Siemens.Engineering.dll",
                         "Siemens.Engineering.Step7.dll",
                         "Siemens.Engineering.Safety.dll",
                     })
            {
                var companionPath = Path.Combine(dir, fileName);
                if (!File.Exists(companionPath))
                {
                    continue;
                }

                if (string.Equals(Path.GetFullPath(companionPath), primaryFull, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var companion = Assembly.LoadFrom(companionPath);
                    t = companion.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
                    if (t != null)
                    {
                        return t;
                    }
                }
                catch
                {
                    // ignored — try next candidate in net48 folder
                }
            }

            return null;
        }

        private static object TryInvokeCompositionFindByName(object composition, string name)
        {
            if (composition == null || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var findMethod = composition.GetType().GetMethod(
                "Find",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (findMethod == null)
            {
                return null;
            }

            try
            {
                return findMethod.Invoke(composition, new object[] { name.Trim() });
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        /// <summary>
        /// Siemens Openness examples use <c>UnitGroup.SafetyUnits.Find("SafetyUnit")</c>; <c>PlcSafetyUnitComposition</c>
        /// may not expose the unit through <see cref="IList"/> enumeration alone.
        /// </summary>
        private static IEnumerable<object> EnumerateCompositionObjectsPreferSafetyUnitManualFind(object composition)
        {
            object fromFind = null;
            if (composition != null)
            {
                fromFind = TryInvokeCompositionFindByName(composition, "SafetyUnit");
                if (fromFind != null)
                {
                    yield return fromFind;
                }
            }

            foreach (var o in EnumerateCompositionObjects(composition))
            {
                if (fromFind != null && ReferenceEquals(fromFind, o))
                {
                    continue;
                }

                yield return o;
            }
        }

        private static IEnumerable<object> EnumerateCompositionObjects(object composition)
        {
            if (composition == null)
            {
                yield break;
            }

            if (composition is IList list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    yield return list[i];
                }

                yield break;
            }

            foreach (var o in AsEnumerable(composition))
            {
                yield return o;
            }
        }

        /// <summary>
        /// Some F-CPUs expose <c>SafetyAdministration</c> under <c>PlcSoftware</c>'s unit provider tree in a shape that
        /// does not match <c>PlcSafetyUnit</c> naming or misleading <c>SafetyUnits.Count</c>; probe SafetyUnits + Units collections.
        /// </summary>
        private static object TryResolveSafetyAdministrationViaUnitCandidateServices(
            object plcSoftware,
            Assembly asm,
            Type safetyAdministrationType,
            string safetyUnitName)
        {
            var providerType = ResolveOpennessReflectTypePreferLoadedFromContext(plcSoftware, asm, PlcUnitProviderTypeName);
            if (providerType == null)
            {
                return null;
            }

            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(plcSoftware, providerType);
            if (provider == null)
            {
                return null;
            }

            var unitGroup = GetPublicPropertyValue(provider, "UnitGroup");
            if (unitGroup == null)
            {
                return null;
            }

            var safetyUnitsComposition = GetPublicPropertyValue(unitGroup, "SafetyUnits");
            var generalUnitsComposition = GetPublicPropertyValue(unitGroup, "Units");

            var matches = new List<Tuple<object, object>>();
            foreach (var composition in new[] { safetyUnitsComposition, generalUnitsComposition })
            {
                IEnumerable<object> sequence =
                    ReferenceEquals(composition, safetyUnitsComposition)
                        ? EnumerateCompositionObjectsPreferSafetyUnitManualFind(composition)
                        : EnumerateCompositionObjects(composition);
                foreach (var o in sequence)
                {
                    if (o == null)
                    {
                        continue;
                    }

                    var adminTypeForCandidate =
                        ResolveOpennessReflectTypePreferLoadedFromContext(o, asm, SafetyAdministrationTypeName)
                        ?? safetyAdministrationType;
                    var svc = TiaOpennessDeviceOperations.InvokeGetServiceAny(o, adminTypeForCandidate);
                    if (svc == null)
                    {
                        continue;
                    }

                    matches.Add(Tuple.Create(o, svc));
                }
            }

            if (matches.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(safetyUnitName))
            {
                var want = safetyUnitName.Trim();
                foreach (var kv in matches)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(kv.Item1, "Name");
                    if (n != null && string.Equals(n, want, StringComparison.OrdinalIgnoreCase))
                    {
                        return kv.Item2;
                    }
                }

                return null;
            }

            if (matches.Count > 1)
            {
                throw new ArgumentException(
                    "Multiple PLC units expose SafetyAdministration; pass safetyUnit (name) to select one.",
                    nameof(safetyUnitName));
            }

            return matches[0].Item2;
        }

        private static List<object> TryCollectPlcSafetyUnitCandidates(
            object unitGroup,
            object safetyUnitsComposition,
            Type plcSafetyUnitReflectType)
        {
            var candidates = new List<object>();

            void AddDistinct(object o)
            {
                if (o == null)
                {
                    return;
                }

                for (var i = 0; i < candidates.Count; i++)
                {
                    if (ReferenceEquals(candidates[i], o))
                    {
                        return;
                    }
                }

                candidates.Add(o);
            }

            if (safetyUnitsComposition != null)
            {
                foreach (var o in EnumerateCompositionObjectsPreferSafetyUnitManualFind(safetyUnitsComposition))
                {
                    if (o != null)
                    {
                        AddDistinct(o);
                    }
                }
            }

            // Some projects expose Fail-Safe units under UnitGroup.Units only; Count on SafetyUnits can be unreliable.
            if (candidates.Count > 0)
            {
                return candidates;
            }

            var units = unitGroup == null ? null : GetPublicPropertyValue(unitGroup, "Units");
            foreach (var o in EnumerateCompositionObjects(units))
            {
                if (!IsPlcSafetyUnitCandidate(o, plcSafetyUnitReflectType))
                {
                    continue;
                }

                candidates.Add(o);
            }

            return candidates;
        }

        private static bool IsPlcSafetyUnitCandidate(object o, Type plcSafetyUnitReflectType)
        {
            if (o == null)
            {
                return false;
            }

            if (plcSafetyUnitReflectType != null && plcSafetyUnitReflectType.IsInstanceOfType(o))
            {
                return true;
            }

            var fn = o.GetType().FullName;
            return fn != null
                && fn.IndexOf("Siemens.Engineering", StringComparison.Ordinal) >= 0
                && fn.EndsWith(".PlcSafetyUnit", StringComparison.Ordinal);
        }

        private static string TryDescribeCompositionCountHint(object composition)
        {
            if (composition == null)
            {
                return "SafetyUnits=<null>";
            }

            try
            {
                var p = composition.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public);
                if (p == null)
                {
                    return composition.GetType().FullName + " (no public Count)";
                }

                var v = p.GetValue(composition, null);
                return "SafetyUnits.Count=" + (v ?? "?") + "; type=" + composition.GetType().FullName;
            }
            catch
            {
                return composition.GetType().FullName ?? "SafetyUnits=?";
            }
        }

        private static object ResolvePlcSafetyUnit(Assembly asm, object plcSoftware, string safetyUnitName)
        {
            var providerType = ResolveOpennessReflectTypePreferLoadedFromContext(plcSoftware, asm, PlcUnitProviderTypeName);
            if (providerType == null)
            {
                throw new InvalidOperationException("Type not found: " + PlcUnitProviderTypeName);
            }

            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(plcSoftware, providerType);
            if (provider == null)
            {
                throw new InvalidOperationException(
                    "GetService<PlcUnitProvider>() returned null. This PLC may not support software units / fail-safe SW structure expected for SafetyAdministration.");
            }

            var unitGroup = GetPublicPropertyValue(provider, "UnitGroup");
            if (unitGroup == null)
            {
                throw new InvalidOperationException("PlcUnitProvider.UnitGroup is null.");
            }

            var safetyUnits = GetPublicPropertyValue(unitGroup, "SafetyUnits");
            if (safetyUnits == null)
            {
                throw new InvalidOperationException("PlcUnitSystemGroup.SafetyUnits is null.");
            }

            var plcSafetyUnitReflect =
                ResolveOpennessReflectTypePreferLoadedFromContext(plcSoftware, asm, "Siemens.Engineering.SW.Units.PlcSafetyUnit");
            var candidates = TryCollectPlcSafetyUnitCandidates(unitGroup, safetyUnits, plcSafetyUnitReflect);
            if (candidates.Count == 0)
            {
                throw new InvalidOperationException(
                    "No PlcSafetyUnit: Siemens Openness requires a system SafetyUnit entry (typically SafetyUnits.Find(\"SafetyUnit\")) under PlcSoftware software units "
                    + "for fail-safe PLC projects that use Managed Fail-safe in software units -- see TIA Portal global setting "
                    + "ManagementOfFailsafeInSoftwareUnitsEnvironment / project creation as fail-safe PLC with software units. "
                    + "Diagnostics at failure: "
                    + TryDescribeCompositionCountHint(safetyUnits));
            }

            if (!string.IsNullOrWhiteSpace(safetyUnitName))
            {
                var want = safetyUnitName.Trim();
                foreach (var c in candidates)
                {
                    var n = TiaOpennessProjectOperations.GetStringProperty(c, "Name");
                    if (n != null && string.Equals(n, want, StringComparison.OrdinalIgnoreCase))
                    {
                        return c;
                    }
                }

                var findMethod = safetyUnits.GetType().GetMethod(
                    "Find",
                    BindingFlags.Instance | BindingFlags.Public,
                    null,
                    new[] { typeof(string) },
                    null);
                if (findMethod != null)
                {
                    try
                    {
                        var found = findMethod.Invoke(safetyUnits, new object[] { want });
                        if (found != null)
                        {
                            return found;
                        }
                    }
                    catch (TargetInvocationException ex)
                    {
                        throw UnwrapInvocation(ex);
                    }
                }

                throw new InvalidOperationException("PlcSafetyUnit not found: " + want);
            }

            if (candidates.Count > 1)
            {
                throw new ArgumentException(
                    "Multiple PlcSafetyUnit instances exist; pass safetyUnit (name) to select one.",
                    nameof(safetyUnitName));
            }

            return candidates[0];
        }

        private static System.Collections.IEnumerable AsEnumerable(object composition)
        {
            if (composition is System.Collections.IEnumerable e)
            {
                return e;
            }

            return new object[0];
        }

        private static bool ReadBoolProperty(object target, string name)
        {
            var p = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                throw new InvalidOperationException("Property not found on SafetyAdministration: " + name);
            }

            try
            {
                var v = p.GetValue(target, null);
                return v != null && Convert.ToBoolean(v, CultureInfo.InvariantCulture);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static void InvokeVoidParameterless(object target, string methodName)
        {
            var m = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null)
            {
                throw new InvalidOperationException("Method not found: " + methodName + "()");
            }

            try
            {
                m.Invoke(target, null);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static void InvokeVoidSecureString(object target, string methodName, string password)
        {
            var m = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(SecureString) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Method not found: " + methodName + "(SecureString)");
            }

            SecureString sec = null;
            try
            {
                sec = ToSecureString(password);
                m.Invoke(target, new object[] { sec });
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
            finally
            {
                sec?.Dispose();
            }
        }

        private static object GetPublicPropertyValue(object o, string name)
        {
            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return null;
            }

            try
            {
                return p.GetValue(o, null);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static SecureString ToSecureString(string password)
        {
            var s = new SecureString();
            foreach (var c in password)
            {
                s.AppendChar(c);
            }

            s.MakeReadOnly();
            return s;
        }

        private static InvalidOperationException UnwrapInvocation(TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            return new InvalidOperationException(inner.Message, inner);
        }
    }
}
