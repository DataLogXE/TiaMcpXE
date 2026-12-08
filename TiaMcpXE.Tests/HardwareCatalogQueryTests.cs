// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Filter variants and ranking for TiaDevice(typeSearch) and TiaDevice(catalogSearch) over
    /// <c>HardwareCatalog.Find</c>; runs without TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class HardwareCatalogQueryTests
    {
        [TestMethod]
        public void TypeIdentifierQueryDropsPrefixAndFirmwareAndAddsSpacingVariants()
        {
            CollectionAssert.AreEqual(
                new[] { "6ES7515-2AM02-0AB0", "6ES7 515-2AM02-0AB0" },
                HardwareCatalogQuery.BuildFilterVariants("OrderNumber:6ES7515-2AM02-0AB0/V2.9").ToArray());
            CollectionAssert.AreEqual(
                new[] { "6ES7 515", "6ES7515" },
                HardwareCatalogQuery.BuildFilterVariants(" 6ES7 515 ").ToArray());
        }

        [TestMethod]
        public void TextQueriesAreKeptAsIs()
        {
            CollectionAssert.AreEqual(new[] { "Unified PC" }, HardwareCatalogQuery.BuildFilterVariants("Unified PC").ToArray());
            CollectionAssert.AreEqual(new[] { "1516" }, HardwareCatalogQuery.BuildFilterVariants("1516").ToArray());
            CollectionAssert.AreEqual(new[] { "Device.PC" }, HardwareCatalogQuery.BuildFilterVariants("System:Device.PC").ToArray());
            Assert.AreEqual(0, HardwareCatalogQuery.BuildFilterVariants("  ").Count);
        }

        [TestMethod]
        public void NameWithoutSpaceGetsTheCatalogSpelling()
        {
            // Live test: "CPU1511" found nothing, the catalog names it "CPU 1511-1 PN".
            CollectionAssert.AreEqual(new[] { "CPU1511", "CPU 1511" }, HardwareCatalogQuery.BuildFilterVariants("CPU1511").ToArray());
            CollectionAssert.AreEqual(new[] { "MTP700", "MTP 700" }, HardwareCatalogQuery.BuildFilterVariants("MTP700").ToArray());
        }

        [TestMethod]
        public void RankPutsExactArticleAndNameMatchesFirstAndRemovesDuplicates()
        {
            var rows = new[]
            {
                Row("OrderNumber:6ES7 521-1BL00-0AB0/V2.2", "DI 32x24VDC HF", "6ES7 521-1BL00-0AB0"),
                Row("OrderNumber:6ES7 515-2AM02-0AB0/V2.9", "CPU 1515-2 PN", "6ES7 515-2AM02-0AB0"),
                Row("OrderNumber:6ES7 515-2AM02-0AB0/V2.9", "CPU 1515-2 PN", "6ES7 515-2AM02-0AB0"),
                Row("OrderNumber:6ES7 515-2AM01-0AB0/V2.8", "CPU 1515-2 PN", "6ES7 515-2AM01-0AB0")
            };

            var ranked = HardwareCatalogQuery.Rank(rows, "6ES7515-2AM01-0AB0");
            Assert.AreEqual(3, ranked.Count);
            Assert.AreEqual("OrderNumber:6ES7 515-2AM01-0AB0/V2.8", ranked[0].TypeIdentifier);

            var byName = HardwareCatalogQuery.Rank(rows, "1515");
            Assert.AreEqual("CPU 1515-2 PN", byName[0].TypeName);
            Assert.AreEqual("OrderNumber:6ES7 521-1BL00-0AB0/V2.2", byName.Last().TypeIdentifier);
        }

        [TestMethod]
        public void RankPutsNewestFirmwareFirstAmongEqualMatches()
        {
            // Live finding (pump test run): the MTP700 V21.0.1 came last behind older firmware.
            var rows = new[]
            {
                Row("OrderNumber:6AV2 128-3KB06-0AX1/V18.0.0", "MTP700 Unified Comfort", "6AV2 128-3KB06-0AX1"),
                Row("OrderNumber:6AV2 128-3KB06-0AX1/V21.0.1", "MTP700 Unified Comfort", "6AV2 128-3KB06-0AX1"),
                Row("OrderNumber:6AV2 128-3KB06-0AX1/V19.0.0", "MTP700 Unified Comfort", "6AV2 128-3KB06-0AX1")
            };

            var ranked = HardwareCatalogQuery.Rank(rows, "6AV2 128-3KB06-0AX1");
            Assert.AreEqual("OrderNumber:6AV2 128-3KB06-0AX1/V21.0.1", ranked[0].TypeIdentifier);
            Assert.AreEqual("OrderNumber:6AV2 128-3KB06-0AX1/V18.0.0", ranked[2].TypeIdentifier);
            Assert.AreEqual(new System.Version(2, 9), HardwareCatalogQuery.FirmwareOf(Row("OrderNumber:x/V2.9", "n", "x")));
        }

        [TestMethod]
        public void RankMatchesFullTypeIdentifierIgnoringSpaces()
        {
            var rows = new[]
            {
                Row("OrderNumber:6ES7 515-2AM02-0AB0/V2.8", "CPU 1515-2 PN", "6ES7 515-2AM02-0AB0"),
                Row("OrderNumber:6ES7 515-2AM02-0AB0/V2.9", "CPU 1515-2 PN", "6ES7 515-2AM02-0AB0")
            };

            Assert.AreEqual(
                "OrderNumber:6ES7 515-2AM02-0AB0/V2.9",
                HardwareCatalogQuery.Rank(rows, "OrderNumber:6ES7515-2AM02-0AB0/V2.9")[0].TypeIdentifier);
        }

        [TestMethod]
        public void MissingLicenseSentenceIsExtractedFromOpennessError()
        {
            var text = "[OrderNumber:6AV2155-xxxxx-xxxx/21.0.1.0] Error when calling method 'CreateWithItem' of type "
                + "'Siemens.Engineering.HW.DeviceComposition'.\r\n\r\nNecessary license 'WinCC Unified' is missing. "
                + "[OrderNumber:6AV2155-xxxxx-xxxx/V21.0.1.0] No hardware object found with the TypeIdentifer.";
            Assert.AreEqual("Necessary license 'WinCC Unified' is missing.", TiaOpennessDeviceOperations.FindMissingLicenseMessage(text));
            Assert.IsNull(TiaOpennessDeviceOperations.FindMissingLicenseMessage("No hardware object found with the TypeIdentifer \"x\"."));
            Assert.IsNull(TiaOpennessDeviceOperations.FindMissingLicenseMessage(null));
        }

        [TestMethod]
        public void CreatableTypeIsTheNewestEntryOfAnExactArticle()
        {
            var rows = HardwareCatalogQuery.Rank(
                new[]
                {
                    Row("OrderNumber:6AV2 123-2GB03-0AX0/17.0.0.0", "KTP700 Basic PN", "6AV2 123-2GB03-0AX0"),
                    Row("OrderNumber:6AV2 123-2GB03-0AX0/18.0.0.0", "KTP700 Basic PN", "6AV2 123-2GB03-0AX0"),
                    Row("OrderNumber:6AV2 123-2GB03-0AX0", "KTP700 Basic PN", "6AV2 123-2GB03-0AX0")
                },
                "6AV2123-2GB03-0AX0");

            Assert.AreEqual(
                "OrderNumber:6AV2 123-2GB03-0AX0/18.0.0.0",
                HardwareCatalogQuery.SelectCreatableTypeIdentifier(rows, "6AV2123-2GB03-0AX0", null, null));
        }

        [TestMethod]
        public void CreatableTypeKeepsThePreferredEntryAndSkipsTheFailedOne()
        {
            var rows = HardwareCatalogQuery.Rank(
                new[]
                {
                    Row("OrderNumber:6AV2 123-2GB03-0AX0/17.0.0.0", "KTP700 Basic PN", "6AV2 123-2GB03-0AX0"),
                    Row("OrderNumber:6AV2 123-2GB03-0AX0/18.0.0.0", "KTP700 Basic PN", "6AV2 123-2GB03-0AX0")
                },
                "6AV2123-2GB03-0AX0");

            Assert.AreEqual(
                "OrderNumber:6AV2 123-2GB03-0AX0/17.0.0.0",
                HardwareCatalogQuery.SelectCreatableTypeIdentifier(rows, "6AV2123-2GB03-0AX0", "OrderNumber:6AV2123-2GB03-0AX0/17.0.0.0", null));
            Assert.AreEqual(
                "OrderNumber:6AV2 123-2GB03-0AX0/17.0.0.0",
                HardwareCatalogQuery.SelectCreatableTypeIdentifier(rows, "6AV2123-2GB03-0AX0", null, "OrderNumber:6AV2123-2GB03-0AX0/18.0.0.0"));
        }

        [TestMethod]
        public void AmbiguousNameMatchesPickNothing()
        {
            var rows = HardwareCatalogQuery.Rank(
                new[]
                {
                    Row("OrderNumber:6ES7 511-1AK02-0AB0/V2.9", "CPU 1511-1 PN", "6ES7 511-1AK02-0AB0"),
                    Row("OrderNumber:6ES7 511-1AL03-0AB0/V3.0", "CPU 1511-1 PN", "6ES7 511-1AL03-0AB0")
                },
                "CPU 1511");

            Assert.IsNull(HardwareCatalogQuery.SelectCreatableTypeIdentifier(rows, "CPU 1511", null, null));
            Assert.AreEqual(
                "OrderNumber:6ES7 511-1AL03-0AB0/V3.0",
                HardwareCatalogQuery.SelectCreatableTypeIdentifier(rows.Take(1).ToList(), "CPU 1511", null, null));
        }

        private static HardwareCatalogRow Row(string typeIdentifier, string typeName, string article)
        {
            return new HardwareCatalogRow { TypeIdentifier = typeIdentifier, TypeName = typeName, ArticleNumber = article };
        }
    }
}
