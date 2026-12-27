// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Hybrid job handling: a bridge call is awaited up to the wait time; when it runs longer the client receives a
    /// jobId and fetches the outcome later via TiaJob instead of timing out and repeating the call.
    /// </summary>
    public sealed partial class McpJsonRpcDispatcher : IDisposable
    {
        private static readonly TimeSpan BlockedDialogPollInterval = TimeSpan.FromSeconds(1);

        private McpJobManager _jobs;

        private McpJobManager Jobs => _jobs ?? (_jobs = new McpJobManager(_options, BuildJobResultText));

        /// <summary>Cancels queued jobs (server shutdown).</summary>
        public void Dispose()
        {
            _jobs?.Dispose();
        }

        private static string BuildJobResultText(McpJob job)
        {
            return BuildToolResultText(job.Call.ToolName, job.Task.Result);
        }

        /// <summary>Runs a routed bridge call as job; returns the tool result envelope (inline outcome or pending job).</summary>
        private async Task<object> InvokeAsJobAsync(McpBridgeCall call, string waitRaw, long startTimestamp, CancellationToken ct)
        {
            var duplicate = Jobs.FindPendingDuplicate(call);
            if (duplicate != null)
            {
                // Join the running job instead of doing the same TIA work twice; the outcome is the one of that job.
                duplicate.Call.AddNotice(
                    "This client already had a " + call.ToolName + "(" + call.Operation + ") call with the same arguments running "
                    + "as job " + duplicate.Id + "; this call did not run a second time and returns the result of that job. "
                    + "Nothing to do; when the result is a jobId, fetch it with TiaJob(result) instead of repeating the call.");
                var joined = await FetchJobResultAsync(duplicate, waitRaw, ct).ConfigureAwait(false);
                LogCallEnd(call, "joined", null, null, startTimestamp, jobId: duplicate.Id);
                return joined;
            }

            var job = Jobs.Start(call, jobToken => _invoker(call, jobToken));
            if (!await WaitForJobAsync(job, ResolveWait(waitRaw), ct, cancelQueuedOnClientCancel: true).ConfigureAwait(false))
            {
                Jobs.Detach(job);
                var pending = AppendCallFields(
                    JsonSerializer.Serialize(BuildJobStatusPayload(job, withHint: true), ToolCallTextOptions),
                    call,
                    startTimestamp);
                LogCallEnd(call, "detached", null, pending, startTimestamp, jobId: job.Id);
                return WrapToolText(pending, isError: false);
            }

            Jobs.Forget(job);
            var bridgeResult = await job.Task.ConfigureAwait(false);
            var text = AppendCallFields(BuildToolResultText(call.ToolName, bridgeResult), call, startTimestamp);
            LogCallEnd(call, "ok", null, text, startTimestamp);
            return WrapToolText(text, isError: false);
        }

        /// <summary>
        /// Waits for <paramref name="job"/> up to <paramref name="wait"/>. When the client cancels, a still queued job is
        /// cancelled; a running one is kept as detached job so its outcome stays retrievable.
        /// </summary>
        private async Task<bool> WaitForJobAsync(McpJob job, TimeSpan wait, CancellationToken ct, bool cancelQueuedOnClientCancel)
        {
            if (job.Task.IsCompleted)
            {
                return true;
            }

            if (wait > TimeSpan.Zero)
            {
                // Wait in short slices so a call blocked by the TIA "Openness access" dialog returns at once with
                // blockedBy instead of after the full wait; the client can then ask the user to answer the dialog.
                var deadline = DateTime.UtcNow + wait;
                while (!ct.IsCancellationRequested)
                {
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        break;
                    }

                    using (var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        var slice = remaining < BlockedDialogPollInterval ? remaining : BlockedDialogPollInterval;
                        var first = await Task.WhenAny(job.Task, Task.Delay(slice, delayCts.Token)).ConfigureAwait(false);
                        delayCts.Cancel();
                        if (first == job.Task)
                        {
                            return true;
                        }
                    }

                    if (PendingDialogGuidance(job) != null)
                    {
                        break;
                    }
                }
            }

            if (ct.IsCancellationRequested)
            {
                if (cancelQueuedOnClientCancel && !job.Call.HasStarted && Jobs.Cancel(job))
                {
                    Jobs.Forget(job);
                }
                else
                {
                    Jobs.Detach(job);
                }

                ct.ThrowIfCancellationRequested();
            }

            return job.Task.IsCompleted;
        }

        private TimeSpan ResolveWait(string waitRaw)
        {
            var wait = _options.SyncWait;
            if (!string.IsNullOrWhiteSpace(waitRaw)
                && int.TryParse(waitRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms))
            {
                wait = TimeSpan.FromMilliseconds(Math.Max(0, ms));
            }

            return wait > _options.MaxSyncWait ? _options.MaxSyncWait : wait;
        }

        /// <summary>TiaJob operations and TiaServer(docs); they never reach the TIA bridge.</summary>
        private async Task<object> HandleJobOperationAsync(
            McpToolOperation op,
            IDictionary<string, string> args,
            string waitRaw,
            McpClientContext client,
            CancellationToken ct)
        {
            args.TryGetValue("jobId", out var jobId);
            switch (op.BridgeMethod)
            {
                case McpToolRegistry.DocsMethod:
                    args.TryGetValue("uri", out var uri);
                    return WrapToolText(JsonSerializer.Serialize(BuildDocsPayload(uri), ToolCallTextOptions), isError: false);
                case McpToolRegistry.DispatcherMethodPrefix + "job.list":
                    return WrapToolText(JsonSerializer.Serialize(BuildJobListPayload(client), ToolCallTextOptions), isError: false);
                case McpToolRegistry.DispatcherMethodPrefix + "job.status":
                    return WrapToolText(
                        JsonSerializer.Serialize(BuildJobStatusPayload(RequireJob(jobId), withHint: true), ToolCallTextOptions),
                        isError: false);
                case McpToolRegistry.DispatcherMethodPrefix + "job.cancel":
                    return WrapToolText(JsonSerializer.Serialize(CancelJob(RequireJob(jobId)), ToolCallTextOptions), isError: false);
                case McpToolRegistry.DispatcherMethodPrefix + "job.result":
                    return await FetchJobResultAsync(RequireJob(jobId), waitRaw, ct).ConfigureAwait(false);
                default:
                    throw new McpToolInvocationException("Unsupported dispatcher operation: " + op.BridgeMethod);
            }
        }

        /// <summary>
        /// TiaServer(docs): the Markdown of one guide (same text as resources/read), or the guide list without uri.
        /// </summary>
        internal static object BuildDocsPayload(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
            {
                var guides = McpServerInstructions.BuildDocumentationResourceList();
                return new
                {
                    count = guides.Length,
                    items = guides,
                    hint = "Call TiaServer(docs) with uri (full URI or its last segment, e.g. hmi-unified) for the Markdown."
                };
            }

            var resolved = McpServerInstructions.ResolveDocumentationUri(uri);
            if (resolved == null)
            {
                throw new ArgumentException(
                    "Unknown documentation uri '" + uri.Trim() + "'. Supported: "
                    + string.Join(", ", McpServerInstructions.AllDocumentationResourceUris) + ".");
            }

            return new { uri = resolved, markdown = McpServerInstructions.TryGetDocumentationMarkdown(resolved) };
        }

        private McpJob RequireJob(string jobId)
        {
            if (string.IsNullOrWhiteSpace(jobId))
            {
                throw new ArgumentException("args.jobId is required.");
            }

            if (!Jobs.TryGet(jobId, out var job))
            {
                throw new TiaMcpException(
                    McpErrorCodes.JobNotFound,
                    "Unknown or expired jobId '" + jobId.Trim() + "'.",
                    "TiaJob(list) shows retained jobs; outcomes expire 30 min after completion.");
            }

            return job;
        }

        private async Task<object> FetchJobResultAsync(McpJob job, string waitRaw, CancellationToken ct)
        {
            if (!await WaitForJobAsync(job, ResolveWait(waitRaw), ct, cancelQueuedOnClientCancel: false).ConfigureAwait(false))
            {
                return WrapToolText(JsonSerializer.Serialize(BuildJobStatusPayload(job, withHint: true), ToolCallTextOptions), isError: false);
            }

            Jobs.Detach(job);
            job.ResultFetched = true;
            var fields = new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("jobId", job.Id)
            };
            if (job.Call.QueueMs.HasValue)
            {
                fields.Add(new KeyValuePair<string, object>("queueMs", job.Call.QueueMs.Value));
            }

            if (job.Call.ExecMs.HasValue)
            {
                fields.Add(new KeyValuePair<string, object>("execMs", job.Call.ExecMs.Value));
            }

            if (job.Call.Defaults.Count > 0)
            {
                fields.Add(new KeyValuePair<string, object>("defaulted", job.Call.Defaults));
            }

            if (job.Call.Notices.Count > 0)
            {
                fields.Add(new KeyValuePair<string, object>("notices", job.Call.Notices));
            }

            var stopped = BuildStoppedField(job.Call);
            if (stopped != null)
            {
                fields.Add(new KeyValuePair<string, object>("stopped", stopped));
            }

            if (job.Error != null)
            {
                var errorText = BuildToolErrorText(job.Call.ToolName, job.Call.Operation, job.Call.ObjectKind, job.Error);
                return WrapToolText(McpToolResultText.AppendFields(errorText, fields, ToolCallTextOptions), isError: true);
            }

            return WrapToolText(McpToolResultText.AppendFields(job.ResultText, fields, ToolCallTextOptions), isError: false);
        }

        private object CancelJob(McpJob job)
        {
            var status = job.Status;
            if (status != McpJobStatus.Queued && status != McpJobStatus.Running)
            {
                return new { jobId = job.Id, cancelled = false, status = StatusText(status), reason = "Job already finished." };
            }

            var cancelled = Jobs.Cancel(job);
            if (cancelled)
            {
                return new { jobId = job.Id, cancelled = true, status = "cancelled" };
            }

            // Calls outside TIA Portal (e.g. TiaProjectFile) end at once when the token is set; give them a moment to show it.
            try
            {
                job.Task.Wait(1000);
            }
            catch (AggregateException)
            {
                // The outcome is read from Status below.
            }

            if (job.Status == McpJobStatus.Cancelled)
            {
                return new { jobId = job.Id, cancelled = true, status = "cancelled" };
            }

            // A call that reports progress runs a bulk loop, which checks the token at every item (TiaMcpCallContext.StopRequested).
            return job.Call.Progress != null
                ? (object)new
                {
                    jobId = job.Id,
                    cancelled = true,
                    status = "stopping",
                    reason = "The running call stops at its next item and returns the items processed so far, marked with "
                        + "stopped. Fetch that partial result with TiaJob(result)."
                }
                : new
                {
                    jobId = job.Id,
                    cancelled = false,
                    status = StatusText(job.Status),
                    reason = "This running Openness call has no item loop and cannot be aborted; it ends on its own. "
                        + "Fetch the outcome with TiaJob(result)."
                };
        }

        private Dictionary<string, object> BuildJobStatusPayload(McpJob job, bool withHint)
        {
            var status = job.Status;
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["jobId"] = job.Id,
                ["status"] = StatusText(status),
                ["tool"] = job.Call.ToolName,
                ["operation"] = job.Call.Operation
            };
            if (!string.IsNullOrEmpty(job.Call.ObjectKind))
            {
                payload["objectKind"] = job.Call.ObjectKind;
            }

            payload["elapsedMs"] = job.Call.ElapsedMs;
            if (job.Call.QueueMs.HasValue)
            {
                payload["queueMs"] = job.Call.QueueMs.Value;
            }

            if (job.Call.RunningMs.HasValue)
            {
                payload["runningMs"] = job.Call.RunningMs.Value;
            }

            var position = Jobs.QueuePosition(job);
            if (position.HasValue)
            {
                payload["position"] = position.Value;
            }

            var progress = job.Call.Progress;
            if (progress != null)
            {
                payload["progress"] = new { done = progress.Done, total = progress.Total, current = progress.Current };
            }

            if (job.CancelRequested)
            {
                payload["cancelRequested"] = true;
            }

            if (status == McpJobStatus.Failed || status == McpJobStatus.Cancelled)
            {
                payload["errorCode"] = job.Error?.Code ?? McpErrorCodes.Cancelled;
            }

            var blockedBy = status == McpJobStatus.Queued || status == McpJobStatus.Running
                ? PendingDialogGuidance(job)
                : null;
            if (withHint)
            {
                payload["hint"] = blockedBy != null
                    ? "Waiting for the user: tell the user to answer the "
                        + DialogName(blockedBy)
                        + " in TIA Portal, then call "
                        + "TiaJob(result) with jobId=" + job.Id + "; do not repeat the original call."
                    : status == McpJobStatus.Queued || status == McpJobStatus.Running
                        ? (UsesTiaPortal(job) ? "Still running in TIA Portal." : "Still running.") + " Call TiaJob(result) with jobId=" + job.Id + " (waits up to "
                            + (int)_options.SyncWait.TotalSeconds + " s); do not repeat the original call."
                        : "Finished. Call TiaJob(result) with jobId=" + job.Id + " for the outcome.";
            }

            if (blockedBy != null)
            {
                payload["blockedBy"] = blockedBy;
            }

            return payload;
        }

        private object BuildJobListPayload(McpClientContext client)
        {
            // Each client sees its own jobs; calls of other clients only appear as counts (they share TIA instances).
            var all = Jobs.Snapshot();
            var jobs = all.Where(j => string.Equals(j.Call.Client.Id, client.Id, StringComparison.Ordinal)).ToList();
            var others = all.Where(j => !string.Equals(j.Call.Client.Id, client.Id, StringComparison.Ordinal)).ToList();
            var running = jobs.Where(j => j.Status == McpJobStatus.Running).Select(j => Summarize(j)).ToArray();
            var queued = jobs.Where(j => j.Status == McpJobStatus.Queued).Select(j => Summarize(j, Jobs.QueuePosition(j))).ToArray();
            var recent = jobs.Where(j => j.Task.IsCompleted && j.Detached)
                .OrderByDescending(j => j.CompletedUtc)
                .Select(j => Summarize(j))
                .ToArray();
            return new
            {
                running,
                queued,
                recent,
                counts = new { running = running.Length, queued = queued.Length, retained = recent.Length },
                otherClients = new
                {
                    running = others.Count(j => j.Status == McpJobStatus.Running),
                    queued = others.Count(j => j.Status == McpJobStatus.Queued)
                }
            };
        }

        private static Dictionary<string, object> Summarize(McpJob job, int? position = null)
        {
            var summary = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["jobId"] = job.Id,
                ["status"] = StatusText(job.Status),
                ["tool"] = job.Call.ToolName,
                ["operation"] = job.Call.Operation,
                ["elapsedMs"] = job.Call.ElapsedMs,
                ["detached"] = job.Detached
            };
            if (!string.IsNullOrEmpty(job.Call.ObjectKind))
            {
                summary["objectKind"] = job.Call.ObjectKind;
            }

            if (position.HasValue)
            {
                summary["position"] = position.Value;
            }

            var processId = job.Call.TargetProcessId;
            if (processId.HasValue)
            {
                summary["processId"] = processId.Value;
            }

            var blockedBy = job.Status == McpJobStatus.Running ? PendingDialogGuidance(job) : null;
            if (blockedBy != null)
            {
                summary["blockedBy"] = blockedBy;
            }

            if (job.Call.ExecMs.HasValue)
            {
                summary["execMs"] = job.Call.ExecMs.Value;
            }

            if (job.CompletedUtc.HasValue)
            {
                summary["completedAt"] = job.CompletedUtc.Value.ToString("o", CultureInfo.InvariantCulture);
                summary["resultFetched"] = job.ResultFetched;
            }

            if (job.Error != null)
            {
                summary["errorCode"] = job.Error.Code;
            }

            return summary;
        }

        private static string StatusText(McpJobStatus status)
        {
            return status.ToString().ToLowerInvariant();
        }

        /// <summary>False for a call that never reaches TIA Portal (TiaPlcOnline talks to the CPU itself, TiaPlcSim to S7-PLCSIM, TiaStep7Project reads files).</summary>
        internal static bool UsesTiaPortal(McpJob job)
        {
            var method = job?.Call?.BridgeMethod;
            return method == null
                || !(method.StartsWith(TiaPlcOnlineOperations.MethodPrefix, StringComparison.Ordinal)
                    || method.StartsWith(TiaStep7ProjectOperations.MethodPrefix, StringComparison.Ordinal)
                    || method.StartsWith("plcsim.", StringComparison.Ordinal));
        }

        /// <summary>Name of the dialog for the hint of a waiting job.</summary>
        internal static string DialogName(string blockedBy)
        {
            return blockedBy.IndexOf("Openness access", StringComparison.Ordinal) >= 0
                ? "\"Openness access\" dialog"
                : blockedBy.IndexOf(MultiuserServerDialogs.LicenseDialogTitle, StringComparison.OrdinalIgnoreCase) >= 0
                    ? "license dialog"
                    : "certificate or login dialog";
        }

        /// <summary>The waiting dialog, for a call that it can block; a call without TIA Portal is never blocked by it.</summary>
        private static string PendingDialogGuidance(McpJob job)
        {
            return UsesTiaPortal(job) ? TiaBridgeService.OpennessDialogPendingGuidance() ?? MultiuserServerDialogs.PendingGuidance(job.Call.TargetProcessId) : null;
        }
    }
}
