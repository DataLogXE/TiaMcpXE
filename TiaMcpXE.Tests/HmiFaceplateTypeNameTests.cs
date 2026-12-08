// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>containedType spellings of a faceplate type.</summary>
    [TestClass]
    public sealed class HmiFaceplateTypeNameTests
    {
        [DataTestMethod]
        [DataRow(@"V0.0.1\FP_Basic", @"V0.0.1\FP_Basic")]
        [DataRow("FP_Basic V0.0.1", @"V0.0.1\FP_Basic")]
        [DataRow("FP_Basic V 0.0.1", @"V0.0.1\FP_Basic")]
        [DataRow("FP_Basic_V_0_0_1", @"V0.0.1\FP_Basic")]
        [DataRow(" FP Motor Pump V1.2 ", @"V1.2\FP Motor Pump")]
        [DataRow("FP_Basic", "FP_Basic")]
        [DataRow("MyWidget", "MyWidget")]
        public void SpellingsMapToTheCanonicalForm(string input, string expected)
        {
            Assert.AreEqual(expected, HmiFaceplateTypeName.Normalize(input));
        }
    }
}
