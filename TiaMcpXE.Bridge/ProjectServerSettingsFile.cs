// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reads the project server connections of every TIA Portal version from its user settings, without TIA Portal:
    /// <c>%APPDATA%\Siemens\Automation\Portal V&lt;n&gt;\Settings\Settings.xml</c>, setting
    /// <c>SettingNode[@name='Multiuser']/Setting[@name='Aliases']/String</c>, a JSON object of alias to server URL, e.g.
    /// <c>{"Local Project Server":"net.tcp://localhost:9337/","Server1":"https://server1:8735/"}</c> (same in V19, V20 and
    /// V21). TIA Portal writes the file at every change, so it is current while TIA runs too. The format is not documented
    /// by Siemens: a file that is missing, locked or not in this form is reported and skipped, and the running instances
    /// are read through Openness instead.
    /// </summary>
    public static class ProjectServerSettingsFile
    {
        private static readonly Regex PortalFolder = new Regex(@"^Portal V(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public sealed class ReadResult
        {
            public List<DiscoveredProjectServer> Servers { get; } = new List<DiscoveredProjectServer>();

            /// <summary>Version labels whose settings file was read.</summary>
            public List<string> ReadVersions { get; } = new List<string>();

            /// <summary>Versions whose settings file exists but could not be read, with the reason.</summary>
            public List<string> Errors { get; } = new List<string>();
        }

        /// <summary>Folder with one <c>Portal V&lt;n&gt;</c> folder per TIA Portal version the user ran.</summary>
        public static string DefaultAutomationFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Siemens", "Automation");

        /// <summary>Reads the settings file of every <c>Portal V&lt;n&gt;</c> folder under <paramref name="automationFolder"/>, oldest version first.</summary>
        public static ReadResult ReadAll(string automationFolder = null)
        {
            var result = new ReadResult();
            var folder = automationFolder ?? DefaultAutomationFolder;
            IEnumerable<(int Major, string Path)> files;
            try
            {
                if (!Directory.Exists(folder))
                {
                    return result;
                }

                files = Directory.GetDirectories(folder)
                    .Select(d => (Match: PortalFolder.Match(Path.GetFileName(d)), Dir: d))
                    .Where(x => x.Match.Success)
                    .Select(x => (Major: int.Parse(x.Match.Groups[1].Value, CultureInfo.InvariantCulture), Path: Path.Combine(x.Dir, "Settings", "Settings.xml")))
                    .Where(x => File.Exists(x.Path))
                    .OrderBy(x => x.Major)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Errors.Add(folder + ": " + ex.Message);
                return result;
            }

            foreach (var file in files)
            {
                var version = "V" + file.Major.ToString(CultureInfo.InvariantCulture);
                try
                {
                    string xml;
                    // TIA Portal may write the file at the same moment.
                    using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true))
                    {
                        xml = reader.ReadToEnd();
                    }

                    result.Servers.AddRange(Parse(xml, version));
                    result.ReadVersions.Add(version);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is JsonException || ex is FormatException)
                {
                    // No user name in the status text.
                    result.Errors.Add(version + " settings: " + ex.Message.Replace(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%"));
                }
            }

            return result;
        }

        /// <summary>
        /// Connections in the text of a Settings.xml; none when the Multiuser setting is missing. Throws
        /// <see cref="XmlException"/> or <see cref="JsonException"/> for a file that is not in the known form.
        /// </summary>
        public static IReadOnlyList<DiscoveredProjectServer> Parse(string xml, string version)
        {
            var document = XDocument.Parse(xml);
            var aliases = document.Descendants()
                .Where(e => e.Name.LocalName == "SettingNode" && (string)e.Attribute("name") == "Multiuser")
                .Elements()
                .Where(e => e.Name.LocalName == "Setting" && (string)e.Attribute("name") == "Aliases")
                .Elements()
                .FirstOrDefault(e => e.Name.LocalName == "String");
            var list = new List<DiscoveredProjectServer>();
            if (aliases == null || string.IsNullOrWhiteSpace(aliases.Value))
            {
                return list;
            }

            using (var json = JsonDocument.Parse(aliases.Value))
            {
                if (json.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException("Multiuser aliases are not a JSON object.");
                }

                foreach (var property in json.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var address = MultiuserServerAddress.Parse(property.Value.GetString());
                    if (address.Host.Length == 0)
                    {
                        continue;
                    }

                    list.Add(new DiscoveredProjectServer
                    {
                        Version = version,
                        Alias = property.Name,
                        Host = address.Host,
                        Port = address.Port ?? DefaultPort(address.Scheme),
                        Local = address.IsLocal
                    });
                }
            }

            return list;
        }

        private static int DefaultPort(string scheme) =>
            string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase) ? 80 : 443;
    }
}
