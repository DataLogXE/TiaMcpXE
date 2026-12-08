// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Pure check of a node subnet write: compares ConnectedSubnet before and after the Openness call, so connect and
    /// disconnect never report success that TIA did not carry out.
    /// </summary>
    internal static class NodeSubnetChangePlanner
    {
        internal sealed class Outcome
        {
            public bool Ok { get; set; }

            public bool Changed { get; set; }

            public string Message { get; set; }

            public string Hint { get; set; }
        }

        internal static Outcome Evaluate(bool connect, string targetSubnet, string subnetBefore, string subnetAfter)
        {
            var changed = !string.Equals(subnetBefore ?? string.Empty, subnetAfter ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            if (connect)
            {
                if (string.Equals(subnetAfter ?? string.Empty, targetSubnet ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(subnetAfter))
                {
                    return new Outcome { Ok = true, Changed = changed };
                }

                return new Outcome
                {
                    Ok = false,
                    Changed = changed,
                    Message = "ConnectToSubnet returned, but the node is "
                        + (string.IsNullOrWhiteSpace(subnetAfter) ? "on no subnet" : "on '" + subnetAfter + "'")
                        + " instead of '" + targetSubnet + "'.",
                    Hint = "Check the interface path with TiaNetwork(interfacesDiscover) and the subnet with TiaNetworkSubnet(list); "
                        + "a node on another subnet is disconnected first with TiaNetworkSubnet(nodeDisconnect)."
                };
            }

            if (string.IsNullOrWhiteSpace(subnetAfter))
            {
                return new Outcome { Ok = true, Changed = changed };
            }

            return new Outcome
            {
                Ok = false,
                Changed = changed,
                Message = "DisconnectFromSubnet returned, but the node is still on subnet '" + subnetAfter + "'.",
                Hint = "Check the interface path with TiaNetwork(interfacesDiscover); IO devices assigned to an IO system may "
                    + "have to leave it first (TiaNetworkIoSystem)."
            };
        }
    }
}
