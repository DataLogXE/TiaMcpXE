// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class PlcExportTargetTests
    {
        [TestMethod]
        public void NamesAcceptJsonArrayAndSeparatedText()
        {
            CollectionAssert.AreEqual(new[] { "FB1", "DB 2" }, (System.Collections.ICollection)PlcObjectSelection.ParseList("[\"FB1\", \"DB 2\", \"fb1\"]"));
            CollectionAssert.AreEqual(new[] { "A", "B", "C" }, (System.Collections.ICollection)PlcObjectSelection.ParseList(" A, B;C\n"));
            Assert.AreEqual(0, PlcObjectSelection.ParseList(null).Count);
            Assert.ThrowsException<ArgumentException>(() => PlcObjectSelection.ParseList("[1,"));
        }

        [TestMethod]
        public void MissingTargetUsesDefaultDirectory()
        {
            var target = PlcExportTargetResolver.Resolve(null, true, @"C:\d");
            Assert.AreEqual(@"C:\d", target.Directory);
            Assert.IsNull(target.File);
            StringAssert.EndsWith(PlcExportTargetResolver.DefaultDirectory("Proj", "St:1", "blocks"), Path.Combine("Proj", "St_1", "blocks"));
        }

        [TestMethod]
        public void DefaultDirectoryIsSeparatedPerTiaProcess()
        {
            using (TiaMcpCallContext.Enter(null, System.Threading.CancellationToken.None, 4711))
            {
                StringAssert.EndsWith(
                    PlcExportTargetResolver.DefaultDirectory("Proj", "PLC_1", "blocks"),
                    Path.Combine("exports", "tia4711", "Proj", "PLC_1", "blocks"));
            }

            Assert.IsNull(TiaMcpCallContext.TiaProcessId);
        }

        [TestMethod]
        public void XmlPathIsAFileOnlyForSingleObjects()
        {
            var target = PlcExportTargetResolver.Resolve(@"C:\x\FB1.xml", false, null);
            Assert.AreEqual(@"C:\x\FB1.xml", target.File);
            Assert.AreEqual(@"C:\x", target.Directory);
            Assert.ThrowsException<ArgumentException>(() => PlcExportTargetResolver.Resolve(@"C:\x\FB1.xml", true, null));
        }

        [TestMethod]
        public void PathWithoutXmlIsADirectoryEvenWhenMissing()
        {
            var missing = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "missing-" + Guid.NewGuid().ToString("N"), "sv");
            var target = PlcExportTargetResolver.Resolve(missing, false, null);
            Assert.AreEqual(missing, target.Directory);
            Assert.IsNull(target.File);
        }

        [TestMethod]
        public void ExistingNonXmlFileIsRejected()
        {
            var file = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "plain-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "x");
            try
            {
                Assert.ThrowsException<ArgumentException>(() => PlcExportTargetResolver.Resolve(file, false, null));
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestMethod]
        public void BoolArgumentDefaults()
        {
            var args = new StringLookupArgs(new System.Collections.Generic.Dictionary<string, string> { ["overwrite"] = "false", ["empty"] = "" });
            Assert.IsFalse(args.AsBool("overwrite", true));
            Assert.IsTrue(args.AsBool("empty", true));
            Assert.IsTrue(args.AsBool("missing", true));
            Assert.IsFalse(args.AsBool("missing", false));
        }
    }
}
