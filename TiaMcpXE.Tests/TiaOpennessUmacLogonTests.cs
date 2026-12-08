// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaOpennessUmacLogonTests
    {
        public enum UmacUserType
        {
            Project,
            Global
        }

        /// <summary>Stand-in for Siemens.Engineering.UmacCredentials (Name, Type, SetPassword).</summary>
        public sealed class UmacCredentials
        {
            public string Name { get; set; }

            public UmacUserType Type { get; set; }

            public string Password { get; private set; }

            public void SetPassword(SecureString password)
            {
                var ptr = Marshal.SecureStringToBSTR(password);
                try
                {
                    Password = Marshal.PtrToStringBSTR(ptr);
                }
                finally
                {
                    Marshal.ZeroFreeBSTR(ptr);
                }
            }
        }

        public delegate void UmacDelegate(UmacCredentials credentials);

        public sealed class ProjectComposition
        {
            public void Open(FileInfo path)
            {
            }

            public void Open(FileInfo path, UmacDelegate umacDelegate)
            {
            }
        }

        [TestMethod]
        public void DelegateFillsTheCredentialsTiaAsksFor()
        {
            // A protected project opens only with Open(FileInfo, UmacDelegate).
            var logon = TiaOpennessUmacLogon.Create("Admin", "Secret#1", "Global");
            var method = TiaOpennessUmacLogon.FindUmacOverload(typeof(ProjectComposition), "Open", typeof(FileInfo));
            Assert.IsNotNull(method);

            var callback = (UmacDelegate)logon.ToDelegate(method.GetParameters()[1].ParameterType);
            var credentials = new UmacCredentials();
            callback(credentials);

            Assert.IsTrue(logon.Requested);
            Assert.AreEqual("Admin", credentials.Name);
            Assert.AreEqual(UmacUserType.Global, credentials.Type);
            Assert.AreEqual("Secret#1", credentials.Password);
        }

        [TestMethod]
        public void NoUserMeansNoLogonAndPasswordAloneIsRejected()
        {
            Assert.IsNull(TiaOpennessUmacLogon.Create(null, null, null));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessUmacLogon.Create(null, "Secret#1", null));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessUmacLogon.Create("Admin", "Secret#1", "Local"));
        }
    }
}
