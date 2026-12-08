// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class UnifiedPcRuntimeTypeTests
    {
        [TestMethod]
        public void UnifiedPcRuntimeIsRecognizedInEverySpelling()
        {
            // Create and plugNew refuse this type before Openness, which cannot add it in V21.
            Assert.IsTrue(HardwareTypeIdentifier.IsUnifiedPcRuntime("OrderNumber:6AV2 155-xxxxx-xxxx/21.0.1.0"));
            Assert.IsTrue(HardwareTypeIdentifier.IsUnifiedPcRuntime("OrderNumber:6AV2155-xxxxx-xxxx/21.0.0.0"));
            Assert.IsTrue(HardwareTypeIdentifier.IsUnifiedPcRuntime("6AV2 155-xxxxx-xxxx"));
        }

        [TestMethod]
        public void PanelsAndPcStationsAreNot()
        {
            Assert.IsFalse(HardwareTypeIdentifier.IsUnifiedPcRuntime("OrderNumber:6AV2 128-3GB06-0AX1/21.0.0.0"));
            Assert.IsFalse(HardwareTypeIdentifier.IsUnifiedPcRuntime("System:Rack.PC"));
            Assert.IsFalse(HardwareTypeIdentifier.IsUnifiedPcRuntime(null));
        }
    }
}
