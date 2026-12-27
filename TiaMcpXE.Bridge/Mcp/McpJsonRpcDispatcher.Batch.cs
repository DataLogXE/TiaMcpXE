// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TiaBatch(run): several tool calls in one request. Every call is validated like a single tools/call before the first
    /// one runs; the calls then run one after another through the bridge, each logged as a call of its own.
    /// </summary>
    public sealed partial class McpJsonRpcDispatcher
    {
        private static readonly HashSet<string> NotBatchableTools =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TiaBatch", "TiaJob", "TiaServer" };

        /// <summary>
        /// The steps a tools/call goes through before the bridge: objectKind defaulting, operation resolution, aliases and
        /// the argument checks. <see cref="Validate"/> throws the same errors as a single call.
        /// </summary>
        private sealed class PreparedToolCall
        {
            private readonly string _defaultedObjectKind;
            private IReadOnlyList<string> _aliasNotes = new string[0];

            public PreparedToolCall(string toolName, Dictionary<string, string> args)
            {
                ToolName = toolName;
                Arguments = args;
                args.TryGetValue(McpToolRegistry.OperationKey, out var operation);
                args.TryGetValue(McpToolRegistry.ObjectKindKey, out var objectKind);
                Operation = operation;
                if (string.IsNullOrWhiteSpace(objectKind)
                    && !string.Equals(operation?.Trim(), McpToolRegistry.HelpOperation, StringComparison.OrdinalIgnoreCase))
                {
                    _defaultedObjectKind = McpToolRegistry.SingleObjectKind(toolName, operation)
                        ?? McpToolRegistry.ObjectKindFromArguments(toolName, operation, args.Keys);
                    if (_defaultedObjectKind != null)
                    {
                        objectKind = _defaultedObjectKind;
                        args[McpToolRegistry.ObjectKindKey] = _defaultedObjectKind;
                    }
                }

                ObjectKind = objectKind;
            }

            public string ToolName { get; }

            public Dictionary<string, string> Arguments { get; }

            public string Operation { get; }

            public string ObjectKind { get; }

            public McpToolOperation Resolved { get; private set; }

            public void Validate()
            {
                var args = Arguments;
                if (!McpToolRegistry.TryResolveOperation(ToolName, args, out var resolvedTool, out var resolved, out var resolveError))
                {
                    throw new McpToolInvocationException(resolveError);
                }

                // instance is a reserved argument of every session tool (routing to a TIA process), not an operation parameter.
                string instance = null;
                if (resolvedTool.RequiresAttachedSession && args.TryGetValue(McpToolRegistry.InstanceKey, out instance))
                {
                    args.Remove(McpToolRegistry.InstanceKey);
                }

                _aliasNotes = McpArgumentValidator.ApplyArgumentAliases(ToolName, resolved, args);
                var unknownArguments = McpArgumentValidator.CheckUnknownArguments(ToolName, resolved, args.Keys);
                if (unknownArguments != null)
                {
                    throw unknownArguments;
                }

                var missingArguments = McpArgumentValidator.CheckMissingRequiredArguments(ToolName, resolved, args);
                if (missingArguments != null)
                {
                    throw missingArguments;
                }

                var relativePaths = McpArgumentValidator.CheckRelativePaths(ToolName, resolved, args);
                if (relativePaths != null)
                {
                    throw relativePaths;
                }

                McpArgumentValidator.NormalizeNameFilter(args, resolved.BridgeMethod);

                if (!string.IsNullOrWhiteSpace(instance))
                {
                    args[McpToolRegistry.InstanceKey] = instance.Trim();
                }

                Resolved = resolved;
            }

            public McpBridgeCall CreateCall(McpClientContext client)
            {
                var call = new McpBridgeCall(ToolName, Operation?.Trim(), ObjectKind?.Trim(), Resolved.BridgeMethod, Arguments, client)
                {
                    IsReadOnly = Resolved.ReadOnly
                };
                if (_defaultedObjectKind != null)
                {
                    call.RecordDefault(McpToolRegistry.ObjectKindKey, _defaultedObjectKind);
                }

                foreach (var aliasNote in _aliasNotes)
                {
                    call.AddNotice(aliasNote);
                }

                return call;
            }
        }

        private sealed class BatchItem
        {
            public int Index;
            public string Id;
            public PreparedToolCall Prepared;
        }

        /// <summary>Validates every call of TiaBatch(run), then runs them as one job (detached after the wait time).</summary>
        private async Task<object> HandleBatchAsync(
            IDictionary<string, string> args,
            string waitRaw,
            McpClientContext client,
            long startTimestamp,
            CancellationToken ct)
        {
            args.TryGetValue("calls", out var callsJson);
            args.TryGetValue("continueOnError", out var continueRaw);
            args.TryGetValue("targetInstance", out var defaultInstance);
            var continueOnError = string.Equals(continueRaw?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            var items = ParseBatchItems(callsJson, defaultInstance);

            var batchCall = new McpBridgeCall("TiaBatch", "run", null, McpToolRegistry.BatchRunMethod, args, client)
            {
                IsReadOnly = items.All(i => i.Prepared.Resolved.ReadOnly)
            };
            LogCallStart(batchCall);
            if (!_options.JobsEnabled)
            {
                var direct = await RunBatchAsync(batchCall, items, continueOnError, ct).ConfigureAwait(false);
                var directText = AppendCallFields(BuildToolResultText("TiaBatch", direct), batchCall, startTimestamp);
                LogCallEnd(batchCall, "ok", null, directText, startTimestamp);
                return WrapToolText(directText, isError: false);
            }

            var job = Jobs.Start(batchCall, jobToken => RunBatchAsync(batchCall, items, continueOnError, jobToken));
            if (!await WaitForJobAsync(job, ResolveWait(waitRaw), ct, cancelQueuedOnClientCancel: false).ConfigureAwait(false))
            {
                Jobs.Detach(job);
                var pending = AppendCallFields(
                    JsonSerializer.Serialize(BuildJobStatusPayload(job, withHint: true), ToolCallTextOptions),
                    batchCall,
                    startTimestamp);
                LogCallEnd(batchCall, "detached", null, pending, startTimestamp, jobId: job.Id);
                return WrapToolText(pending, isError: false);
            }

            Jobs.Forget(job);
            var result = await job.Task.ConfigureAwait(false);
            var text = AppendCallFields(BuildToolResultText("TiaBatch", result), batchCall, startTimestamp);
            LogCallEnd(batchCall, "ok", null, text, startTimestamp);
            return WrapToolText(text, isError: false);
        }

        /// <summary>
        /// Parses and validates the calls of a batch; any problem rejects the whole batch before a call runs.
        /// </summary>
        internal static List<BatchItemInfo> ValidateBatchCalls(string callsJson, string defaultInstance)
        {
            return ParseBatchItems(callsJson, defaultInstance)
                .Select(i => new BatchItemInfo(i.Index, i.Id, i.Prepared.ToolName, i.Prepared.Resolved.Operation, i.Prepared.Resolved.ObjectKind))
                .ToList();
        }

        private static List<BatchItem> ParseBatchItems(string callsJson, string defaultInstance)
        {
            JsonNode root;
            try
            {
                root = string.IsNullOrWhiteSpace(callsJson) ? null : JsonNode.Parse(callsJson);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException("args.calls is not valid JSON: " + ex.Message);
            }

            if (!(root is JsonArray array) || array.Count == 0)
            {
                throw new ArgumentException("args.calls must be a non-empty JSON array of calls, e.g. [{\"tool\":\"TiaProject\",\"operation\":\"list\"}].");
            }

            if (array.Count > McpToolRegistry.MaxBatchCalls)
            {
                throw new ArgumentException(
                    "args.calls has " + array.Count + " calls; pass at most " + McpToolRegistry.MaxBatchCalls + " per TiaBatch(run).");
            }

            var items = new List<BatchItem>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < array.Count; i++)
            {
                var label = "calls[" + i + "]";
                if (!(array[i] is JsonObject obj))
                {
                    throw new ArgumentException(label + " is not a JSON object.");
                }

                string toolName = null;
                string id = null;
                var callArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in obj)
                {
                    var value = NodeToString(property.Value);
                    if (string.Equals(property.Key, "tool", StringComparison.OrdinalIgnoreCase))
                    {
                        toolName = value?.Trim();
                    }
                    else if (string.Equals(property.Key, "id", StringComparison.OrdinalIgnoreCase))
                    {
                        id = value?.Trim();
                    }
                    else if (string.Equals(property.Key, McpToolRegistry.WaitKey, StringComparison.OrdinalIgnoreCase))
                    {
                        // The batch has one wait time; waitMs of a single call has no meaning inside it.
                    }
                    else
                    {
                        callArgs[property.Key] = value;
                    }
                }

                id = string.IsNullOrEmpty(id) ? (i + 1).ToString(CultureInfo.InvariantCulture) : id;
                if (!ids.Add(id))
                {
                    throw new ArgumentException(label + ": id '" + id + "' is used twice; every call needs its own id.");
                }

                if (string.IsNullOrEmpty(toolName))
                {
                    throw new ArgumentException(label + " (id " + id + ") has no tool, e.g. \"tool\":\"TiaPlcSoftware\".");
                }

                if (NotBatchableTools.Contains(toolName))
                {
                    throw new ArgumentException(label + " (id " + id + "): " + toolName + " cannot run inside TiaBatch; call it on its own.");
                }

                callArgs.TryGetValue(McpToolRegistry.OperationKey, out var operation);
                if (string.Equals(operation?.Trim(), McpToolRegistry.HelpOperation, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(label + " (id " + id + "): help cannot run inside TiaBatch; call it on its own.");
                }

                if (!string.IsNullOrWhiteSpace(defaultInstance) && !callArgs.ContainsKey(McpToolRegistry.InstanceKey))
                {
                    callArgs[McpToolRegistry.InstanceKey] = defaultInstance.Trim();
                }

                var prepared = new PreparedToolCall(toolName, callArgs);
                try
                {
                    prepared.Validate();
                }
                catch (Exception ex) when (ex is McpToolInvocationException || ex is ArgumentException || ex is TiaMcpException)
                {
                    throw new ArgumentException(label + " (id " + id + ", " + toolName + "): " + ex.Message, ex);
                }

                items.Add(new BatchItem { Index = i, Id = id, Prepared = prepared });
            }

            return items;
        }

        private static string NodeToString(JsonNode node)
        {
            if (node == null)
            {
                return string.Empty;
            }

            if (node is JsonValue value)
            {
                if (value.TryGetValue<string>(out var text))
                {
                    return text;
                }

                if (value.TryGetValue<bool>(out var flag))
                {
                    return flag ? "true" : "false";
                }
            }

            return node.ToJsonString();
        }

        private async Task<object> RunBatchAsync(
            McpBridgeCall batchCall,
            IReadOnlyList<BatchItem> items,
            bool continueOnError,
            CancellationToken ct)
        {
            batchCall.OnStarted();
            var results = new List<object>();
            int succeeded = 0, failed = 0, skipped = 0;
            var stop = false;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var prepared = item.Prepared;
                if (stop || ct.IsCancellationRequested)
                {
                    if (!stop)
                    {
                        batchCall.ReportStopped(i, items.Count);
                        stop = true;
                    }

                    skipped++;
                    results.Add(BatchEntry(item, "skipped", null, null, null));
                    continue;
                }

                batchCall.ReportProgress(i, items.Count, item.Id + ": " + prepared.ToolName + "(" + prepared.Operation + ")");
                var startTimestamp = Stopwatch.GetTimestamp();
                var call = prepared.CreateCall(batchCall.Client);
                call.TargetProcessIdChanged += c => batchCall.TargetProcessId = c.TargetProcessId;
                LogCallStart(call);
                try
                {
                    var bridgeResult = await WithCancellation(_invoker(call, ct), ct).ConfigureAwait(false);
                    var text = BuildToolResultText(prepared.ToolName, bridgeResult);
                    LogCallEnd(call, "ok", null, text, startTimestamp);
                    succeeded++;
                    results.Add(BatchEntry(item, "ok", ParseResultText(text), null, call, ElapsedMs(startTimestamp)));
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex, prepared.ToolName, prepared.Operation);
                    var errorText = BuildToolErrorText(prepared.ToolName, prepared.Operation, prepared.ObjectKind, error);
                    LogCallEnd(call, ex is OperationCanceledException ? "cancelled" : "error", error.Code, errorText, startTimestamp, error);
                    failed++;
                    results.Add(BatchEntry(item, "error", null, ParseResultText(errorText), call, ElapsedMs(startTimestamp)));
                    if (!continueOnError || ex is OperationCanceledException)
                    {
                        stop = true;
                    }
                }
            }

            batchCall.ReportProgress(items.Count, items.Count, null);
            batchCall.OnCompleted();
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["count"] = items.Count,
                ["succeeded"] = succeeded,
                ["failed"] = failed,
                ["skipped"] = skipped,
                ["results"] = results
            };
            if (skipped > 0)
            {
                payload["hint"] = failed > 0 && !continueOnError
                    ? "The batch stopped at the first failed call; calls before it stay applied. Fix that call and send a "
                        + "batch with it and the skipped calls, or pass continueOnError true."
                    : "The batch was cancelled; the skipped calls did not run.";
            }

            return payload;
        }

        private static object BatchEntry(BatchItem item, string status, JsonNode result, JsonNode error, McpBridgeCall call, long? durationMs = null)
        {
            var entry = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = item.Id,
                ["tool"] = item.Prepared.ToolName,
                ["operation"] = item.Prepared.Resolved.Operation,
                ["status"] = status
            };
            if (!string.IsNullOrEmpty(item.Prepared.Resolved.ObjectKind))
            {
                entry["objectKind"] = item.Prepared.Resolved.ObjectKind;
            }

            if (result != null)
            {
                entry["result"] = result;
            }

            if (error != null)
            {
                entry["error"] = error;
            }

            if (call != null)
            {
                if (call.Defaults.Count > 0)
                {
                    entry["defaulted"] = call.Defaults;
                }

                if (call.Notices.Count > 0)
                {
                    entry["notices"] = call.Notices;
                }
            }

            if (durationMs.HasValue)
            {
                entry["durationMs"] = durationMs.Value;
            }

            return entry;
        }

        private static JsonNode ParseResultText(string text)
        {
            try
            {
                return JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                return JsonValue.Create(text);
            }
        }
    }

    /// <summary>One validated call of a TiaBatch(run) (tests and diagnostics).</summary>
    public sealed class BatchItemInfo
    {
        public BatchItemInfo(int index, string id, string tool, string operation, string objectKind)
        {
            Index = index;
            Id = id;
            Tool = tool;
            Operation = operation;
            ObjectKind = objectKind;
        }

        public int Index { get; }

        public string Id { get; }

        public string Tool { get; }

        public string Operation { get; }

        public string ObjectKind { get; }
    }
}
