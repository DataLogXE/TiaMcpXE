// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: connection parameters shared by the online and download operations (Openness OnlineProvider / DownloadProvider).</summary>
    public static partial class McpToolRegistry
    {
        private const string PConnectionMode = "Optional connection mode; default PN/IE.";
        private const string PPcInterface = "PG/PC interface name from TiaDevice(connectionTargetsList), e.g. PLCSIM (S7-PLCSIM, TiaPlcSim) or an adapter name.";
        private const string PPcInterfaceNumber = "Optional interface number when several interfaces share the name (integer as string).";
        private const string PTargetInterface = "Optional CPU target interface name; default the first one.";
    }
}
