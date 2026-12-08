// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>What was read about the security settings of one CPU (see <see cref="TiaOpennessPlcSecurityProbe"/>).</summary>
    internal sealed class PlcSecurityFacts
    {
        public string Device { get; set; }

        /// <summary>PlcMasterSecretConfigurator.MasterSecretConfiguration (None, WithPassword, WithoutPassword, ...); null when unreadable.</summary>
        public string MasterSecretConfiguration { get; set; }

        /// <summary>True when the CPU offers the UMAC runtime right Full access (the CPU uses user management).</summary>
        public bool UsesUmac { get; set; }

        /// <summary>False when a role's rights could not be read; then no full-access gap is claimed.</summary>
        public bool FullAccessKnown { get; set; } = true;

        /// <summary>Active project users whose roles grant Full access on this CPU.</summary>
        public List<string> FullAccessUsers { get; set; } = new List<string>();

        public bool AnonymousActive { get; set; }

        /// <summary>PlcAccessLevelProvider.PlcProtectionAccessLevel (CPUs with protection levels); null without provider or unreadable.</summary>
        public string AccessLevel { get; set; }

        /// <summary>
        /// True when the protection level passwords are known to be unset (a CPU that was just created). Openness offers no
        /// read of the password state, so an existing CPU is judged only by its compile diagnoses.
        /// </summary>
        public bool AccessLevelPasswordsUnset { get; set; }

        public bool AnonymousHasFullAccess { get; set; }

        /// <summary>TiaCompileDiagnostics ids found by compiling the CPU (only filled when a compile ran).</summary>
        public List<string> CompileDiagnosisIds { get; set; } = new List<string>();

        /// <summary>Reads that failed; reported so a missing fact is never mistaken for a clean state.</summary>
        public List<string> ProbeErrors { get; set; } = new List<string>();
    }

    /// <summary>
    /// Pure rules that turn <see cref="PlcSecurityFacts"/> into the missing prerequisites and the options to fix them
    /// (user test: an HMI connection to a new CPU 1514SP FW V4.1 failed 20 times because the CPU did not compile:
    /// master secret WithoutPassword and no UMAC user with Full access).
    /// </summary>
    internal static class PlcSecurityGuidancePlanner
    {
        internal const string FullAccessRole = "PLCAdministrator";
        private const string UserPlaceholder = "<user name>";
        private const string PasswordPlaceholder = "<ask the user>";

        /// <summary>True when the master secret setting blocks the CPU compile.</summary>
        internal static bool MasterSecretBlocks(PlcSecurityFacts facts) =>
            facts != null
            && (string.Equals(facts.MasterSecretConfiguration, "WithoutPassword", StringComparison.OrdinalIgnoreCase)
                || facts.CompileDiagnosisIds.Contains("plcMasterSecret"));

        /// <summary>True when the CPU uses UMAC and no active user (named or anonymous) has Full access.</summary>
        internal static bool FullAccessMissing(PlcSecurityFacts facts) =>
            facts != null
            && ((facts.UsesUmac && facts.FullAccessKnown && facts.FullAccessUsers.Count == 0 && !facts.AnonymousHasFullAccess)
                || facts.CompileDiagnosisIds.Contains("umacFullAccessUser"));

        /// <summary>
        /// True when the protection level is stricter than full access but the full-access password is missing (live test
        /// the filling station test: a new CPU 1515-2 PN V2.9 had NoAccess without passwords and failed to compile).
        /// </summary>
        internal static bool AccessLevelPasswordMissing(PlcSecurityFacts facts) =>
            facts != null
            && ((!facts.UsesUmac && facts.AccessLevelPasswordsUnset
                    && TiaOpennessDeviceOperations.AccessLevelStrictness(facts.AccessLevel) > TiaOpennessDeviceOperations.AccessLevelStrictness("FullAccess"))
                || facts.CompileDiagnosisIds.Contains("accessLevelPassword"));

        /// <summary>One sentence per missing prerequisite; empty when the CPU security settings do not block it.</summary>
        internal static List<string> Missing(PlcSecurityFacts facts)
        {
            var missing = new List<string>();
            if (facts == null)
            {
                return missing;
            }

            var device = "'" + facts.Device + "'";
            if (MasterSecretBlocks(facts))
            {
                missing.Add("CPU " + device + ": 'Protect confidential PLC configuration data' is on without a master secret "
                    + "password (MasterSecretConfiguration " + (facts.MasterSecretConfiguration ?? "unknown")
                    + "); the CPU does not compile in this state.");
            }

            if (FullAccessMissing(facts))
            {
                missing.Add("CPU " + device + ": no active user has the runtime right Full access (user management UMAC); "
                    + "the CPU does not compile without one.");
            }

            if (AccessLevelPasswordMissing(facts))
            {
                missing.Add("CPU " + device + ": the protection level is " + (facts.AccessLevel ?? "above full access")
                    + " but the password for full access is not set; the CPU does not compile in this state.");
            }

            if (facts.CompileDiagnosisIds.Contains("umacFailSafeUser"))
            {
                missing.Add("CPU " + device + ": no active user has the runtime right Full access including fail-safe "
                    + "(role PLCFAdministrator).");
            }

            return missing;
        }

        /// <summary>
        /// A secure option (master secret password, named user with role PLCAdministrator) and a quick option for test
        /// projects (protection off, anonymous user with role PLCAdministrator); empty when nothing is missing.
        /// </summary>
        internal static List<McpGuidanceOption> Options(PlcSecurityFacts facts)
        {
            var options = new List<McpGuidanceOption>();
            if (facts == null)
            {
                return options;
            }

            var masterSecret = MasterSecretBlocks(facts);
            var fullAccess = FullAccessMissing(facts);
            var accessLevelPassword = AccessLevelPasswordMissing(facts);
            if (!masterSecret && !fullAccess && !accessLevelPassword)
            {
                return options;
            }

            var device = facts.Device;
            var secure = new List<McpGuidanceCall>();
            var quick = new List<McpGuidanceCall>();
            if (masterSecret)
            {
                secure.Add(new McpGuidanceCall("TiaProjectSecurity", "plcMasterSecretProtect",
                    McpGuidance.Args(("device", device), ("password", PasswordPlaceholder))));
                quick.Add(new McpGuidanceCall("TiaProjectSecurity", "plcMasterSecretUnprotect",
                    McpGuidance.Args(("device", device))));
            }

            if (fullAccess)
            {
                secure.Add(new McpGuidanceCall("TiaUmacUser", "userAdd",
                    McpGuidance.Args(("user", UserPlaceholder), ("password", PasswordPlaceholder))));
                secure.Add(new McpGuidanceCall("TiaUmacUser", "userRoleAssign",
                    McpGuidance.Args(("user", UserPlaceholder), ("role", FullAccessRole))));
                if (!facts.AnonymousActive)
                {
                    quick.Add(new McpGuidanceCall("TiaUmacUser", "anonymousActivate"));
                }

                quick.Add(new McpGuidanceCall("TiaUmacUser", "anonymousRoleAssign",
                    McpGuidance.Args(("role", FullAccessRole))));
            }

            if (accessLevelPassword)
            {
                secure.Add(new McpGuidanceCall("TiaProjectSecurity", "accessLevelSet",
                    McpGuidance.Args(("device", device), ("passwordsJson", "{\"FullAccess\":\"" + PasswordPlaceholder + "\"}"))));
                quick.Add(new McpGuidanceCall("TiaProjectSecurity", "accessLevelSet",
                    McpGuidance.Args(("device", device), ("accessLevel", "FullAccess"))));
            }

            var lowered = new List<string>();
            if (masterSecret)
            {
                lowered.Add("confidential PLC configuration data (keys, certificates, passwords) are stored unencrypted");
            }

            if (fullAccess)
            {
                lowered.Add("everyone who reaches the CPU gets full access without logging on");
            }

            if (accessLevelPassword)
            {
                lowered.Add("the CPU has no access protection (protection level full access)");
            }

            options.Add(new McpGuidanceOption(
                "secure",
                "Protection stays on. Ask the user for the passwords (user password at least 10 characters); downloads "
                + "and online access to the CPU then need them.",
                secure.ToArray()));
            options.Add(new McpGuidanceOption(
                "testOnly",
                "Lowers security: " + string.Join(" and ", lowered) + ". Only for test projects, and only when the user agrees.",
                quick.ToArray()));
            return options;
        }

        /// <summary>Compact security state of the CPU for result <c>context</c>.</summary>
        internal static object Context(PlcSecurityFacts facts)
        {
            if (facts == null)
            {
                return null;
            }

            return new
            {
                device = facts.Device,
                masterSecretConfiguration = facts.MasterSecretConfiguration,
                usesUmac = facts.UsesUmac,
                fullAccessUsers = facts.FullAccessUsers.Count == 0 ? null : facts.FullAccessUsers,
                anonymousActive = facts.AnonymousActive,
                anonymousHasFullAccess = facts.AnonymousHasFullAccess,
                accessLevel = facts.AccessLevel,
                compileDiagnoses = facts.CompileDiagnosisIds.Count == 0 ? null : facts.CompileDiagnosisIds,
                probeErrors = facts.ProbeErrors.Count == 0 ? null : facts.ProbeErrors
            };
        }

        /// <summary>True when a role or right name stands for the runtime right Full access (not the fail-safe variant).</summary>
        internal static bool IsFullAccessRight(string name, string identifier)
        {
            foreach (var text in new[] { name, identifier })
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var compact = new string(text.Where(char.IsLetter).ToArray());
                if (compact.EndsWith("FullAccess", StringComparison.OrdinalIgnoreCase)
                    || compact.Equals("Vollzugriff", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
