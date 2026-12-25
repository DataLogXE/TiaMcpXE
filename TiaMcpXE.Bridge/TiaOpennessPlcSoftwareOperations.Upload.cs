// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Station upload (Openness V21 "Uploading PLC device"): Project.GetService&lt;StationUploadProvider&gt;.StationUpload(
    /// ConfigurationAddress, UploadConfigurationDelegate) creates a new station from a reachable PLC (hardware, software and
    /// files). The address is created on a PG/PC interface of StationUploadProvider.Configuration. Upload configurations are
    /// answered like download configurations (UploadMissingProducts: TryUpload); password configurations get the caller's password of the
    /// matching kind (TiaOpennessDownloadSupport.CpuCredentials).
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private const string StationUploadProviderTypeName = "Siemens.Engineering.Upload.StationUploadProvider";

        public static object UploadStation(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string targetAddress,
            string mode,
            string pcInterface,
            int pcInterfaceNumber,
            bool dryRun,
            TiaOpennessDownloadSupport.CpuCredentials credentials = null,
            bool trustCertificate = false)
        {
            const string method = "tia.project.device.upload";
            RequireArg(targetAddress, "targetAddress", method);
            RequireArg(pcInterface, "pcInterface", method);
            // Safety: the upload reads from the target; only allowed addresses are contacted (plant CPUs stay unreachable).
            AllowedTargetAddresses.Refuse(new[] { targetAddress.Trim() }, "Upload", AllowedTargetAddresses.OnlineAccess.Read);

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var providerType = tiaPortalType.Assembly.GetType(StationUploadProviderTypeName, false)
                ?? AppDomain.CurrentDomain.GetAssemblies()
                    .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    .Select(a => a.GetType(StationUploadProviderTypeName, false))
                    .FirstOrDefault(t => t != null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, StationUploadProviderTypeName + " not found.");
            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(project, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no StationUploadProvider.");
            var configuration = GetProperty(provider, "Configuration");
            var pc = ResolvePcInterface(configuration, mode, pcInterface, pcInterfaceNumber, out var connection);
            var stationsBefore = TiaOpennessDeviceOperations.EnumerateAllProjectDevices(project)
                .Select(d => TiaOpennessProjectOperations.GetStringProperty(d.Device, "Name"))
                .ToList();
            if (dryRun)
            {
                return new
                {
                    dryRun = true,
                    planned = true,
                    targetAddress = targetAddress.Trim(),
                    connection,
                    stationCount = stationsBefore.Count,
                    hint = "Call again with dryRun false to upload; the PLC must be reachable from this PG/PC interface."
                };
            }

            var address = InvokeMethodNamed(GetProperty(pc, "Addresses"), "Create", new object[] { targetAddress.Trim() });
            var upload = provider.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "StationUpload" && m.GetParameters().Length == 2)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "StationUploadProvider.StationUpload(ConfigurationAddress, UploadConfigurationDelegate) not found.");
            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>();
            var callback = TiaOpennessDownloadSupport.CreateDelegate(upload.GetParameters()[1].ParameterType, false, log, credentials);
            var legitimation = new List<object>();
            var legitimationIssues = new List<string>();
            object result;
            using (OnlineLegitimationScope.Attach(configuration, trustCertificate, legitimation, credentials, legitimationIssues))
            {
                try
                {
                    result = TiaOpennessDownloadSupport.RunReportingCredentialIssues(
                        () => InvokeUnwrapped(upload, provider, new[] { address, callback }), log, "Upload");
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && IsUntrustedDeviceError(DescribeOpennessError(ex)))
                {
                    throw new TiaMcpException(McpErrorCodes.PermissionDenied, DescribeOpennessError(ex), UntrustedDeviceHint, ex);
                }
                catch (Exception ex) when (!(ex is TiaMcpException) && legitimationIssues.Count > 0)
                {
                    // Openness only says "Online connection to X failed"; the unanswered request is the reason.
                    throw new TiaMcpException(
                        McpErrorCodes.PermissionDenied,
                        "Upload failed after online legitimation requests were not answered: " + string.Join("; ", legitimationIssues) + ". " + DescribeOpennessError(ex),
                        "Pass trustCertificate true after checking that the address is the intended CPU, password for the read access "
                        + "password, or userName / password / userType for user authentication.",
                        ex);
                }
            }

            var credentialIssues = TiaOpennessDownloadSupport.CredentialIssues(log).Concat(legitimationIssues).ToArray();

            var messages = new List<object>();
            CollectDownloadMessages(GetProperty(result, "Messages"), 0, messages);
            var station = TryGetProperty(result, "UploadedStation");
            return new
            {
                dryRun = false,
                targetAddress = targetAddress.Trim(),
                connection,
                state = TryGetProperty(result, "State")?.ToString(),
                errorCount = TryGetProperty(result, "ErrorCount"),
                warningCount = TryGetProperty(result, "WarningCount"),
                uploadedStation = station == null ? null : TiaOpennessProjectOperations.GetStringProperty(station, "Name"),
                credentialIssues = credentialIssues.Length == 0 ? null : credentialIssues,
                legitimation = legitimation.Count == 0 ? null : legitimation.ToArray(),
                configurations = log.Select(e => new { configuration = e.Type, message = e.Message, action = e.Action, value = e.Value, options = e.Options }).ToArray(),
                messages = messages.ToArray()
            };
        }
    }
}
