// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The TIA Portal "Openness access" security dialog is confirmed only with the development switch, while TIA Portal
    /// confirmations during MCP calls are acknowledged by default; plus the validation of the allowed PLC addresses
    /// edited in the safety settings.
    /// </summary>
    [TestClass]
    public sealed class DevelopmentDialogSwitchTests
    {
        private static readonly string[] Variables =
        {
            "TIA_OPENNESS_NO_AUTO_DISMISS", "TIA_OPENNESS_AUTO_DISMISS", "TIA_OPENNESS_DISMISS_REMEMBER",
            "TIA_OPENNESS_NO_CONFIRMATION", "TIA_OPENNESS_HEADLESS"
        };

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var name in Variables)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }

        [TestMethod]
        public void OnlyTheOpennessAccessDialogWaitsForTheUserByDefault()
        {
            var options = TiaConnectOptions.FromEnvironmentOrDefault();
            Assert.AreEqual(TiaOpennessAccessDialogAction.None, options.GetEffectiveOpennessAccessDialogAction());
            Assert.IsTrue(options.GetEffectiveConfirmationAutoAcknowledge(), "Confirmations during MCP calls are acknowledged.");
        }

        [TestMethod]
        public void TheDevelopmentSwitchConfirmsTheOpennessAccessDialog()
        {
            Environment.SetEnvironmentVariable("TIA_OPENNESS_AUTO_DISMISS", "1");
            var options = TiaConnectOptions.FromEnvironmentOrDefault();
            Assert.AreEqual(TiaOpennessAccessDialogAction.AcceptOnce, options.GetEffectiveOpennessAccessDialogAction());

            Environment.SetEnvironmentVariable("TIA_OPENNESS_NO_AUTO_DISMISS", "1");
            Assert.AreEqual(TiaOpennessAccessDialogAction.None, options.GetEffectiveOpennessAccessDialogAction(), "NO_AUTO_DISMISS wins.");
        }

        [TestMethod]
        public void AllowedAddressValidationAcceptsAddressesAndNetworksOnly()
        {
            foreach (var valid in new[] { "198.51.100.240", " 198.51.100.240/31 ", "198.18.0.0/15", "0.0.0.0/0" })
            {
                Assert.IsTrue(AllowedTargetAddresses.IsValidEntry(valid), valid);
            }

            foreach (var invalid in new[] { "300.1.1.1", "plc.local", "203.0.113.1/33", "1", "203.0.113.1/x", "", null })
            {
                Assert.IsFalse(AllowedTargetAddresses.IsValidEntry(invalid), invalid ?? "null");
            }
        }
    }
}
