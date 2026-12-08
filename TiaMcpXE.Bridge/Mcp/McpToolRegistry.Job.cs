// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaJob (long-running calls handed over as jobs; answered by the dispatcher itself).</summary>
    public static partial class McpToolRegistry
    {
        private static McpToolDefinition BuildTiaJobTool()
        {
            const string jobIdDescription = "Job id returned by a call that took longer than the wait time (e.g. j12-3f9a).";
            return new McpToolDefinition(
                "TiaJob",
                "Follow calls that run longer than the wait time (default 25 s): instead of timing out they return jobId "
                + "while TIA Portal keeps working. Fetch the outcome with result instead of repeating the original call. "
                + "Works without a TIA session; jobs live in the MCP host until fetched or expired (30 min after completion).",
                requiresAttachedSession: false,
                operations: new[]
                {
                    Op(
                        "status",
                        DispatcherMethodPrefix + "job.status",
                        "job state and progress",
                        "State of one job without waiting: status (queued, running, succeeded, failed, cancelled), elapsedMs, "
                        + "queueMs, position in the TIA queue, progress of bulk operations. Returns: jobId, status, progress.",
                        Req("jobId"),
                        Param("jobId", jobIdDescription)),
                    ReadOnlyOp(
                        "result",
                        DispatcherMethodPrefix + "job.result",
                        "wait for job outcome",
                        "Waits up to waitMs (default 25000) for the job and returns the original tool result (or its error) "
                        + "plus jobId; while still running it returns the job status again. Can be repeated until the job expires.",
                        Req("jobId"),
                        Param("jobId", jobIdDescription)),
                    Op(
                        "list",
                        DispatcherMethodPrefix + "job.list",
                        "running and recent jobs",
                        "Lists the running call, queued calls with their position, and recent detached jobs with status and "
                        + "durationMs. Returns: running, queued[], recent[], counts.",
                        Req()),
                    Op(
                        "cancel",
                        DispatcherMethodPrefix + "job.cancel",
                        "cancel queued or running job",
                        "Cancels a queued job before it starts. A running bulk operation (searches, exports, cross references, "
                        + "text edits; status shows progress) stops at its next item: status stopping, then TiaJob(result) returns "
                        + "the items processed so far with stopped (reason, done, total). A single running Openness call without "
                        + "items cannot be aborted. Returns: jobId, cancelled, status, reason.",
                        Req("jobId"),
                        Param("jobId", jobIdDescription))
                });
        }
    }
}
