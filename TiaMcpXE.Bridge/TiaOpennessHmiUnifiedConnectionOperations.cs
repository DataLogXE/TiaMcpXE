// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// WinCC Unified connections via <c>HmiSoftware.Connections</c> (an <c>HmiConnection</c> composition in
    /// <c>Siemens.Engineering.WinCCUnified.dll</c>). Bridge methods: <c>tia.project.hmi_unified.connection.*</c>.
    /// Property read/write whitelists come from <see cref="HmiConnectionPropertyCatalog"/>.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        private const string ConnectionsCompositionPropertyName = "Connections";

        // ------------------------------------------------------------------
        // Connections (HmiSoftware.Connections)
        // ------------------------------------------------------------------

        public static object ListConnections(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string nameFilter)
        {
            var connections = ResolveConnectionComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.connection.list");
            return ListNamedComposition(
                connections,
                nameFilter,
                o => ReadConnectionProperties(o, HmiConnectionPropertyCatalog.ListProperties));
        }

        /// <summary>Names of the Unified connections of one device (HmiSoftware.Connections).</summary>
        internal static List<string> ConnectionNames(object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var connections = ResolveConnectionComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.connection.list");
            return EnumerateComposition(connections).Cast<object>().Select(ObjectName).ToList();
        }

        public static object CreateConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string communicationDriver)
        {
            RequireName(name, "tia.project.hmi_unified.connection.create");
            var connections = ResolveConnectionComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.connection.create");

            var trimmedName = name.Trim();
            var driver = communicationDriver?.Trim();
            object created;
            string driverError = null;
            if (!string.IsNullOrEmpty(driver) && HasTwoArgCreate(connections))
            {
                created = InvokeCreateTwoArg(connections, trimmedName, driver);
            }
            else
            {
                created = InvokeCreate(connections, trimmedName);
                if (!string.IsNullOrEmpty(driver))
                {
                    try
                    {
                        SetObjectAttributeOrProperty(created, "CommunicationDriver", driver);
                    }
                    catch (InvalidOperationException ex)
                    {
                        // The connection exists already; report the rejected driver instead of hiding the created object.
                        driverError = ex.Message
                            + " The connection was created with its default driver; check the exact driver name (e.g. via get on an existing connection) or delete it.";
                    }
                }
            }

            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(created, "Name") ?? trimmedName,
                communicationDriver = ReadConnectionProperty(created, "CommunicationDriver"),
                driverError
            };
        }

        public static object GetConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            var connection = ResolveConnection(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name,
                "tia.project.hmi_unified.connection.get");
            return ReadConnectionProperties(connection, HmiConnectionPropertyCatalog.ReadProperties);
        }

        public static object SetConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string attribute,
            string value)
        {
            const string method = "tia.project.hmi_unified.connection.set";
            if (string.IsNullOrWhiteSpace(attribute))
            {
                throw new ArgumentException("args.attribute is required for " + method + ".");
            }

            HmiConnectionPropertyCatalog.EnsureWritable(attribute);
            var opennessProperty = HmiConnectionPropertyCatalog.Normalize(attribute);
            if (HmiConnectionPropertyCatalog.IsBoolean(opennessProperty)
                && !bool.TryParse((value ?? string.Empty).Trim(), out _))
            {
                throw new ArgumentException(
                    "args.value must be true or false for '" + opennessProperty + "' (got '" + value + "').");
            }

            var connection = ResolveConnection(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, method);
            var opennessMember = HmiConnectionPropertyCatalog.OpennessMember(opennessProperty);
            SetObjectAttributeOrProperty(connection, opennessMember, value);
            var warning = HmiConnectionPropertyCatalog.DescribeInvertedWriteWarning(opennessProperty, value);
            return new
            {
                updated = true,
                // Reread the name so a rename reports the identifier that follow-up calls must use.
                name = TiaOpennessProjectOperations.GetStringProperty(connection, "Name") ?? name.Trim(),
                attribute = opennessProperty,
                value,
                online = string.Equals(
                        opennessMember, HmiConnectionPropertyCatalog.DisabledAtStartupProperty, StringComparison.Ordinal)
                    ? ReadConnectionProperty(connection, opennessMember)
                    : null,
                warning
            };
        }

        public static object DeleteConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name)
        {
            RequireName(name, "tia.project.hmi_unified.connection.delete");
            var connections = ResolveConnectionComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey,
                "tia.project.hmi_unified.connection.delete");
            var connection = InvokeFind(connections, name.Trim());
            InvokeDelete(connection, ConnectionNotFoundMessage(connections, name.Trim()));
            return new { deleted = true, name = name.Trim() };
        }

        /// <summary>
        /// Exports one connection to XML when the installed Openness version offers <c>Export</c> on
        /// <c>HmiConnection</c>; otherwise reports <c>notSupportedByOpenness</c> instead of throwing.
        /// </summary>
        public static object ExportConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string targetPath,
            string exportMode)
        {
            const string method = "tia.project.hmi_unified.connection.export";
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("args.targetPath is required for " + method + ".");
            }

            var connection = ResolveConnection(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name, method);
            var connectionName = TiaOpennessProjectOperations.GetStringProperty(connection, "Name") ?? name.Trim();
            var export = FindFileInfoMethod(connection, "Export");
            if (export == null)
            {
                return new
                {
                    exported = false,
                    notSupportedByOpenness = true,
                    name = connectionName,
                    hint = "Export(FileInfo, …) is not available on " + connection.GetType().Name
                        + " in this Openness version. Clone a connection property by property instead: read it with "
                        + "the get operation, then create and set the copy."
                };
            }

            var file = ResolveConnectionXmlFile(targetPath, connectionName);
            if (file.Directory != null && !file.Directory.Exists)
            {
                file.Directory.Create();
            }

            InvokeAndUnwrap(export, connection, BuildFileInfoArguments(export, file, tiaPortalType, connection, exportMode, isExport: true));
            return new { exported = true, name = connectionName, targetPath = file.FullName };
        }

        /// <summary>
        /// Imports connections from XML when the installed Openness version offers <c>Import</c> on the
        /// connection composition; otherwise reports <c>notSupportedByOpenness</c> instead of throwing.
        /// </summary>
        public static object ImportConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string sourcePath,
            string importMode)
        {
            const string method = "tia.project.hmi_unified.connection.import";
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("args.sourcePath is required for " + method + ".");
            }

            var connections = ResolveConnectionComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method);
            var import = FindFileInfoMethod(connections, "Import");
            if (import == null)
            {
                return new
                {
                    imported = false,
                    notSupportedByOpenness = true,
                    hint = "Import(FileInfo, …) is not available on " + connections.GetType().Name
                        + " in this Openness version. Recreate the connection with the create and set operations "
                        + "instead."
                };
            }

            var file = new FileInfo(Path.GetFullPath(sourcePath.Trim()));
            if (!file.Exists)
            {
                throw new FileNotFoundException("sourcePath not found: " + file.FullName, file.FullName);
            }

            var result = InvokeAndUnwrap(
                import,
                connections,
                BuildFileInfoArguments(import, file, tiaPortalType, connections, importMode, isExport: false));
            var names = EnumerateComposition(result)
                .Cast<object>()
                .Select(o => TiaOpennessProjectOperations.GetStringProperty(o, "Name"))
                .Where(n => !string.IsNullOrEmpty(n))
                .ToList();
            return new { imported = true, sourcePath = file.FullName, count = names.Count, names };
        }

        // ------------------------------------------------------------------
        // Connection resolution
        // ------------------------------------------------------------------

        private static object ResolveConnectionComposition(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string forMethod)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod);
            var connections = GetProperty(hmi, ConnectionsCompositionPropertyName);
            if (connections == null)
            {
                throw new InvalidOperationException(
                    "Property '" + ConnectionsCompositionPropertyName + "' not found on " + hmi.GetType().Name
                    + ". Upgrade WinCC Unified Openness (Siemens.Engineering.WinCCUnified.dll).");
            }

            return connections;
        }

        private static object ResolveConnection(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string forMethod)
        {
            RequireName(name, forMethod);
            var connections = ResolveConnectionComposition(
                tiaPortalInstance, tiaPortalType, projectKey, deviceKey, forMethod);
            var connection = InvokeFind(connections, name.Trim());
            if (connection == null)
            {
                throw new InvalidOperationException(ConnectionNotFoundMessage(connections, name.Trim()));
            }

            return connection;
        }

        private static string ConnectionNotFoundMessage(object connections, string name)
        {
            var available = EnumerateComposition(connections)
                .Cast<object>()
                .Select(o => TiaOpennessProjectOperations.GetStringProperty(o, "Name"))
                .Where(n => !string.IsNullOrEmpty(n))
                .Take(20)
                .ToList();
            return "Connection not found: " + name + ". Available: "
                + (available.Count == 0 ? "(none)" : string.Join(", ", available)) + ".";
        }

        // ------------------------------------------------------------------
        // Property reading
        // ------------------------------------------------------------------

        private static Dictionary<string, object> ReadConnectionProperties(
            object connection,
            IEnumerable<string> opennessNames)
        {
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var opennessName in opennessNames)
            {
                // Online reads the Openness member DisabledAtStartup, whose true means online (see the catalog).
                values[HmiConnectionPropertyCatalog.ToJsonField(opennessName)] =
                    ReadConnectionProperty(connection, HmiConnectionPropertyCatalog.OpennessMember(opennessName));
            }

            return values;
        }

        /// <summary>
        /// Reads one connection property. Partner, Node, and Station are Openness objects, so their
        /// <c>Name</c> is reported instead of a proxy string that would be useless to the caller.
        /// </summary>
        private static object ReadConnectionProperty(object connection, string opennessName)
        {
            var raw = GetRawEngineeringMember(connection, opennessName);
            if (raw == null || IsMissingEngineeringMember(raw))
            {
                return null;
            }

            if (raw is string || raw is bool || raw is Enum || raw.GetType().IsPrimitive || raw is decimal)
            {
                return CoerceValue(raw);
            }

            var referencedName = TiaOpennessProjectOperations.GetStringProperty(raw, "Name");
            return string.IsNullOrEmpty(referencedName) ? CoerceValue(raw) : referencedName;
        }

        // ------------------------------------------------------------------
        // Export / import plumbing
        // ------------------------------------------------------------------

        private static bool HasTwoArgCreate(object composition)
        {
            return composition.GetType().GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(string) },
                null) != null;
        }

        /// <summary>First <paramref name="methodName"/> overload whose first parameter is a <see cref="FileInfo"/>.</summary>
        private static MethodInfo FindFileInfoMethod(object target, string methodName)
        {
            return target.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => string.Equals(m.Name, methodName, StringComparison.Ordinal))
                .Where(m => m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(FileInfo))
                .OrderBy(m => m.GetParameters().Length)
                .LastOrDefault();
        }

        private static object[] BuildFileInfoArguments(
            MethodInfo method,
            FileInfo file,
            Type tiaPortalType,
            object anyOpennessObject,
            string mode,
            bool isExport)
        {
            var parameters = method.GetParameters();
            var arguments = new object[parameters.Length];
            arguments[0] = file;
            for (var i = 1; i < parameters.Length; i++)
            {
                var parameterType = parameters[i].ParameterType;
                if (parameterType.IsEnum)
                {
                    arguments[i] = ResolveExportImportOptionValue(parameterType, mode, isExport);
                    continue;
                }

                arguments[i] = parameterType.IsValueType ? Activator.CreateInstance(parameterType) : null;
            }

            return arguments;
        }

        private static object ResolveExportImportOptionValue(Type enumType, string mode, bool isExport)
        {
            if (!string.IsNullOrWhiteSpace(mode))
            {
                try
                {
                    return Enum.Parse(enumType, mode.Trim(), true);
                }
                catch (ArgumentException)
                {
                    throw new ArgumentException(
                        "Unknown " + enumType.Name + " value '" + mode.Trim() + "'. Allowed: "
                        + string.Join(", ", Enum.GetNames(enumType)) + ".");
                }
            }

            var fallback = isExport ? "WithDefaults" : "Override";
            return Enum.GetNames(enumType).Any(n => string.Equals(n, fallback, StringComparison.Ordinal))
                ? Enum.Parse(enumType, fallback)
                : Enum.GetValues(enumType).GetValue(0);
        }

        private static FileInfo ResolveConnectionXmlFile(string targetPath, string connectionName)
        {
            var trimmed = targetPath.Trim();
            var full = Path.GetFullPath(trimmed);
            var looksLikeDirectory = Directory.Exists(full)
                || trimmed.EndsWith("\\", StringComparison.Ordinal)
                || trimmed.EndsWith("/", StringComparison.Ordinal);
            if (!looksLikeDirectory)
            {
                return new FileInfo(full);
            }

            var invalid = Path.GetInvalidFileNameChars();
            var fileName = new string(connectionName.Select(c => invalid.Contains(c) ? '_' : c).ToArray()) + ".xml";
            return new FileInfo(Path.Combine(full, fileName));
        }

        // ------------------------------------------------------------------
        // Reflection helpers
        // ------------------------------------------------------------------

        /// <summary>Invokes <paramref name="method"/> and surfaces the Openness exception instead of the wrapper.</summary>
        private static object InvokeAndUnwrap(MethodInfo method, object target, object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }
    }
}
