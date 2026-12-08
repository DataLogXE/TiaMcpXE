// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class PlcOnlineSafetyHelperTests
    {
        public enum StubIoType
        {
            None,
            Input,
            Output,
            Complex
        }

        public sealed class StubChannel
        {
            public StubIoType IoType { get; set; }

            public int Number { get; set; }
        }

        [TestMethod]
        public void ChannelIsChosenByIoTypeAndNumberNotByPosition()
        {
            // TM Timer DIDQ style: inputs and outputs in one Channels list.
            var channels = new object[]
            {
                new StubChannel { IoType = StubIoType.Input, Number = 0 },
                new StubChannel { IoType = StubIoType.Input, Number = 1 },
                new StubChannel { IoType = StubIoType.Output, Number = 0 },
                new StubChannel { IoType = StubIoType.Output, Number = 1 }
            };

            var output = (StubChannel)TiaOpennessPlcSoftwareOperations.SelectChannel(channels, 1, "Output");
            Assert.AreEqual(StubIoType.Output, output.IoType);
            Assert.AreEqual(1, output.Number);
            var input = (StubChannel)TiaOpennessPlcSoftwareOperations.SelectChannel(channels, 1, "Input");
            Assert.AreEqual(StubIoType.Input, input.IoType);
        }

        [TestMethod]
        public void AmbiguousOrMissingChannelNumbersAreRefused()
        {
            var channels = new object[]
            {
                new StubChannel { IoType = StubIoType.Input, Number = 0 },
                new StubChannel { IoType = StubIoType.Output, Number = 0 }
            };

            Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.SelectChannel(channels, 0, null));
            var missing = Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.SelectChannel(channels, 3, "Output"));
            StringAssert.Contains(missing.Message, "Output 0");
        }

        [TestMethod]
        public void ZeroSignatureCountsAsMissing()
        {
            Assert.IsTrue(TiaOpennessSafetyAdministrationOperations.IsMissingSignature(0UL));
            Assert.IsTrue(TiaOpennessSafetyAdministrationOperations.IsMissingSignature(0U));
            Assert.IsFalse(TiaOpennessSafetyAdministrationOperations.IsMissingSignature(0x1234ABCDUL));
            Assert.IsFalse(TiaOpennessSafetyAdministrationOperations.IsMissingSignature(null));
        }

        [TestMethod]
        public void CompileNoticeDoesNotPresentAZeroSignatureAsSignature()
        {
            var onlyMissing = TiaBridgeService.DescribeSafetySignatures(new object[]
            {
                new { type = "CollectiveOfflineSignature", value = "0x00000000", missing = (bool?)true }
            });
            StringAssert.StartsWith(onlyMissing, "No program signature");
            StringAssert.Contains(onlyMissing, "CollectiveOfflineSignature missing");

            var valid = TiaBridgeService.DescribeSafetySignatures(new object[]
            {
                new { type = "CollectiveOfflineSignature", value = "0x1234ABCD", missing = (bool?)null }
            });
            Assert.AreEqual("Signatures: CollectiveOfflineSignature 0x1234ABCD", valid);
            StringAssert.StartsWith(TiaBridgeService.DescribeSafetySignatures(null), "No program signature");
        }
    }
}
