// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace TiaMcpXE.Bridge
{
    /// <summary>PlcSimRuntime partial: which simulation products are installed and which API DLL is loaded.</summary>
    public sealed partial class PlcSimRuntime
    {
        /// <summary>Shared Tools key of the Simulation Runtime (SimRT) that S7-PLCSIM Advanced and S7-PLCSIM V21 share (32-bit view).</summary>
        internal const string SimRtRegistryKey = @"SOFTWARE\Siemens\Shared Tools\PLCSIMADV_SimRT";

        /// <summary>Installation key of the S7-PLCSIM Advanced product (32-bit view); absent when only the SimRT is installed.</summary>
        internal const string AdvancedProductRegistryKey = @"SOFTWARE\Siemens\Automation\_InstalledSW\PLCSIMADV\EditionMain";

        internal const string ApiFileName = "Siemens.Simatic.Simulation.Runtime.Api.x64.dll";

        /// <summary>Oldest S7-PLCSIM Advanced API TiaPlcSim loads (S7-PLCSIM Advanced V6.0, TIA Portal V19).</summary>
        internal static readonly Version MinimumAdvancedApi = new Version(6, 0);

        /// <summary>The API of S7-PLCSIM V21.</summary>
        internal static readonly Version PlcSimV21Api = new Version(8, 0);

        /// <summary>
        /// Environment variable that picks the product whose API is loaded when both are installed: v21 or advanced. Unset:
        /// the highest API version, S7-PLCSIM V21 on a tie. Both talk to the same Runtime Manager.
        /// </summary>
        public const string ApiPreferenceVariable = "TIAMCPXE_PLCSIM_API";

        /// <summary>One API DLL TiaPlcSim could load.</summary>
        internal sealed class ApiCandidate
        {
            public ApiCandidate(string product, Version version, string path)
            {
                Product = product;
                Version = version;
                Path = path;
            }

            public string Product { get; }

            public Version Version { get; }

            public string Path { get; }
        }

        /// <summary>
        /// The API to load: the highest version (it matches the newest Simulation Runtime Manager on the PC, which both
        /// products share); S7-PLCSIM V21 wins a tie. Throws OPERATION_NOT_SUPPORTED when neither product is installed.
        /// </summary>
        internal static ApiCandidate SelectApi(string plcSimV21Folder, IReadOnlyList<ApiCandidate> advanced, string preference = null)
        {
            var candidates = new List<ApiCandidate>();
            if (plcSimV21Folder != null)
            {
                var path = Path.Combine(plcSimV21Folder, ApiRelativePath);
                if (File.Exists(path))
                {
                    candidates.Add(new ApiCandidate("S7-PLCSIM V21", PlcSimV21Api, path));
                }
            }

            candidates.AddRange((advanced ?? Array.Empty<ApiCandidate>()).Where(a => a.Version >= MinimumAdvancedApi && File.Exists(a.Path)));
            var wanted = (preference ?? string.Empty).Trim().ToLowerInvariant();
            if (wanted == "v21" || wanted == "advanced")
            {
                var preferred = candidates.Where(c => (c.Product == "S7-PLCSIM V21") == (wanted == "v21")).OrderByDescending(c => c.Version).FirstOrDefault();
                if (preferred != null)
                {
                    return preferred;
                }
            }

            var best = candidates.OrderByDescending(c => c.Version).ThenBy(c => c.Product == "S7-PLCSIM V21" ? 0 : 1).FirstOrDefault();
            if (best != null)
            {
                return best;
            }

            throw new TiaMcpException(
                McpErrorCodes.OperationNotSupported,
                plcSimV21Folder != null
                    ? "The Simulation Runtime API of S7-PLCSIM V21 is missing: " + Path.Combine(plcSimV21Folder, ApiRelativePath) + "."
                    : "Neither S7-PLCSIM V21 nor S7-PLCSIM Advanced V6.0 or later is installed.",
                plcSimV21Folder != null
                    ? "Repair the S7-PLCSIM V21 installation."
                    : "Install S7-PLCSIM V21 (TIA Portal V21) or S7-PLCSIM Advanced V6.0 or later; TiaPlcSim uses their Simulation Runtime.");
        }

        /// <summary>The x64 API DLLs of S7-PLCSIM Advanced, from the folder of its Simulation Runtime (API\&lt;version&gt;).</summary>
        internal static IReadOnlyList<ApiCandidate> FindAdvancedApis()
        {
            var folder = AdvancedFolder();
            var apiRoot = folder == null ? null : Path.Combine(folder, "API");
            if (apiRoot == null || !Directory.Exists(apiRoot))
            {
                return Array.Empty<ApiCandidate>();
            }

            var advanced = AdvancedVersion();
            var product = advanced == null ? "Simulation Runtime (SimRT)" : "S7-PLCSIM Advanced " + advanced;
            return Directory.GetDirectories(apiRoot)
                .Select(d => (Folder: d, Version: Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
                .Where(x => x.Version != null && File.Exists(Path.Combine(x.Folder, ApiFileName)))
                .Select(x => new ApiCandidate(product, x.Version, Path.Combine(x.Folder, ApiFileName)))
                .OrderByDescending(c => c.Version)
                .ToList();
        }

        private static string AdvancedFolder()
        {
            return RegistryValue(SimRtRegistryKey, "Path");
        }

        /// <summary>Version of the S7-PLCSIM Advanced product, e.g. V8.0; null when it is not installed.</summary>
        internal static string AdvancedVersion()
        {
            return RegistryValue(AdvancedProductRegistryKey, "VersionString");
        }

        private static string RegistryValue(string path, string name)
        {
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            using (var key = hive.OpenSubKey(path))
            {
                var value = key?.GetValue(name) as string;
                return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            }
        }

        /// <summary>The simulation products on this PC, for TiaPlcSim(info).</summary>
        private object InstalledProducts()
        {
            return new
            {
                plcsimV21 = FindInstallFolder() != null,
                plcsimAdvanced = AdvancedVersion(),
                simRtApis = FindAdvancedApis().Select(a => a.Version.ToString(2)).ToArray(),
                apiFileVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(_apiPath).FileVersion
            };
        }
    }
}
