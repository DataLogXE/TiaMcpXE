// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Tests
{
    /// <summary>Locates repository source files and extracts argument keys consumed by the bridge.</summary>
    internal static class RepositorySource
    {
        private static readonly Regex[] ArgumentKeyPatterns =
        {
            new Regex("args\\.Get\\(\"(?<key>[^\"]+)\"", RegexOptions.Compiled),
            new Regex("args\\.As(?:Int|Bool)\\(\"(?<key>[^\"]+)\"", RegexOptions.Compiled),
            new Regex("args\\.HasArgument\\(\"(?<key>[^\"]+)\"", RegexOptions.Compiled),
            new Regex("ParseInt16\\(args,\\s*\"(?<key>[^\"]+)\"", RegexOptions.Compiled)
        };

        public static string RepositoryRoot { get; } = FindRepositoryRoot();

        public static string BridgeServicePath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaBridgeService.cs");

        public static string PasswordPolicyOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessPasswordPolicyOperations.cs");

        /// <summary>Hardware feature operations dispatched as <c>case "tia.hw.*"</c> blocks.</summary>
        public static string HardwareFeatureOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessHardwareFeatureOperations.cs");

        /// <summary>PLC software features dispatched as <c>case "tia.project.plc.feature.*"</c> blocks.</summary>
        public static string PlcFeatureOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessPlcSoftwareOperations.Features.cs");

        /// <summary>Classic HMI operations dispatched as <c>case "tia.project.hmi_classic.*"</c> blocks.</summary>
        public static string HmiClassicOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessHmiClassicOperations.cs");

        /// <summary>TiaSafetyValidation operations dispatched as <c>case "tia.project.safety_validation.*"</c> blocks.</summary>
        public static string SafetyValidationOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessSafetyValidationOperations.cs");

        /// <summary>Central user operations dispatched as <c>case "tia.project.umac.central.*"</c> blocks.</summary>
        public static string CentralUserOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessUmacOperations.Central.cs");

        /// <summary>VCI operations dispatched as <c>case "tia.project.vci.*"</c> blocks.</summary>
        public static string TestSuiteOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessTestSuiteOperations.cs");

        public static string VersionControlOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessVersionControlOperations.cs");

        /// <summary>TiaMultiuser operations dispatched as <c>case "tia.multiuser.*"</c> blocks.</summary>
        public static string MultiuserOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessMultiuserOperations.cs");

        /// <summary>TiaPlcSim operations dispatched as <c>case "plcsim.*"</c> blocks of the S7-PLCSIM runtime class.</summary>
        public static string PlcSimRuntimePath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "PlcSimRuntime.cs");

        /// <summary>TiaProjectFile operations dispatched as <c>case "projectfile.*"</c> blocks.</summary>
        public static string ProjectFileOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaProjectFileOperations.cs");

        /// <summary>TiaPlcOnline operations dispatched as <c>case "plconline.*"</c> blocks.</summary>
        public static string PlcOnlineOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaPlcOnlineOperations.cs");

        /// <summary>TiaStep7Project operations dispatched as <c>case "step7project.*"</c> blocks.</summary>
        public static string Step7ProjectOperationsPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaStep7ProjectOperations.cs");

        /// <summary>Multi-client TiaInstance operations dispatched as <c>case "tia.instance.*"</c> blocks of the session router.</summary>
        public static string SessionRouterPath =>
            Path.Combine(RepositoryRoot, "TiaMcpXE.Bridge", "TiaSessionRouter.cs");

        private static string FindRepositoryRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "TiaMcpXE.Bridge", "TiaBridgeService.cs")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException(
                "Repository root not found (TiaMcpXE.Bridge/TiaBridgeService.cs) above " + AppContext.BaseDirectory);
        }

        public static HashSet<string> ExtractArgumentKeys(string sourceText)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pattern in ArgumentKeyPatterns)
            {
                foreach (Match match in pattern.Matches(sourceText))
                {
                    keys.Add(match.Groups["key"].Value);
                }
            }

            return keys;
        }

        /// <summary>
        /// Splits <c>TiaBridgeService.cs</c> into handler blocks per bridge method: each block starts at its
        /// <c>normalizedMethod == "..."</c> comparison and ends at the next one or at the next private member
        /// declaration (so trailing helper methods are not attributed to the last handler).
        /// </summary>
        public static IReadOnlyDictionary<string, string> SplitBridgeServiceHandlerBlocks(string sourceText)
        {
            var marker = new Regex("normalizedMethod == \"(?<method>[^\"]+)\"", RegexOptions.Compiled);
            var matches = marker.Matches(sourceText);
            var blocks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < matches.Count; i++)
            {
                var method = matches[i].Groups["method"].Value;
                var start = matches[i].Index;
                var end = i + 1 < matches.Count ? matches[i + 1].Index : sourceText.Length;
                var nextPrivate = sourceText.IndexOf("\n        private ", start, StringComparison.Ordinal);
                if (nextPrivate >= 0 && nextPrivate < end)
                {
                    end = nextPrivate;
                }

                var block = sourceText.Substring(start, end - start);
                if (blocks.TryGetValue(method, out var existing))
                {
                    blocks[method] = existing + block;
                }
                else
                {
                    blocks[method] = block;
                }
            }

            return blocks;
        }

        /// <summary>
        /// Splits a switch dispatcher into handler blocks per bridge method: each block starts at its
        /// <c>case "..."</c> label and ends at the next <c>case "</c> or <c>default:</c> label.
        /// </summary>
        public static IReadOnlyDictionary<string, string> SplitSwitchHandlerBlocks(string sourceText)
        {
            var marker = new Regex("case \"(?<method>[^\"]+)\":", RegexOptions.Compiled);
            var matches = marker.Matches(sourceText);
            var blocks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < matches.Count; i++)
            {
                var start = matches[i].Index;
                var end = i + 1 < matches.Count ? matches[i + 1].Index : sourceText.Length;
                var defaultLabel = sourceText.IndexOf("default:", start, StringComparison.Ordinal);
                if (defaultLabel >= 0 && defaultLabel < end)
                {
                    end = defaultLabel;
                }

                blocks[matches[i].Groups["method"].Value] = sourceText.Substring(start, end - start);
            }

            return blocks;
        }
    }
}
