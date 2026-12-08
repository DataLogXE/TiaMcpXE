// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaConnectOptionsConfirmationTests
    {
        private const string NoConfirmationVar = "TIA_OPENNESS_NO_CONFIRMATION";
        private const string ConfirmationResultVar = "TIA_OPENNESS_CONFIRMATION_RESULT";
        private const string ConfirmationVar = "TIA_OPENNESS_CONFIRMATION";

        [TestCleanup]
        public void Cleanup()
        {
            Environment.SetEnvironmentVariable(NoConfirmationVar, null);
            Environment.SetEnvironmentVariable(ConfirmationResultVar, null);
            Environment.SetEnvironmentVariable(ConfirmationVar, null);
        }

        [TestMethod]
        public void GetEffectiveConfirmationAutoAcknowledge_DefaultOnWithUi()
        {
            var options = new TiaConnectOptions { WithUserInterface = true };
            Assert.IsTrue(options.GetEffectiveConfirmationAutoAcknowledge());
        }

        [TestMethod]
        public void GetEffectiveConfirmationAutoAcknowledge_OffWhenHeadlessUnlessForced()
        {
            var options = new TiaConnectOptions { WithUserInterface = false };
            Assert.IsFalse(options.GetEffectiveConfirmationAutoAcknowledge());

            Environment.SetEnvironmentVariable(ConfirmationVar, "1");
            Assert.IsTrue(options.GetEffectiveConfirmationAutoAcknowledge());
        }

        [TestMethod]
        public void GetEffectiveConfirmationAutoAcknowledge_RespectsNoConfirmationEnv()
        {
            Environment.SetEnvironmentVariable(NoConfirmationVar, "1");
            var options = new TiaConnectOptions { WithUserInterface = true };
            Assert.IsFalse(options.GetEffectiveConfirmationAutoAcknowledge());
        }

        [TestMethod]
        public void GetEffectiveConfirmationPreferredResult_UsesEnvOverride()
        {
            Environment.SetEnvironmentVariable(ConfirmationResultVar, "Cancel");
            var options = new TiaConnectOptions { ConfirmationPreferredResult = "OK" };
            Assert.AreEqual("Cancel", options.GetEffectiveConfirmationPreferredResult());
        }

        [TestMethod]
        public void FromEnvironmentOrDefault_ParsesConfirmationSettings()
        {
            Environment.SetEnvironmentVariable(NoConfirmationVar, "true");
            Environment.SetEnvironmentVariable(ConfirmationResultVar, "yes");

            var options = TiaConnectOptions.FromEnvironmentOrDefault();
            Assert.IsFalse(options.ConfirmationAutoAcknowledge);
            Assert.AreEqual("Yes", options.ConfirmationPreferredResult);
        }
    }
}
