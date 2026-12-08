// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The catalog cache spares the 17 s hardware catalog load of the first TiaDevice(typeSearch) per TIA instance.
    /// </summary>
    [TestClass]
    public sealed class HardwareCatalogCacheTests
    {
        private static readonly DateTime Now = new DateTime(2026, 11, 12, 22, 0, 0, DateTimeKind.Utc);
        private string _previous;
        private string _folder;

        [TestInitialize]
        public void Init()
        {
            _previous = HardwareCatalogCache.Directory;
            _folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "catalog-cache-" + Guid.NewGuid().ToString("N"));
            HardwareCatalogCache.Directory = _folder;
        }

        [TestCleanup]
        public void Cleanup()
        {
            HardwareCatalogCache.Directory = _previous;
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        [TestMethod]
        public void StoredResultIsReturnedPerVersion()
        {
            var key = HardwareCatalogCache.Key("6ES7 515-2FN03-0AB0", null, 2000);
            Assert.IsNull(HardwareCatalogCache.Put("V21", key, Entry(Now), Now));

            var hit = HardwareCatalogCache.TryGet("V21", key, Now.AddDays(1), out var problem);
            Assert.IsNull(problem);
            Assert.IsNotNull(hit);
            Assert.AreEqual("OrderNumber:6ES7 515-2FN03-0AB0/V3.1", hit.Rows[0].TypeIdentifier);
            Assert.AreEqual("6ES7 515-2FN03-0AB0", hit.Filter);
            Assert.IsNull(HardwareCatalogCache.TryGet("V20", key, Now, out _), "the catalog differs per TIA version");
        }

        [TestMethod]
        public void KeyIgnoresCaseAndOuterSpacesButNotTheCompatibilityFilter()
        {
            Assert.AreEqual(HardwareCatalogCache.Key(" 6es7 515 ", null, 2000), HardwareCatalogCache.Key("6ES7 515", null, 2000));
            Assert.AreNotEqual(
                HardwareCatalogCache.Key("6ES7 515", null, 2000),
                HardwareCatalogCache.Key("6ES7 515", "OrderNumber:6ES7 155-6AU02-0BN0/V4.2", 2000));
        }

        [TestMethod]
        public void OldAndEmptyResultsAreNotServed()
        {
            var key = HardwareCatalogCache.Key("6ES7 515", null, 2000);
            HardwareCatalogCache.Put("V21", key, Entry(Now), Now);
            Assert.IsNull(HardwareCatalogCache.TryGet("V21", key, Now + HardwareCatalogCache.MaxAge + TimeSpan.FromMinutes(1), out _));

            var empty = HardwareCatalogCache.Key("6ES7 999", null, 2000);
            HardwareCatalogCache.Put("V21", empty, new HardwareCatalogCache.Entry { SavedUtc = Now, Rows = new List<HardwareCatalogRow>() }, Now);
            Assert.IsNull(HardwareCatalogCache.TryGet("V21", empty, Now, out _), "a missing HSP may be installed later");
        }

        [TestMethod]
        public void UnreadableFileIsReportedAndTreatedAsEmpty()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(HardwareCatalogCache.FilePath("V21"), "{ not json");

            Assert.IsNull(HardwareCatalogCache.TryGet("V21", "x", Now, out var problem));
            StringAssert.Contains(problem, "not read");
            Assert.IsNull(HardwareCatalogCache.Put("V21", "x", Entry(Now), Now), "a broken file is replaced");
            Assert.IsNotNull(HardwareCatalogCache.TryGet("V21", "x", Now, out _));
        }

        private static HardwareCatalogCache.Entry Entry(DateTime saved)
        {
            return new HardwareCatalogCache.Entry
            {
                SavedUtc = saved,
                Filter = "6ES7 515-2FN03-0AB0",
                Rows = new List<HardwareCatalogRow>
                {
                    new HardwareCatalogRow
                    {
                        TypeIdentifier = "OrderNumber:6ES7 515-2FN03-0AB0/V3.1",
                        TypeName = "CPU 1515F-2 PN",
                        ArticleNumber = "6ES7 515-2FN03-0AB0",
                        Version = "V3.1"
                    }
                }
            };
        }
    }
}
