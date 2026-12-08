// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Maps known TIA compiler messages (texts found live in V21 projects, English and German UI) to the next tool
    /// call, so that a client does not have to interpret the Openness text itself. Used by every compile result
    /// (TiaProject, TiaPlcSoftware, TiaHmiUnified, TiaDeviceItem and the compile after PLC imports).
    /// </summary>
    internal static class TiaCompileDiagnostics
    {
        private sealed class Rule
        {
            public Rule(string id, string pattern, string cause, string nextSteps)
            {
                Id = id;
                Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Cause = cause;
                NextSteps = nextSteps;
            }

            public string Id { get; }

            public Regex Pattern { get; }

            public string Cause { get; }

            public string NextSteps { get; }
        }

        private static readonly Rule[] Rules =
        {
            new Rule(
                "plcMasterSecret",
                @"confidential PLC configuration data|vertraulichen? PLC-Konfigurationsdaten",
                "The CPU protects confidential PLC configuration data, but no master secret password is set.",
                "Check with TiaProjectSecurity(plcMasterSecretGet). Security decision for the user: either set a master "
                + "secret password with TiaProjectSecurity(plcMasterSecretProtect) (ask the user for it), or (test projects "
                + "only) switch the protection off with TiaProjectSecurity(plcMasterSecretUnprotect). Then TiaProject(compile) "
                + "again."),
            new Rule(
                "umacFailSafeUser",
                @"runtime right:\s*Full access including fail-safe|Vollzugriff inkl(\.|usive) fehlersicher",
                "CPU firmware V4.x with user management (UMAC) requires a local user with the runtime right Full access "
                + "including fail-safe.",
                "Security decision for the user: either TiaUmacUser(userAdd) with a password and TiaUmacUser(userRoleAssign) "
                + "with role PLCFAdministrator (display name 'PLC F administrator'), or (test projects only) "
                + "TiaUmacUser(anonymousActivate), then TiaUmacUser(anonymousRoleAssign) with that role. List roles with TiaUmacRole(systemRolesList). Then "
                + "TiaProject(compile) again."),
            new Rule(
                "umacFullAccessUser",
                @"runtime right:\s*Full access(?!\s*incl)|Laufzeitrecht:?\s*Vollzugriff(?!\s*inkl)",
                "CPU firmware V4.x with user management (UMAC) requires a user with the runtime right Full access (seen "
                + "on a CPU 1511).",
                "Security decision for the user: either TiaUmacUser(userAdd) (password at least 10 characters) and "
                + "TiaUmacUser(userRoleAssign) with role PLCAdministrator (display name 'PLC administrator'), or (test projects "
                + "only) TiaUmacUser(anonymousActivate), then TiaUmacUser(anonymousRoleAssign) with that role. System roles "
                + "are assigned to users, not edited with TiaUmacRole. Then TiaProject(compile) again."),
            new Rule(
                "mainSafetyBlockMissing",
                @"does not have a valid main safety block|keinen gültigen Main-Safety-Baustein|kein gültiger Main-Safety-Baustein",
                "The F-runtime group has no main safety block. Importing the main safety block with Override (documentWrite, "
                + "networkWrite, import, documentImport) recreates it and drops this assignment (seen live in V21).",
                "Check with TiaProjectSecurity(safetyRuntimeGroupList) (mainSafetyBlock is empty). Openness V21 has no setter: "
                + "the user selects the block again in TIA Portal (Safety Administration > F-runtime groups > Main safety block). "
                + "Then TiaProject(compile) again. Keep safety logic in a separate F-FB called by the main safety block, so "
                + "later edits do not touch the main safety block."),
            new Rule(
                "recompilePlc",
                @"recompile your PLC|übersetzen Sie (die|Ihre) (PLC|CPU) erneut",
                "The certificate configuration of the CPU changed (e.g. after the master secret or UMAC settings).",
                "Compile the PLC once more: TiaDeviceItem(compile) on the CPU or TiaProject(compile); the message disappears "
                + "on the second pass."),
            new Rule(
                "accessLevelPassword",
                @"password for full access \(no protection\) must be set|Passwort für Vollzugriff",
                "The CPU protection level is above full access, but the full-access password is missing.",
                "TiaProjectSecurity(accessLevelGet), then TiaProjectSecurity(accessLevelSet) with passwordsJson "
                + "{\"FullAccess\":\"...\"} (ask the user for the password) or accessLevel FullAccess. On CPU firmware V4.x the "
                + "protection levels are replaced by UMAC users and roles (TiaUmacUser)."),
            new Rule(
                "hmiRuntimePassword",
                @"password security concept|password confirmation does not match|Passwort(bestätigung| entspricht nicht)",
                "A password required by the security policy is missing or invalid. For a WinCC Unified panel (path "
                + "<HMI> > Runtime settings) this is the secure transfer password: TIA validates the attributes "
                + "SecureTransferPassword and ConfirmSecureTransferPassword of the runtime settings, which the V21 Openness "
                + "API does not expose, and the obligation cannot be switched off through Openness either (checked with "
                + "TIA Portal V21).",
                "Ask the user to enter the transfer password and its confirmation in TIA Portal (HMI device > Runtime "
                + "settings); see tia-mcp://docs/hmi-unified-runtime-settings. No tool can set it. Then TiaProject(compile) "
                + "again."),
            new Rule(
                "cpuDisplayPassword",
                @"CPU display does not contain any password protection|Display.*kein.*Passwortschutz",
                "Warning only: the S7-1500 display has no password.",
                "Optional: TiaProjectSecurity(displayPasswordSet) with a password from the user."),
            new Rule(
                "hmiUserManagementRight",
                @"function right\s*.User management.|Funktionsrecht\s*.Benutzerverwaltung.",
                "Warning: no user of the project has the HMI function right User management, so user data cannot be "
                + "changed in WinCC Unified runtime.",
                "TiaUmacUser(usersList), then TiaUmacUser(userRoleAssign) with an existing administrator as user and role "
                + "HMIAdministrator (display name 'HMI Administrator'; it holds User management, the warning disappeared live "
                + "in V21). Then TiaProject(compile) again."),
            new Rule(
                "outputMaybeUninitialized",
                @"might not be initiali[sz]ed|möglicherweise nicht initialisiert",
                "Warning: an output, in/out or temporary variable of the block is not written in every branch, so it can "
                + "keep an old or undefined value.",
                "Decide per variable whether that is intended. Do not silence the warning with a blanket assignment at the "
                + "start of the block: it hides logic errors. Read the block with TiaPlcSoftware(documentGet) and check the "
                + "other outputs too; one that is never assigned gives no such warning. Then compile again."),
            new Rule(
                "inconsistentObjects",
                @"\binconsistent\b|nicht konsistent|inkonsistent",
                "Objects are inconsistent, typically after imports or interface changes.",
                "TiaPlcSoftware(compile) for the PLC program (it compiles dependent blocks), then TiaProject(compile).")
        };

        /// <summary>Rule id and next-step prose, for the documentation cross-reference tests.</summary>
        internal static IEnumerable<(string Id, string Text)> RuleTexts => Rules.Select(r => (r.Id, r.Cause + " " + r.NextSteps));

        /// <summary>
        /// One entry per matched rule: id, cause, nextSteps, number of matching messages and the first message.
        /// Empty when no message is known.
        /// </summary>
        public static List<object> Diagnose(IEnumerable<object> messages)
        {
            var hits = new List<(Rule Rule, string Path, string Description)>();
            foreach (var message in messages ?? Enumerable.Empty<object>())
            {
                var description = ReadString(message, "description");
                if (string.IsNullOrWhiteSpace(description))
                {
                    continue;
                }

                var rule = Rules.FirstOrDefault(r => r.Pattern.IsMatch(description));
                if (rule != null)
                {
                    hits.Add((rule, ReadString(message, "path"), description));
                }
            }

            return hits
                .GroupBy(h => h.Rule)
                .Select(g => (object)new
                {
                    id = g.Key.Id,
                    cause = g.Key.Cause,
                    nextSteps = g.Key.NextSteps,
                    count = g.Count(),
                    example = new { path = g.First().Path, description = g.First().Description }
                })
                .ToList();
        }

        /// <summary>Short hint for a compile result with errors: the matched next steps, or a generic pointer.</summary>
        public static string Hint(int errorCount, IReadOnlyCollection<object> diagnoses)
        {
            if (diagnoses != null && diagnoses.Count > 0)
            {
                return "Known causes found; follow diagnoses[].nextSteps.";
            }

            return errorCount > 0
                ? "Read messages[].path and description; fix the object with the tool of its family (TiaPlcSoftware, "
                  + "TiaHmiUnified, TiaDeviceItem) and compile again."
                : null;
        }

        private static string ReadString(object o, string property)
        {
            return o?.GetType().GetProperty(property)?.GetValue(o, null) as string;
        }
    }
}
