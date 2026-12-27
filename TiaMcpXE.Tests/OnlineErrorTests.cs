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

        [TestMethod]
        public void DownloadNamesTheUntrustedCertificateInTheMessage()
        {
            var legitimation = new object[]
            {
                new
                {
                    configuration = "TlsVerificationConfiguration",
                    certificates = new object[] { new { subject = "CN=PLC_1", issuer = "CN=PLC_1", thumbprint = "AB12", notAfter = "2037-01-01" } }
                }
            };
            var error = TiaOpennessPlcSoftwareOperations.UnansweredLegitimationError(
                "Download", "Connect to module PLC_1 failed.",
                new[] { "TlsVerificationConfiguration: not trusted (pass trustCertificate true after checking the certificate)" }, legitimation);

            Assert.AreEqual(McpErrorCodes.PermissionDenied, error.Code);
            StringAssert.Contains(error.Message, "certificate of the CPU is not trusted");
            StringAssert.Contains(error.Message, "CN=PLC_1");
            StringAssert.Contains(error.Message, "AB12");
            StringAssert.Contains(error.Message, "trustCertificate true");
            StringAssert.Contains(error.Message, "Connect to module PLC_1 failed.");
        }

        [TestMethod]
        public void DownloadDoesNotBlameTheCertificateForAnotherRequest()
        {
            var error = TiaOpennessPlcSoftwareOperations.UnansweredLegitimationError(
                "Download", "Connect to module PLC_1 failed.", new[] { "ReadAccessPassword: not answered" }, new object[0]);

            Assert.AreEqual(McpErrorCodes.PermissionDenied, error.Code);
            StringAssert.Contains(error.Message, "ReadAccessPassword: not answered");
            Assert.IsFalse((error.Message + error.Hint).Contains("ertificate"));
        }

        [TestMethod]
        public void SclBlocksKeepOneNetwork()
        {
            var error = Assert.ThrowsException<TiaMcpException>(
                () => TiaOpennessPlcSoftwareOperations.CheckSclNetworkCount("SCL", "FC_Lamps", "append", 2));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
            StringAssert.Contains(error.Message, "Nothing was changed");
            StringAssert.Contains(error.Hint, "mode replace, index 1");

            TiaOpennessPlcSoftwareOperations.CheckSclNetworkCount("SCL", "FC_Lamps", "replace", 1);
            TiaOpennessPlcSoftwareOperations.CheckSclNetworkCount("LAD", "FC_Mixed", "append", 5);
            TiaOpennessPlcSoftwareOperations.CheckSclNetworkCount("FBD", "FC_Mixed", "insert", 2);
            TiaOpennessPlcSoftwareOperations.CheckSclNetworkCount(null, "FC_Mixed", "append", 2);
        }
    }
}
