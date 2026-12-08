// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaOpennessConfirmationResultResolverTests
    {
        [TestMethod]
        public void BuildPreferenceOrder_PutsPreferredFirst()
        {
            var order = TiaOpennessConfirmationResultResolver.BuildPreferenceOrder("Yes");
            Assert.AreEqual("Yes", order[0]);
            CollectionAssert.AreEqual(
                new[] { "Yes", "OK", "Cancel", "No" },
                order.ToArray());
        }

        [TestMethod]
        public void BuildPreferenceOrder_DefaultWhenPreferredEmpty()
        {
            var order = TiaOpennessConfirmationResultResolver.BuildPreferenceOrder(null);
            CollectionAssert.AreEqual(
                TiaOpennessConfirmationResultResolver.DefaultFallbackOrder,
                order.ToArray());
        }

        [TestMethod]
        public void NormalizeResultName_IsCaseInsensitiveForKnownValues()
        {
            Assert.AreEqual("OK", TiaOpennessConfirmationResultResolver.NormalizeResultName("ok"));
            Assert.AreEqual("Yes", TiaOpennessConfirmationResultResolver.NormalizeResultName(" YES "));
        }
    }
}
