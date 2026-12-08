// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Files of a newer TIA Portal version are refused before TIA is called.</summary>
    [TestClass]
    public sealed class TiaFileVersionGuardTests
    {
        private string _dir;

        [TestInitialize]
        public void Init()
        {
            _dir = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "guard-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            Directory.Delete(_dir, true);
        }

        [TestMethod]
        public void VersionComesFromTheExtensionOrTheSimaticMlEngineeringElement()
        {
            Assert.AreEqual(21, TiaFileVersionGuard.VersionOf(@"C:\p\Plant.ap21"));
            Assert.AreEqual(20, TiaFileVersionGuard.VersionOf(@"C:\p\Plant.zap20"));
            Assert.AreEqual(19, TiaFileVersionGuard.VersionOf(@"C:\l\Lib.al19"));
            Assert.AreEqual(21, TiaFileVersionGuard.VersionOf(@"C:\l\Lib.ZAL21"));
            Assert.AreEqual(21, TiaFileVersionGuard.VersionOf(SimaticMl("FB1.xml", "V21")));
            Assert.AreEqual(19, TiaFileVersionGuard.VersionOf(SimaticMl("FB2.xml", "V19")));
            Assert.IsNull(TiaFileVersionGuard.VersionOf(Write("plain.xml", "<Root><Item/></Root>")));
            Assert.IsNull(TiaFileVersionGuard.VersionOf(Write("source.scl", "FUNCTION_BLOCK FB1")));
            Assert.IsNull(TiaFileVersionGuard.VersionOf(Path.Combine(_dir, "missing.xml")));
        }

        [TestMethod]
        public void NewerExportIsRefusedWithBothVersionsAndTheWayOut()
        {
            var file = SimaticMl("FB_Pump.xml", "V21");

            var error = Assert.ThrowsException<TiaMcpException>(() =>
                TiaFileVersionGuard.ThrowIfNewer("tia.project.plc.block.import", Args("sourcePath", file), 20));

            Assert.AreEqual(McpErrorCodes.NotSupportedInVersion, error.Code);
            StringAssert.Contains(error.Message, "written by TIA Portal V21");
            StringAssert.Contains(error.Message, "runs TIA Portal V20");
            StringAssert.Contains(error.Hint, "TiaInstance(acquire) with version V21");
        }

        [TestMethod]
        public void SameOrOlderVersionAndUnknownFilesPass()
        {
            TiaFileVersionGuard.ThrowIfNewer("tia.project.plc.block.import", Args("sourcePath", SimaticMl("a.xml", "V20")), 20);
            TiaFileVersionGuard.ThrowIfNewer("tia.project.plc.block.import", Args("sourcePath", SimaticMl("b.xml", "V19")), 21);
            TiaFileVersionGuard.ThrowIfNewer("tia.project.plc.block.import", Args("sourcePath", Write("c.xml", "<Root/>")), 19);
            TiaFileVersionGuard.ThrowIfNewer("tia.project.retrieve", Args("archivePath", @"C:\a\Plant.zap19"), 20);
        }

        [TestMethod]
        public void ProjectsLibrariesAndArchivesOfNewerVersionsAreRefused()
        {
            Assert.ThrowsException<TiaMcpException>(() => TiaFileVersionGuard.ThrowIfNewer("tia.project.open", Args("path", @"C:\p\Plant.ap21"), 20));
            Assert.ThrowsException<TiaMcpException>(() => TiaFileVersionGuard.ThrowIfNewer("tia.project.retrieve", Args("archivePath", @"C:\p\Plant.zap21"), 19));
            Assert.ThrowsException<TiaMcpException>(() => TiaFileVersionGuard.ThrowIfNewer("tia.library.open", Args("path", @"C:\l\Lib.al20"), 19));
            Assert.ThrowsException<TiaMcpException>(() => TiaFileVersionGuard.ThrowIfNewer("tia.library.retrieve", Args("archivePath", @"C:\l\Lib.zal21"), 20));
        }

        [TestMethod]
        public void PathIsTheTargetProjectEverywhereButOpen()
        {
            // For an import, path names the open project the import goes into, not a file to read.
            TiaFileVersionGuard.ThrowIfNewer("tia.project.plc.block.import", Args("path", @"C:\p\Plant.ap21"), 20);
        }

        [TestMethod]
        public void FoldersAreCheckedFileByFileOrByTheNamedFile()
        {
            var folder = Path.Combine(_dir, "export");
            Directory.CreateDirectory(folder);
            File.Copy(SimaticMl("old.xml", "V19"), Path.Combine(folder, "old.xml"));
            File.Copy(SimaticMl("new.xml", "V21"), Path.Combine(folder, "new.xml"));

            var error = Assert.ThrowsException<TiaMcpException>(() =>
                TiaFileVersionGuard.ThrowIfNewer("tia.project.hmi_unified.screen.import_xml", Args("importDir", folder), 20));
            StringAssert.Contains(error.Message, "new.xml");

            TiaFileVersionGuard.ThrowIfNewer(
                "tia.project.hmi_unified.screen.import_xml",
                new StringLookupArgs(new Dictionary<string, string> { ["importDir"] = folder, ["fileName"] = "old.xml" }),
                20);
        }

        [TestMethod]
        public void OperationsThatReadNoFilesAreNotChecked()
        {
            TiaFileVersionGuard.ThrowIfNewer("tia.project.plc.block.export", Args("sourcePath", SimaticMl("x.xml", "V21")), 19);
            TiaFileVersionGuard.ThrowIfNewer("tia.project.list", Args("sourcePath", SimaticMl("y.xml", "V21")), 19);
        }

        private string SimaticMl(string name, string version)
        {
            return Write(name, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Document>\r\n  <Engineering version=\"" + version
                               + "\" />\r\n  <SW.Blocks.FB ID=\"0\" />\r\n</Document>");
        }

        private string Write(string name, string text)
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllText(path, text);
            return path;
        }

        private static StringLookupArgs Args(string key, string value)
        {
            return new StringLookupArgs(new Dictionary<string, string> { [key] = value });
        }
    }
}
