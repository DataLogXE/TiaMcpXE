// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One TIA session of the <see cref="TiaSessionRouter"/>: a <see cref="TiaBridgeService"/> in the router's process or a
    /// <see cref="WorkerTiaSession"/> that runs it in a <c>TiaMcpXE.Worker</c> process. State members
    /// never call into Openness and can be read from any thread.
    /// </summary>
    internal interface ITiaSession : IDisposable
    {
        /// <summary>TIA Portal process this session belongs to; null until known.</summary>
        int? PinnedProcessId { get; }

        bool IsPortalConnected { get; }

        bool IsPortalOwnedByBridge { get; }

        int? AttachedProcessId { get; }

        string PortalMode { get; }

        int StaQueueDepth { get; }

        string StaCurrentWorkName { get; }

        /// <summary>Folder of the diagnostic call logs (the router passes the UI setting on).</summary>
        string DiagnosticsLogDirectory { get; set; }

        /// <summary>TIA version label of the loaded Openness (e.g. <c>V21</c>).</summary>
        string TiaVersion { get; }

        event EventHandler<string> LogReceived;

        /// <summary>Pins the session to <paramref name="processId"/>: it attaches and re-attaches only to that process.</summary>
        Task PinAsync(int? processId);

        TiaStatusSnapshot GetTiaStatus();

        Task<object> ExecuteMcpInstanceMethodAsync(
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken,
            ITiaCallObserver observer);

        Task<int?> ReadOpenProjectCountAsync(CancellationToken cancellationToken = default);
    }
}
