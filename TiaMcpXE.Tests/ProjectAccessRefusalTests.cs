// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class ProjectAccessRefusalTests
    {
        [TestMethod]
        public void ProtectionMessageIsAnAccessRefusal()
        {
            // Open without credentials.
            Assert.IsTrue(TiaOpennessProjectOperations.IsProjectAccessRefusal(
                "The project is protected. You are not authorized to open the project in write mode. Log on with different access authorization."));
        }

        [TestMethod]
        public void OtherOpenFailuresAreNot()
        {
            Assert.IsFalse(TiaOpennessProjectOperations.IsProjectAccessRefusal("The project is already opened by another TIA Portal instance."));
            Assert.IsFalse(TiaOpennessProjectOperations.IsProjectAccessRefusal(null));
        }
    }
}
