// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The addresses calls were refused for: the TiaMcpXE window shows them on its Online access button and suggests
    /// them in the dialog. A request never allows anything; it ends when the user allows the address or removes it.
    /// </summary>
    [TestClass]
    public sealed class AllowedAddressRequestsTests
    {
        private const string First = "192.0.2.10";
        private const string Second = "192.0.2.11";

        private const AllowedTargetAddresses.OnlineAccess Read = AllowedTargetAddresses.OnlineAccess.Read;
        private const AllowedTargetAddresses.OnlineAccess Write = AllowedTargetAddresses.OnlineAccess.Write;

        private string[] _allowedBefore;
        private string[] _allowedWriteBefore;
        private int _changes;

        [TestInitialize]
        public void SetUp()
        {
            _allowedBefore = AllowedTargetAddresses.Allowed.ToArray();
            _allowedWriteBefore = AllowedTargetAddresses.AllowedWrite.ToArray();
            AllowedTargetAddresses.SetAllowed(new string[0], new string[0]);
            AllowedTargetAddresses.DismissRequests();
            _changes = 0;
            AllowedTargetAddresses.RequestsChanged += OnChanged;
        }

        [TestCleanup]
        public void TearDown()
        {
            AllowedTargetAddresses.RequestsChanged -= OnChanged;
            AllowedTargetAddresses.DismissRequests();
            AllowedTargetAddresses.SetAllowed(_allowedBefore, _allowedWriteBefore);
        }

        private void OnChanged(object sender, EventArgs e) => _changes++;

        [TestMethod]
        public void ARefusedCallLeavesARequestAndAllowsNothing()
        {
            var ex = Assert.ThrowsException<TiaMcpException>(
                () => AllowedTargetAddresses.Refuse(new[] { First }, "TiaPlcOnline(status)", Read));

            Assert.AreEqual(McpErrorCodes.PermissionDenied, ex.Code);
            StringAssert.Contains(ex.Hint, "Online access");
            var request = AllowedTargetAddresses.Requests.Single();
            Assert.AreEqual(First, request.Address);
            Assert.AreEqual("TiaPlcOnline(status)", request.Operation);
            Assert.AreEqual(1, request.Count);
            Assert.AreEqual(1, _changes);
            Assert.AreEqual(0, AllowedTargetAddresses.Allowed.Count, "a request is a suggestion, never a permission");
            Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(new[] { First }, "TiaPlcOnline(blocks)", Read));
            request = AllowedTargetAddresses.Requests.Single();
            Assert.AreEqual(2, request.Count, "the same address stays one request");
            Assert.AreEqual("TiaPlcOnline(blocks)", request.Operation);
        }

        [TestMethod]
        public void AllowingTheAddressOrItsNetworkEndsTheRequest()
        {
            AllowedTargetAddresses.NoteRefused(new[] { First, Second }, "Download", Write);
            Assert.AreEqual(2, AllowedTargetAddresses.Requests.Count);

            AllowedTargetAddresses.SetAllowed(new string[0], new[] { First });
            Assert.AreEqual(Second, AllowedTargetAddresses.Requests.Single().Address);

            AllowedTargetAddresses.SetAllowed(new string[0], new[] { "192.0.2.0/24" });
            Assert.AreEqual(0, AllowedTargetAddresses.Requests.Count);
            AllowedTargetAddresses.Refuse(new[] { Second }, "Download", Write);
            Assert.AreEqual(0, AllowedTargetAddresses.Requests.Count, "an allowed call leaves no request");
        }

        [TestMethod]
        public void TheUserCanDeclineARequest()
        {
            AllowedTargetAddresses.NoteRefused(new[] { First, Second }, "GoOnline", Read);

            AllowedTargetAddresses.DismissRequests(new[] { First });

            Assert.AreEqual(Second, AllowedTargetAddresses.Requests.Single().Address);
            Assert.AreEqual(0, AllowedTargetAddresses.Allowed.Count);
        }

        [TestMethod]
        public void OnlyPlainIpv4AddressesBecomeRequests()
        {
            AllowedTargetAddresses.NoteRefused(new[] { "192.0.2.0/24", "plc.example", " ", null, First }, "Upload", Read);

            Assert.AreEqual(First, AllowedTargetAddresses.Requests.Single().Address);
        }

        [TestMethod]
        public void ARefusalOfAWorkerReachesTheWindowThroughTheErrorDetails()
        {
            // What a worker sends back: the details of the PERMISSION_DENIED error as JSON.
            TiaMcpException refused = null;
            try
            {
                AllowedTargetAddresses.Refuse(new[] { First }, "Download", Write);
            }
            catch (TiaMcpException ex)
            {
                refused = ex;
            }

            Assert.IsNotNull(refused);
            var details = JsonSerializer.SerializeToElement(refused.Details);
            AllowedTargetAddresses.DismissRequests();

            AllowedTargetAddresses.NoteRefusedFromDetails(McpErrorCodes.InvalidArgument, details);
            Assert.AreEqual(0, AllowedTargetAddresses.Requests.Count, "only PERMISSION_DENIED carries a request");
            AllowedTargetAddresses.NoteRefusedFromDetails(McpErrorCodes.PermissionDenied, details);
            var request = AllowedTargetAddresses.Requests.Single();
            Assert.AreEqual(First, request.Address);
            Assert.AreEqual("Download", request.Operation);
            Assert.IsTrue(request.NeedsWrite, "the access travels with the details");
            Assert.IsFalse(request.NeedsRead);
            AllowedTargetAddresses.NoteRefusedFromDetails(McpErrorCodes.PermissionDenied, null);
            AllowedTargetAddresses.NoteRefusedFromDetails(McpErrorCodes.PermissionDenied, JsonSerializer.SerializeToElement(new { other = 1 }));
            Assert.AreEqual(1, AllowedTargetAddresses.Requests.Count);
        }

        [TestMethod]
        public void ACertificateThatIsNotTrustedIsNotReportedAsAnUnreachableCpu()
        {
            Assert.IsTrue(TiaOpennessPlcSoftwareOperations.IsUntrustedDeviceError(
                "Connection to device cannot be established. The device is not trusted. Please check the certificate."));
            Assert.IsFalse(TiaOpennessPlcSoftwareOperations.IsUntrustedDeviceError("Changing to online mode failed."));
            Assert.IsFalse(TiaOpennessPlcSoftwareOperations.IsUntrustedDeviceError(null));
            StringAssert.Contains(TiaOpennessPlcSoftwareOperations.UntrustedDeviceHint, "trustCertificate true");
            Assert.IsTrue(TiaOpennessPlcSoftwareOperations.IsConnectToModuleError("Connect to module SimPlc failed."));
            Assert.IsFalse(TiaOpennessPlcSoftwareOperations.IsConnectToModuleError("Download failed."));
        }

        [TestMethod]
        public void AnAccessRequestThatNobodyAnsweredTellsWhatToAnswer()
        {
            Assert.IsTrue(McpErrorMapper.IsOpennessAccessTimeout("Security error. The operation has timed out."));
            Assert.IsFalse(McpErrorMapper.IsOpennessAccessTimeout("Security error. Access denied."));
            StringAssert.Contains(McpErrorMapper.OpennessAccessTimeoutHint, "Openness Firewall");
        }

        [TestMethod]
        public void ReadAndWriteAreAllowedSeparately()
        {
            AllowedTargetAddresses.SetAllowed(new[] { First }, new[] { Second });

            AllowedTargetAddresses.Refuse(new[] { First }, "TiaPlcOnline(status)", Read);
            var write = Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(new[] { First }, "TiaPlcOnline(writeValues)", Write));
            Assert.AreEqual(McpErrorCodes.PermissionDenied, write.Code);
            StringAssert.Contains(write.Message, "not allowed for write access");
            StringAssert.Contains(write.Hint, "tick Write");
            Assert.AreEqual("write", JsonSerializer.SerializeToElement(write.Details).GetProperty(AllowedTargetAddresses.RefusedAccessKey).GetString());

            AllowedTargetAddresses.Refuse(new[] { Second }, "Download", Write);
            var read = Assert.ThrowsException<TiaMcpException>(() => AllowedTargetAddresses.Refuse(new[] { Second }, "GoOnline", Read));
            StringAssert.Contains(read.Message, "not allowed for read access");
            StringAssert.Contains(read.Hint, "tick Read");

            var requests = AllowedTargetAddresses.Requests;
            Assert.AreEqual(2, requests.Count);
            Assert.IsTrue(requests.Single(r => r.Address == First).NeedsWrite);
            Assert.IsFalse(requests.Single(r => r.Address == First).NeedsRead);
            Assert.IsTrue(requests.Single(r => r.Address == Second).NeedsRead);
        }

        [TestMethod]
        public void ARequestEndsOnlyWhenEveryAccessItAskedForIsAllowed()
        {
            AllowedTargetAddresses.NoteRefused(new[] { First }, "TiaPlcOnline(status)", Read);
            AllowedTargetAddresses.NoteRefused(new[] { First }, "TiaPlcOnline(writeValues)", Write);

            AllowedTargetAddresses.SetAllowed(new[] { First }, new string[0]);
            var request = AllowedTargetAddresses.Requests.Single();
            Assert.IsFalse(request.NeedsRead, "reading is answered");
            Assert.IsTrue(request.NeedsWrite, "writing still waits");

            AllowedTargetAddresses.SetAllowed(new[] { First }, new[] { First });
            Assert.AreEqual(0, AllowedTargetAddresses.Requests.Count);
        }

        [TestMethod]
        public void ARefusalOfAnOlderWorkerWithoutAccessCountsAsRead()
        {
            var details = JsonSerializer.SerializeToElement(new Dictionary<string, object>
            {
                [AllowedTargetAddresses.RefusedAddressesKey] = new[] { First },
                [AllowedTargetAddresses.RefusedOperationKey] = "GoOnline"
            });

            AllowedTargetAddresses.NoteRefusedFromDetails(McpErrorCodes.PermissionDenied, details);

            var request = AllowedTargetAddresses.Requests.Single();
            Assert.IsTrue(request.NeedsRead);
            Assert.IsFalse(request.NeedsWrite);
        }

        [TestMethod]
        public void AnEntryCoversItsAddressOrNetwork()
        {
            Assert.IsTrue(AllowedTargetAddresses.Covers(First, First));
            Assert.IsTrue(AllowedTargetAddresses.Covers("192.0.2.0/24", First));
            Assert.IsFalse(AllowedTargetAddresses.Covers("192.0.3.0/24", First));
            Assert.IsFalse(AllowedTargetAddresses.Covers("not an address", First));
        }
    }
}
