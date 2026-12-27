// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Openness V21 CPU features around the web server and certificates: the web applications of a CPU with their default page
    /// (<c>DefaultWebPagesFeature</c>), the services that take their certificate at runtime
    /// (<c>CertificateManagementConfiguration.CertificateSupportedServices</c>), the fixed web server users of SIWAREX modules
    /// (<c>SimpleWebserverUserManagement</c>) and DeviceItem attributes whose value is another module
    /// (<c>PlcAccessCommunicationModule</c>).
    /// </summary>
    internal static partial class TiaOpennessDeviceOperations
    {
        private const int MaxServiceGroupNameLength = 64;

        // ----- web applications ------------------------------------------------------------------------------------

        private static object DescribeWebApplication(object application)
        {
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(application, "Name"),
                applicationType = GetPropertyValue(application, "ApplicationType")?.ToString(),
                isDefault = GetPropertyValue(application, "IsDefault") as bool?
            };
        }

        private static object WebApplicationList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var service = RequireServiceNearby(owner, ownerPath, "DefaultWebPagesFeature", out var servicePath);
            var items = FeatureItems(GetPropertyValue(service, "WebApplicationConfigurations"))
                .Select(DescribeWebApplication).ToArray();
            return new { device = deviceKey, deviceItemPath = servicePath, count = items.Length, items };
        }

        private static object WebApplicationDefaultSet(object portal, Type portalType, string projectKey, string deviceKey, string dip, string name)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set default web application", () =>
            {
                var service = RequireServiceNearby(owner, ownerPath, "DefaultWebPagesFeature", out var servicePath);
                var applications = FeatureItems(GetPropertyValue(service, "WebApplicationConfigurations")).ToList();
                var application = applications.FirstOrDefault(a => string.Equals(TiaOpennessProjectOperations.GetStringProperty(a, "Name"), name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new TiaMcpException(
                        McpErrorCodes.NotFound,
                        "Web application '" + name + "' not found. Available: "
                        + (applications.Count == 0 ? "(none)" : string.Join(", ", applications.Select(a => TiaOpennessProjectOperations.GetStringProperty(a, "Name")))) + ".",
                        "The web server of the CPU must be active: TiaDeviceItem(setDetails) with attributesJson {\"WebserverActivate\":true}.");
                WriteFeatureProperty(application, "IsDefault", true);
                return new { updated = true, device = deviceKey, deviceItemPath = servicePath, items = applications.Select(DescribeWebApplication).ToArray() };
            });
        }

        // ----- certificates of services at runtime -----------------------------------------------------------------

        /// <summary>
        /// Everything but ServiceType: reading it ends the TIA Portal V21 process (measured for the web server service of a CPU 1511
        /// with firmware V4.1). The group name and the application URI show the service.
        /// </summary>
        private static object DescribeCertificateService(object service)
        {
            return new
            {
                id = GetPropertyValue(service, "Id"),
                serviceGroupName = TiaOpennessProjectOperations.GetStringProperty(service, "ServiceGroupName"),
                applicationUri = TryReadFeatureProperty(service, "ApplicationUri"),
                guid = TryReadFeatureProperty(service, "Guid")
            };
        }

        private static object CertificateServices(object owner, string ownerPath, out object configuration, out string servicePath)
        {
            configuration = RequireServiceNearby(owner, ownerPath, "CertificateManagementConfiguration", out servicePath);
            return GetPropertyValue(configuration, "CertificateSupportedServices")
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "CertificateSupportedServices is not available in this Openness version.");
        }

        private static object FindCertificateService(object services, int id)
        {
            return FeatureItems(services).FirstOrDefault(s => Convert.ToInt64(GetPropertyValue(s, "Id"), CultureInfo.InvariantCulture) == id);
        }

        private static object RequireCertificateService(object services, int id)
        {
            return FindCertificateService(services, id)
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotFound, "Certificate service with id " + id + " not found.", "TiaDeviceItem(certificateServiceList) lists the services.");
        }

        private static object CertificateServiceList(object portal, Type portalType, string projectKey, string deviceKey, string dip)
        {
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out _, out var ownerPath);
            var services = CertificateServices(owner, ownerPath, out var configuration, out var servicePath);
            var items = FeatureItems(services).Select(DescribeCertificateService).ToArray();
            return new
            {
                device = deviceKey,
                deviceItemPath = servicePath,
                usage = TryReadFeatureProperty(configuration, "Usage"),
                certificateExpirationEventActivated = TryReadFeatureProperty(configuration, "CertificateExpirationEventActivated"),
                remainingCertificateLifetime = TryReadFeatureProperty(configuration, "RemainingCertificateLifetime"),
                count = items.Length,
                items
            };
        }

        private static object CertificateServiceCreate(
            object portal, Type portalType, string projectKey, string deviceKey, string dip, int id, string serviceGroupName, string serviceType)
        {
            CheckCertificateServiceArguments(id, serviceGroupName);
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Create certificate service", () =>
            {
                var services = CertificateServices(owner, ownerPath, out _, out var servicePath);
                var type = ParseEnumForMethodParameter(services, "Create", 2, string.IsNullOrWhiteSpace(serviceType) ? "OpcUaClient" : serviceType);
                InvokeFeature(services, "Create", (uint)id, serviceGroupName, type);

                // Reading a property of the object that Create returns ends TIA Portal V21; the object read again is fine.
                var created = RequireCertificateService(CertificateServices(owner, ownerPath, out _, out _), id);
                return new { created = true, device = deviceKey, deviceItemPath = servicePath, service = DescribeCertificateService(created) };
            });
        }

        private static object CertificateServiceSet(
            object portal, Type portalType, string projectKey, string deviceKey, string dip, int id, int? newId, string serviceGroupName)
        {
            if (newId == null && string.IsNullOrWhiteSpace(serviceGroupName))
            {
                throw new ArgumentException("Provide serviceGroupName and/or newId.");
            }

            CheckCertificateServiceArguments(newId ?? id, serviceGroupName);
            var owner = ResolveFeatureOwner(portal, portalType, projectKey, deviceKey, dip, out var project, out var ownerPath);
            return RunFeatureWrite(portal, project, "Set certificate service", () =>
            {
                var service = RequireCertificateService(CertificateServices(owner, ownerPath, out _, out var servicePath), id);
                if (!string.IsNullOrWhiteSpace(serviceGroupName))
                {
                    WriteFeatureProperty(service, "ServiceGroupName", serviceGroupName.Trim());
                }

                if (newId.HasValue)
                {
                    WriteFeatureProperty(service, "Id", (uint)newId.Value);
                }

                return new { updated = true, device = deviceKey, deviceItemPath = servicePath, service = DescribeCertificateService(service) };
            });
        }

        internal static void CheckCertificateServiceArguments(int id, string serviceGroupName)
        {
            if (id < 0)
            {
                throw new ArgumentException("The id of a certificate service must not be negative.");
            }

            if ((serviceGroupName ?? string.Empty).Trim().Length > MaxServiceGroupNameLength)
            {
                throw new ArgumentException("serviceGroupName must have at most " + MaxServiceGroupNameLength + " characters.");
            }
        }

        // ----- web server users of SIWAREX modules -----------------------------------------------------------------

        /// <summary>
        /// The web server users near the owner: <c>WebserverUserManagement</c> of a CPU, or the five fixed users of a SIWAREX
        /// module (<c>SimpleWebserverUserManagement</c>), which can be changed but not created or deleted.
        /// </summary>
        private static object WebserverUsersOf(object owner, string ownerPath, out string servicePath, out bool fixedUsers)
        {
            fixedUsers = false;
            try
            {
                return UserComposition(owner, ownerPath, webserver: true, out servicePath);
            }
            catch (TiaMcpException ex) when (ex.Code == McpErrorCodes.OperationNotSupported)
            {
                object service;
                try
                {
                    service = RequireServiceNearby(owner, ownerPath, "SimpleWebserverUserManagement", out servicePath);
                }
                catch (TiaMcpException)
                {
                    throw ex;
                }

                fixedUsers = true;
                return GetPropertyValue(service, "WebserverUsers")
                    ?? throw new TiaMcpException(McpErrorCodes.OpennessError, "User composition not available.");
            }
        }

        // ----- modules as attribute values -------------------------------------------------------------------------

        /// <summary>DeviceItem attributes whose value is a module of the same station (Openness reports them as type Object).</summary>
        private static readonly HashSet<string> ModuleAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PlcAccessCommunicationModule" };

        private static bool IsModule(object value)
        {
            return value != null && PublicTypeName(value) == "DeviceItem";
        }

        private static object ModuleValueForJson(object value)
        {
            return IsModule(value) ? DescribeHardwareObjectPath(value) : value;
        }

        /// <summary>The module of the station of <paramref name="deviceItem"/> with this name or path; null when there is none.</summary>
        private static object FindStationModule(object deviceItem, string nameOrPath)
        {
            var station = deviceItem;
            while (station != null && PublicTypeName(station) != "Device")
            {
                station = GetPropertyValue(station, "Parent");
            }

            var wanted = (nameOrPath ?? string.Empty).Trim().Trim('/', '\\').Replace('\\', '/');
            var queue = new Queue<KeyValuePair<object, string>>();
            queue.Enqueue(new KeyValuePair<object, string>(station, string.Empty));
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var child in FeatureItems(GetPropertyValue(current.Key, "DeviceItems")))
                {
                    var name = TiaOpennessProjectOperations.GetStringProperty(child, "Name");
                    var path = DeviceItemPathHelper.BuildChildPath(current.Value.Length == 0 ? null : current.Value, name);
                    if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase) || string.Equals(path, wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        return child;
                    }

                    queue.Enqueue(new KeyValuePair<object, string>(child, path));
                }
            }

            return null;
        }

        private static IEnumerable<object> FeatureItems(object composition)
        {
            return composition is IEnumerable items ? items.Cast<object>().Where(i => i != null) : Enumerable.Empty<object>();
        }

        // ----- properties ------------------------------------------------------------------------------------------

        /// <summary>Writes a modeled property; an Openness error keeps its own text.</summary>
        private static void WriteFeatureProperty(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (property == null || !property.CanWrite)
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, target.GetType().Name + "." + name + " cannot be written in this Openness version.");
            }

            try
            {
                property.SetValue(target, value, null);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, name + " was not set: " + ex.InnerException.Message, null, ex.InnerException);
            }
        }

        /// <summary>A modeled property as JSON value; null when Openness offers it only in another state of the configuration.</summary>
        private static object TryReadFeatureProperty(object target, string name)
        {
            try
            {
                var value = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(target, null);
                return value is Enum || value is Guid ? value.ToString() : value;
            }
            catch (TargetInvocationException ex) when (!TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                return null;
            }
        }
    }
}
