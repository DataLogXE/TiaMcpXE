// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// The Openness API folder of one installed TIA Portal major version. Every Openness assembly of a process must come
    /// from <see cref="OpennessDirectory"/> of a single installation: .NET Framework cannot unload assemblies, and mixing
    /// versions in one process breaks type identity.
    /// </summary>
    /// <remarks>
    /// Two layouts exist on disk (verified against the installed V19, V20 and V21):
    /// V21 and later ship <c>PublicAPI\V{nn}\net48\Siemens.Engineering.Base.dll</c> plus satellite assemblies such as
    /// <c>Siemens.Engineering.Step7.dll</c> and <c>Siemens.Engineering.WinCCUnified.dll</c>; V19 and V20 ship one
    /// <c>PublicAPI\V{nn}\Siemens.Engineering.dll</c> that also contains the <c>Siemens.Engineering.HmiUnified</c> types.
    /// </remarks>
    public sealed class TiaOpennessInstallation
    {
        internal const string WinCCUnifiedAssemblyFileName = "Siemens.Engineering.WinCCUnified.dll";

        public TiaOpennessInstallation(int majorVersion, string installRoot, string entryAssemblyPath)
        {
            if (string.IsNullOrWhiteSpace(entryAssemblyPath))
            {
                throw new ArgumentException("The Openness entry assembly path is required.", nameof(entryAssemblyPath));
            }

            MajorVersion = majorVersion;
            InstallRoot = installRoot;
            EntryAssemblyPath = entryAssemblyPath;
            OpennessDirectory = Path.GetDirectoryName(entryAssemblyPath);
            IsNet48Layout = string.Equals(Path.GetFileName(OpennessDirectory), "net48", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>TIA Portal major version, e.g. 21.</summary>
        public int MajorVersion { get; }

        /// <summary>Version label as TIA and SimaticML write it, e.g. <c>V21</c>.</summary>
        public string VersionLabel => "V" + MajorVersion;

        /// <summary>TIA Portal installation folder from the registry, e.g. <c>C:\Program Files\Siemens\Automation\Portal V21</c>.</summary>
        public string InstallRoot { get; }

        /// <summary>Folder holding the entry assembly; the only folder Openness assemblies of this version are loaded from.</summary>
        public string OpennessDirectory { get; }

        /// <summary><c>Siemens.Engineering.Base.dll</c> (V21+) or <c>Siemens.Engineering.dll</c> (up to V20).</summary>
        public string EntryAssemblyPath { get; }

        /// <summary>True for the V21+ layout with a <c>net48</c> folder and satellite assemblies.</summary>
        public bool IsNet48Layout { get; }

        /// <summary>
        /// Assembly that holds the <c>Siemens.Engineering.HmiUnified</c> types: the separate WinCC Unified assembly in the
        /// net48 layout, the entry assembly in the older single-assembly layout.
        /// </summary>
        public string HmiUnifiedAssemblyPath => IsNet48Layout
            ? Path.Combine(OpennessDirectory, WinCCUnifiedAssemblyFileName)
            : EntryAssemblyPath;

        /// <summary>Path of <paramref name="fileName"/> inside <see cref="OpennessDirectory"/> (never another version's folder).</summary>
        public string GetCompanionAssemblyPath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(new[] { '\\', '/' }) >= 0)
            {
                throw new ArgumentException("A plain assembly file name is required.", nameof(fileName));
            }

            return Path.Combine(OpennessDirectory, fileName);
        }

        public override string ToString()
        {
            return VersionLabel + " (" + EntryAssemblyPath + ")";
        }
    }
}
