// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Reflection;
using System.Security;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// CPU confidential PLC configuration protection via <c>PlcMasterSecretConfigurator</c> (Openness HW feature).
    /// </summary>
    internal static class TiaOpennessPlcMasterSecretOperations
    {
        private const string ConfiguratorTypeNameFeatures = "Siemens.Engineering.HW.Features.PlcMasterSecretConfigurator";
        private const string ConfiguratorTypeNameHw = "Siemens.Engineering.HW.PlcMasterSecretConfigurator";

        public static object GetMasterSecretConfiguration(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var configurator = ResolveConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
            var mode = ReadMasterSecretConfiguration(configurator);
            return new
            {
                masterSecretConfiguration = mode.ToString(),
                masterSecretConfigurationValue = (int)mode,
                protectConfidentialPlcConfigurationEnabled = mode != MasterSecretMode.None
            };
        }

        public static object UnprotectConfidentialPlcConfiguration(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string password)
        {
            var configurator = ResolveConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
            var mode = ReadMasterSecretConfiguration(configurator);
            if (mode == MasterSecretMode.None)
            {
                return new
                {
                    unprotected = true,
                    alreadyDisabled = true,
                    masterSecretConfiguration = mode.ToString()
                };
            }

            switch (mode)
            {
                case MasterSecretMode.WithoutPassword:
                    InvokeParameterless(configurator, "Unprotect");
                    break;
                case MasterSecretMode.WithPassword:
                    if (string.IsNullOrEmpty(password))
                    {
                        throw new ArgumentException(
                            "password is required to disable confidential PLC configuration when a master secret password is set.");
                    }

                    InvokeSecureString(configurator, "Unprotect", password);
                    break;
                case MasterSecretMode.WithPasswordAllDataProtection:
                    if (string.IsNullOrEmpty(password))
                    {
                        throw new ArgumentException(
                            "password is required to disable confidential PLC configuration when full data protection is enabled.");
                    }

                    UnprotectAllDataProtection(tiaPortalInstance, tiaPortalType, projectKey, configurator, password);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported MasterSecretConfiguration: " + mode);
            }

            var after = ReadMasterSecretConfiguration(configurator);
            return new
            {
                unprotected = after == MasterSecretMode.None,
                previousMasterSecretConfiguration = mode.ToString(),
                masterSecretConfiguration = after.ToString(),
                masterSecretConfigurationValue = (int)after
            };
        }

        /// <summary>
        /// WithPasswordAllDataProtection → None. UnprotectAllPlcConfiguration takes no password and only
        /// Unprotect(SecureString) checks the master secret (manual "Managing PLC Master Secret in PLCs"), so a wrong password
        /// would leave the CPU downgraded to WithPassword. Both calls run in one undo transaction, and when Unprotect fails
        /// the all-data protection is switched on again with ProtectAllPlcConfiguration (documented for a CPU whose master
        /// secret is configured); the error reports the state the CPU is left in.
        /// </summary>
        private static void UnprotectAllDataProtection(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, object configurator, string password)
        {
            if (!HasPublicMethod(configurator, "UnprotectAllPlcConfiguration"))
            {
                InvokeSecureString(configurator, "Unprotect", password);
                return;
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "PLC master secret unprotect",
                () =>
                {
                    InvokeParameterless(configurator, "UnprotectAllPlcConfiguration");
                    try
                    {
                        InvokeSecureString(configurator, "Unprotect", password);
                    }
                    catch (Exception unprotectError)
                    {
                        string restore;
                        try
                        {
                            if (ReadMasterSecretConfiguration(configurator) == MasterSecretMode.WithPassword
                                && HasPublicMethod(configurator, "ProtectAllPlcConfiguration"))
                            {
                                InvokeParameterless(configurator, "ProtectAllPlcConfiguration");
                            }

                            restore = "the CPU is now " + ReadMasterSecretConfiguration(configurator) + ".";
                        }
                        catch (Exception restoreError)
                        {
                            restore = "restoring the all-data protection failed (" + restoreError.Message + "); check the CPU with "
                                + "TiaProjectSecurity(plcMasterSecretGet).";
                        }

                        throw new TiaMcpException(
                            McpErrorCodes.PermissionDenied,
                            "Unprotect(password) failed: " + unprotectError.Message + " The all-data protection was removed before the "
                            + "password check; " + restore,
                            "Pass the PLC Master Secret password set with TiaProjectSecurity(plcMasterSecretProtect); ask the user, never guess.",
                            unprotectError);
                    }

                    return null;
                });
        }

        /// <summary>
        /// Switches on "Protect confidential PLC configuration data" with a master secret password via
        /// <c>PlcMasterSecretConfigurator.Protect(SecureString)</c>. A CPU that already has a password is left unchanged.
        /// </summary>
        public static object ProtectConfidentialPlcConfiguration(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string password)
        {
            if (string.IsNullOrEmpty(password))
            {
                throw new ArgumentException("args.password (the new master secret password; ask the user) is required.");
            }

            var configurator = ResolveConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
            var mode = ReadMasterSecretConfiguration(configurator);
            if (mode == MasterSecretMode.WithPassword || mode == MasterSecretMode.WithPasswordAllDataProtection)
            {
                return new
                {
                    @protected = true,
                    alreadyProtected = true,
                    masterSecretConfiguration = mode.ToString(),
                    hint = "The CPU already has a master secret password; it was not changed."
                };
            }

            InvokeSecureString(configurator, "Protect", password);
            var after = ReadMasterSecretConfiguration(configurator);
            return new
            {
                @protected = after == MasterSecretMode.WithPassword || after == MasterSecretMode.WithPasswordAllDataProtection,
                previousMasterSecretConfiguration = mode.ToString(),
                masterSecretConfiguration = after.ToString(),
                masterSecretConfigurationValue = (int)after,
                nextSteps = new[] { "TiaDeviceItem(compile) on the CPU or TiaProject(compile)." }
            };
        }

        private static object ResolveConfigurator(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(
                    project,
                    deviceKey?.Trim() ?? string.Empty,
                    out var device,
                    out var hint))
            {
                throw new InvalidOperationException("Device not found: " + (hint ?? deviceKey));
            }

            object cpu;
            if (!string.IsNullOrWhiteSpace(deviceItemPath))
            {
                if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                        tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath.Trim(), out cpu, out var itemHint))
                {
                    throw new TiaMcpException(McpErrorCodes.NotFound, "CPU DeviceItem not found: " + deviceItemPath + ".", itemHint);
                }
            }
            else
            {
                var cpuItems = TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(device, asm);
                if (cpuItems.Count == 0)
                {
                    throw new InvalidOperationException("No CPU DeviceItem found under device: " + deviceKey);
                }

                if (cpuItems.Count > 1)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "'" + deviceKey + "' has " + cpuItems.Count + " CPUs: "
                        + string.Join(", ", cpuItems.Select(c => TiaOpennessProjectOperations.GetStringProperty(c, "Name"))) + ".",
                        "Pass deviceItemPath of one CPU; an R/H system needs the call for both CPUs.");
                }

                cpu = cpuItems[0];
            }

            var configurator = TryGetConfigurator(asm, cpu);
            if (configurator == null)
            {
                throw new InvalidOperationException(
                    "GetService<PlcMasterSecretConfigurator>() returned null for CPU on device: " + deviceKey);
            }

            return configurator;
        }

        /// <summary>MasterSecretConfiguration of a CPU DeviceItem as text; null when the CPU has no configurator.</summary>
        internal static string TryReadMasterSecretConfiguration(Assembly asm, object cpu)
        {
            var configurator = TryGetConfigurator(asm, cpu);
            return configurator == null ? null : ReadMasterSecretConfiguration(configurator).ToString();
        }

        private static object TryGetConfigurator(Assembly asm, object cpu)
        {
            var configurator = TiaOpennessEngineeringServiceInfos.TryGetServiceByRegisteredType(
                cpu,
                t => t != null && t.Name.IndexOf("PlcMasterSecretConfigurator", StringComparison.Ordinal) >= 0);
            if (configurator == null)
            {
                var configuratorType = asm.GetType(ConfiguratorTypeNameFeatures, false, false)
                    ?? asm.GetType(ConfiguratorTypeNameHw, false, false);
                if (configuratorType != null)
                {
                    configurator = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, configuratorType);
                }
            }

            return configurator;
        }

        private static MasterSecretMode ReadMasterSecretConfiguration(object configurator)
        {
            var value = GetPublicPropertyValue(configurator, "MasterSecretConfiguration");
            if (value == null)
            {
                return MasterSecretMode.None;
            }

            try
            {
                return (MasterSecretMode)Convert.ToInt32(value);
            }
            catch
            {
                return Enum.TryParse(value.ToString(), out MasterSecretMode parsed) ? parsed : MasterSecretMode.None;
            }
        }

        private static bool HasPublicMethod(object target, string methodName) =>
            target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public) != null;

        private static void InvokeParameterless(object target, string methodName)
        {
            var m = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null)
            {
                throw new InvalidOperationException("Method not found: " + methodName + "()");
            }

            try
            {
                m.Invoke(target, Array.Empty<object>());
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static void InvokeSecureString(object target, string methodName, string password)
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

        private static SecureString ToSecureString(string password)
        {
            var s = new SecureString();
            if (string.IsNullOrEmpty(password))
            {
                return s;
            }

            foreach (var ch in password)
            {
                s.AppendChar(ch);
            }

            return s;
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

        private static Exception UnwrapInvocation(TargetInvocationException ex) =>
            ex.InnerException ?? ex;

        private enum MasterSecretMode
        {
            None = 0,
            WithPassword = 1,
            WithoutPassword = 2,
            WithPasswordAllDataProtection = 3
        }
    }
}
