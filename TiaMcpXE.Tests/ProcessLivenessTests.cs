// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class ProcessLivenessTests
    {
        /// <summary>READ_CONTROL, SYNCHRONIZE and PROCESS_QUERY_LIMITED_INFORMATION: what stays towards an elevated process.</summary>
        private const int RightsTowardsElevatedProcess = 0x00020000 | 0x00100000 | 0x1000;

        private const uint DaclSecurityInformation = 4;

        [TestMethod]
        public void ProcessWithHigherRightsCountsAsRunningUntilItEnds()
        {
            // 0.1.5: TIA Portal elevated, TiaMcpXE not: attach succeeded, then Process.HasExited threw "Access is denied".
            using (var child = StartChild())
            {
                try
                {
                    RestrictLikeElevated(child);
                    using (var other = Process.GetProcessById(child.Id))
                    {
                        Assert.ThrowsException<Win32Exception>(() => other.HasExited, "the restriction must reproduce the refusal");
                        Assert.IsFalse(ProcessLiveness.HasExited(other));
                        Assert.IsTrue(ProcessLiveness.IsRunning(child.Id));
                        Assert.IsNotNull(TiaInstanceStateStore.ProcessStartTime(child.Id));
                        StringAssert.EndsWith(ProcessLiveness.ExecutablePath(child.Id).ToLowerInvariant(), @"\ping.exe",
                            "without the path the TIA Portal version of an elevated process is unknown");

                        child.Kill();
                        Assert.IsTrue(child.WaitForExit(5000));
                        Assert.IsTrue(ProcessLiveness.HasExited(other));
                    }
                }
                finally
                {
                    if (!child.HasExited)
                    {
                        child.Kill();
                    }
                }
            }
        }

        [TestMethod]
        public void UnknownProcessIdIsNotRunning()
        {
            // Process ids are multiples of 4.
            Assert.IsFalse(ProcessLiveness.IsRunning(int.MaxValue));
            Assert.IsNull(ProcessLiveness.ExecutablePath(int.MaxValue));
        }

        private static Process StartChild()
        {
            return Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true });
        }

        private static void RestrictLikeElevated(Process process)
        {
            var acl = new DiscretionaryAcl(false, false, 1);
            acl.AddAccess(AccessControlType.Allow, new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                RightsTowardsElevatedProcess, InheritanceFlags.None, PropagationFlags.None);
            var descriptor = new CommonSecurityDescriptor(false, false, ControlFlags.DiscretionaryAclPresent, null, null, null, acl);
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            if (!SetKernelObjectSecurity(process.Handle, DaclSecurityInformation, bytes))
            {
                throw new Win32Exception();
            }
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetKernelObjectSecurity(IntPtr handle, uint securityInformation, byte[] securityDescriptor);
    }
}
