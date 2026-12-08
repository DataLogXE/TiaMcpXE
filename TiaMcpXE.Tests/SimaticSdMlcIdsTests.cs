// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class SimaticSdMlcIdsTests
    {
        private const string Source =
            "FUNCTION_BLOCK \"Ctrl\"\r\n"
            + "{\r\n    S7_BlockTitle := \"MLC_T\"\r\n}\r\n"
            + "    {\r\n        S7_Language := \"LAD\";\r\n        S7_NetworkTitle := \"MLC_3hB\"\r\n    }\r\n    NETWORK\r\n    END_NETWORK\r\n"
            + "    {\r\n        S7_Language := \"LAD\";\r\n        S7_NetworkTitle := \"MLC_3hB\"\r\n    }\r\n    NETWORK\r\n    END_NETWORK\r\n"
            + "END_FUNCTION_BLOCK\r\n";

        private const string Resources =
            "MultiLingualTexts:\r\n"
            + "  - id: MLC_T\r\n    en-US: Controller\r\n"
            + "  - id: MLC_3hB\r\n    en-US: Count the recipes\r\n"
            + "  - id: MLC_3hB\r\n    en-US: Count the module slots\r\n";

        [TestMethod]
        public void MakeUnique_RenamesLaterUsesInBothFiles()
        {
            var source = Source;
            var resources = Resources;

            var renamings = SimaticSdMlcIds.MakeUnique(ref source, ref resources);

            Assert.AreEqual(1, renamings.Count);
            Assert.IsTrue(renamings[0].TextsDiffer);
            CollectionAssert.AreEqual(new[] { "MLC_3hB_2" }, renamings[0].NewIds);
            var doc = SimaticSdDocument.Parse(source);
            var res = SimaticSdResources.Parse(resources);
            Assert.AreEqual("Count the recipes", res.Texts[doc.Networks[0].Pragmas["S7_NetworkTitle"]]["en-US"]);
            Assert.AreEqual("Count the module slots", res.Texts[doc.Networks[1].Pragmas["S7_NetworkTitle"]]["en-US"]);
            Assert.AreEqual("Controller", res.Texts["MLC_T"]["en-US"]);
        }

        [TestMethod]
        public void MakeUnique_RepeatsTheTextWhenUsesOutnumberTexts()
        {
            var source = Source;
            var resources = "MultiLingualTexts:\r\n  - id: MLC_T\r\n    en-US: Controller\r\n  - id: MLC_3hB\r\n    en-US: Same\r\n";

            var renamings = SimaticSdMlcIds.MakeUnique(ref source, ref resources);

            Assert.AreEqual(1, renamings.Count);
            Assert.IsFalse(renamings[0].TextsDiffer);
            var res = SimaticSdResources.Parse(resources);
            Assert.AreEqual("Same", res.Texts["MLC_3hB"]["en-US"]);
            Assert.AreEqual("Same", res.Texts["MLC_3hB_2"]["en-US"]);
            Assert.AreEqual(1, source.Split(new[] { "\"MLC_3hB_2\"" }, System.StringSplitOptions.None).Length - 1);
        }

        [TestMethod]
        public void MakeUnique_LeavesUniqueDocumentsUnchanged()
        {
            var source = Source.Replace("MLC_3hB\"\r\n    }\r\n    NETWORK\r\n    END_NETWORK\r\nEND", "MLC_X\"\r\n    }\r\n    NETWORK\r\n    END_NETWORK\r\nEND");
            var resources = Resources.Replace("  - id: MLC_3hB\r\n    en-US: Count the module slots", "  - id: MLC_X\r\n    en-US: Count the module slots");
            var before = source + resources;

            var renamings = SimaticSdMlcIds.MakeUnique(ref source, ref resources);

            Assert.AreEqual(0, renamings.Count);
            Assert.AreEqual(before, source + resources);
            Assert.IsNull(SimaticSdMlcIds.Describe(renamings, "Ctrl"));
        }

        [TestMethod]
        public void MakeUnique_KeepsBlockScalarTextsAndOtherSections()
        {
            var source = Source;
            var resources = "MultiLingualTexts:\r\n  - id: MLC_T\r\n    en-US: |-\r\n      line one\r\n      line two\r\n"
                + "  - id: MLC_3hB\r\n    en-US: A\r\n  - id: MLC_3hB\r\n    en-US: B\r\nOther:\r\n  key: value\r\n";

            SimaticSdMlcIds.MakeUnique(ref source, ref resources);

            var res = SimaticSdResources.Parse(resources);
            Assert.AreEqual("line one\nline two", res.Texts["MLC_T"]["en-US"]);
            Assert.AreEqual("B", res.Texts["MLC_3hB_2"]["en-US"]);
            Assert.IsTrue(res.OtherLines.Any(l => l.Contains("key: value")));
        }
    }
}
