// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>What carries out a tool operation.</summary>
    public enum McpOperationEngine
    {
        /// <summary>The Openness API of a running TIA Portal (live, version-dependent).</summary>
        Openness,

        /// <summary>
        /// OpenPEData in TiaMcpXE.OfflineReader, without TIA Portal: reads saved project and library files (TiaProjectFile, TiaStep7Project)
        /// and connects directly to a CPU (TiaPlcOnline).
        /// </summary>
        OpenPEData,

        /// <summary>The server itself or S7-PLCSIM: neither Openness nor project files (status, jobs, batch, docs, PLCSIM).</summary>
        Server
    }

    public static partial class McpToolRegistry
    {
        /// <summary>Bridge methods under the <c>tia.</c> prefix that make no Openness call.</summary>
        private static readonly string[] NonOpennessTiaMethods = { "tia.instance.versions" };

        /// <summary>Engine of one operation, from its bridge method.</summary>
        public static McpOperationEngine EngineOf(McpToolOperation operation)
        {
            if (operation == null)
            {
                throw new ArgumentNullException(nameof(operation));
            }

            var method = operation.BridgeMethod;
            if (method.StartsWith(TiaProjectFileOperations.MethodPrefix, StringComparison.Ordinal)
                || method.StartsWith(TiaStep7ProjectOperations.MethodPrefix, StringComparison.Ordinal)
                || method.StartsWith(TiaPlcOnlineOperations.MethodPrefix, StringComparison.Ordinal))
            {
                return McpOperationEngine.OpenPEData;
            }

            if (method.StartsWith("tia.", StringComparison.Ordinal) && Array.IndexOf(NonOpennessTiaMethods, method) < 0)
            {
                return McpOperationEngine.Openness;
            }

            return McpOperationEngine.Server;
        }
    }
}
