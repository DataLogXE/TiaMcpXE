// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Library helpers that run without TIA: archive names per LibraryArchivationMode (V21 manual: only the Compressed modes
    /// write a .zal* zip), strict enum parsing for openMode / archivationMode, CompareTo property differences and the
    /// harmonizeMode guard.
    /// </summary>
    [TestClass]
    public sealed class GlobalLibraryArchiveAndCompareTests
    {
        private const string LibraryPath = @"C:\Libs\MyLib\MyLib.al21";

        [TestMethod]
        public void CompressedModesAppendZalSuffix()
        {
            Assert.AreEqual("MyLib.zal21", TiaMcpGlobalLibraryArchiveName.NormalizeForArchiveOutput("MyLib", LibraryPath, "Compressed"));
            Assert.AreEqual("MyLib.zal21", TiaMcpGlobalLibraryArchiveName.NormalizeForArchiveOutput("MyLib", LibraryPath, "DiscardRestorableDataAndCompressed"));
        }

        [TestMethod]
        public void UncompressedModesKeepNameAndDropZalSuffix()
        {
            Assert.AreEqual("MyLib", TiaMcpGlobalLibraryArchiveName.NormalizeForArchiveOutput("MyLib", LibraryPath, "None"));
            Assert.AreEqual("MyLib", TiaMcpGlobalLibraryArchiveName.NormalizeForArchiveOutput("MyLib.zal21", LibraryPath, "DiscardRestorableData"));
            Assert.IsFalse(TiaMcpGlobalLibraryArchiveName.IsCompressedArchivationMode("None"));
            Assert.IsTrue(TiaMcpGlobalLibraryArchiveName.IsCompressedArchivationMode("Compressed"));
        }

        [TestMethod]
        public void StrictEnumParsingRejectsUnknownNames()
        {
            Assert.AreEqual(FileShare.Read, TiaOpennessGlobalLibraryOperations.ParseEnumNameStrict(typeof(FileShare), "read", "openMode"));
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessGlobalLibraryOperations.ParseEnumNameStrict(typeof(FileShare), "ReadMode", "openMode"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Hint, "ReadWrite");
            Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessGlobalLibraryOperations.ParseEnumNameStrict(typeof(FileShare), "1", "openMode"));
        }

        public enum FakeDetailStatus
        {
            ObjectsDifferent,
            ObjectsIdentical
        }

        public sealed class FakeDetail
        {
            public string Description { get; set; }

            public FakeDetailStatus DetailCompareStatus { get; set; }

            public object LeftValue { get; set; }

            public object RightValue { get; set; }
        }

        public sealed class FakeDetailedCompareResult
        {
            public List<FakeDetail> Properties { get; } = new List<FakeDetail>();
        }

        public sealed class FakeLibraryType
        {
            public FakeDetailedCompareResult Result { get; set; }

            public FakeDetailedCompareResult CompareTo(FakeLibraryType other)
            {
                return Result ?? throw new InvalidOperationException("not comparable");
            }
        }

        [TestMethod]
        public void PropertyDifferencesComeFromCompareTo()
        {
            var details = new FakeDetailedCompareResult();
            details.Properties.Add(new FakeDetail { Description = "Author", DetailCompareStatus = FakeDetailStatus.ObjectsDifferent, LeftValue = "A", RightValue = "B" });
            details.Properties.Add(new FakeDetail { Description = "Name", DetailCompareStatus = FakeDetailStatus.ObjectsIdentical, LeftValue = "X", RightValue = "X" });
            var differences = TiaOpennessLibraryCompareOperations.ReadPropertyDifferences(
                new FakeLibraryType { Result = details }, new FakeLibraryType(), out var error);

            Assert.IsNull(error);
            Assert.AreEqual(1, differences.Length);
            StringAssert.Contains(differences[0].ToString(), "Author");
        }

        [TestMethod]
        public void PropertyDifferencesReportCompareToFailure()
        {
            var differences = TiaOpennessLibraryCompareOperations.ReadPropertyDifferences(new FakeLibraryType(), new FakeLibraryType(), out var error);

            Assert.IsNull(differences);
            Assert.AreEqual("not comparable", error);
        }

        [TestMethod]
        public void PropertyDifferencesAreNullForObjectsWithoutCompareTo()
        {
            Assert.IsNull(TiaOpennessLibraryCompareOperations.ReadPropertyDifferences("folder", "folder", out var error));
            Assert.IsNull(error);
        }

        [Flags]
        public enum FakeHarmonizeProjectOptions
        {
            None = 0,
            HarmonizeNames = 1,
            HarmonizePaths = 2
        }

        public sealed class FakeLibrary
        {
            public void HarmonizeProject(IEnumerable<string> selection, IEnumerable<object> scopes, FakeHarmonizeProjectOptions options)
            {
                throw new AssertFailedException("must not be called");
            }
        }

        [TestMethod]
        public void UnknownHarmonizeModeIsRejectedBeforeTiaIsTouched()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectLibraryOperations.HarmonizeILibraryWithSelection(
                    null, typeof(object), null, new FakeLibrary(), "Everything", new object[] { "T1" }));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessProjectLibraryOperations.HarmonizeILibraryWithSelection(
                    null, typeof(object), null, new FakeLibrary(), "None", new object[] { "T1" }));
        }
    }
}
