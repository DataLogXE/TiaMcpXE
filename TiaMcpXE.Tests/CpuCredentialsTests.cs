// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class CpuCredentialsTests
    {
        [TestMethod]
        public void PasswordConfigurationsGetThePasswordAsSecureString()
        {
            var configuration = new StubPasswordConfiguration();
            var credentials = TiaOpennessDownloadSupport.CpuCredentials.From("secret", null, null);
            Assert.AreEqual("passwordSet", TiaOpennessDownloadSupport.AnswerCredentials(configuration, credentials));
            Assert.AreEqual("secret", configuration.Received);
        }

        [TestMethod]
        public void AuthenticationGetsUserTypeNameAndPassword()
        {
            var configuration = new StubAuthenticationConfiguration();
            var action = TiaOpennessDownloadSupport.AnswerCredentials(
                configuration, TiaOpennessDownloadSupport.CpuCredentials.From("pw", "Operator", null));
            StringAssert.Contains(action, "ProjectUser");
            Assert.IsFalse(action.Contains("pw"), "the password never appears in the log");
            Assert.AreEqual("Operator", configuration.OnlineCredentials.Name);
            Assert.AreEqual(StubUserType.ProjectUser, configuration.OnlineCredentials.Type);
            Assert.AreEqual("pw", configuration.OnlineCredentials.Received);
        }

        [TestMethod]
        public void WithoutCredentialsTheRequestIsOnlyReported()
        {
            Assert.AreEqual("passwordRequired", TiaOpennessDownloadSupport.AnswerCredentials(new StubPasswordConfiguration(), null));
            Assert.IsNull(TiaOpennessDownloadSupport.AnswerCredentials(new object(), null));
        }

        [TestMethod]
        public void MasterSecretAndBlockBindingGetOnlyTheirOwnPassword()
        {
            var credentials = TiaOpennessDownloadSupport.CpuCredentials.From("access", null, null, "secret", "binding");
            var master = new PlcMasterSecretPassword();
            var binding = new BlockBindingPassword();
            var access = new StubPasswordConfiguration();
            Assert.AreEqual("passwordSet", TiaOpennessDownloadSupport.AnswerCredentials(master, credentials));
            Assert.AreEqual("passwordSet", TiaOpennessDownloadSupport.AnswerCredentials(binding, credentials));
            Assert.AreEqual("passwordSet", TiaOpennessDownloadSupport.AnswerCredentials(access, credentials));
            Assert.AreEqual("secret", master.Received);
            Assert.AreEqual("binding", binding.Received);
            Assert.AreEqual("access", access.Received);
        }

        [TestMethod]
        public void AMissingPasswordOfAKindIsReportedAndNotReplacedByAnother()
        {
            var credentials = TiaOpennessDownloadSupport.CpuCredentials.From("access", null, null);
            var master = new PlcMasterSecretPassword();
            Assert.AreEqual(
                "passwordRequired (pass masterSecretPassword)", TiaOpennessDownloadSupport.AnswerCredentials(master, credentials));
            Assert.IsNull(master.Received, "the CPU access password is never sent as master secret");

            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>
            {
                TiaOpennessDownloadSupport.Handle(new StubPasswordConfiguration(), false, credentials),
                TiaOpennessDownloadSupport.Handle(master, false, credentials)
            };
            CollectionAssert.AreEqual(
                new[] { "PlcMasterSecretPassword: passwordRequired (pass masterSecretPassword)" },
                TiaOpennessDownloadSupport.CredentialIssues(log));
        }

        [TestMethod]
        public void ARejectedPasswordIsReportedAsError()
        {
            var action = TiaOpennessDownloadSupport.AnswerCredentials(
                new RejectingPasswordConfiguration(), TiaOpennessDownloadSupport.CpuCredentials.From("wrong", null, null));
            StringAssert.StartsWith(action, "error: ");
            StringAssert.Contains(action, "The password provided is invalid");
            Assert.AreEqual(1, TiaOpennessDownloadSupport.CredentialIssues(new[]
            {
                new TiaOpennessDownloadSupport.ConfigurationLogEntry { Type = "ModuleWriteAccessPassword", Action = action }
            }).Length);
        }

        [TestMethod]
        public void MasterSecretAloneCreatesCredentials()
        {
            Assert.IsNull(TiaOpennessDownloadSupport.CpuCredentials.From(null, null, null, null, null));
            Assert.IsNotNull(TiaOpennessDownloadSupport.CpuCredentials.From(null, null, null, "secret"));
        }

        private static string Plain(SecureString secure)
        {
            var pointer = Marshal.SecureStringToGlobalAllocUnicode(secure);
            try
            {
                return Marshal.PtrToStringUni(pointer);
            }
            finally
            {
                Marshal.ZeroFreeGlobalAllocUnicode(pointer);
            }
        }

        public enum StubUserType
        {
            None,
            ProjectUser,
            PasswordOnly
        }

        public sealed class StubPasswordConfiguration
        {
            public string Received { get; private set; }

            public void SetPassword(SecureString password)
            {
                Received = Plain(password);
            }
        }

        public sealed class PlcMasterSecretPassword
        {
            public string Received { get; private set; }

            public void SetPassword(SecureString password)
            {
                Received = Plain(password);
            }
        }

        public sealed class BlockBindingPassword
        {
            public string Received { get; private set; }

            public void SetPassword(SecureString password)
            {
                Received = Plain(password);
            }
        }

        public sealed class RejectingPasswordConfiguration
        {
            public void SetPassword(SecureString password)
            {
                throw new InvalidOperationException("The password provided is invalid");
            }
        }

        public sealed class StubCredentials
        {
            public string Name { get; set; }

            public StubUserType Type { get; set; }

            public string Received { get; private set; }

            public void SetPassword(SecureString password)
            {
                Received = Plain(password);
            }
        }

        public sealed class StubAuthenticationConfiguration
        {
            public StubCredentials OnlineCredentials { get; } = new StubCredentials();
        }
    }
}
