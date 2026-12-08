// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Tag addresses against the CPU address space (live test: DI at byte 0, AI 4xI at bytes 1..8,
    /// DQ at byte 0; the level tag was created on %IW2, half of channel 0 and half of channel 1).
    /// </summary>
    [TestClass]
    public sealed class PlcTagAddressCheckTests
    {
        private static readonly IoAddressSpaceEntry[] FillingStation =
        {
            new IoAddressSpaceEntry("Input", 0, 1, "ET200SP_Pumpe/DI_Overflow"),
            new IoAddressSpaceEntry("Input", 1, 8, "ET200SP_Pumpe/AI_Level"),
            new IoAddressSpaceEntry("Output", 0, 1, "ET200SP_Pumpe/DQ_Pump")
        };

        [TestMethod]
        public void WordBetweenTwoAnalogChannelsIsReported()
        {
            var warning = PlcTagAddressCheck.Check("I_Level", "%IW2", FillingStation);
            Assert.IsNotNull(warning);
            StringAssert.Contains(warning, "AI_Level");
            StringAssert.Contains(warning, "%IW1, %IW3, %IW5, %IW7");
            StringAssert.Contains(warning, "half of two channels");
        }

        [TestMethod]
        public void ChannelAddressesAndBitsOfExistingModulesPass()
        {
            Assert.IsNull(PlcTagAddressCheck.Check("I_Level", "%IW1", FillingStation));
            Assert.IsNull(PlcTagAddressCheck.Check("I_Level", "%IW7", FillingStation));
            Assert.IsNull(PlcTagAddressCheck.Check("I_Overflow", "%I0.0", FillingStation));
            Assert.IsNull(PlcTagAddressCheck.Check("Q_Pump", "%Q0.0", FillingStation));
            Assert.IsNull(PlcTagAddressCheck.Check("Q_Pump", "%A0.0", FillingStation), "German area letters.");
            Assert.IsNull(PlcTagAddressCheck.Check("Raw", "%ID1", FillingStation));
        }

        [TestMethod]
        public void AddressWithoutModuleAndOverrunAreReported()
        {
            StringAssert.Contains(PlcTagAddressCheck.Check("Q_Valve", "%Q4.0", FillingStation), "no module of the CPU");
            StringAssert.Contains(PlcTagAddressCheck.Check("I_Last", "%IW8", FillingStation), "into the next module");
        }

        [TestMethod]
        public void OtherAreasAndUnknownSpacesAreNotChecked()
        {
            Assert.IsNull(PlcTagAddressCheck.Check("M", "%M0.0", FillingStation));
            Assert.IsNull(PlcTagAddressCheck.Check("MW", "%MW2", FillingStation));
            Assert.IsNull(PlcTagAddressCheck.Check("I", "%IW2", null));
            Assert.IsNull(PlcTagAddressCheck.Check("I", "%IW2", new IoAddressSpaceEntry[0]));
            Assert.IsNull(PlcTagAddressCheck.Parse("%I0"), "A bit address needs the bit number.");
        }

        [TestMethod]
        public void TagAddressesOfARowListTheChannelWords()
        {
            var ai = FillingStation[1];
            CollectionAssert.AreEqual(new[] { "%IW1", "%IW3", "%IW5", "%IW7" }, PlcTagAddressCheck.WordAddresses(ai).ToArray());
            Assert.AreEqual("%I1.0..%I8.7", PlcTagAddressCheck.BitRange(ai));
            Assert.AreEqual(0, PlcTagAddressCheck.WordAddresses(FillingStation[0]).Count());
        }
    }
}
