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
    /// Connection targets, go online and download of a PLC via Openness OnlineProvider / DownloadProvider (services of the
    /// CPU DeviceItem). The PG/PC interface (e.g. PLCSIM for S7-PLCSIM in Softbus mode) is applied to both
    /// providers' ConnectionConfiguration. Download configurations are answered by TiaOpennessDownloadSupport (stop,
    /// consistent download, overwrite, start) and reported back; password requests get the caller's credentials when given.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private const string DownloadProviderTypeName = "Siemens.Engineering.Download.DownloadProvider";

        /// <summary>Modes, PG/PC interfaces and target interfaces of the CPU connection configuration.</summary>
        public static object GetConnectionTargets(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, bool scanAccessible)
        {
            var target = SingleOnlineTarget(tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var configuration = GetProperty(target.Provider, "Configuration")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "OnlineProvider.Configuration not available.");
            var modes = new List<object>();
            foreach (var mode in AsEnumerable(GetProperty(configuration, "Modes")))
            {
                var interfaces = new List<object>();
                foreach (var pc in AsEnumerable(GetProperty(mode, "PcInterfaces")))
                {
                    object accessible = null;
                    if (scanAccessible)
                    {
                        try
                        {
                            accessible = AsEnumerable(InvokeMethodNamed(pc, "GetAccessibleDevices", new object[0]))
                                .Select(d => DescribeAccessibleDevice(d))
                                .ToArray();
                        }
                        catch (Exception ex)
                        {
                            accessible = new { error = DescribeOpennessError(ex) };
                        }
                    }

                    interfaces.Add(new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(pc, "Name"),
                        number = TryGetProperty(pc, "Number"),
                        targetInterfaces = AsEnumerable(GetProperty(pc, "TargetInterfaces")).Select(t => TiaOpennessProjectOperations.GetStringProperty(t, "Name")).ToArray(),
                        subnets = AsEnumerable(GetProperty(pc, "Subnets")).Select(s => TiaOpennessProjectOperations.GetStringProperty(s, "Name")).ToArray(),
                        accessibleDevices = accessible
                    });
                }

                modes.Add(new { name = TiaOpennessProjectOperations.GetStringProperty(mode, "Name"), pcInterfaces = interfaces.ToArray() });
            }

            return new
            {
                device = target.Info.DevicePath,
                cpu = target.Info.CpuName,
                state = ReadOnlineState(target.Provider),
                isConfigured = TryGetNullableBool(configuration, "IsConfigured"),
                modes = modes.ToArray()
            };
        }

        /// <summary>
        /// Applies mode / PG-PC interface / target interface to the online and download configuration of the CPU. Refused
        /// while the CPU is online (manual "Accessing parameters of an online connection": ApplyConfiguration throws then).
        /// </summary>
        public static object ConfigureConnection(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string mode, string pcInterface, int pcInterfaceNumber, string targetInterface)
        {
            var target = SingleOnlineTarget(tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var state = ReadOnlineState(target.Provider);
            if (IsOnlineState(state))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OnlineMode,
                    "The connection of '" + target.Info.DevicePath + "' cannot be configured while the CPU is " + state + ".",
                    "Call TiaDevice(goOffline) first, then configure the connection and go online again.");
            }

            var applied = ApplyConnection(target, tiaPortalType, mode, pcInterface, pcInterfaceNumber, targetInterface);
            return new
            {
                device = target.Info.DevicePath,
                cpu = target.Info.CpuName,
                configured = applied.OnlineConfigured != false && applied.DownloadConfigured != false,
                onlineConfigured = applied.OnlineConfigured,
                downloadConfigured = applied.DownloadConfigured,
                applied = applied.Description
            };
        }

        /// <summary>
        /// OnlineProvider.GoOnline after an optional connection configuration, or GoOnline(ConfigurationAddress) to an IP
        /// address other than the project address (Openness V21, S7-1200/1500 only; the address is created on the PG/PC
        /// interface with ConfigurationAddressComposition.Create).
        /// </summary>
        public static object GoOnline(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string mode, string pcInterface, int pcInterfaceNumber, string targetInterface,
            bool trustCertificate, string targetAddress = null, TiaOpennessDownloadSupport.CpuCredentials credentials = null)
        {
            var target = SingleOnlineTarget(tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            // Going online to an online PLC has no effect (manual "Setting PLC Online"), and ApplyConfiguration throws while
            // the PLC is online ("Accessing parameters of an online connection"): the state is read before anything is applied.
            var previous = ReadOnlineState(target.Provider);
            var alreadyOnline = IsOnlineState(previous);
            object applied = null;
            object customAddress = null;
            if (!string.IsNullOrWhiteSpace(targetAddress))
            {
                RequireArg(pcInterface, "pcInterface", "tia.project.device.go_online with targetAddress");
                // Safety: the custom address must be allowed like the project address (real CPUs on the LAN stay unreachable).
                AllowedTargetAddresses.Refuse(new[] { targetAddress.Trim() }, "GoOnline", AllowedTargetAddresses.OnlineAccess.Read);
                var pc = ResolvePcInterface(GetProperty(target.Provider, "Configuration"), mode, pcInterface, pcInterfaceNumber, out applied);
                if (alreadyOnline)
                {
                    TiaMcpCallContext.AddNotice(
                        "The CPU is already " + previous + "; targetAddress was not applied. Call TiaDevice(goOffline) first to connect to another address.");
                }
                else
                {
                    customAddress = InvokeMethodNamed(GetProperty(pc, "Addresses"), "Create", new object[] { targetAddress.Trim() });
                }
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(pcInterface))
                {
                    if (alreadyOnline)
                    {
                        TiaMcpCallContext.AddNotice(
                            "The CPU is already " + previous + "; the connection (mode, pcInterface, targetInterface) was not applied. "
                            + "Call TiaDevice(goOffline) first to change it.");
                    }
                    else
                    {
                        var connection = ApplyConnection(target, tiaPortalType, mode, pcInterface, pcInterfaceNumber, targetInterface);
                        if (connection.OnlineConfigured == false)
                        {
                            throw new TiaMcpException(
                                McpErrorCodes.OpennessError,
                                "OnlineProvider.Configuration.ApplyConfiguration returned false for '" + target.Info.DevicePath + "'; the connection was not set.",
                                "Check mode, pcInterface and targetInterface with TiaDevice(connectionTargetsList).");
                        }

                        applied = connection.Description;
                    }
                }

                // Safety: connect only to allowed addresses (real CPUs on the LAN stay unreachable); TIA connects to the project address of the CPU.
                AllowedTargetAddresses.Refuse(CpuInterfaceAddresses(CpuOfOnlineTarget(target)), "GoOnline", AllowedTargetAddresses.OnlineAccess.Read);
            }

            var state = previous;
            var legitimation = new List<object>();
            var legitimationIssues = new List<string>();
            if (!alreadyOnline)
            {
                using (OnlineLegitimationScope.Attach(GetProperty(target.Provider, "Configuration"), trustCertificate, legitimation, credentials, legitimationIssues))
                try
                {
                    if (customAddress == null)
                    {
                        InvokeMethodNamed(target.Provider, "GoOnline", new object[0]);
                    }
                    else
                    {
                        var goOnline = target.Provider.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                            .FirstOrDefault(m => m.Name == "GoOnline" && m.GetParameters().Length == 1)
                            ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "OnlineProvider.GoOnline(ConfigurationAddress) is not available (Openness V21 or later, S7-1200/1500).");
                        InvokeUnwrapped(goOnline, target.Provider, new[] { customAddress });
                    }
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && IsUntrustedDeviceError(DescribeOpennessError(ex)))
                {
                    // The CPU answers, but TIA Portal does not trust its certificate: not an address or route problem.
                    throw new TiaMcpException(McpErrorCodes.PermissionDenied, DescribeOpennessError(ex), UntrustedDeviceHint);
                }
                catch (Exception ex) when (IsUnreachableTargetError(ex))
                {
                    // The Openness text ("Changing to online mode failed") would otherwise map to ONLINE_MODE and suggest going offline.
                    throw new TiaMcpException(
                        McpErrorCodes.OpennessError,
                        DescribeOpennessError(ex),
                        "The CPU does not answer at " + (targetAddress?.Trim() ?? "its project address") + ": check the address, the route from "
                        + "the PG/PC interface (TiaDevice(connectionTargetsList)) and that the CPU or PLCSIM instance is running.");
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && legitimationIssues.Count > 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.PermissionDenied,
                        "GoOnline failed after online legitimation requests were not answered: " + string.Join("; ", legitimationIssues) + ". " + DescribeOpennessError(ex),
                        "Pass trustCertificate true after checking the certificate, password for the read access password, "
                        + "or userName / password / userType for user authentication.",
                        ex);
                }

                state = ReadOnlineState(target.Provider);
            }

            if (!IsOnlineState(state))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "GoOnline ended in state " + state + " for '" + target.Info.DevicePath + "'.",
                    "Check the PG/PC interface with TiaDevice(connectionTargetsList); for S7-PLCSIM the instance must be powered on (TiaPlcSim(list), TiaPlcSim(powerOn)) and the CPU downloaded once.");
            }

            return new
            {
                device = target.Info.DevicePath,
                cpu = target.Info.CpuName,
                targetAddress = targetAddress?.Trim(),
                previousState = previous,
                state,
                alreadyOnline,
                applied,
                legitimation = legitimation.ToArray(),
                legitimationIssues = legitimationIssues.Count == 0 ? null : legitimationIssues.ToArray()
            };
        }

        /// <summary>
        /// DownloadProvider.Download(target, preConfigurationDelegate, postConfigurationDelegate, options). Hardware and / or
        /// software (or only changes); the CPU is stopped when needed (StopModules: StopAll) and started afterwards
        /// (StartModules: StartModule).
        /// </summary>
        public static object DownloadPlc(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string options,
            string mode,
            string pcInterface,
            int pcInterfaceNumber,
            string targetInterface,
            string expectedAddress,
            bool trustCertificate,
            TiaOpennessDownloadSupport.CpuCredentials credentials = null,
            bool? startAfterDownload = null,
            string userManagementData = null)
        {
            var selections = TiaOpennessDownloadSupport.PlcDownloadSelections(startAfterDownload, userManagementData);
            var target = SingleOnlineTarget(tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var cpu = CpuOfOnlineTarget(target);
            var providerType = tiaPortalType.Assembly.GetType(DownloadProviderTypeName, false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, DownloadProviderTypeName + " not found.");
            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "CPU '" + target.Info.CpuName + "' offers no DownloadProvider.");
            var configuration = GetProperty(provider, "Configuration");
            var targetConfiguration = string.IsNullOrWhiteSpace(pcInterface)
                ? null
                : ResolveTargetInterface(configuration, mode, pcInterface, pcInterfaceNumber, targetInterface, out _);
            if (targetConfiguration == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "pcInterface is required for the download target (e.g. PLCSIM for S7-PLCSIM).",
                    "TiaDevice(connectionTargetsList) lists modes, PG/PC interfaces and target interfaces.");
            }

            // Safety: the caller names the address it expects to load into; refuse any other target (e.g. real CPUs on the LAN).
            RequireArg(expectedAddress, "expectedAddress", "tia.project.device.download");
            var targetAddresses = AsEnumerable(GetProperty(targetConfiguration, "Addresses"))
                .Select(a => TiaOpennessProjectOperations.GetStringProperty(a, "Address"))
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .ToArray();
            if (targetAddresses.Length == 0)
            {
                // Target interfaces of a never-loaded CPU carry no address: TIA connects to the project address of the CPU.
                targetAddresses = CpuInterfaceAddresses(cpu).ToArray();
            }
            AllowedTargetAddresses.Refuse(targetAddresses.Concat(new[] { expectedAddress.Trim() }), "Download", AllowedTargetAddresses.OnlineAccess.Write);
            if (!targetAddresses.Contains(expectedAddress.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Download refused: the target interface addresses (" + (targetAddresses.Length == 0 ? "none" : string.Join(", ", targetAddresses))
                    + ") do not contain expectedAddress " + expectedAddress.Trim() + ".",
                    "Set the CPU interface address in the project (TiaNetworkNode(setIpv4)) to the intended target, compile, and retry.");
            }

            var download = provider.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Download" && m.GetParameters().Length == 4)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "DownloadProvider.Download(IConfiguration, pre, post, DownloadOptions) not found.");
            var parameters = download.GetParameters();
            var optionsValue = TiaOpennessDownloadSupport.ParseDownloadOptions(
                parameters[3].ParameterType, string.IsNullOrWhiteSpace(options) ? "Hardware,Software" : options);
            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>();
            // The PG/PC interface PLCSIM (manual "Accessing parameters of an online connection") means a simulated CPU.
            var simulationTarget = IsPlcSimInterface(pcInterface);
            var pre = TiaOpennessDownloadSupport.CreateDelegate(parameters[1].ParameterType, false, log, credentials, simulationTarget, selections);
            var post = TiaOpennessDownloadSupport.CreateDelegate(parameters[2].ParameterType, true, log, credentials, simulationTarget, selections);
            // Openness downloads only offline; an online connection of this CPU is closed first.
            var wasOnline = IsOnlineState(ReadOnlineState(target.Provider));
            if (wasOnline)
            {
                InvokeMethodNamed(target.Provider, "GoOffline", new object[0]);
            }

            var legitimation = new List<object>();
            var legitimationIssues = new List<string>();
            object result;
            using (OnlineLegitimationScope.Attach(configuration, trustCertificate, legitimation, credentials, legitimationIssues))
            {
                try
                {
                    result = TiaOpennessDownloadSupport.RunReportingCredentialIssues(
                        () => InvokeUnwrapped(download, provider, new[] { targetConfiguration, pre, post, optionsValue }), log, "Download");
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && IsUntrustedDeviceError(DescribeOpennessError(ex)))
                {
                    throw new TiaMcpException(McpErrorCodes.PermissionDenied, DescribeOpennessError(ex), UntrustedDeviceHint);
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && IsConnectToModuleError(DescribeOpennessError(ex)))
                {
                    // Openness names no reason here; going online to the same target does.
                    throw new TiaMcpException(
                        McpErrorCodes.OpennessError,
                        DescribeOpennessError(ex),
                        "The download could not connect and Openness names no reason. Call TiaDevice(goOnline) for the same CPU: it tells "
                        + "whether the CPU does not answer, its certificate is not trusted (then pass trustCertificate true after "
                        + "checking the certificate) or a password is missing.");
                }
            }

            var credentialIssues = TiaOpennessDownloadSupport.CredentialIssues(log).Concat(legitimationIssues).ToArray();

            var state = TryGetProperty(result, "State")?.ToString();
            var messages = new List<object>();
            CollectDownloadMessages(GetProperty(result, "Messages"), 0, messages);
            return new
            {
                device = target.Info.DevicePath,
                cpu = target.Info.CpuName,
                options = optionsValue.ToString(),
                targetAddresses,
                wentOfflineFirst = wasOnline,
                state,
                errorCount = TryGetProperty(result, "ErrorCount"),
                warningCount = TryGetProperty(result, "WarningCount"),
                legitimation = legitimation.ToArray(),
                credentialIssues = credentialIssues.Length == 0 ? null : credentialIssues,
                configurations = log.Select(e => new { phase = e.Phase, configuration = e.Type, message = e.Message, action = e.Action, value = e.Value }).ToArray(),
                messages = messages.ToArray(),
                onlineState = ReadOnlineState(target.Provider)
            };
        }

        /// <summary>
        /// DownloadProvider.Download(DirectoryInfo, DownloadConfigurationDelegate) (manual "Downloading PLC to a Windows
        /// folder"): writes the SIMATIC memory card content of the PLC into a local folder without a connection to a CPU or
        /// simulation. OverwriteOnMemoryCard is answered with Load, TargetForSoftware with CPU or, for simulation, with
        /// PlcSimulationAdvanced. The folder must be empty or not exist yet, so nothing of the caller is overwritten.
        /// </summary>
        public static object DownloadPlcToFolder(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string targetDirectory, bool simulation)
        {
            RequireArg(targetDirectory, "targetDirectory", "tia.project.device.download_to_folder");
            var directory = new System.IO.DirectoryInfo(System.IO.Path.GetFullPath(targetDirectory.Trim()));
            if (directory.Exists && directory.EnumerateFileSystemInfos().Any())
            {
                throw new TiaMcpException(
                    McpErrorCodes.AlreadyExists,
                    "targetDirectory '" + directory.FullName + "' is not empty.",
                    "Pass a new or empty folder; the download never overwrites existing files.");
            }

            var target = SingleOnlineTarget(tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var cpu = CpuOfOnlineTarget(target);
            var providerType = tiaPortalType.Assembly.GetType(DownloadProviderTypeName, false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, DownloadProviderTypeName + " not found.");
            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "CPU '" + target.Info.CpuName + "' offers no DownloadProvider.");
            var download = provider.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Download" && m.GetParameters().Length == 2
                    && m.GetParameters()[0].ParameterType == typeof(System.IO.DirectoryInfo))
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotSupportedInVersion,
                    "DownloadProvider.Download(DirectoryInfo, DownloadConfigurationDelegate) is not available in this Openness version.");
            if (!directory.Exists)
            {
                directory.Create();
            }

            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>();
            var callback = TiaOpennessDownloadSupport.CreateDelegate(download.GetParameters()[1].ParameterType, false, log, null, simulation);
            var result = TiaOpennessDownloadSupport.RunReportingCredentialIssues(
                () => InvokeUnwrapped(download, provider, new[] { (object)directory, callback }), log, "Download");
            var messages = new List<object>();
            CollectDownloadMessages(GetProperty(result, "Messages"), 0, messages);
            var state = TryGetProperty(result, "State")?.ToString();
            if (simulation && state == "Error"
                && messages.Any(m => (TryGetProperty(m, "message") as string ?? string.Empty).IndexOf("cannot be simulated", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                TiaMcpCallContext.AddNotice(
                    "Blocks without simulation support: enable TiaDevice(plcSimulationSet), recompile the PLC and repeat, or pass simulation false for a real CPU.");
            }

            directory.Refresh();
            var files = directory.Exists ? directory.EnumerateFiles("*", System.IO.SearchOption.AllDirectories).ToList() : new List<System.IO.FileInfo>();
            return new
            {
                device = target.Info.DevicePath,
                cpu = target.Info.CpuName,
                targetDirectory = directory.FullName,
                simulation,
                state,
                errorCount = TryGetProperty(result, "ErrorCount"),
                warningCount = TryGetProperty(result, "WarningCount"),
                fileCount = files.Count,
                bytes = files.Sum(f => f.Length),
                configurations = log.Select(e => new { phase = e.Phase, configuration = e.Type, message = e.Message, action = e.Action, value = e.Value }).ToArray(),
                messages = messages.ToArray()
            };
        }

        /// <summary>
        /// Simulation support and virtual PLC support (manual "Updating project properties": IsSimulationDuringBlockCompilationEnabled
        /// and IsVirtualPlcDuringBlockCompilationEnabled of the project, needed for S7-PLCSIM Advanced and virtual SINUMERIK
        /// controllers). The V21 DLL carries them on PlcSimulationSettingsProvider / VirtualPlcSettingsProvider; the project
        /// service is tried first, then the project attribute, then the provider of the only PLC.
        /// </summary>
        public static object SetPlcSimulationSupport(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, bool? enabled, bool? virtualPlc = null)
        {
            if (enabled == null && virtualPlc == null)
            {
                throw new ArgumentException("Pass enabled (simulation support) and / or virtualPlc (virtual PLC support).");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            object simulation = null;
            object virtualResult = null;
            if (enabled.HasValue)
            {
                simulation = SetSimulationSetting(
                    tiaPortalInstance, tiaPortalType, projectKey, deviceKey, project,
                    "Siemens.Engineering.SW.PlcSimulationSettingsProvider", "IsSimulationDuringBlockCompilationEnabled", enabled.Value);
            }

            if (virtualPlc.HasValue)
            {
                virtualResult = SetSimulationSetting(
                    tiaPortalInstance, tiaPortalType, projectKey, deviceKey, project,
                    "Siemens.Engineering.SW.VirtualPlcSettingsProvider", "IsVirtualPlcDuringBlockCompilationEnabled", virtualPlc.Value);
            }

            return new
            {
                simulation,
                virtualPlc = virtualResult,
                hint = enabled == true ? "Compile the PLC software so the blocks get simulation support (needed for TargetOption PlcSim and PLCSIM downloads)." : null
            };
        }

        private static object SetSimulationSetting(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, object project, string providerTypeName, string attribute, bool value)
        {
            var providerType = project.GetType().Assembly.GetType(providerTypeName, false)
                ?? AppDomain.CurrentDomain.GetAssemblies()
                    .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    .Select(a => a.GetType(providerTypeName, false))
                    .FirstOrDefault(t => t != null);
            var target = providerType == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(project, providerType);
            var source = "project service " + providerType?.Name;
            if (target == null && TryReadAttribute(project, attribute, out _))
            {
                target = project;
                source = "project attribute";
            }

            if (target == null && providerType != null)
            {
                // Older placement: the provider of a PLC (PlcSoftware or its CPU DeviceItem).
                var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.device.plc_simulation.set", out var deviceName);
                var cpu = GetProperty(GetProperty(sw, "Parent"), "Parent");
                target = GetGenericService(sw, providerType) ?? (cpu == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, providerType));
                source = "PLC " + deviceName;
            }

            if (target == null)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, attribute + " is not available in this TIA Portal / Openness installation.");
            }

            TryReadAttribute(target, attribute, out var before);
            SetOpennessValue(target, attribute, value);
            TryReadAttribute(target, attribute, out var after);
            return new { source, before, value = after };
        }

        /// <summary>Reads a CLR property or, when absent, the dynamic attribute of the same name.</summary>
        private static bool TryReadAttribute(object target, string attribute, out object value)
        {
            value = null;
            var property = target.GetType().GetProperty(attribute, BindingFlags.Instance | BindingFlags.Public);
            try
            {
                value = property != null ? property.GetValue(target, null) : InvokeMethod(target, "GetAttribute", new object[] { attribute });
                return true;
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is InvalidOperationException || ex is MissingMethodException)
            {
                // The object has no such attribute.
                return false;
            }
        }

        private static void CollectDownloadMessages(object composition, int depth, List<object> rows)
        {
            foreach (var m in AsEnumerable(composition))
            {
                if (rows.Count >= 300)
                {
                    return;
                }

                rows.Add(new
                {
                    depth,
                    state = TryGetProperty(m, "State")?.ToString(),
                    message = TiaOpennessProjectOperations.GetStringProperty(m, "Message")
                });
                CollectDownloadMessages(GetProperty(m, "Messages"), depth + 1, rows);
            }
        }

        /// <summary>Outcome of <see cref="ApplyConnection"/>: the Boolean results of both ApplyConfiguration calls (null: no download configuration).</summary>
        private sealed class AppliedConnection
        {
            public object Description;
            public bool? OnlineConfigured;
            public bool? DownloadConfigured;
        }

        /// <summary>
        /// ConnectionConfiguration.ApplyConfiguration on the online and the download configuration. The call returns whether the
        /// configuration was set (manual "Supporting secure S7 communication TLS"); a false result gets a notice.
        /// </summary>
        private static AppliedConnection ApplyConnection(OnlineTarget target, Type tiaPortalType, string mode, string pcInterface, int pcInterfaceNumber, string targetInterface)
        {
            RequireArg(pcInterface, "pcInterface", "tia.project.device.connection.configure");
            var onlineConfig = GetProperty(target.Provider, "Configuration");
            var onlineTarget = ResolveTargetInterface(onlineConfig, mode, pcInterface, pcInterfaceNumber, targetInterface, out var description);
            var applied = new AppliedConnection
            {
                Description = description,
                OnlineConfigured = ApplyConfigurationResult(onlineConfig, InvokeMethodNamed(onlineConfig, "ApplyConfiguration", new[] { onlineTarget }))
            };
            if (applied.OnlineConfigured == false)
            {
                TiaMcpCallContext.AddNotice("The online connection configuration was not set (ApplyConfiguration returned false).");
            }

            var providerType = tiaPortalType.Assembly.GetType(DownloadProviderTypeName, false);
            var download = providerType == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(CpuOfOnlineTarget(target), providerType);
            var downloadConfig = download == null ? null : GetProperty(download, "Configuration");
            if (downloadConfig != null)
            {
                var downloadTarget = ResolveTargetInterface(downloadConfig, mode, pcInterface, pcInterfaceNumber, targetInterface, out _);
                applied.DownloadConfigured = ApplyConfigurationResult(downloadConfig, InvokeMethodNamed(downloadConfig, "ApplyConfiguration", new[] { downloadTarget }));
                if (applied.DownloadConfigured == false)
                {
                    TiaMcpCallContext.AddNotice("The download connection configuration was not set (ApplyConfiguration returned false).");
                }
            }

            return applied;
        }

        /// <summary>The Boolean ApplyConfiguration returned, else ConnectionConfiguration.IsConfigured read back.</summary>
        private static bool? ApplyConfigurationResult(object configuration, object returned)
        {
            return returned is bool b ? b : TryGetNullableBool(configuration, "IsConfigured");
        }

        /// <summary>ConfigurationMode → ConfigurationPcInterface of a ConnectionConfiguration (online, download or upload).</summary>
        private static object ResolvePcInterface(object configuration, string mode, string pcInterface, int pcInterfaceNumber, out object description)
        {
            var modeName = string.IsNullOrWhiteSpace(mode) ? "PN/IE" : mode.Trim();
            var modeObject = AsEnumerable(GetProperty(configuration, "Modes"))
                .FirstOrDefault(m => string.Equals(TiaOpennessProjectOperations.GetStringProperty(m, "Name"), modeName, StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Connection mode not found: " + modeName + ".",
                    "Modes: " + string.Join(", ", AsEnumerable(GetProperty(configuration, "Modes")).Select(m => TiaOpennessProjectOperations.GetStringProperty(m, "Name"))));
            var pcs = AsEnumerable(GetProperty(modeObject, "PcInterfaces")).ToList();
            var pc = pcs.FirstOrDefault(p =>
                    string.Equals(TiaOpennessProjectOperations.GetStringProperty(p, "Name"), pcInterface.Trim(), StringComparison.OrdinalIgnoreCase)
                    && (pcInterfaceNumber <= 0 || Equals(TryGetProperty(p, "Number"), pcInterfaceNumber)))
                ?? pcs.FirstOrDefault(p => (TiaOpennessProjectOperations.GetStringProperty(p, "Name") ?? string.Empty).IndexOf(pcInterface.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "PG/PC interface not found in mode " + modeName + ": " + pcInterface.Trim() + ".",
                    "Interfaces: " + string.Join(", ", pcs.Select(p => TiaOpennessProjectOperations.GetStringProperty(p, "Name"))));
            description = new
            {
                mode = modeName,
                pcInterface = TiaOpennessProjectOperations.GetStringProperty(pc, "Name"),
                pcInterfaceNumber = TryGetProperty(pc, "Number")
            };
            return pc;
        }

        private static object ResolveTargetInterface(
            object configuration, string mode, string pcInterface, int pcInterfaceNumber, string targetInterface, out object description)
        {
            var modeName = string.IsNullOrWhiteSpace(mode) ? "PN/IE" : mode.Trim();
            var modeObject = AsEnumerable(GetProperty(configuration, "Modes"))
                .FirstOrDefault(m => string.Equals(TiaOpennessProjectOperations.GetStringProperty(m, "Name"), modeName, StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Connection mode not found: " + modeName + ".",
                    "Modes: " + string.Join(", ", AsEnumerable(GetProperty(configuration, "Modes")).Select(m => TiaOpennessProjectOperations.GetStringProperty(m, "Name"))));
            var pcs = AsEnumerable(GetProperty(modeObject, "PcInterfaces")).ToList();
            var pc = pcs.FirstOrDefault(p =>
                    string.Equals(TiaOpennessProjectOperations.GetStringProperty(p, "Name"), pcInterface.Trim(), StringComparison.OrdinalIgnoreCase)
                    && (pcInterfaceNumber <= 0 || Equals(TryGetProperty(p, "Number"), pcInterfaceNumber)))
                ?? pcs.FirstOrDefault(p => (TiaOpennessProjectOperations.GetStringProperty(p, "Name") ?? string.Empty).IndexOf(pcInterface.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "PG/PC interface not found in mode " + modeName + ": " + pcInterface.Trim() + ".",
                    "Interfaces: " + string.Join(", ", pcs.Select(p => TiaOpennessProjectOperations.GetStringProperty(p, "Name"))));
            var targets = AsEnumerable(GetProperty(pc, "TargetInterfaces")).ToList();
            var chosen = string.IsNullOrWhiteSpace(targetInterface)
                ? targets.FirstOrDefault()
                : targets.FirstOrDefault(t => string.Equals(TiaOpennessProjectOperations.GetStringProperty(t, "Name"), targetInterface.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? targets.FirstOrDefault(t => (TiaOpennessProjectOperations.GetStringProperty(t, "Name") ?? string.Empty).IndexOf(targetInterface.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
            if (chosen == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Target interface not found: " + (targetInterface ?? "(first)") + ".",
                    "Target interfaces: " + string.Join(", ", targets.Select(t => TiaOpennessProjectOperations.GetStringProperty(t, "Name"))));
            }

            description = new
            {
                mode = modeName,
                pcInterface = TiaOpennessProjectOperations.GetStringProperty(pc, "Name"),
                pcInterfaceNumber = TryGetProperty(pc, "Number"),
                targetInterface = TiaOpennessProjectOperations.GetStringProperty(chosen, "Name")
            };
            return chosen;
        }

        private static OnlineTarget SingleOnlineTarget(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var targets = SelectOnlineTargets(tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            if (targets.Count != 1)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    targets.Count == 0 ? "No PLC with an OnlineProvider found." : "Several PLCs found; pass device.",
                    "TiaDevice(onlineStateGet) lists the PLCs.");
            }

            return targets[0];
        }

        /// <summary>
        /// Refuses an online operation unless every project address of the CPU of <paramref name="plcSoftware"/> is allowed
        /// for <paramref name="access"/>.
        /// </summary>
        private static void RefuseNotAllowedCpu(object plcSoftware, Type tiaPortalType, string operation, AllowedTargetAddresses.OnlineAccess access)
        {
            // PlcSoftware -> SoftwareContainer -> CPU DeviceItem, as in OnlineProviderOf.
            var container = TiaOpennessDeviceOperations.GetPropertyValue(plcSoftware, "Parent");
            var cpu = TiaOpennessDeviceOperations.GetPropertyValue(container, "Parent");
            // Without a CPU no address can be checked, which the allow list refuses as well.
            AllowedTargetAddresses.Refuse(cpu == null ? Enumerable.Empty<string>() : CpuInterfaceAddresses(cpu), operation, access);
        }

        private static object CpuOfOnlineTarget(OnlineTarget target)
        {
            return GetProperty(target.Provider, "Parent")
                ?? throw new InvalidOperationException("OnlineProvider.Parent (CPU) not available.");
        }

        /// <summary>
        /// Subscribes ConnectionConfiguration.OnlineLegitimation for one call: TLS verification requests (the CPU presents a
        /// certificate the project does not trust yet, e.g. a PLCSIM Advanced instance) are answered Trusted only when
        /// trustCertificate is true; read-access passwords and user authentication (OnlineAuthenticationConfiguration) are
        /// answered with the caller's credentials when given. Every request is logged with PLC name and verification info.
        /// </summary>
        private sealed class OnlineLegitimationScope : IDisposable
        {
            private object _configuration;
            private EventInfo _event;
            private Delegate _handler;
            private bool _trust;
            private List<object> _log;
            private TiaOpennessDownloadSupport.CpuCredentials _credentials;
            private List<string> _issues;

            /// <param name="issues">Receives "Type: action" for every request that stayed unanswered or failed.</param>
            public static OnlineLegitimationScope Attach(
                object configuration, bool trust, List<object> log, TiaOpennessDownloadSupport.CpuCredentials credentials = null, List<string> issues = null)
            {
                var scope = new OnlineLegitimationScope { _configuration = configuration, _trust = trust, _log = log, _credentials = credentials, _issues = issues };
                scope._event = configuration?.GetType().GetEvent("OnlineLegitimation", BindingFlags.Instance | BindingFlags.Public);
                if (scope._event != null)
                {
                    var invoke = scope._event.EventHandlerType.GetMethod("Invoke");
                    var parameter = System.Linq.Expressions.Expression.Parameter(invoke.GetParameters()[0].ParameterType, "configuration");
                    Action<object> handler = scope.Handle;
                    var body = System.Linq.Expressions.Expression.Invoke(
                        System.Linq.Expressions.Expression.Constant(handler),
                        System.Linq.Expressions.Expression.Convert(parameter, typeof(object)));
                    scope._handler = System.Linq.Expressions.Expression.Lambda(scope._event.EventHandlerType, body, parameter).Compile();
                    scope._event.AddEventHandler(configuration, scope._handler);
                }

                return scope;
            }

            private void Handle(object configuration)
            {
                var typeName = configuration?.GetType().Name ?? "?";
                var action = "not answered";
                try
                {
                    var selection = configuration?.GetType().GetProperty("CurrentSelection", BindingFlags.Instance | BindingFlags.Public);
                    if (typeName == "TlsVerificationConfiguration" && selection != null && selection.CanWrite)
                    {
                        if (_trust)
                        {
                            selection.SetValue(configuration, Enum.Parse(selection.PropertyType, "Trusted"), null);
                            action = "trusted";
                        }
                        else
                        {
                            action = "not trusted (pass trustCertificate true after checking the certificate)";
                        }
                    }
                    else
                    {
                        action = TiaOpennessDownloadSupport.AnswerCredentials(configuration, _credentials) ?? action;
                    }
                }
                catch (Exception ex)
                {
                    action = TiaOpennessDownloadSupport.CredentialErrorAction + DescribeOpennessError(ex);
                }

                if (_issues != null && action != "trusted" && !action.StartsWith("passwordSet", StringComparison.Ordinal)
                    && !action.StartsWith("credentialsSet", StringComparison.Ordinal))
                {
                    _issues.Add(typeName + ": " + action);
                }

                _log.Add(new
                {
                    configuration = typeName,
                    plcName = TiaOpennessProjectOperations.GetStringProperty(configuration, "PlcName"),
                    verificationInfo = TryGetProperty(configuration, "VerificationInfo")?.ToString(),
                    certificates = DescribeVerificationCertificates(configuration),
                    action
                });
            }

            /// <summary>Subject, issuer, thumbprint and validity of the certificates a TlsVerificationConfiguration presents (V21).</summary>
            private static object[] DescribeVerificationCertificates(object configuration)
            {
                var certificates = configuration?.GetType().GetProperty("Certificates", BindingFlags.Instance | BindingFlags.Public);
                if (certificates == null)
                {
                    return null;
                }

                return AsEnumerable(certificates.GetValue(configuration, null))
                    .Select(c => TryGetProperty(c, "Certificate") as System.Security.Cryptography.X509Certificates.X509Certificate2)
                    .Where(c => c != null)
                    .Select(c => (object)new { subject = c.Subject, issuer = c.Issuer, thumbprint = c.Thumbprint, notBefore = c.NotBefore.ToString("o"), notAfter = c.NotAfter.ToString("o") })
                    .ToArray();
            }

            public void Dispose()
            {
                if (_event != null && _handler != null)
                {
                    _event.RemoveEventHandler(_configuration, _handler);
                }
            }
        }

        /// <summary>True for the PG/PC interface S7-PLCSIM offers while it runs (named PLCSIM in the V21 manual).</summary>
        internal static bool IsPlcSimInterface(string pcInterface)
        {
            return (pcInterface ?? string.Empty).IndexOf("PLCSIM", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal const string UntrustedDeviceHint =
            "The CPU answers, but TIA Portal does not trust its certificate (typical for a new CPU or a PLCSIM Advanced instance). "
            + "Check that the address is the intended CPU, then repeat the call with trustCertificate true; the result lists the "
            + "certificate under legitimation.";

        /// <summary>True for the Openness text of a device whose certificate the project does not trust.</summary>
        internal static bool IsUntrustedDeviceError(string message)
        {
            return !string.IsNullOrEmpty(message)
                && (message.IndexOf("not trusted", StringComparison.OrdinalIgnoreCase) >= 0
                    || message.IndexOf("nicht vertrauensw", StringComparison.OrdinalIgnoreCase) >= 0
                    || (message.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0
                        && message.IndexOf("trust", StringComparison.OrdinalIgnoreCase) >= 0));
        }

        /// <summary>True for the Openness text of a download that could not connect ("Connect to module X failed").</summary>
        internal static bool IsConnectToModuleError(string message)
        {
            return !string.IsNullOrEmpty(message)
                && message.IndexOf("Connect to module", StringComparison.OrdinalIgnoreCase) >= 0
                && message.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>True for Openness errors that mean the target CPU did not answer (not reachable, no response).</summary>
        internal static bool IsUnreachableTargetError(Exception ex)
        {
            var message = ex?.Message ?? string.Empty;
            return message.IndexOf("not responding", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("cannot be established", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("could not be established", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("antwortet nicht", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("nicht aufgebaut", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>IP addresses (node attribute Address) of every network interface below the CPU DeviceItem.</summary>
        internal static IEnumerable<string> CpuInterfaceAddresses(object deviceItem)
        {
            var nifType = deviceItem.GetType().Assembly.GetType("Siemens.Engineering.HW.Features.NetworkInterface", false);
            var nif = nifType == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(deviceItem, nifType);
            foreach (var node in AsEnumerable(GetProperty(nif, "Nodes")))
            {
                string address = null;
                try
                {
                    address = InvokeMethodNamed(node, "GetAttribute", new object[] { "Address" })?.ToString();
                }
                catch (Exception ex)
                {
                    TiaMcpCallContext.AddNotice("Node address not readable: " + DescribeOpennessError(ex));
                }

                if (!string.IsNullOrWhiteSpace(address))
                {
                    yield return address;
                }
            }

            foreach (var child in AsEnumerable(GetProperty(deviceItem, "DeviceItems")))
            {
                foreach (var a in CpuInterfaceAddresses(child))
                {
                    yield return a;
                }
            }
        }

        private static object DescribeAccessibleDevice(object device)
        {
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(device, "Name"),
                address = TiaOpennessProjectOperations.GetStringProperty(device, "Address"),
                type = TiaOpennessProjectOperations.GetStringProperty(device, "TypeName") ?? device?.GetType().Name
            };
        }

        private static IEnumerable<object> AsEnumerable(object composition)
        {
            return composition is IEnumerable seq ? seq.Cast<object>() : Enumerable.Empty<object>();
        }
    }
}
