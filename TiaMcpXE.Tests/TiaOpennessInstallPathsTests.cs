// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Version-bound Openness path resolution. The layouts mirror the installed
    /// V19, V20 and V21 as measured on real installations; the registry and file system are simulated.
    /// </summary>
    [TestClass]
    public sealed class TiaOpennessInstallPathsTests
    {
        private const string V19Root = @"C:\Program Files\Siemens\Automation\Portal V19";
        private const string V20Root = @"C:\Program Files\Siemens\Automation\Portal V20";
        private const string V21Root = @"C:\Program Files\Siemens\Automation\Portal V21";

        private static readonly HashSet<string> Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            V19Root + @"\PublicAPI\V19\Siemens.Engineering.dll",
            V19Root + @"\PublicAPI\V18\Siemens.Engineering.dll",
            V20Root + @"\PublicAPI\V20\Siemens.Engineering.dll",
            V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.Base.dll",
            V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.WinCCUnified.dll",
        };

        private static string Root(int major)
        {
            switch (major)
            {
                case 19:
                    return V19Root;
                case 20:
                    return V20Root + @"\";
                case 21:
                    return V21Root;
                default:
                    return null;
            }
        }

        [TestInitialize]
        [TestCleanup]
        public void ResetLoadedInstallation()
        {
            TiaOpennessInstallPaths.ResetLoadedInstallationForTest();
        }

        [TestMethod]
        public void InstalledVersionsAreListedNewestFirstWithTheirOwnFolders()
        {
            var installed = TiaOpennessInstallPaths.GetInstalledInstallations(Root, Files.Contains);

            CollectionAssert.AreEqual(new[] { 21, 20, 19 }, installed.Select(i => i.MajorVersion).ToArray());
            Assert.AreEqual(V21Root + @"\PublicAPI\V21\net48", installed[0].OpennessDirectory);
            Assert.IsTrue(installed[0].IsNet48Layout);
            Assert.AreEqual(V20Root + @"\PublicAPI\V20", installed[1].OpennessDirectory);
            Assert.IsFalse(installed[1].IsNet48Layout);
            Assert.AreEqual(V20Root, installed[1].InstallRoot, "A trailing separator in the registry value is trimmed.");
        }

        [TestMethod]
        public void LegacyLayoutUsesTheVersionsOwnFolderNotAnOlderApiFolder()
        {
            Assert.IsTrue(TiaOpennessInstallPaths.TryGetInstallation(19, Root, Files.Contains, out var v19));
            Assert.AreEqual(V19Root + @"\PublicAPI\V19\Siemens.Engineering.dll", v19.EntryAssemblyPath);
            Assert.AreEqual("V19", v19.VersionLabel);
        }

        [TestMethod]
        public void HmiUnifiedTypesComeFromTheSatelliteFromV21AndFromTheEntryAssemblyBefore()
        {
            Assert.IsTrue(TiaOpennessInstallPaths.TryGetInstallation(21, Root, Files.Contains, out var v21));
            Assert.IsTrue(TiaOpennessInstallPaths.TryGetInstallation(20, Root, Files.Contains, out var v20));

            Assert.AreEqual(V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.WinCCUnified.dll", v21.HmiUnifiedAssemblyPath);
            Assert.AreEqual(v20.EntryAssemblyPath, v20.HmiUnifiedAssemblyPath);
        }

        [TestMethod]
        public void MissingVersionIsNotResolved()
        {
            Assert.IsFalse(TiaOpennessInstallPaths.TryGetInstallation(22, Root, Files.Contains, out var installation));
            Assert.IsNull(installation);
            Assert.IsFalse(TiaOpennessInstallPaths.TryGetInstallation(18, Root, Files.Contains, out _),
                "V18 has no own installation; the V18 API folder inside Portal V19 must not count.");
        }

        [TestMethod]
        public void CompanionAssembliesStayInsideTheVersionFolder()
        {
            Assert.IsTrue(TiaOpennessInstallPaths.TryGetInstallation(21, Root, Files.Contains, out var v21));

            Assert.AreEqual(V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.Step7.dll",
                v21.GetCompanionAssemblyPath("Siemens.Engineering.Step7.dll"));
            Assert.ThrowsException<ArgumentException>(() => v21.GetCompanionAssemblyPath(@"..\..\V20\Siemens.Engineering.dll"));
        }

        [TestMethod]
        public void EntryAssemblyPathRevealsVersionAndInstallRoot()
        {
            var v21 = TiaOpennessInstallPaths.CreateFromEntryAssemblyPath(V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.Base.dll");
            var v19 = TiaOpennessInstallPaths.CreateFromEntryAssemblyPath(V19Root + @"\PublicAPI\V19\Siemens.Engineering.dll");

            Assert.AreEqual(21, v21.MajorVersion);
            Assert.AreEqual(V21Root, v21.InstallRoot);
            Assert.AreEqual(19, v19.MajorVersion);
            Assert.AreEqual(V19Root, v19.InstallRoot);
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessInstallPaths.CreateFromEntryAssemblyPath(@"C:\Temp\Siemens.Engineering.dll"));
        }

        [TestMethod]
        public void SecondOpennessVersionInOneProcessIsRefused()
        {
            var first = TiaOpennessInstallPaths.RegisterLoadedEntryAssembly(V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.Base.dll");
            var again = TiaOpennessInstallPaths.RegisterLoadedEntryAssembly(V21Root + @"\PublicAPI\V21\net48\Siemens.Engineering.Base.dll");

            Assert.AreSame(first, again);
            Assert.AreEqual("V21", TiaOpennessInstallPaths.LoadedInstallation.VersionLabel);
            var ex = Assert.ThrowsException<InvalidOperationException>(
                () => TiaOpennessInstallPaths.RegisterLoadedEntryAssembly(V19Root + @"\PublicAPI\V19\Siemens.Engineering.dll"));
            StringAssert.Contains(ex.Message, "separate process");
            Assert.AreEqual("V21", TiaOpennessInstallPaths.LoadedInstallation.VersionLabel);
        }

        [TestMethod]
        public void UnifiedLookupFollowsTheLoadedVersion()
        {
            var loadedLegacy = TiaOpennessInstallPaths.RegisterLoadedEntryAssembly(V20Root + @"\PublicAPI\V20\Siemens.Engineering.dll");

            Assert.AreEqual(V20Root + @"\PublicAPI\V20", TiaOpennessInstallPaths.TryGetOpennessNet48Directory(),
                "B2: satellites of the loaded V20 must not come from a newer installed version.");
            Assert.AreEqual(loadedLegacy.EntryAssemblyPath, loadedLegacy.HmiUnifiedAssemblyPath);
        }

        [DataTestMethod]
        [DataRow("21", 21)]
        [DataRow("V20", 20)]
        [DataRow(" v19 ", 19)]
        public void ConfiguredVersionIsParsed(string value, int expected)
        {
            Assert.IsTrue(TiaOpennessInstallPaths.TryParseMajorVersion(value, out var major, out var problem));
            Assert.AreEqual(expected, major);
            Assert.IsNull(problem);
        }

        [DataTestMethod]
        [DataRow("21.0")]
        [DataRow("V5")]
        [DataRow("latest")]
        public void InvalidConfiguredVersionReportsAProblem(string value)
        {
            Assert.IsFalse(TiaOpennessInstallPaths.TryParseMajorVersion(value, out _, out var problem));
            StringAssert.Contains(problem, TiaOpennessInstallPaths.TiaVersionEnvironmentVariable);
        }

        [TestMethod]
        public void UnsetConfiguredVersionIsNoProblem()
        {
            Assert.IsFalse(TiaOpennessInstallPaths.TryParseMajorVersion("  ", out _, out var problem));
            Assert.IsNull(problem);
        }

        /// <summary>
        /// <c>Dispose</c> on a <c>TiaPortalProcess</c> from <c>GetProcesses</c> ends a TIA instance
        /// the process started, and makes any other instance unreachable through Openness. Code that enumerates
        /// processes must therefore never dispose them.
        /// </summary>
        [TestMethod]
        public void ProcessEnumerationNeverDisposesTiaPortalProcessObjects()
        {
            var bridgeDir = Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Bridge");
            var disposeOnProcess = new Regex(@"\bprocess\w*\b[^;\n]*\bDispose\b|""Dispose""", RegexOptions.IgnoreCase);
            var offenders = new List<string>();
            foreach (var file in Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                if (text.IndexOf("\"GetProcesses\"", StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                foreach (Match match in disposeOnProcess.Matches(text))
                {
                    offenders.Add(Path.GetFileName(file) + ": " + match.Value.Trim());
                }
            }

            Assert.AreEqual(0, offenders.Count, string.Join(Environment.NewLine, offenders));
        }
    }
}
