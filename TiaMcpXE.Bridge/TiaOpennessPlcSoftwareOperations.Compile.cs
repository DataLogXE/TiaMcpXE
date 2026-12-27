// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>Compile of PLC software only (whole program, one block folder, or one block) with compiler messages.</summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        public static object CompilePlcSoftware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath)
        {
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, BlockKind.BridgeMethodPrefix + ".compile", out var deviceName);
            var compilableType = TiaOpennessProjectOperations.ResolveCompilableType(tiaPortalType.Assembly);

            string scope;
            string target;
            object scopeObject;
            if (!string.IsNullOrWhiteSpace(name))
            {
                var startGroup = ResolveGroupByPath(sw, groupPath, BlockKind);
                scopeObject = FindItemRecursive(startGroup, name.Trim(), BlockKind, out _, NormalizeGroupPath(groupPath))
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "block not found: " + name.Trim() + ".", "TiaPlcSoftware(list) shows the names.");
                scope = "block";
                target = name.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(groupPath))
            {
                scopeObject = ResolveGroupByPath(sw, groupPath, BlockKind);
                scope = "group";
                target = NormalizeGroupPath(groupPath);
            }
            else
            {
                scopeObject = sw;
                scope = ReferenceEquals(PlcSoftwareOf(sw), sw) ? "plcSoftware" : "unit";
                target = TiaOpennessProjectOperations.GetStringProperty(sw, "Name");
            }

            var plcSoftware = PlcSoftwareOf(sw);
            string fallbackFrom = null;
            var compilable = TiaOpennessProjectOperations.GetCompilableService(scopeObject, compilableType);
            if (compilable == null && !ReferenceEquals(scopeObject, plcSoftware))
            {
                // Not every object offers ICompilable; the PLC software always does.
                fallbackFrom = scope;
                scope = "plcSoftware";
                target = TiaOpennessProjectOperations.GetStringProperty(plcSoftware, "Name");
                compilable = TiaOpennessProjectOperations.GetCompilableService(plcSoftware, compilableType);
            }

            if (compilable == null)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "PLC software offers no ICompilable service.");
            }

            var result = TiaOpennessProjectOperations.CompileViaICompilable(compilable);
            return new
            {
                scope,
                target,
                device = deviceName,
                fallbackFrom,
                state = result.State,
                errorCount = result.ErrorCount,
                warningCount = result.WarningCount,
                messages = result.Messages,
                diagnoses = result.Diagnoses,
                hint = result.Hint,
                // Live test: a model read Success here as "PLC is error free" while the hardware configuration
                // of the same CPU (users and roles, IP addresses) still had errors.
                coverage = "Software only: hardware configuration, network and HMI are not compiled; TiaProject(compile) checks them."
            };
        }
    }
}
