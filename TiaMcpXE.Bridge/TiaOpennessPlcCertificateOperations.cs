// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// CPU certificate store and web server certificate assignment via <c>LocalCertificateManager</c> (Openness HW feature).
    /// </summary>
    internal static class TiaOpennessPlcCertificateOperations
    {
        /// <summary>The DeviceItemFeature LocalCertificateManager (V21 DLL and manual: namespace Siemens.Engineering.Security).</summary>
        private const string LocalCertificateManagerTypeName = "Siemens.Engineering.Security.LocalCertificateManager";

        private const string WebserverCertificateAttributeName = "WebserverCertificate";

        private const string DefaultUsage = "WebServer";

        private const string DefaultSignature = "Sha256RSA";

        public static object ListCertificates(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
            var items = CollectCertificateRows(ctx.Store, ctx.Cpu);
            return new { count = items.Count, items };
        }

        public static object CreateCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string usage,
            string subjectCommonName,
            string subjectAlternativeNamesJson,
            string validUntil,
            string signature)
        {
            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "PLC certificate create",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var cert = CreateCertificateOnStore(
                        asm,
                        ctx.Store,
                        usage,
                        subjectCommonName,
                        subjectAlternativeNamesJson,
                        validUntil,
                        signature);
                    var row = BuildCertificateRow(cert);
                    return new
                    {
                        created = true,
                        certificateId = row.Id,
                        // The template usage the certificate was created from; a store certificate does not report it back.
                        requestedUsage = string.IsNullOrWhiteSpace(usage) ? DefaultUsage : usage.Trim()
                    };
                });
        }

        public static object ImportCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string certificatePath,
            string password)
        {
            if (string.IsNullOrWhiteSpace(certificatePath))
            {
                throw new ArgumentException("args.certificatePath is required for tia.project.plc_certificate.import.");
            }

            var fullPath = Path.GetFullPath(certificatePath.Trim());
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Certificate file not found: " + fullPath);
            }

            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "PLC certificate import",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var cert = ImportCertificateToStore(ctx.Store, fullPath, password);
                    var row = BuildCertificateRow(cert);
                    return new
                    {
                        imported = true,
                        certificateId = row.Id,
                        hasPrivateKey = row.HasPrivateKey
                    };
                });
        }

        public static object ExportCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string certificateId,
            string targetPath)
        {
            if (string.IsNullOrWhiteSpace(certificateId))
            {
                throw new ArgumentException("args.certificateId is required for tia.project.plc_certificate.export.");
            }

            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("args.targetPath is required for tia.project.plc_certificate.export.");
            }

            var fullPath = Path.GetFullPath(targetPath.Trim());

            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "PLC certificate export",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var cert = FindCertificateById(ctx.Store, certificateId.Trim());
                    ExportCertificateToFile(cert, fullPath);
                    return new
                    {
                        exported = true,
                        certificateId = certificateId.Trim(),
                        targetPath = fullPath
                    };
                });
        }

        public static object DeleteCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string certificateId)
        {
            if (string.IsNullOrWhiteSpace(certificateId))
            {
                throw new ArgumentException("args.certificateId is required for tia.project.plc_certificate.delete.");
            }

            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "PLC certificate delete",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var cert = FindCertificateById(ctx.Store, certificateId.Trim());
                    InvokeParameterless(cert, "Delete");
                    return new { deleted = true, certificateId = certificateId.Trim() };
                });
        }

        public static object GetWebserverCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
            var assignedCert = GetAttributeValue(ctx.Cpu, WebserverCertificateAttributeName);
            if (assignedCert == null)
            {
                return new { assigned = false, certificateId = (string)null, subjectCommonName = (string)null };
            }

            var row = BuildCertificateRow(assignedCert);
            return new
            {
                assigned = true,
                certificateId = row.Id,
                subjectCommonName = row.SubjectCommonName
            };
        }

        public static object AssignWebserverCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string certificateId)
        {
            if (string.IsNullOrWhiteSpace(certificateId))
            {
                throw new ArgumentException("args.certificateId is required for tia.project.webserver_certificate.assign.");
            }

            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "Webserver certificate assign",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var cert = FindCertificateById(ctx.Store, certificateId.Trim());
                    SetWebserverCertificateAttribute(ctx.Cpu, cert);
                    return new { assigned = true, certificateId = certificateId.Trim() };
                });
        }

        public static object UnassignWebserverCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "Webserver certificate unassign",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var previous = GetAttributeValue(ctx.Cpu, WebserverCertificateAttributeName);
                    var previousId = previous == null ? null : BuildCertificateRow(previous).Id;
                    SetWebserverCertificateAttribute(ctx.Cpu, null);
                    return new { unassigned = true, previousCertificateId = previousId };
                });
        }

        public static object EnsureWebserverCertificate(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string subjectCommonName,
            string subjectAlternativeNamesJson)
        {
            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _),
                "Webserver certificate ensure",
                () =>
                {
                    var ctx = ResolveContext(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, deviceItemPath);
                    var assignedCert = GetAttributeValue(ctx.Cpu, WebserverCertificateAttributeName);
                    if (assignedCert != null)
                    {
                        var existing = BuildCertificateRow(assignedCert);
                        return new
                        {
                            assigned = true,
                            created = false,
                            alreadyAssigned = true,
                            certificateId = existing.Id
                        };
                    }

                    var cert = CreateCertificateOnStore(
                        asm,
                        ctx.Store,
                        DefaultUsage,
                        subjectCommonName,
                        subjectAlternativeNamesJson,
                        validUntil: null,
                        signature: DefaultSignature);
                    SetWebserverCertificateAttribute(ctx.Cpu, cert);
                    var row = BuildCertificateRow(cert);
                    return new
                    {
                        assigned = true,
                        created = true,
                        alreadyAssigned = false,
                        certificateId = row.Id
                    };
                });
        }

        private sealed class CertificateContext
        {
            internal object Cpu;
            internal object Manager;
            internal object Store;
        }

        private static CertificateContext ResolveContext(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath)
        {
            var dk = deviceKey?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device is required.");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, dk, out var device, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + (hint ?? dk));
            }

            object cpu;
            if (!string.IsNullOrWhiteSpace(deviceItemPath))
            {
                if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                        tiaPortalInstance,
                        tiaPortalType,
                        projectKey,
                        dk,
                        deviceItemPath.Trim(),
                        out cpu,
                        out var resolveHint))
                {
                    throw new InvalidOperationException("CPU DeviceItem not found. " + resolveHint);
                }
            }
            else
            {
                var cpuItems = TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(device, asm);
                if (cpuItems.Count == 0)
                {
                    throw new InvalidOperationException(
                        "No CPU DeviceItem found under device: "
                        + dk
                        + ". Enable the Web server on a supported CPU or pass deviceItemPath from TiaDevice(getDetails).");
                }

                if (cpuItems.Count > 1)
                {
                    throw new InvalidOperationException(
                        "Multiple CPU DeviceItems found under device "
                        + dk
                        + "; pass deviceItemPath from TiaDevice(getDetails).");
                }

                cpu = cpuItems[0];
            }

            var manager = TiaOpennessEngineeringServiceInfos.TryGetServiceByRegisteredType(
                cpu,
                t => t != null && t.Name.IndexOf("LocalCertificateManager", StringComparison.Ordinal) >= 0);
            if (manager == null)
            {
                var managerType = FindSiemensType(asm, LocalCertificateManagerTypeName);
                if (managerType != null)
                {
                    manager = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, managerType);
                }
            }

            if (manager == null)
            {
                throw new InvalidOperationException(
                    "GetService<LocalCertificateManager>() returned null for CPU on device: "
                    + dk
                    + ". The CPU firmware may not support local certificate management.");
            }

            var store = GetPublicPropertyValue(manager, "LocalCertificateStore");
            if (store == null)
            {
                throw new InvalidOperationException("LocalCertificateManager.LocalCertificateStore is null.");
            }

            return new CertificateContext { Cpu = cpu, Manager = manager, Store = store };
        }

        private static object CreateCertificateOnStore(
            Assembly asm,
            object store,
            string usage,
            string subjectCommonName,
            string subjectAlternativeNamesJson,
            string validUntil,
            string signature)
        {
            var usageName = string.IsNullOrWhiteSpace(usage) ? DefaultUsage : usage.Trim();
            var usageEnum = ParseEnumFromAssembly(asm, "CertificateUsage", usageName);
            var template = InvokeSingleArg(store, "GetCertificateTemplate", usageEnum);
            if (template == null)
            {
                throw new InvalidOperationException("GetCertificateTemplate returned null for usage: " + usageName);
            }

            if (!string.IsNullOrWhiteSpace(subjectCommonName))
            {
                SetPublicProperty(template, "SubjectCommonName", subjectCommonName.Trim());
            }

            if (!string.IsNullOrWhiteSpace(signature))
            {
                var sigEnum = ParseEnumFromAssembly(asm, "SignatureAlgorithm", signature.Trim());
                SetPublicProperty(template, "Signature", sigEnum);
            }

            if (!string.IsNullOrWhiteSpace(validUntil)
                && DateTime.TryParse(validUntil.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var until))
            {
                SetPublicProperty(template, "ValidUntil", until);
            }

            ApplySubjectAlternativeNames(asm, template, subjectAlternativeNamesJson);

            var certificates = GetPublicPropertyValue(store, "Certificates");
            if (certificates == null)
            {
                throw new InvalidOperationException("LocalCertificateStore.Certificates is null.");
            }

            return InvokeSingleArg(certificates, "Create", template);
        }

        private static void ApplySubjectAlternativeNames(Assembly asm, object template, string subjectAlternativeNamesJson)
        {
            if (string.IsNullOrWhiteSpace(subjectAlternativeNamesJson))
            {
                return;
            }

            JsonNode root;
            try
            {
                root = JsonNode.Parse(subjectAlternativeNamesJson);
            }
            catch (Exception ex)
            {
                throw new ArgumentException("subjectAlternativeNamesJson is not valid JSON: " + ex.Message, ex);
            }

            if (root is not JsonArray array)
            {
                throw new ArgumentException("subjectAlternativeNamesJson must be a JSON array.");
            }

            var sanComposition = GetPublicPropertyValue(template, "SubjectAlternativeNames");
            if (sanComposition == null)
            {
                throw new InvalidOperationException("Certificate template has no SubjectAlternativeNames composition.");
            }

            foreach (var node in array)
            {
                if (node is not JsonObject obj)
                {
                    continue;
                }

                var typeName = obj["type"]?.GetValue<string>()?.Trim();
                var value = obj["value"]?.GetValue<string>()?.Trim();
                if (string.IsNullOrEmpty(typeName) || string.IsNullOrEmpty(value))
                {
                    continue;
                }

                var sanType = ParseEnumFromAssembly(asm, "SubjectAlternativeNameType", typeName);
                InvokeTwoArgs(sanComposition, "Create", sanType, value);
            }
        }

        private static object ImportCertificateToStore(object store, string fullPath, string password)
        {
            var certificates = GetPublicPropertyValue(store, "Certificates");
            if (certificates == null)
            {
                throw new InvalidOperationException("LocalCertificateStore.Certificates is null.");
            }

            var fileInfo = new FileInfo(fullPath);
            if (string.IsNullOrEmpty(password))
            {
                return InvokeSingleArg(certificates, "Import", fileInfo);
            }

            SecureString sec = null;
            try
            {
                sec = ToSecureString(password);
                return InvokeTwoArgs(certificates, "Import", fileInfo, sec);
            }
            finally
            {
                sec?.Dispose();
            }
        }

        private static void ExportCertificateToFile(object cert, string fullPath)
        {
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            InvokeSingleArg(cert, "Export", new FileInfo(fullPath));
        }

        private static object FindCertificateById(object store, string certificateId)
        {
            foreach (var cert in EnumerateCertificates(store))
            {
                var row = BuildCertificateRow(cert);
                if (string.Equals(row.Id, certificateId, StringComparison.OrdinalIgnoreCase))
                {
                    return cert;
                }
            }

            var ids = new List<string>();
            foreach (var cert in EnumerateCertificates(store))
            {
                var knownId = BuildCertificateRow(cert).Id;
                if (!string.IsNullOrEmpty(knownId))
                {
                    ids.Add(knownId);
                }
            }

            throw new InvalidOperationException(
                "Certificate id not found: "
                + certificateId
                + (ids.Count == 0
                    ? ". Run TiaProjectSecurity(plcCertificateList) to list certificates."
                    : ". Known ids: " + string.Join(", ", ids) + "."));
        }

        private static List<object> CollectCertificateRows(object store, object cpu)
        {
            var webServerCertificate = GetAttributeValue(cpu, WebserverCertificateAttributeName);
            var webServerCertificateId = webServerCertificate == null ? null : BuildCertificateRow(webServerCertificate).Id;
            var items = new List<object>();
            foreach (var cert in EnumerateCertificates(store))
            {
                items.Add(ToCertificateListItem(BuildCertificateRow(cert), webServerCertificateId));
            }

            return items;
        }

        private static IEnumerable<object> EnumerateCertificates(object store)
        {
            var certificates = GetPublicPropertyValue(store, "Certificates") as IEnumerable;
            if (certificates == null)
            {
                yield break;
            }

            foreach (var cert in certificates)
            {
                if (cert != null)
                {
                    yield return cert;
                }
            }
        }

        private sealed class CertificateRow
        {
            internal string Id;
            internal string SubjectCommonName;
            internal string ValidUntil;
            internal bool HasPrivateKey;
        }

        /// <summary>
        /// The members Siemens.Engineering.Security.Certificate has in V21: Id, HasPrivateKey, SubjectCommonName, ValidUntil.
        /// Usage, ValidFrom and SubjectAlternativeNames exist only on CertificateTemplate, so a store certificate does not
        /// tell its usage.
        /// </summary>
        private static CertificateRow BuildCertificateRow(object cert)
        {
            return new CertificateRow
            {
                Id = FormatCertificateId(GetPublicPropertyValue(cert, "Id")),
                SubjectCommonName = ReadStringProperty(cert, "SubjectCommonName"),
                ValidUntil = FormatDateTime(GetPublicPropertyValue(cert, "ValidUntil")),
                HasPrivateKey = ReadBoolProperty(cert, "HasPrivateKey")
            };
        }

        private static object ToCertificateListItem(CertificateRow row, string webServerCertificateId) =>
            new
            {
                id = row.Id,
                subjectCommonName = row.SubjectCommonName,
                validUntil = row.ValidUntil,
                hasPrivateKey = row.HasPrivateKey,
                // The usage is known only through an assignment; the CPU attribute WebserverCertificate is the one read here.
                webServerAssigned = webServerCertificateId != null && string.Equals(row.Id, webServerCertificateId, StringComparison.Ordinal)
            };

        private static void SetWebserverCertificateAttribute(object cpu, object certificateOrNull)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    cpu,
                    "SetAttribute",
                    out _,
                    out var err,
                    WebserverCertificateAttributeName,
                    certificateOrNull))
            {
                throw new InvalidOperationException(
                    string.IsNullOrEmpty(err)
                        ? "SetAttribute(\"WebserverCertificate\", ...) failed."
                        : err);
            }
        }

        private static object GetAttributeValue(object cpu, string attributeName)
        {
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(cpu, "GetAttribute", out var value, out _, attributeName))
            {
                return null;
            }

            return value;
        }

        /// <summary>A type by full name from <paramref name="asm"/>, else from any loaded Siemens.Engineering assembly.</summary>
        private static Type FindSiemensType(Assembly asm, string fullName)
        {
            var type = asm?.GetType(fullName, false, false);
            if (type != null)
            {
                return type;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if ((assembly.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                {
                    type = assembly.GetType(fullName, false, false);
                    if (type != null)
                    {
                        return type;
                    }
                }
            }

            return null;
        }

        private static object ParseEnumFromAssembly(Assembly asm, string enumTypeName, string valueName)
        {
            if (asm == null || string.IsNullOrWhiteSpace(enumTypeName) || string.IsNullOrWhiteSpace(valueName))
            {
                throw new ArgumentException("Enum type and value are required.");
            }

            // The certificate enums live in Siemens.Engineering.Security (V21 DLL); the name scan stays as fallback.
            var enumType = FindSiemensType(asm, "Siemens.Engineering.Security." + enumTypeName);
            foreach (var t in enumType != null ? Type.EmptyTypes : asm.GetTypes())
            {
                if (string.Equals(t.Name, enumTypeName, StringComparison.Ordinal))
                {
                    enumType = t;
                    break;
                }
            }

            if (enumType == null || !enumType.IsEnum)
            {
                throw new InvalidOperationException("Openness enum type not found: " + enumTypeName);
            }

            try
            {
                return Enum.Parse(enumType, valueName.Trim(), ignoreCase: true);
            }
            catch (Exception ex)
            {
                throw new ArgumentException("Invalid enum value '" + valueName + "' for " + enumTypeName + ".", ex);
            }
        }

        private static object InvokeSingleArg(object target, string methodName, object arg)
        {
            var m = FindMethod(target, methodName, 1);
            if (m == null)
            {
                throw new InvalidOperationException("Method not found: " + methodName + "(...)");
            }

            try
            {
                return m.Invoke(target, new[] { arg });
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static object InvokeTwoArgs(object target, string methodName, object arg1, object arg2)
        {
            var m = FindMethod(target, methodName, 2);
            if (m == null)
            {
                throw new InvalidOperationException("Method not found: " + methodName + "(...)");
            }

            try
            {
                return m.Invoke(target, new[] { arg1, arg2 });
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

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

        private static MethodInfo FindMethod(object target, string methodName, int parameterCount)
        {
            foreach (var m in target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(m.Name, methodName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (m.GetParameters().Length == parameterCount)
                {
                    return m;
                }
            }

            return null;
        }

        private static void SetPublicProperty(object target, string name, object value)
        {
            var p = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null || !p.CanWrite)
            {
                throw new InvalidOperationException("Property not writable: " + name);
            }

            try
            {
                p.SetValue(target, value, null);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static object GetPublicPropertyValue(object target, string name)
        {
            var p = target?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                return null;
            }

            try
            {
                return p.GetValue(target, null);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static bool ReadBoolProperty(object target, string name)
        {
            var v = GetPublicPropertyValue(target, name);
            if (v is bool b)
            {
                return b;
            }

            return v != null && bool.TryParse(v.ToString(), out var parsed) && parsed;
        }

        private static string ReadStringProperty(object target, string name)
        {
            return GetPublicPropertyValue(target, name)?.ToString();
        }

        private static string FormatCertificateId(object id)
        {
            if (id == null)
            {
                return null;
            }

            return id.ToString();
        }

        private static string FormatDateTime(object value)
        {
            if (value is DateTime dt)
            {
                return dt.ToString("o", CultureInfo.InvariantCulture);
            }

            return value?.ToString();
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

        private static Exception UnwrapInvocation(TargetInvocationException ex) => ex.InnerException ?? ex;
    }
}
