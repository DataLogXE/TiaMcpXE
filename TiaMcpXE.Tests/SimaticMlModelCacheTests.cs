// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class SimaticMlModelCacheTests
    {
        [TestMethod]
        public void EntryIsValidOnlyForTheSameStamp()
        {
            var cache = new SimaticMlModelCache(10, 1000);
            var doc = new SimaticMlDocument { Kind = "block" };
            var key = SimaticMlModelCache.Key("P", "PLC_1", "block", "FB1");
            cache.Put(key, "2026-10-14|x|True", doc, 10);

            Assert.IsTrue(cache.TryGet(key, "2026-10-14|x|True", out var hit));
            Assert.AreSame(doc, hit);
            Assert.IsFalse(cache.TryGet(key, "2026-10-15|x|True", out _), "A changed stamp invalidates the entry.");
            Assert.AreEqual(0, cache.Count);
        }

        [TestMethod]
        public void LeastRecentlyUsedEntriesAreEvictedByCountAndSize()
        {
            var cache = new SimaticMlModelCache(2, 1000);
            cache.Put("a", "1", new SimaticMlDocument(), 10);
            cache.Put("b", "1", new SimaticMlDocument(), 10);
            Assert.IsTrue(cache.TryGet("a", "1", out _));
            cache.Put("c", "1", new SimaticMlDocument(), 10);
            Assert.IsFalse(cache.TryGet("b", "1", out _), "b was least recently used.");
            Assert.IsTrue(cache.TryGet("a", "1", out _));

            var small = new SimaticMlModelCache(10, 100);
            small.Put("x", "1", new SimaticMlDocument(), 80);
            small.Put("y", "1", new SimaticMlDocument(), 80);
            Assert.AreEqual(1, small.Count, "Byte budget evicts older entries.");
            Assert.IsTrue(small.TryGet("y", "1", out _));
        }
    }
}
