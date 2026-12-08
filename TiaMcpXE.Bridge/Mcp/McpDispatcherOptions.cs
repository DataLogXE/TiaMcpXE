// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;

namespace TiaMcpXE.Bridge
{
    /// <summary>Runtime behavior of <see cref="McpJsonRpcDispatcher"/> beyond plain JSON-RPC routing.</summary>
    public sealed class McpDispatcherOptions
    {
        /// <summary>Adds <c>durationMs</c>/<c>queueMs</c> to object tool results (env <c>TIA_MCP_RESULT_TIMING=0</c> disables).</summary>
        public bool ResultTiming { get; set; } = true;

        /// <summary>
        /// Hands calls exceeding <see cref="SyncWait"/> over as jobs (TiaJob) instead of letting the client time out.
        /// </summary>
        public bool JobsEnabled { get; set; } = true;

        /// <summary>Default inline wait before a jobId is returned (env <c>TIA_MCP_SYNC_WAIT_MS</c>).</summary>
        public TimeSpan SyncWait { get; set; } = TimeSpan.FromSeconds(25);

        /// <summary>Upper bound for the per-call <c>waitMs</c> argument (MCP clients abort around 60 s).</summary>
        public TimeSpan MaxSyncWait { get; set; } = TimeSpan.FromSeconds(50);

        /// <summary>How long a completed detached job stays retrievable (env <c>TIA_MCP_JOB_RETENTION_MIN</c>).</summary>
        public TimeSpan JobRetention { get; set; } = TimeSpan.FromMinutes(30);

        public int MaxRetainedJobs { get; set; } = 100;

        public int MaxPendingJobs { get; set; } = 64;

        /// <summary>Diagnostic log of calls and jobs.</summary>
        public IMcpLog Log { get; set; } = NullMcpLog.Instance;

        /// <summary>Log directory reported by status operations (null when not logging to a file).</summary>
        public string LogFilePath { get; set; }

        /// <summary>
        /// Plain request/response behavior without timing fields or jobs (legacy stdio host, tests with a simple invoker).
        /// </summary>
        public static McpDispatcherOptions Passthrough => new McpDispatcherOptions { ResultTiming = false, JobsEnabled = false };

        /// <summary>Defaults overridden by <c>TIA_MCP_*</c> environment variables.</summary>
        public static McpDispatcherOptions FromEnvironment(IMcpLog log = null)
        {
            var options = new McpDispatcherOptions { Log = log ?? NullMcpLog.Instance };
            var timing = Environment.GetEnvironmentVariable("TIA_MCP_RESULT_TIMING");
            if (timing == "0" || string.Equals(timing, "false", StringComparison.OrdinalIgnoreCase))
            {
                options.ResultTiming = false;
            }

            var waitMs = ReadIntEnvironment("TIA_MCP_SYNC_WAIT_MS");
            if (waitMs.HasValue && waitMs.Value >= 0)
            {
                options.SyncWait = TimeSpan.FromMilliseconds(Math.Min(waitMs.Value, 55000));
            }

            var retentionMinutes = ReadIntEnvironment("TIA_MCP_JOB_RETENTION_MIN");
            if (retentionMinutes.HasValue && retentionMinutes.Value > 0)
            {
                options.JobRetention = TimeSpan.FromMinutes(retentionMinutes.Value);
            }

            return options;
        }

        internal static int? ReadIntEnvironment(string name)
        {
            var raw = Environment.GetEnvironmentVariable(name);
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : (int?)null;
        }
    }
}
