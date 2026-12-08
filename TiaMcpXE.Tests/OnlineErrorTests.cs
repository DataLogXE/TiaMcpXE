// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class OnlineErrorTests
    {
        [TestMethod]
        public void UnreachableTargetsAreRecognized()
        {
            Assert.IsTrue(TiaOpennessPlcSoftwareOperations.IsUnreachableTargetError(new InvalidOperationException(
                "Changing to online mode failed: 'Connection to device cannot be established. Online: Connection could not be established. The connection partner is not responding.'")));
            Assert.IsFalse(TiaOpennessPlcSoftwareOperations.IsUnreachableTargetError(new InvalidOperationException("Not supported in online mode.")));
        }
    }
}
