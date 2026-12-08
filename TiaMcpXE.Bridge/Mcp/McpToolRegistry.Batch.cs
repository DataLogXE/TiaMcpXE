// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaBatch (several tool calls in one request; answered by the dispatcher itself).</summary>
    public static partial class McpToolRegistry
    {
        /// <summary>Bridge method of TiaBatch(run); the dispatcher runs the items itself.</summary>
        public const string BatchRunMethod = DispatcherMethodPrefix + "batch.run";

        /// <summary>Most calls one TiaBatch(run) accepts.</summary>
        public const int MaxBatchCalls = 50;

        private static McpToolDefinition BuildTiaBatchTool()
        {
            return new McpToolDefinition(
                "TiaBatch",
                "Runs up to " + MaxBatchCalls + " calls of the other tools in one request; all are validated before the first runs. "
                + "Pair with expectedContentHash to refuse stale writes.",
                requiresAttachedSession: false,
                operations: new[]
                {
                    DestructiveOp(
                        "run",
                        BatchRunMethod,
                        "run several tool calls",
                        "Runs calls one after another, one result per call. Each call is a JSON object with tool, the tool's "
                        + "arguments and an optional id, e.g. [{\"id\":\"read\",\"tool\":\"TiaPlcSoftware\",\"operation\":\"get\","
                        + "\"objectKind\":\"block\",\"name\":\"FB_Pump\"}]. All calls are validated first; an invalid one rejects "
                        + "the batch with INVALID_ARGUMENT naming its index. The batch stops at the first failed call (the rest "
                        + "are skipped) unless continueOnError is true; nothing is rolled back. TiaBatch, TiaJob, TiaServer and help "
                        + "cannot be batched. A long batch returns a jobId like any call; TiaJob(cancel) stops it before its next "
                        + "call. Returns: count, succeeded, failed, skipped, results[] (id, status ok | error | skipped, result or error).",
                        Req("calls"),
                        Param("calls", "JSON array of 1 to " + MaxBatchCalls + " calls, each {\"id\"?, \"tool\", \"operation\", ...arguments of that tool}."),
                        Param("continueOnError", "Optional true continues after a failed call."),
                        Param("targetInstance", "Optional default instance for calls without one."))
                });
        }
    }
}
