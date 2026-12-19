// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    public sealed partial class TiaBridgeService
    {
        /// <summary>
        /// After a compile on an F-CPU: one notice with the main safety block of each F-runtime group and the program
        /// signatures, so the caller sees whether the safety program exists and was compiled (STA only).
        /// </summary>
        private static void AddSafetyCompileNotice(string device, object groups)
        {
            var parts = new List<string>();
            if (groups.GetType().GetProperty("runtimeGroups")?.GetValue(groups) is IEnumerable items)
            {
                foreach (var g in items)
                {
                    var name = g.GetType().GetProperty("name")?.GetValue(g) as string;
                    var main = g.GetType().GetProperty("mainSafetyBlock")?.GetValue(g) as string;
                    parts.Add(name + ": " + (string.IsNullOrEmpty(main)
                        ? "NO main safety block (the safety program is not compiled; the user reassigns it in Safety Administration)"
                        : "main safety block " + main));
                }
            }

            if (parts.Count > 0)
            {
                TiaMcpCallContext.AddNotice("Safety program of " + device + ": " + string.Join("; ", parts) + ". "
                    + DescribeSafetySignatures(groups.GetType().GetProperty("signatures")?.GetValue(groups) as IEnumerable) + ".");
            }
        }

        /// <summary>
        /// The signature part of the safety compile notice. A signature row marked missing (value 0: the F-signature does
        /// not exist or is no longer valid) is not a signature; with no valid signature the program counts as not compiled.
        /// </summary>
        internal static string DescribeSafetySignatures(IEnumerable signatureRows)
        {
            var valid = new List<string>();
            var missing = new List<string>();
            foreach (var s in signatureRows ?? new object[0])
            {
                var type = s.GetType().GetProperty("type")?.GetValue(s);
                if (s.GetType().GetProperty("missing")?.GetValue(s) is bool isMissing && isMissing)
                {
                    missing.Add(type + " missing");
                }
                else
                {
                    valid.Add(type + " " + s.GetType().GetProperty("value")?.GetValue(s));
                }
            }

            if (valid.Count == 0)
            {
                return "No program signature (safety program not compiled, or changed since the last compile)"
                    + (missing.Count > 0 ? ": " + string.Join(", ", missing) : string.Empty);
            }

            return "Signatures: " + string.Join(", ", valid.Concat(missing));
        }

        /// <summary>Project calls after which no Multiuser notice applies (the session is closed, saved or only read).</summary>
        private static readonly HashSet<string> MultiuserNoticeExempt = new HashSet<string>(StringComparer.Ordinal)
        {
            "tia.project.open",
            "tia.project.close",
            "tia.project.save",
            "tia.project.create",
            "tia.project.list",
            "tia.project.retrieve",
            "tia.project.archive"
        };

        /// <summary>
        /// After a write in a project of a Multiuser session: the uniform notice (local session: objects are marked, check in
        /// from TIA Portal; server project view or exclusive session: commit) and a warning when the session is not up to date.
        /// </summary>
        private void NoteMultiuserWrite(string normalizedMethod, IDictionary<string, string> arguments, bool? readOnly)
        {
            if (readOnly != false || _tiaPortalInstance == null
                || !normalizedMethod.StartsWith("tia.", StringComparison.Ordinal)
                || normalizedMethod.StartsWith(TiaOpennessMultiuserOperations.MethodPrefix, StringComparison.Ordinal)
                || normalizedMethod.StartsWith("tia.instance.", StringComparison.Ordinal)
                || normalizedMethod.StartsWith("tia.library.", StringComparison.Ordinal)
                || MultiuserNoticeExempt.Contains(normalizedMethod))
            {
                return;
            }

            TiaOpennessMultiuserOperations.AddWriteNotice(_tiaPortalInstance, _tiaPortalType, new StringLookupArgs(arguments).Get("path", null));
        }

        /// <summary>PLC block writes that import with Override and can recreate the main safety block (live V21).</summary>
        private static readonly HashSet<string> BlockImportMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "tia.project.plc.block.document.write",
            "tia.project.plc.block.network.write",
            "tia.project.plc.block.document.import",
            "tia.project.plc.block.import"
        };

        /// <summary>Compile calls after which the safety program state is reported.</summary>
        private static readonly HashSet<string> CompileMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "tia.project.compile",
            "tia.project.plc.block.compile"
        };

        /// <summary>
        /// After a block import on an F-CPU: adds a notice when an F-runtime group lost its main safety block, so the
        /// caller does not trust a successful compile of the standard program (STA only).
        /// </summary>
        private void WarnWhenMainSafetyBlockLost(string normalizedMethod, IDictionary<string, string> arguments)
        {
            var isCompile = CompileMethods.Contains(normalizedMethod);
            if (!(isCompile || BlockImportMethods.Contains(normalizedMethod)) || _tiaPortalInstance == null)
            {
                return;
            }

            var args = new StringLookupArgs(arguments);
            var projectKey = args.Get("path", null);
            var devices = new List<string>();
            var device = args.Get("device", null);
            if (!string.IsNullOrWhiteSpace(device))
            {
                devices.Add(device);
            }
            else
            {
                // device was defaulted to the only PLC: check every station, standard ones are skipped below.
                try
                {
                    var project = TiaOpennessProjectOperations.ResolveOpenProject(_tiaPortalInstance, _tiaPortalType, projectKey, out _);
                    foreach (var station in TiaOpennessDeviceOperations.CollectStations(project))
                    {
                        devices.Add(TiaNetworkProvisionKeys.ResolveStationDeviceKey(station.Path, station.Name ?? string.Empty));
                    }
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    WriteLog("Main safety block check skipped: " + ex.Message);
                    return;
                }
            }

            var list = new List<object>();
            foreach (var key in devices)
            {
                try
                {
                    var groups = TiaOpennessSafetyAdministrationOperations.TryListSafetyRuntimeGroups(
                        _opennessAssembly, _tiaPortalInstance, _tiaPortalType, projectKey, key);
                    if (groups == null)
                    {
                        // Standard CPU, HMI or distributed I/O without a safety program: nothing to check.
                        continue;
                    }

                    if (groups.GetType().GetProperty("runtimeGroups")?.GetValue(groups) is IEnumerable items)
                    {
                        foreach (var item in items)
                        {
                            list.Add(item);
                        }
                    }

                    if (isCompile)
                    {
                        AddSafetyCompileNotice(key, groups);
                    }
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    // The check is a courtesy after the call: an unexpected failure must not fail the call itself.
                    WriteLog("Main safety block check failed for " + key + ": " + ex.Message);
                }
            }

            foreach (var group in list)
            {
                var main = group.GetType().GetProperty("mainSafetyBlock")?.GetValue(group) as string;
                if (string.IsNullOrEmpty(main) && !isCompile)
                {
                    var name = group.GetType().GetProperty("name")?.GetValue(group) as string;
                    TiaMcpCallContext.AddNotice(
                        "F-runtime group '" + name + "' has no main safety block after this import (an import with Override "
                        + "recreates the block and drops the assignment). The safety program does not compile until the user "
                        + "selects the main safety block again in TIA Portal (Safety Administration > F-runtime groups); check "
                        + "with TiaProjectSecurity(safetyRuntimeGroupList).");
                }
            }
        }
    }
}
