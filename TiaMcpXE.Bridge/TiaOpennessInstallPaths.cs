// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Resolves the Openness API folder for TIA Portal. Since TIA Portal V21, Siemens documents the
    /// default location as
    /// <c>…\Portal V21\PublicAPI\V21\net48\</c> with
    /// <see href="https://support.industry.siemens.com/cs/attachments/109760816/109760816_TiaOpennessExplorer_DOC_V2_0_en.pdf">Siemens.Engineering.Base.dll</see>
    /// (TIA Openness Explorer documentation). The product install root is read from the registry key
    /// <c>HKLM\SOFTWARE\Siemens\Automation\_InstalledSW\TIAP{major}\Global</c> value <c>Path</c>, as used in the
    /// official <see href="https://github.com/siemens/tia-portal-openness-code-snippets">tia-portal-openness-code-snippets</see>
    /// <c>Directory.Build.props</c> (TiaVersion 21).
    /// </summary>
    /// <remarks>
    /// Several TIA versions can be installed side by side. All lookups are bound to one version
    /// (<see cref="TryGetInstallation(int, out TiaOpennessInstallation)"/>); once the bridge loaded an entry assembly
    /// (<see cref="RegisterLoadedEntryAssembly"/>), satellite assemblies such as WinCC Unified come only from that
    /// version's folder.
    /// </remarks>
    public static class TiaOpennessInstallPaths
    {
        public const int DefaultTiaMajorVersion = 21;
        public const int MaxTiaMajorVersionProbe = 23;
        public const int MinTiaMajorVersionProbe = 16;

        /// <summary>Environment variable that selects the TIA major version to load (e.g. <c>20</c> or <c>V20</c>).</summary>
        public const string TiaVersionEnvironmentVariable = "TIA_MCP_TIA_VERSION";

        private static readonly Regex PublicApiVersionSegment = new Regex(
            @"[\\/]PublicAPI[\\/]V(?<major>\d{2})(?:[\\/]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly object LoadedSync = new object();
        private static TiaOpennessInstallation _loaded;

        /// <summary>
        /// Openness installation whose entry assembly this process loaded, or <c>null</c> before the bridge connected.
        /// </summary>
        public static TiaOpennessInstallation LoadedInstallation
        {
            get
            {
                lock (LoadedSync)
                {
                    return _loaded;
                }
            }
        }

        /// <summary>
        /// Returns the entry assembly the UI loads: the version from <see cref="TiaVersionEnvironmentVariable"/> when it
        /// is set and installed, otherwise the newest installed version, otherwise the documented default for
        /// <paramref name="tiaMajorVersion"/>.
        /// </summary>
        public static string GetPreferredEngineeringDllPathForUi(int tiaMajorVersion = DefaultTiaMajorVersion)
        {
            if (TryGetConfiguredMajorVersion(out var configured, out _) && TryResolveEngineeringDllPath(configured, out var chosen))
            {
                return chosen;
            }

            if (TryResolveFirstInstalledEngineeringDllPath(out var any))
            {
                return any;
            }

            if (TryResolveEngineeringDllPath(tiaMajorVersion, out var path))
            {
                return path;
            }

            return GetDocumentedDefaultPath(tiaMajorVersion);
        }

        /// <summary>
        /// Reads <see cref="TiaVersionEnvironmentVariable"/>. True with the major version when it is set and valid;
        /// false when it is unset (<paramref name="problem"/> null) or invalid (<paramref name="problem"/> explains why).
        /// </summary>
        public static bool TryGetConfiguredMajorVersion(out int majorVersion, out string problem)
        {
            return TryParseMajorVersion(Environment.GetEnvironmentVariable(TiaVersionEnvironmentVariable), out majorVersion, out problem);
        }

        /// <summary>
        /// One line for the UI log that says which TIA version is loaded and why, including a configured version that is
        /// invalid or not installed.
        /// </summary>
        public static string DescribeVersionSelection(string chosenEntryAssemblyPath)
        {
            var chosen = TryCreateFromEntryAssemblyPath(chosenEntryAssemblyPath);
            var installed = GetInstalledInstallations();
            var labels = new List<string>();
            foreach (var installation in installed)
            {
                labels.Add(installation.VersionLabel);
            }

            var installedText = labels.Count == 0 ? "none" : string.Join(", ", labels);
            var chosenText = chosen?.VersionLabel ?? "unknown version";
            if (TryGetConfiguredMajorVersion(out var configured, out var problem))
            {
                return chosen != null && chosen.MajorVersion == configured
                    ? "TIA " + chosenText + " selected by " + TiaVersionEnvironmentVariable + " (installed: " + installedText + ")."
                    : TiaVersionEnvironmentVariable + "=V" + configured + " is not installed; using " + chosenText
                        + " (installed: " + installedText + ").";
            }

            return problem != null
                ? problem + " Using " + chosenText + " (installed: " + installedText + ")."
                : "TIA " + chosenText + " selected as newest installed version (installed: " + installedText
                    + "; set " + TiaVersionEnvironmentVariable + " to choose another).";
        }

        /// <summary>Parses <c>21</c>, <c>V21</c> or <c>v21</c>; empty input returns false without a problem.</summary>
        internal static bool TryParseMajorVersion(string value, out int majorVersion, out string problem)
        {
            majorVersion = 0;
            problem = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var text = value.Trim();
            if (text.StartsWith("V", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(1);
            }

            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out majorVersion)
                || majorVersion < MinTiaMajorVersionProbe
                || majorVersion > MaxTiaMajorVersionProbe)
            {
                majorVersion = 0;
                problem = TiaVersionEnvironmentVariable + "='" + value + "' is not a TIA major version (V"
                    + MinTiaMajorVersionProbe + " to V" + MaxTiaMajorVersionProbe + ").";
                return false;
            }

            return true;
        }

        /// <summary>First registry-resolved, existing Openness DLL among supported TIA major versions (high to low).</summary>
        public static bool TryResolveFirstInstalledEngineeringDllPath(out string path)
        {
            var installations = GetInstalledInstallations();
            path = installations.Count > 0 ? installations[0].EntryAssemblyPath : null;
            return path != null;
        }

        /// <summary>
        /// Tries to find a loadable Openness assembly: prefers V21+ <c>net48\Siemens.Engineering.Base.dll</c>, then
        /// <c>net48\Siemens.Engineering.dll</c>, then legacy <c>PublicAPI\Vxx\Siemens.Engineering.dll</c>.
        /// </summary>
        public static bool TryResolveEngineeringDllPath(int tiaMajorVersion, out string path)
        {
            path = TryGetInstallation(tiaMajorVersion, out var installation) ? installation.EntryAssemblyPath : null;
            return path != null;
        }

        /// <summary>Openness installation of exactly <paramref name="tiaMajorVersion"/> (registry and files checked).</summary>
        public static bool TryGetInstallation(int tiaMajorVersion, out TiaOpennessInstallation installation)
        {
            return TryGetInstallation(tiaMajorVersion, TryGetTiaPortalRootFromRegistry, File.Exists, out installation);
        }

        internal static bool TryGetInstallation(
            int tiaMajorVersion,
            Func<int, string> getInstallRoot,
            Func<string, bool> fileExists,
            out TiaOpennessInstallation installation)
        {
            installation = null;
            var baseDir = getInstallRoot(tiaMajorVersion);
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                return false;
            }

            baseDir = baseDir.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var v = "V" + tiaMajorVersion.ToString(CultureInfo.InvariantCulture);
            var candidates = new[]
            {
                Path.Combine(baseDir, "PublicAPI", v, "net48", "Siemens.Engineering.Base.dll"),
                Path.Combine(baseDir, "PublicAPI", v, "net48", "Siemens.Engineering.dll"),
                Path.Combine(baseDir, "PublicAPI", v, "Siemens.Engineering.dll"),
            };

            foreach (var candidate in candidates)
            {
                if (fileExists(candidate))
                {
                    installation = new TiaOpennessInstallation(tiaMajorVersion, baseDir, candidate);
                    return true;
                }
            }

            return false;
        }

        /// <summary>All installed TIA versions with an Openness API folder, newest first.</summary>
        public static IReadOnlyList<TiaOpennessInstallation> GetInstalledInstallations()
        {
            return GetInstalledInstallations(TryGetTiaPortalRootFromRegistry, File.Exists);
        }

        internal static IReadOnlyList<TiaOpennessInstallation> GetInstalledInstallations(
            Func<int, string> getInstallRoot,
            Func<string, bool> fileExists)
        {
            var result = new List<TiaOpennessInstallation>();
            for (var major = MaxTiaMajorVersionProbe; major >= MinTiaMajorVersionProbe; major--)
            {
                if (TryGetInstallation(major, getInstallRoot, fileExists, out var installation))
                {
                    result.Add(installation);
                }
            }

            return result;
        }

        /// <summary>
        /// Records the entry assembly the bridge loaded. Throws when an entry assembly from another folder was loaded
        /// before, because one process can hold only one Openness version.
        /// </summary>
        public static TiaOpennessInstallation RegisterLoadedEntryAssembly(string entryAssemblyPath)
        {
            var installation = CreateFromEntryAssemblyPath(entryAssemblyPath);
            lock (LoadedSync)
            {
                if (_loaded != null
                    && !string.Equals(_loaded.OpennessDirectory, installation.OpennessDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Openness " + _loaded + " is already loaded in this process; " + installation
                        + " needs a separate process.");
                }

                _loaded = _loaded ?? installation;
                return _loaded;
            }
        }

        internal static void ResetLoadedInstallationForTest()
        {
            lock (LoadedSync)
            {
                _loaded = null;
            }
        }

        /// <summary>
        /// Builds the installation from an entry assembly path; the major version comes from the
        /// <c>PublicAPI\V{nn}</c> segment, the install root is the folder above <c>PublicAPI</c>.
        /// </summary>
        internal static TiaOpennessInstallation CreateFromEntryAssemblyPath(string entryAssemblyPath)
        {
            if (string.IsNullOrWhiteSpace(entryAssemblyPath))
            {
                throw new ArgumentException("The Openness entry assembly path is required.", nameof(entryAssemblyPath));
            }

            var fullPath = Path.GetFullPath(entryAssemblyPath);
            var match = PublicApiVersionSegment.Match(fullPath);
            if (!match.Success)
            {
                throw new ArgumentException(
                    "The Openness entry assembly is not inside a 'PublicAPI\\V{nn}' folder: " + fullPath,
                    nameof(entryAssemblyPath));
            }

            var major = int.Parse(match.Groups["major"].Value, CultureInfo.InvariantCulture);
            var installRoot = fullPath.Substring(0, match.Index);
            return new TiaOpennessInstallation(major, installRoot, fullPath);
        }

        private static TiaOpennessInstallation TryCreateFromEntryAssemblyPath(string entryAssemblyPath)
        {
            return entryAssemblyPath != null && PublicApiVersionSegment.IsMatch(entryAssemblyPath)
                ? CreateFromEntryAssemblyPath(entryAssemblyPath)
                : null;
        }

        private static string TryGetTiaPortalRootFromRegistry(int tiaMajorVersion)
        {
            try
            {
                var subKey = @"SOFTWARE\Siemens\Automation\_InstalledSW\TIAP" + tiaMajorVersion + @"\Global";
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = baseKey.OpenSubKey(subKey, false))
                {
                    return key?.GetValue("Path") as string;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string GetDocumentedDefaultPath(int tiaMajorVersion)
        {
            return $@"C:\Program Files\Siemens\Automation\Portal V{tiaMajorVersion}\PublicAPI\V{tiaMajorVersion}\net48\Siemens.Engineering.Base.dll";
        }

        /// <summary>
        /// The installation lookups refer to: the loaded one, otherwise (no bridge connected, e.g. in tests) the one the
        /// UI would load.
        /// </summary>
        private static TiaOpennessInstallation GetEffectiveInstallation()
        {
            var loaded = LoadedInstallation;
            if (loaded != null)
            {
                return loaded;
            }

            var path = GetPreferredEngineeringDllPathForUi();
            return File.Exists(path) ? TryCreateFromEntryAssemblyPath(path) : null;
        }

        /// <summary>
        /// Folder of the loaded Openness entry assembly (<c>net48</c> from V21, <c>PublicAPI\Vxx</c> before), or of the
        /// preferred installation while nothing is loaded; <c>null</c> when no TIA is installed.
        /// </summary>
        public static string TryGetOpennessNet48Directory()
        {
            return GetEffectiveInstallation()?.OpennessDirectory;
        }

        /// <summary>
        /// Assembly with the <c>Siemens.Engineering.HmiUnified</c> types of the loaded version:
        /// <c>Siemens.Engineering.WinCCUnified.dll</c> from V21, the entry assembly itself in V19/V20.
        /// </summary>
        public static bool TryGetWinCCUnifiedDllPath(out string path)
        {
            path = GetEffectiveInstallation()?.HmiUnifiedAssemblyPath;
            if (path != null && File.Exists(path))
            {
                return true;
            }

            path = null;
            return false;
        }

        /// <summary>Loads the HMI Unified Openness assembly of the loaded version when present (no throw on failure).</summary>
        public static System.Reflection.Assembly TryLoadWinCCUnifiedAssembly()
        {
            if (!TryGetWinCCUnifiedDllPath(out var dll))
            {
                return null;
            }

            try
            {
                return System.Reflection.Assembly.LoadFrom(dll);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
