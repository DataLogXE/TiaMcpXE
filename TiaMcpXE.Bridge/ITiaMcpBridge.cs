// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>Bridge surface used by <see cref="McpLocalTcpServer"/> and tests.</summary>
    public interface ITiaMcpBridge
    {
        TiaConnectionState ConnectionState { get; }

        string ActiveDllPath { get; }

        bool IsBridgeReady { get; }

        bool IsPortalConnected { get; }

        int? AttachedProcessId { get; }

        bool IsPortalOwnedByBridge { get; }

        string PortalMode { get; }

        Task<object> ExecuteMcpInstanceMethodAsync(string method, IDictionary<string, string> arguments = null);

        Task<object> ExecuteMcpInstanceMethodAsync(string method, IDictionary<string, string> arguments, CancellationToken cancellationToken);

        /// <summary>Same as above; <paramref name="observer"/> is notified when the call starts and ends (queue vs. execution time).</summary>
        Task<object> ExecuteMcpInstanceMethodAsync(
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken,
            ITiaCallObserver observer);
    }
}
