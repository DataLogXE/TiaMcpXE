// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Security.Principal;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Checks whether the Windows user running the server belongs to the local group "Siemens TIA Openness", which TIA
    /// Portal requires before an Openness client may attach (the server checks it and says so).
    /// The check reads the user's logon token, so a membership added after logon only counts after signing out and in.
    /// </summary>
    public static class TiaOpennessGroup
    {
        /// <summary>Name of the local group the TIA Portal setup creates for Openness users.</summary>
        public const string GroupName = "Siemens TIA Openness";

        /// <summary>Result of <see cref="Check"/>.</summary>
        public sealed class Status
        {
            /// <summary>true member, false not a member or the group is missing, null not determinable.</summary>
            public bool? IsMember { get; set; }

            /// <summary>false when the group does not exist on this computer (TIA Portal or Openness not installed).</summary>
            public bool GroupExists { get; set; }

            /// <summary>Windows account the check ran for.</summary>
            public string User { get; set; }

            /// <summary>What the user has to do; null when nothing is needed.</summary>
            public string Guidance { get; set; }
        }

        private static readonly Lazy<Status> CurrentUser = new Lazy<Status>(Check);

        /// <summary>Result for the server process; the logon token does not change while the process runs.</summary>
        public static Status ForCurrentProcess => CurrentUser.Value;

        /// <summary>Checks the current Windows user.</summary>
        public static Status Check()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    return Evaluate(identity.Name, () => new NTAccount(GroupName).Translate(typeof(SecurityIdentifier)) as SecurityIdentifier,
                        sid => new WindowsPrincipal(identity).IsInRole(sid));
                }
            }
            catch (SystemException ex)
            {
                System.Diagnostics.Trace.WriteLine("TiaMcpXE: Openness group check failed: " + ex.Message);
                return new Status { IsMember = null, GroupExists = true, Guidance = null };
            }
        }

        /// <summary>Testable core of <see cref="Check"/>.</summary>
        internal static Status Evaluate(string user, Func<SecurityIdentifier> resolveGroup, Func<SecurityIdentifier, bool> isInRole)
        {
            SecurityIdentifier sid;
            try
            {
                sid = resolveGroup();
            }
            catch (IdentityNotMappedException)
            {
                sid = null;
            }

            if (sid == null)
            {
                return new Status
                {
                    IsMember = false,
                    GroupExists = false,
                    User = user,
                    Guidance = "The Windows group \"" + GroupName + "\" does not exist on this computer: install TIA Portal with "
                        + "the Openness option (TIA Portal setup, Options > TIA Openness), then add " + user + " to the group, "
                        + "sign out of Windows and sign in again."
                };
            }

            var member = isInRole(sid);
            return new Status
            {
                IsMember = member,
                GroupExists = true,
                User = user,
                Guidance = member
                    ? null
                    : "The Windows user " + user + " is not in the group \"" + GroupName + "\", so TIA Portal refuses Openness "
                        + "access. Add the user in Computer Management > Local Users and Groups > Groups (or ask an administrator: "
                        + "net localgroup \"" + GroupName + "\" \"" + user + "\" /add), then sign out of Windows and sign in again "
                        + "and restart the TiaMcpXE server."
            };
        }
    }
}
