// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaCompileDiagnosticsTests
    {
        private static object Message(string path, string description)
        {
            return new { path, state = "Error", description };
        }

        private static List<string> Ids(IEnumerable<object> diagnoses)
        {
            return diagnoses.Select(d => JsonDocument.Parse(JsonSerializer.Serialize(d)).RootElement.GetProperty("id").GetString()).ToList();
        }

        [TestMethod]
        public void KnownV21MessagesMapToTheirRule()
        {
            // Texts as TIA Portal V21 reported them for the pump test project.
            var messages = new[]
            {
                Message("PLC_1", "Password for confidential PLC configuration data is not configured in the PLC."),
                Message("PLC_1", "The PLC communication certificate cannot be configured without the password for confidential PLC configuration data. Enter the password."),
                Message("PLC_1", "At least one local user must have the following runtime right: Full access including fail-safe"),
                Message("PLC_1 > Safety", "The F-runtime group \"F-runtime group 1\" does not have a valid main safety block."),
                Message("PLC_1", "Invalid certificate configuration, please recompile your PLC 'PLC_1'."),
                Message("PLC_1", "If access control via access level is enabled and a higher access level (= access without login) than full access (no protection) is set, the password for full access (no protection) must be set."),
                Message("HMI_RT_1", "The entered password does not comply with the password security concept: At least one special character."),
                Message("PLC_1", "The S7-1500 CPU display does not contain any password protection.")
            };

            var diagnoses = TiaCompileDiagnostics.Diagnose(messages);

            CollectionAssert.AreEqual(
                new[] { "plcMasterSecret", "umacFailSafeUser", "mainSafetyBlockMissing", "recompilePlc", "accessLevelPassword", "hmiRuntimePassword", "cpuDisplayPassword" },
                Ids(diagnoses));
            var masterSecret = JsonDocument.Parse(JsonSerializer.Serialize(diagnoses[0])).RootElement;
            Assert.AreEqual(2, masterSecret.GetProperty("count").GetInt32());
        }

        [TestMethod]
        public void FullAccessOnAStandardCpuHasItsOwnRule()
        {
            // Live test, CPU 1511-1 PN V4.1: without a rule the model needed four calls.
            var diagnoses = TiaCompileDiagnostics.Diagnose(new[]
            {
                Message("PLC1 > Users and roles", "At least one user must have the following runtime right: Full access")
            });

            CollectionAssert.AreEqual(new[] { "umacFullAccessUser" }, Ids(diagnoses));
            StringAssert.Contains(JsonSerializer.Serialize(diagnoses[0]), "PLCAdministrator");
        }

        [TestMethod]
        public void LiveTestPumpWarningsHaveRules()
        {
            // Texts as TIA Portal V21 reported them (typographic quotes around User management).
            var diagnoses = TiaCompileDiagnostics.Diagnose(new[]
            {
                Message("HMI_1", "The configuration is missing a user with the function right “User management”. User data cannot be changed in runtime"),
                Message("PLC_1 > Program blocks > PumpControl (FB1) > 44", "The parameter '#outPumpRun' might not be initialized."),
                Message("HMI_1 > Runtime settings", "The entered password confirmation does not match the password. ")
            });

            CollectionAssert.AreEqual(new[] { "hmiUserManagementRight", "outputMaybeUninitialized", "hmiRuntimePassword" }, Ids(diagnoses));
            var text = JsonSerializer.Serialize(diagnoses);
            StringAssert.Contains(text, "HMIAdministrator");
            StringAssert.Contains(text, "SecureTransferPassword");
        }

        [TestMethod]
        public void UnknownMessagesGiveNoDiagnosisButAGenericHint()
        {
            var diagnoses = TiaCompileDiagnostics.Diagnose(new[] { Message("FB1", "Network 2: operand not defined.") });

            Assert.AreEqual(0, diagnoses.Count);
            StringAssert.Contains(TiaCompileDiagnostics.Hint(1, diagnoses), "messages[]");
            Assert.IsNull(TiaCompileDiagnostics.Hint(0, diagnoses));
        }
    }
}
