// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Security.Principal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Check of the Windows group "Siemens TIA Openness".</summary>
    [TestClass]
    public sealed class TiaOpennessGroupTests
    {
        private static readonly SecurityIdentifier GroupSid = new SecurityIdentifier("S-1-5-21-1-2-3-1001");

        [TestMethod]
        public void Evaluate_MemberNeedsNoGuidance()
        {
            var status = TiaOpennessGroup.Evaluate(@"PC\user1", () => GroupSid, sid => true);

            Assert.AreEqual(true, status.IsMember);
            Assert.IsTrue(status.GroupExists);
            Assert.IsNull(status.Guidance);
        }

        [TestMethod]
        public void Evaluate_NonMemberGetsTheCommandAndTheSignOutStep()
        {
            var status = TiaOpennessGroup.Evaluate(@"PC\user1", () => GroupSid, sid => false);

            Assert.AreEqual(false, status.IsMember);
            StringAssert.Contains(status.Guidance, @"net localgroup ""Siemens TIA Openness"" ""PC\user1"" /add");
            StringAssert.Contains(status.Guidance, "sign out of Windows and sign in again");
        }

        [TestMethod]
        public void Evaluate_MissingGroupPointsToTheOpennessSetupOption()
        {
            var status = TiaOpennessGroup.Evaluate(@"PC\user1", () => throw new IdentityNotMappedException(), sid => false);

            Assert.AreEqual(false, status.IsMember);
            Assert.IsFalse(status.GroupExists);
            StringAssert.Contains(status.Guidance, "does not exist on this computer");
        }

        [TestMethod]
        public void Check_RunsForTheCurrentUser()
        {
            var status = TiaOpennessGroup.Check();

            Assert.IsFalse(string.IsNullOrEmpty(status.User));
            System.Console.WriteLine(status.User + " member=" + status.IsMember + " groupExists=" + status.GroupExists);
        }
    }
}
