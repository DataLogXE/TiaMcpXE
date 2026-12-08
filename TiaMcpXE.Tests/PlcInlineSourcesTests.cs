// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class PlcInlineSourcesTests
    {
        [TestMethod]
        public void SourcesArrayAndSingleTextAreParsed()
        {
            var sources = PlcInlineSources.Parse(
                "[{\"name\":\"PumpControl.scl\",\"text\":\"FUNCTION_BLOCK \\\"PumpControl\\\"\"},{\"name\":\"Pump.udt\",\"text\":\"TYPE\"}]",
                null, null, null);
            Assert.AreEqual(2, sources.Count);
            Assert.AreEqual("PumpControl.scl", sources[0].Key);
            StringAssert.StartsWith(sources[0].Value, "FUNCTION_BLOCK");

            var single = PlcInlineSources.Parse(null, "DATA_BLOCK", "Data.db", null);
            Assert.AreEqual("Data.db", single[0].Key);
            Assert.AreEqual(0, PlcInlineSources.Parse(null, null, null, @"C:\src").Count);
        }

        [TestMethod]
        public void UnsafeOrAmbiguousInputIsRejected()
        {
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse(null, "x", @"..\evil.scl", null));
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse(null, "x", @"sub\a.scl", null));
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse(null, "x", "a.xml", null));
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse(null, "x", null, null));
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse(null, "x", "a.scl", @"C:\src"));
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse("[]", null, null, null));
            Assert.ThrowsException<ArgumentException>(() => PlcInlineSources.Parse(
                "[{\"name\":\"a.scl\",\"text\":\"x\"},{\"name\":\"A.scl\",\"text\":\"y\"}]", null, null, null));
        }

        [TestMethod]
        public void SourcesAreWrittenToAFreshTemporaryDirectory()
        {
            var directory = PlcInlineSources.WriteToTemporaryDirectory(PlcInlineSources.Parse(null, "FUNCTION \"F\"", "F.scl", null));
            try
            {
                StringAssert.StartsWith(directory, Path.Combine(Path.GetTempPath(), "TiaMcpXE", "sources"));
                Assert.AreEqual("FUNCTION \"F\"", File.ReadAllText(Path.Combine(directory, "F.scl")));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
