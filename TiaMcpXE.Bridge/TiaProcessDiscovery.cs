// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Management;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Finds running TIA Portal instances of every installed version without Openness: the
    /// process list gives id, start time and command line, and the file version of <c>Siemens.Automation.Portal.exe</c>
    /// gives the major version (1900.* = V19, 2000.* = V20, 2100.* = V21). Background processes that TIA starts with the
    /// same executable (<c>-Name=...</c>, parent is TIA) are not instances. No access dialog, no worker needed.
    /// </summary>
    public static class TiaProcessDiscovery
    {
        public const string TiaExecutableName = "Siemens.Automation.Portal.exe";

        /// <summary>One TIA Portal instance as seen from the process list.</summary>
        public sealed class TiaProcessInfo
        {
            public int ProcessId { get; set; }

            /// <summary>Major version, e.g. 21; null when the file version cannot be read.</summary>
            public int? MajorVersion { get; set; }

            public string VersionLabel => MajorVersion.HasValue ? "V" + MajorVersion.Value.ToString(CultureInfo.InvariantCulture) : null;

            public string ExecutablePath { get; set; }

            public DateTime? StartTime { get; set; }
        }

        /// <summary>One raw entry of the process list (testable without WMI).</summary>
        internal sealed class RawProcess
        {
            public int ProcessId { get; set; }

            public int ParentProcessId { get; set; }

            public string CommandLine { get; set; }

            public string ExecutablePath { get; set; }

            public DateTime? StartTime { get; set; }
        }

        /// <summary>All TIA Portal instances (main processes only), optionally of one major version.</summary>
        public static IReadOnlyList<TiaProcessInfo> List(int? majorVersion = null)
        {
            var result = Filter(ReadRaw(), ReadMajorVersion);
            return majorVersion.HasValue ? result.Where(p => p.MajorVersion == majorVersion).ToList() : result;
        }

        internal static IReadOnlyList<TiaProcessInfo> Filter(IReadOnlyList<RawProcess> raw, Func<string, int?> majorOfExecutable)
        {
            var tiaIds = new HashSet<int>(raw.Select(p => p.ProcessId));
            return raw
                .Where(p => !IsBackgroundProcess(p, tiaIds))
                .Select(p => new TiaProcessInfo
                {
                    ProcessId = p.ProcessId,
                    ExecutablePath = p.ExecutablePath,
                    StartTime = p.StartTime,
                    MajorVersion = majorOfExecutable(p.ExecutablePath)
                })
                .OrderBy(p => p.ProcessId)
                .ToList();
        }

        /// <summary>
        /// A background helper of TIA (search, compile servers): started by a TIA process, or carrying the
        /// <c>-Name=</c> switch of the TIA bootstrapper.
        /// </summary>
        internal static bool IsBackgroundProcess(RawProcess process, ISet<int> tiaProcessIds)
        {
            return tiaProcessIds.Contains(process.ParentProcessId)
                   || (process.CommandLine ?? string.Empty).IndexOf(" -Name=", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>1900.5.101.1 → 19; null for anything that is not a TIA file version.</summary>
        internal static int? MajorFromFileVersion(string fileVersion)
        {
            if (string.IsNullOrWhiteSpace(fileVersion))
            {
                return null;
            }

            var first = fileVersion.Split('.')[0];
            if (!int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1000)
            {
                return null;
            }

            var major = value / 100;
            return major >= TiaOpennessInstallPaths.MinTiaMajorVersionProbe && major <= TiaOpennessInstallPaths.MaxTiaMajorVersionProbe
                ? major
                : (int?)null;
        }

        private static int? ReadMajorVersion(string executablePath)
        {
            if (string.IsNullOrEmpty(executablePath))
            {
                return null;
            }

            try
            {
                return MajorFromFileVersion(FileVersionInfo.GetVersionInfo(executablePath).FileVersion);
            }
            catch (System.IO.FileNotFoundException)
            {
                return null;
            }
        }

        private static IReadOnlyList<RawProcess> ReadRaw()
        {
            var result = new List<RawProcess>();
            using (var searcher = new ManagementObjectSearcher(
                       "SELECT ProcessId, ParentProcessId, CommandLine, ExecutablePath, CreationDate FROM Win32_Process WHERE Name = '"
                       + TiaExecutableName + "'"))
            using (var items = searcher.Get())
            {
                foreach (ManagementObject item in items)
                {
                    using (item)
                    {
                        var created = item["CreationDate"] as string;
                        var processId = Convert.ToInt32(item["ProcessId"], CultureInfo.InvariantCulture);
                        result.Add(new RawProcess
                        {
                            ProcessId = processId,
                            ParentProcessId = Convert.ToInt32(item["ParentProcessId"], CultureInfo.InvariantCulture),
                            CommandLine = item["CommandLine"] as string,
                            // WMI leaves the path out for a process with higher rights; without it the version is unknown
                            // and the session would get the Openness of the default version.
                            ExecutablePath = item["ExecutablePath"] as string ?? ProcessLiveness.ExecutablePath(processId),
                            StartTime = string.IsNullOrEmpty(created) ? (DateTime?)null : ManagementDateTimeConverter.ToDateTime(created)
                        });
                    }
                }
            }

            return result;
        }
    }
}
