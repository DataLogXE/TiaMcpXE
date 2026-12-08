// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reads the CPU security settings that keep a CPU from compiling (master secret, UMAC user with Full access), so
    /// that a failing operation can name the real blocker instead of the Openness exception text.
    /// </summary>
    internal static class TiaOpennessPlcSecurityProbe
    {
        private const int MaxCompileErrors = 5;

        /// <summary>
        /// Reads the master secret setting and the UMAC users of <paramref name="cpuItem"/>. Failed reads go to
        /// <see cref="PlcSecurityFacts.ProbeErrors"/>.
        /// </summary>
        internal static PlcSecurityFacts Probe(Assembly asm, object project, object plcDevice, string deviceName, object cpuItem)
        {
            var facts = new PlcSecurityFacts { Device = deviceName };
            try
            {
                facts.MasterSecretConfiguration = cpuItem == null
                    ? null
                    : TiaOpennessPlcMasterSecretOperations.TryReadMasterSecretConfiguration(asm, cpuItem);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                facts.ProbeErrors.Add("Master secret not readable: " + Unwrap(ex).Message);
            }

            try
            {
                TiaOpennessUmacOperations.ReadFullAccessState(asm, project, plcDevice, facts);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                facts.FullAccessKnown = false;
                facts.ProbeErrors.Add("UMAC users not readable: " + Unwrap(ex).Message);
            }

            try
            {
                facts.AccessLevel = cpuItem == null ? null : TiaOpennessDeviceOperations.TryReadAccessLevel(cpuItem);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                facts.ProbeErrors.Add("Protection level not readable: " + Unwrap(ex).Message);
            }

            return facts;
        }

        /// <summary>Probe for the CPU of a whole station (first CPU DeviceItem); null when the station has no CPU.</summary>
        internal static PlcSecurityFacts ProbeStation(Assembly asm, object project, object device, string deviceName)
        {
            var cpu = TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(device, asm).FirstOrDefault();
            return cpu == null ? null : Probe(asm, project, device, deviceName, cpu);
        }

        /// <summary>
        /// Compiles whole stations (hardware and software, like TiaProject(compile) per device) and adds the matched
        /// compile diagnoses and the first error messages. Returns the names of the compiled stations.
        /// </summary>
        internal static List<string> CompileStations(
            Assembly asm, IEnumerable<(object Device, string Name)> stations, PlcSecurityFacts facts, List<string> compileErrors)
        {
            var compiled = new List<string>();
            foreach (var (device, name) in stations)
            {
                if (CompileStation(asm, device, name, facts, compileErrors))
                {
                    compiled.Add("'" + name + "'");
                }
            }

            return compiled;
        }

        private static bool CompileStation(Assembly asm, object device, string name, PlcSecurityFacts facts, List<string> compileErrors)
        {
            try
            {
                var compilable = TiaOpennessProjectOperations.GetCompilableService(
                    device, TiaOpennessProjectOperations.ResolveCompilableType(asm));
                if (compilable == null)
                {
                    facts.ProbeErrors.Add("Station '" + name + "' offers no ICompilable service; it was not compiled.");
                    return false;
                }

                var result = TiaOpennessProjectOperations.CompileViaICompilable(compilable);
                foreach (var diagnosis in result.Diagnoses ?? new List<object>())
                {
                    if (diagnosis.GetType().GetProperty("id")?.GetValue(diagnosis, null) is string id)
                    {
                        facts.CompileDiagnosisIds.Add(id);
                    }
                }

                if (compileErrors != null)
                {
                    compileErrors.AddRange(result.Messages
                        .Where(m => (m.GetType().GetProperty("state")?.GetValue(m, null) as string ?? string.Empty)
                            .IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                        .Select(m => (m.GetType().GetProperty("path")?.GetValue(m, null) as string) + ": "
                            + (m.GetType().GetProperty("description")?.GetValue(m, null) as string))
                        .Take(MaxCompileErrors));
                }

                return true;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                facts.ProbeErrors.Add("Compile of station '" + name + "' failed: " + Unwrap(ex).Message);
                return false;
            }
        }

        private static Exception Unwrap(Exception ex) =>
            ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
    }
}
