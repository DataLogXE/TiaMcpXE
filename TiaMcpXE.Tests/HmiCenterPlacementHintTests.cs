// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Left/Top on items placed by their center (#115).</summary>
    [TestClass]
    public sealed class HmiCenterPlacementHintTests
    {
        public sealed class HmiCircleSegment
        {
            public int CenterX { get; set; }

            public int CenterY { get; set; }

            public int Radius { get; set; }
        }

        [TestMethod]
        public void LeftOnACenterPlacedItemNamesCenterAndRadius()
        {
            var item = new HmiCircleSegment();
            var hint = TiaOpennessHmiUnifiedOperations.CenterPlacementHint(item, "left", TiaOpennessHmiUnifiedOperations.KnownMemberNames(item));
            Assert.AreEqual(" HmiCircleSegment is placed by its center: CenterX, CenterY; size: Radius.", hint);
        }

        [TestMethod]
        public void OtherNamesGetNoHint()
        {
            var item = new HmiCircleSegment();
            Assert.AreEqual(string.Empty, TiaOpennessHmiUnifiedOperations.CenterPlacementHint(item, "BackColor", TiaOpennessHmiUnifiedOperations.KnownMemberNames(item)));
        }
    }
}
