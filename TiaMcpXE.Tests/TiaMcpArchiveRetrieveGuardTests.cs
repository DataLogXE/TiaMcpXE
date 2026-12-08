// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaMcpArchiveRetrieveGuardTests
    {
        private const string DataInfoXmlNs =
            "http://www.siemens.com/2007/07/Automation/CommonServices/DataInfoValueData";

        [TestMethod]
        public void ReadArchiveObjectName_Project_ReturnsNameFromXml()
        {
            var archivePath = CreateArchive(
                "SampleProject/SampleProject.ap21",
                ProjectXml("MyMotorProject"));

            try
            {
                var name = TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                    archivePath,
                    TiaArchiveObjectKind.Project);
                Assert.AreEqual("MyMotorProject", name);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ReadArchiveObjectName_Library_ReturnsNameFromXml()
        {
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var name = TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                    archivePath,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual("McpLibrary", name);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ReadArchiveObjectName_PicksShallowestMatchingEntry()
        {
            var archivePath = CreateArchive(
                new[]
                {
                    Tuple.Create("deep/nested/Other.ap21", ProjectXml("DeepProject")),
                    Tuple.Create("Shallow/Shallow.ap21", ProjectXml("ShallowProject"))
                });

            try
            {
                var name = TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                    archivePath,
                    TiaArchiveObjectKind.Project);
                Assert.AreEqual("ShallowProject", name);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void EnsureNativeRetrieveTargetAvailable_ThrowsWhenFileExists()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var existingFile = Path.Combine(targetDirectory, "McpLibrary", "McpLibrary.al21");
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            Directory.CreateDirectory(Path.GetDirectoryName(existingFile));
            File.WriteAllText(existingFile, "existing");
            try
            {
                var ex = Assert.ThrowsException<InvalidOperationException>(() =>
                    TiaMcpArchiveRetrieveGuard.EnsureNativeRetrieveTargetAvailable(
                        targetDirectory,
                        archivePath,
                        TiaArchiveObjectKind.Library));
                StringAssert.Contains(ex.Message, "file already exists");
                StringAssert.Contains(ex.Message, existingFile);
            }
            finally
            {
                if (Directory.Exists(targetDirectory))
                {
                    Directory.Delete(targetDirectory, recursive: true);
                }

                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void EnsureNativeRetrieveTargetAvailable_PassesWhenFolderMissing()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            try
            {
                TiaMcpArchiveRetrieveGuard.EnsureNativeRetrieveTargetAvailable(
                    targetDirectory,
                    archivePath,
                    TiaArchiveObjectKind.Library);
            }
            finally
            {
                if (Directory.Exists(targetDirectory))
                {
                    Directory.Delete(targetDirectory);
                }

                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ReadArchiveObjectName_ThrowsWhenNoMatchingEntry()
        {
            var archivePath = CreateArchive(
                "readme.txt",
                "not an archive root");

            try
            {
                Assert.ThrowsException<InvalidOperationException>(() =>
                    TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                        archivePath,
                        TiaArchiveObjectKind.Project));
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ReadArchiveRootFileName_Library_ReturnsArchiveEntryFileName()
        {
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var fileName = TiaMcpArchiveRetrieveGuard.ReadArchiveRootFileName(
                    archivePath,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual("McpLibrary.al21", fileName);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void GetExpectedRetrievedFolder_Library_ReturnsTargetPlusObjectName()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                "McpLibrary/McpLibrary.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var folder = TiaMcpArchiveRetrieveGuard.GetExpectedRetrievedFolder(
                    targetDirectory,
                    archivePath,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual(Path.Combine(targetDirectory, "McpLibrary"), folder);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void GetExpectedNativeRetrievedFilePath_Library_FlatArchiveLayout_ReturnsXmlNameFolder()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                "McpLibrary_20260731_1424.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var expected = TiaMcpArchiveRetrieveGuard.GetExpectedNativeRetrievedFilePath(
                    targetDirectory,
                    archivePath,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual(Path.Combine(targetDirectory, "McpLibrary", "McpLibrary.al21"), expected);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ExtractArchiveToDirectory_CreatesExpectedLibraryFile()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                new[]
                {
                    Tuple.Create("McpLibrary/McpLibrary.al21", LibraryXml("McpLibrary")),
                    Tuple.Create("McpLibrary/LibraryInfo.txt", "info")
                });

            try
            {
                var expected = TiaMcpArchiveRetrieveGuard.ExtractArchiveToDirectory(
                    archivePath,
                    targetDirectory,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual(Path.Combine(targetDirectory, "McpLibrary", "McpLibrary.al21"), expected);
                Assert.IsTrue(File.Exists(expected));
                Assert.IsTrue(File.Exists(Path.Combine(targetDirectory, "McpLibrary", "LibraryInfo.txt")));
            }
            finally
            {
                if (Directory.Exists(targetDirectory))
                {
                    Directory.Delete(targetDirectory, recursive: true);
                }

                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ExtractArchiveToDirectory_FlatLibraryLayout_CreatesExpectedLibraryFile()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                new[]
                {
                    Tuple.Create("McpLibrary_20260731_1424.al21", LibraryXml("McpLibrary")),
                    Tuple.Create("LibraryInfo.txt", "info")
                });

            try
            {
                var expected = TiaMcpArchiveRetrieveGuard.ExtractArchiveToDirectory(
                    archivePath,
                    targetDirectory,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual(Path.Combine(targetDirectory, "McpLibrary_20260731_1424.al21"), expected);
                Assert.IsTrue(File.Exists(expected));
                Assert.IsTrue(File.Exists(Path.Combine(targetDirectory, "LibraryInfo.txt")));
            }
            finally
            {
                if (Directory.Exists(targetDirectory))
                {
                    Directory.Delete(targetDirectory, recursive: true);
                }

                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void GetExpectedRetrievedFilePath_FlatLibraryLayout_ReturnsZipEntryPath()
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "TiaMcpArchiveRetrieveGuardTests_" + Guid.NewGuid());
            var archivePath = CreateArchive(
                "McpLibrary_20260731_1424.al21",
                LibraryXml("McpLibrary"));

            try
            {
                var expected = TiaMcpArchiveRetrieveGuard.GetExpectedRetrievedFilePath(
                    targetDirectory,
                    archivePath,
                    TiaArchiveObjectKind.Library);
                Assert.AreEqual(Path.Combine(targetDirectory, "McpLibrary_20260731_1424.al21"), expected);
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ReadArchiveObjectName_ThrowsWhenNameMissing()
        {
            var archivePath = CreateArchive(
                "Broken/Broken.ap21",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><Data Type=\"Project\" xmlns=\"" + DataInfoXmlNs + "\" />");

            try
            {
                Assert.ThrowsException<InvalidOperationException>(() =>
                    TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                        archivePath,
                        TiaArchiveObjectKind.Project));
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        [TestMethod]
        public void ReadArchiveObjectName_ThrowsWhenTypeMismatch()
        {
            var archivePath = CreateArchive(
                "Wrong/W.ap21",
                LibraryXml("WrongType"));

            try
            {
                Assert.ThrowsException<InvalidOperationException>(() =>
                    TiaMcpArchiveRetrieveGuard.ReadArchiveObjectName(
                        archivePath,
                        TiaArchiveObjectKind.Project));
            }
            finally
            {
                File.Delete(archivePath);
            }
        }

        private static string ProjectXml(string name)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<Data Type=\"Project\" Name=\"" + name + "\" xmlns=\"" + DataInfoXmlNs + "\" />";
        }

        private static string LibraryXml(string name)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<Data Type=\"Library\" Name=\"" + name + "\" xmlns=\"" + DataInfoXmlNs + "\" />";
        }

        private static string CreateArchive(string entryPath, string content)
        {
            return CreateArchive(new[] { Tuple.Create(entryPath, content) });
        }

        private static string CreateArchive(Tuple<string, string>[] entries)
        {
            var archivePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
            using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                foreach (var entry in entries)
                {
                    var zipEntry = zip.CreateEntry(entry.Item1.Replace('\\', '/'));
                    using (var writer = new StreamWriter(zipEntry.Open()))
                    {
                        writer.Write(entry.Item2);
                    }
                }
            }

            return archivePath;
        }
    }

    [TestClass]
    public sealed class ArchiveNamingConsistencyTests
    {
        [TestMethod]
        public void TiaProjectAndTiaLibrary_HaveArchiveAndRetrieveOperations()
        {
            foreach (var toolName in new[] { "TiaProject", "TiaLibrary" })
            {
                var ops = McpToolRegistry.Tools
                    .Single(t => string.Equals(t.Name, toolName, StringComparison.Ordinal))
                    .Operations
                    .Select(o => o.Operation)
                    .ToArray();
                CollectionAssert.Contains(ops, "archive");
                CollectionAssert.Contains(ops, "retrieve");
                Assert.IsFalse(ops.Contains("unarchive"));
            }
        }

        [TestMethod]
        public void ProjectRetrieveOperation_UsesRetrieveBridgeMethod()
        {
            var retrieve = McpToolRegistry.Tools
                .Single(t => string.Equals(t.Name, "TiaProject", StringComparison.Ordinal))
                .Operations
                .Single(o => string.Equals(o.Operation, "retrieve", StringComparison.Ordinal));
            Assert.AreEqual("tia.project.retrieve", retrieve.BridgeMethod);
        }
    }
}
