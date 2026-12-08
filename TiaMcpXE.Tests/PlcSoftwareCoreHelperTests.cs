// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Export/import option parsing, attribute order and cross-reference counting of TiaPlcSoftware without TIA Portal.</summary>
    [TestClass]
    public sealed class PlcSoftwareCoreHelperTests
    {
        /// <summary>Same members and values as Siemens.Engineering.ExportOptions (V21).</summary>
        [Flags]
        private enum FakeExportOptions
        {
            None = 0,
            WithDefaults = 1,
            WithReadOnly = 2
        }

        /// <summary>Same members and values as Siemens.Engineering.ImportOptions (V21).</summary>
        [Flags]
        private enum FakeImportOptions
        {
            None = 0,
            Override = 1,
            SkipInactiveCultures = 2,
            ActivateInactiveCultures = 4
        }

        private enum FakeSingleChoice
        {
            First,
            Second
        }

        [TestMethod]
        public void BlankOptionsSelectTheDefault()
        {
            Assert.AreEqual(FakeExportOptions.WithDefaults, TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeExportOptions), null, "exportMode", "WithDefaults"));
            Assert.AreEqual(FakeImportOptions.Override, TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeImportOptions), "  ", "importMode", "Override"));
        }

        [TestMethod]
        public void OptionNamesParseCaseInsensitiveAndCombineFlags()
        {
            Assert.AreEqual(FakeImportOptions.None, TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeImportOptions), "none", "importMode", "Override"));
            Assert.AreEqual(
                FakeImportOptions.Override | FakeImportOptions.SkipInactiveCultures,
                TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeImportOptions), "Override | skipInactiveCultures", "importMode", "Override"));
            Assert.AreEqual(
                FakeExportOptions.WithDefaults | FakeExportOptions.WithReadOnly,
                TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeExportOptions), "WithDefaults, WithReadOnly", "exportMode", "WithDefaults"));
        }

        [TestMethod]
        public void WithDefaultsAndReadOnlyIsBothExportFlags()
        {
            Assert.AreEqual(
                FakeExportOptions.WithDefaults | FakeExportOptions.WithReadOnly,
                TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeExportOptions), "WithDefaultsAndReadOnly", "exportMode", "WithDefaults"));
        }

        [TestMethod]
        public void UnknownOptionIsAnArgumentErrorListingTheValidNames()
        {
            var ex = Assert.ThrowsException<ArgumentException>(
                () => TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeImportOptions), "Skip", "importMode", "Override"));
            StringAssert.Contains(ex.Message, "importMode");
            StringAssert.Contains(ex.Message, "unknown: Skip");
            StringAssert.Contains(ex.Message, "None, Override, SkipInactiveCultures, ActivateInactiveCultures");
        }

        [TestMethod]
        public void NumbersAndSeveralNamesOfANonFlagsEnumAreRejected()
        {
            Assert.ThrowsException<ArgumentException>(
                () => TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeImportOptions), "1", "importMode", "Override"));
            Assert.ThrowsException<ArgumentException>(
                () => TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeSingleChoice), "First, Second", "mode", "First"));
            Assert.ThrowsException<ArgumentException>(
                () => TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(typeof(FakeImportOptions), ",", "importMode", "Override"));
        }

        [TestMethod]
        public void AutoNumberIsAppliedBeforeNumber()
        {
            CollectionAssert.AreEqual(
                new[] { "HeaderAuthor", "AutoNumber", "Number", "MemoryLayout" },
                TiaOpennessPlcSoftwareOperations.OrderAttributeNames(new[] { "HeaderAuthor", "Number", "MemoryLayout", "AutoNumber" }));
            CollectionAssert.AreEqual(
                new[] { "AutoNumber", "Number" },
                TiaOpennessPlcSoftwareOperations.OrderAttributeNames(new[] { "AutoNumber", "Number" }));
            CollectionAssert.AreEqual(
                new[] { "Number", "HeaderVersion" },
                TiaOpennessPlcSoftwareOperations.OrderAttributeNames(new[] { "Number", "HeaderVersion" }));
        }

        [TestMethod]
        public void UsesCountsOnlyReferenceTypeUses()
        {
            var source = new Dictionary<string, object>
            {
                ["references"] = new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["locations"] = new List<object>
                        {
                            new Dictionary<string, object> { ["referenceType"] = "UsedBy" },
                            new Dictionary<string, object> { ["referenceType"] = "Uses" },
                            new Dictionary<string, object> { ["referenceType"] = "TypeInstance" },
                            new Dictionary<string, object> { ["referenceType"] = "OverlapsWith" },
                            new Dictionary<string, object> { ["referenceType"] = "OverlapsWith" },
                            new Dictionary<string, object>()
                        }
                    }
                }
            };

            var usedBy = 0;
            var uses = 0;
            var other = new SortedDictionary<string, int>(StringComparer.Ordinal);
            TiaOpennessPlcSoftwareOperations.CountLocations(source, ref usedBy, ref uses, other);
            Assert.AreEqual(1, usedBy);
            Assert.AreEqual(1, uses);
            Assert.AreEqual(2, other["OverlapsWith"]);
            Assert.AreEqual(1, other["TypeInstance"]);
            Assert.AreEqual(1, other["Unknown"]);
        }
    }
}
