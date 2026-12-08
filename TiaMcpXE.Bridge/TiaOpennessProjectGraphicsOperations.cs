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
    /// Project graphics (Openness V21 "Project graphics", "Deleting project graphics"):
    /// <c>Project.GetService&lt;GraphicsProvider&gt;.Graphics</c> (MultiLingualGraphicComposition) with Find, Import(FileInfo,
    /// ImportOptions), MultiLingualGraphic.Export(FileInfo, ExportOptions) and Delete. Bridge methods: <c>tia.project.graphic.*</c>.
    /// </summary>
    public static class TiaOpennessProjectGraphicsOperations
    {
        private const string GraphicsProviderTypeName = "Siemens.Engineering.Hmi.Globalization.GraphicsProvider";

        public static object ListGraphics(object tiaPortalInstance, Type tiaPortalType, string projectKey, string nameFilter)
        {
            var graphics = ResolveGraphics(tiaPortalInstance, tiaPortalType, projectKey);
            var names = Enumerate(graphics)
                .Select(g => TiaOpennessProjectOperations.GetStringProperty(g, "Name"))
                .Where(n => !string.IsNullOrEmpty(n))
                .Where(n => string.IsNullOrWhiteSpace(nameFilter) || n.IndexOf(nameFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new { count = names.Count, items = names.Select(n => new { name = n }).ToArray() };
        }

        /// <summary>
        /// Exports one graphic (<paramref name="name"/>) or all to <paramref name="exportDir"/>: one &lt;name&gt;.xml per graphic and
        /// the image files of every language in the "&lt;name&gt;.xml files" folder TIA creates next to it.
        /// </summary>
        public static object ExportGraphics(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string name, string exportDir, string exportMode)
        {
            const string method = "tia.project.graphic.export";
            if (string.IsNullOrWhiteSpace(exportDir))
            {
                throw new ArgumentException("args.exportDir is required for " + method + ".");
            }

            var graphics = ResolveGraphics(tiaPortalInstance, tiaPortalType, projectKey);
            var selected = string.IsNullOrWhiteSpace(name)
                ? Enumerate(graphics).ToList()
                : new List<object> { FindGraphic(graphics, name) };
            var directory = Directory.CreateDirectory(Path.GetFullPath(exportDir.Trim()));
            var items = new List<object>();
            foreach (var graphic in selected)
            {
                var graphicName = TiaOpennessProjectOperations.GetStringProperty(graphic, "Name");
                var xml = new FileInfo(Path.Combine(directory.FullName, SafeFileName(graphicName) + ".xml"));
                try
                {
                    if (xml.Exists)
                    {
                        // Export refuses to overwrite; a repeated export replaces the previous one.
                        xml.Delete();
                    }

                    var before = new HashSet<string>(Directory.GetDirectories(directory.FullName), StringComparer.OrdinalIgnoreCase);
                    var export = graphic.GetType().GetMethod("Export", BindingFlags.Instance | BindingFlags.Public)
                        ?? throw new InvalidOperationException("MultiLingualGraphic.Export not found.");
                    Invoke(export, graphic, new[] { xml, ParseOption(export.GetParameters()[1].ParameterType, exportMode, "WithDefaults") });
                    var files = Directory.GetDirectories(directory.FullName)
                        .Where(d => !before.Contains(d) || Path.GetFileName(d).StartsWith(xml.Name, StringComparison.OrdinalIgnoreCase))
                        .SelectMany(d => Directory.GetFiles(d))
                        .ToArray();
                    items.Add(new { name = graphicName, status = "exported", xmlPath = xml.FullName, files });
                }
                catch (Exception ex)
                {
                    items.Add(new { name = graphicName, status = "error", message = TiaOpennessExceptionClassifier.Unwrap(ex).Message });
                }
            }

            return new { exportDir = directory.FullName, count = items.Count, items };
        }

        /// <summary>
        /// Imports graphics: an XML file written by export (with its "… files" folder) directly; an image file is wrapped in
        /// a generated XML (see <see cref="ProjectGraphicXml"/>) as the default image of <paramref name="name"/>.
        /// </summary>
        public static object ImportGraphic(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string sourcePath, string name, string importMode)
        {
            const string method = "tia.project.graphic.import";
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("args.sourcePath is required for " + method + ".");
            }

            var source = new FileInfo(Path.GetFullPath(sourcePath.Trim()));
            if (!source.Exists)
            {
                throw new FileNotFoundException("sourcePath not found: " + source.FullName, source.FullName);
            }

            var graphics = ResolveGraphics(tiaPortalInstance, tiaPortalType, projectKey);
            var import = graphics.GetType().GetMethod("Import", BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException("MultiLingualGraphicComposition.Import not found.");
            var option = ParseOption(import.GetParameters()[1].ParameterType, importMode, "Override");
            FileInfo xml = source;
            string tempDirectory = null;
            if (!string.Equals(source.Extension, ".xml", StringComparison.OrdinalIgnoreCase))
            {
                if (!ProjectGraphicXml.IsSupportedImage(source.Extension))
                {
                    throw new ArgumentException(
                        "sourcePath must be an XML file from TiaProject(graphicExport) or an image (" + string.Join(", ", ProjectGraphicXml.ImageExtensions) + ").");
                }

                var graphicName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(source.Name) : name.Trim();
                tempDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "graphics", Guid.NewGuid().ToString("N"));
                xml = ProjectGraphicXml.Write(tempDirectory, graphicName, source);
            }

            try
            {
                var imported = Invoke(import, graphics, new[] { xml, option });
                var names = Enumerate(imported)
                    .Select(g => TiaOpennessProjectOperations.GetStringProperty(g, "Name"))
                    .Where(n => !string.IsNullOrEmpty(n))
                    .ToList();
                return new { imported = true, sourcePath = source.FullName, count = names.Count, names };
            }
            finally
            {
                if (tempDirectory != null && Directory.Exists(tempDirectory))
                {
                    try
                    {
                        Directory.Delete(tempDirectory, true);
                    }
                    catch (IOException)
                    {
                        // A leftover temp folder is harmless; the import result matters.
                    }
                }
            }
        }

        public static object DeleteGraphic(object tiaPortalInstance, Type tiaPortalType, string projectKey, string name)
        {
            const string method = "tia.project.graphic.delete";
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for " + method + ".");
            }

            var graphic = FindGraphic(ResolveGraphics(tiaPortalInstance, tiaPortalType, projectKey), name);
            var delete = graphic.GetType().GetMethod("Delete", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("MultiLingualGraphic.Delete not found.");
            Invoke(delete, graphic, null);
            return new { deleted = true, name = name.Trim() };
        }

        private static object ResolveGraphics(object tiaPortalInstance, Type tiaPortalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var providerType = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                .Select(a => a.GetType(GraphicsProviderTypeName, false))
                .FirstOrDefault(t => t != null);
            if (providerType == null)
            {
                // Openness V19 and V20 have no GraphicsProvider; the graphics are Project.Graphics there (DLLs compared).
                return project.GetType().GetProperty("Graphics")?.GetValue(project, null)
                    ?? throw new TiaMcpException(
                        McpErrorCodes.NotSupportedInVersion,
                        "TIA Portal " + (TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel ?? "of this instance")
                        + " Openness offers neither " + GraphicsProviderTypeName + " nor Project.Graphics.");
            }
            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(project, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no GraphicsProvider.");
            return provider.GetType().GetProperty("Graphics")?.GetValue(provider, null)
                ?? throw new InvalidOperationException("GraphicsProvider.Graphics not found.");
        }

        private static object FindGraphic(object graphics, string name)
        {
            var trimmed = name.Trim();
            var find = graphics.GetType().GetMethod("Find", new[] { typeof(string) });
            var found = find == null ? null : Invoke(find, graphics, new object[] { trimmed });
            found = found ?? Enumerate(graphics).FirstOrDefault(g =>
                string.Equals(TiaOpennessProjectOperations.GetStringProperty(g, "Name"), trimmed, StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                return found;
            }

            var available = Enumerate(graphics).Select(g => TiaOpennessProjectOperations.GetStringProperty(g, "Name")).Take(20).ToList();
            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "Project graphic not found: " + trimmed + ". Available: " + (available.Count == 0 ? "(none)" : string.Join(", ", available)) + ".");
        }

        private static object ParseOption(Type enumType, string value, string fallback)
        {
            var text = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
            try
            {
                return Enum.Parse(enumType, text, true);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException("Unknown " + enumType.Name + " value '" + text + "'. Allowed: " + string.Join(", ", Enum.GetNames(enumType)) + ".");
            }
        }

        private static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return new string((name ?? "graphic").Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        }

        private static IEnumerable<object> Enumerate(object composition)
        {
            if (!(composition is IEnumerable items))
            {
                yield break;
            }

            foreach (var item in items)
            {
                if (item != null)
                {
                    yield return item;
                }
            }
        }

        private static object Invoke(MethodInfo method, object target, object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw TiaOpennessExceptionClassifier.Unwrap(ex.InnerException);
            }
        }
    }
}
