// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaMcpPathGuardTests
    {
        private const string DataInfoXmlNs =
            "http://www.siemens.com/2007/07/Automation/CommonServices/DataInfoValueData";

        [TestMethod]
        public void EnsureFileExists_ReturnsFullPathWhenFileExists()
        {
            var filePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".al21");
            File.WriteAllText(filePath, "test");
            try
            {
                var full = TiaMcpPathGuard.EnsureFileExists(filePath, "global library");
                Assert.AreEqual(Path.GetFullPath(filePath), full);
            }
            finally
            {
                File.Delete(filePath);
            }
        }

        [TestMethod]
        public void EnsureFileExists_ThrowsWhenFileMissing()
        {
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".al21");
            var ex = Assert.ThrowsException<FileNotFoundException>(() =>
                TiaMcpPathGuard.EnsureFileExists(missing, "global library"));
            StringAssert.Contains(ex.Message, "Global library file not found");
            StringAssert.Contains(ex.Message, "before calling Openness");
        }

        [TestMethod]
        public void EnsureFileExists_IncludesDidYouMeanHintWhenLibrariesSegmentIsWrong()
        {
            var root = Path.Combine(Path.GetTempPath(), "TiaMcpPathGuardTests_" + Guid.NewGuid());
            var correctFolder = Path.Combine(root, "McpLibrary");
            var correctFile = Path.Combine(correctFolder, "McpLibrary.al21");
            var wrongFile = Path.Combine(root, "Libraries", "McpLibrary", "McpLibrary.al21");

            Directory.CreateDirectory(correctFolder);
            File.WriteAllText(correctFile, "test");
            try
            {
                var ex = Assert.ThrowsException<FileNotFoundException>(() =>
                    TiaMcpPathGuard.EnsureFileExists(wrongFile, "global library"));
                StringAssert.Contains(ex.Message, "Did you mean:");
                StringAssert.Contains(ex.Message, correctFile);
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        }

        [TestMethod]
        public void EnsureOpenKeyFileExistsIfPathLike_ThrowsForMissingLibraryPath()
        {
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".al21");
            Assert.ThrowsException<FileNotFoundException>(() =>
                TiaMcpPathGuard.EnsureOpenKeyFileExistsIfPathLike(missing, "global library"));
        }

        [TestMethod]
        public void EnsureOpenKeyFileExistsIfPathLike_IgnoresNonFileKeys()
        {
            TiaMcpPathGuard.EnsureOpenKeyFileExistsIfPathLike("McpLibrary", "global library");
            TiaMcpPathGuard.EnsureOpenKeyFileExistsIfPathLike("0", "global library");
        }

        [TestMethod]
        public void LooksLikeTiaLibraryFile_MatchesAlExtension()
        {
            Assert.IsTrue(TiaMcpPathGuard.LooksLikeTiaLibraryFile(@"C:\Libs\McpLibrary.al21"));
            Assert.IsFalse(TiaMcpPathGuard.LooksLikeTiaLibraryFile(@"C:\Libs\McpLibrary.zal21"));
        }

        [TestMethod]
        public void LooksLikeTiaProjectFile_MatchesApExtension()
        {
            Assert.IsTrue(TiaMcpPathGuard.LooksLikeTiaProjectFile(@"C:\Projects\MyTestProject.ap21"));
            Assert.IsFalse(TiaMcpPathGuard.LooksLikeTiaProjectFile(@"C:\Projects\MyTestProject.zap21"));
        }

        [TestMethod]
        public void GetExpectedRetrievedFilePath_Library_ReturnsFolderAndRootFile()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpPathGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var expected = TiaMcpArchiveRetrieveGuard.GetExpectedRetrievedFilePath(
                    targetDirectory,
                    archivePath,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual(
                    Path.Combine(targetDirectory, "McpLibrary", "McpLibrary.al21"),
                    expected);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void EnsureRetrievedFileExists_ThrowsWhenExpectedFileMissing()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpPathGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var ex = Assert.ThrowsException<InvalidOperationException>(() =>
                    TiaMcpArchiveRetrieveGuard.EnsureRetrievedFileExists(
                        targetDirectory,
                        archivePath,
                        TiaArchiveObjectKind.Library,
                        useNativePath: true));
                StringAssert.Contains(ex.Message, "expected file was not found");
                StringAssert.Contains(ex.Message, "expectedFilePath");
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        private static string LibraryXml(string name)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<Data Type=\"Library\" Name=\"" + name + "\" xmlns=\"" + DataInfoXmlNs + "\" />";
        }

        private static string CreateArchive(string entryPath, string content)
        {
            var archivePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
            using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                var zipEntry = zip.CreateEntry(entryPath.Replace('\\', '/'));
                using (var writer = new StreamWriter(zipEntry.Open()))
                {
                    writer.Write(content);
                }
            }

            return archivePath;
        }
    }
}
