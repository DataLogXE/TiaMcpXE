// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Shared MCP JSON-RPC dispatcher used by both the in-process UI HTTP server and
    /// <see cref="McpStdioTcpBridgeHost"/> (stdio process). Handles <c>initialize</c> (with top-level <c>instructions</c>),
    /// <c>resources/list</c>, <c>resources/read</c>, <c>prompts/list</c>, <c>prompts/get</c>, <c>ping</c>,
    /// <c>tools/list</c>, <c>tools/call</c> and notifications (<c>notifications/cancelled</c> cancels a running
    /// <c>tools/call</c>). Tool calls are resolved via <see cref="McpToolRegistry"/> (tool + operation to bridge method)
    /// and executed through a configurable <see cref="BridgeInvoker"/>.
    /// </summary>
    public sealed partial class McpJsonRpcDispatcher
    {
        public delegate Task<object> BridgeInvoker(
            string bridgeMethod,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken);

        /// <summary>Bridge invoker that receives the routed call (timing observer and notice sink).</summary>
        public delegate Task<object> TrackedBridgeInvoker(McpBridgeCall call, CancellationToken cancellationToken);

        /// <summary>
        /// Tool results whose compact JSON exceeds this many characters (about 10k tokens) are written to a file
        /// under <see cref="LargeResultDirectory"/>; the client receives a shape summary, a preview, and the path.
        /// </summary>
        public const int MaxInlineResultChars = 40000;

        private const int LargeResultPreviewChars = 4000;

        private static readonly TimeSpan LargeResultRetention = TimeSpan.FromDays(1);

        /// <summary>
        /// Compact JSON keeps tool results token-efficient for LLM clients; relaxed escaping keeps umlauts and
        /// apostrophes readable (the text is embedded in a JSON-RPC envelope, never in HTML).
        /// </summary>
        private static readonly JsonSerializerOptions ToolCallTextOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly JsonSerializerOptions LargeResultFileOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        private readonly TrackedBridgeInvoker _invoker;
        private readonly McpDispatcherOptions _options;
        private readonly string _serverName;
        private readonly string _serverVersion;
        private readonly string _protocolVersion;
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _runningRequests =
            new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.Ordinal);
        private readonly McpClientContext _defaultClient = new McpClientContext(McpClientContext.DefaultId);

        /// <summary>Directory for spilled large tool results (<c>%TEMP%\TiaMcpXE\results</c>).</summary>
        public static string LargeResultDirectory => Path.Combine(Path.GetTempPath(), "TiaMcpXE", "results");

        /// <summary>Plain dispatcher (legacy stdio host, tests): no timing fields.</summary>
        public McpJsonRpcDispatcher(
            BridgeInvoker invoker,
            string serverName,
            string serverVersion = "0.1.0",
            string protocolVersion = "2024-11-05")
            : this(WrapLegacyInvoker(invoker), serverName, McpDispatcherOptions.Passthrough, serverVersion, protocolVersion)
        {
        }

        public McpJsonRpcDispatcher(
            TrackedBridgeInvoker invoker,
            string serverName,
            McpDispatcherOptions options,
            string serverVersion = "0.1.0",
            string protocolVersion = "2024-11-05")
        {
            _invoker = invoker ?? throw new ArgumentNullException(nameof(invoker));
            _options = options ?? new McpDispatcherOptions();
            _serverName = string.IsNullOrWhiteSpace(serverName) ? "TiaMcpXE" : serverName;
            _serverVersion = string.IsNullOrWhiteSpace(serverVersion) ? "0.1.0" : serverVersion;
            _protocolVersion = string.IsNullOrWhiteSpace(protocolVersion) ? "2024-11-05" : protocolVersion;
        }

        private static TrackedBridgeInvoker WrapLegacyInvoker(BridgeInvoker invoker)
        {
            if (invoker == null)
            {
                throw new ArgumentNullException(nameof(invoker));
            }

            return async (call, ct) =>
            {
                call.OnStarted();
                try
                {
                    return await invoker(call.BridgeMethod, call.Arguments, ct).ConfigureAwait(false);
                }
                finally
                {
                    call.OnCompleted();
                }
            };
        }

        /// <summary>
        /// Processes a single JSON-RPC request element. Returns the response envelope to serialize,
        /// or <c>null</c> when the request was a notification (no <c>id</c>) and no response is owed.
        /// </summary>
        public Task<object> HandleAsync(JsonElement root, CancellationToken cancellationToken)
        {
            return HandleAsync(root, _defaultClient, cancellationToken);
        }

        /// <summary>
        /// Same as <see cref="HandleAsync(JsonElement, CancellationToken)"/> for the request of <paramref name="client"/>:
        /// JSON-RPC ids and cancellations are scoped to that client, and tool calls carry it to the session router.
        /// </summary>
        public async Task<object> HandleAsync(JsonElement root, McpClientContext client, CancellationToken cancellationToken)
        {
            client = client ?? _defaultClient;
            client.Touch();
            JsonElement idCopy = default;
            var hasId = false;
            string method = null;
            JsonElement parameters = default;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("id", out var idElement))
                {
                    hasId = true;
                    idCopy = idElement.Clone();
                }

                if (root.TryGetProperty("method", out var methodEl))
                {
                    method = methodEl.GetString();
                }

                if (root.TryGetProperty("params", out var paramsEl))
                {
                    parameters = paramsEl;
                }
            }

            if (string.IsNullOrWhiteSpace(method))
            {
                return hasId
                    ? JsonRpcErrorResponse(idCopy, JsonRpcErrorCodes.InvalidRequest, "Missing method")
                    : null;
            }

            // JSON-RPC notifications (no id) get no response, regardless of method.
            if (!hasId)
            {
                if (string.Equals(method, "notifications/cancelled", StringComparison.Ordinal))
                {
                    CancelRunningRequest(parameters, client);
                }

                return null;
            }

            // Two clients may use the same JSON-RPC ids; scope the key so a cancel never hits another client's call.
            var requestKey = RequestKey(client, idCopy);
            var requestCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _runningRequests[requestKey] = requestCts;
            try
            {
                var result = await HandleMethodAsync(method, parameters, client, requestCts.Token).ConfigureAwait(false);
                return JsonRpcSuccessResponse(idCopy, result);
            }
            catch (McpMethodNotFoundException ex)
            {
                return JsonRpcErrorResponse(idCopy, JsonRpcErrorCodes.MethodNotFound, ex.Message);
            }
            catch (McpToolInvocationException ex)
            {
                var toolErrorResult = new
                {
                    content = new[]
                    {
                        new { type = "text", text = ex.Message }
                    },
                    isError = true
                };

                return JsonRpcSuccessResponse(idCopy, toolErrorResult);
            }
            catch (OperationCanceledException)
            {
                return JsonRpcErrorResponse(idCopy, JsonRpcErrorCodes.InternalError, "Request cancelled.");
            }
            catch (Exception ex)
            {
                return JsonRpcErrorResponse(
                    idCopy,
                    JsonRpcErrorCodes.InternalError,
                    "Internal error: " + FormatExceptionForClient(ex));
            }
            finally
            {
                if (_runningRequests.TryGetValue(requestKey, out var registered) && ReferenceEquals(registered, requestCts))
                {
                    _runningRequests.TryRemove(requestKey, out _);
                }

                requestCts.Dispose();
            }
        }

        /// <summary>
        /// Cancels the request named by <c>params.requestId</c> of a <c>notifications/cancelled</c>. Work still queued on
        /// the Openness STA thread is skipped; an Openness call that already runs completes in TIA, but the client
        /// gets its answer immediately.
        /// </summary>
        private void CancelRunningRequest(JsonElement parameters, McpClientContext client)
        {
            if (parameters.ValueKind != JsonValueKind.Object
                || !parameters.TryGetProperty("requestId", out var requestId))
            {
                return;
            }

            if (_runningRequests.TryGetValue(RequestKey(client, requestId), out var cts))
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Request completed concurrently.
                }
            }
        }

        private static string RequestKey(McpClientContext client, JsonElement id)
        {
            return client.Id + "\n" + id.GetRawText();
        }

        /// <summary>Surfaces <see cref="System.Reflection.TargetInvocationException.InnerException"/> (TIA Openness) like <c>McpLocalTcpServer</c> does for line-RPC.</summary>
        private static string FormatExceptionForClient(Exception ex)
        {
            if (ex is DeviceCreateFailureException dce)
            {
                return dce.Message + "\n" + JsonSerializer.Serialize(
                    new
                    {
                        code = dce.Code,
                        attemptedTypeIdentifier = dce.AttemptedTypeIdentifier,
                        possibleCauses = dce.PossibleCauses
                    },
                    ToolCallTextOptions);
            }

            if (ex is System.Reflection.TargetInvocationException && ex.InnerException != null)
            {
                if (ex.InnerException is DeviceCreateFailureException dce2)
                {
                    return FormatExceptionForClient(dce2);
                }

                return ex.InnerException.GetType().Name + ": " + ex.InnerException.Message;
            }

            if (ex.InnerException != null
                && (ex is AggregateException || ex is System.InvalidOperationException))
            {
                return ex.GetType().Name + ": " + ex.Message + " | Inner: " + ex.InnerException.Message;
            }

            return ex.Message;
        }

        private async Task<object> HandleMethodAsync(string method, JsonElement parameters, McpClientContext client, CancellationToken ct)
        {
            if (string.Equals(method, "initialize", StringComparison.Ordinal))
            {
                var clientName = TryGetClientInfoName(parameters);
                if (clientName != null && client.Id != McpClientContext.DefaultId)
                {
                    client.Name = clientName;
                }

                // Cursor and other current MCP clients send a newer protocolVersion (e.g. 2025-11-25)
                // in params; we must echo it in the result or the client rejects the handshake.
                var negotiated = ResolveProtocolVersionForInitialize(parameters);
                return new
                {
                    protocolVersion = negotiated,
                    capabilities = new
                    {
                        tools = new { listChanged = false },
                        resources = new { subscribe = false, listChanged = false },
                        prompts = new { listChanged = false }
                    },
                    serverInfo = new
                    {
                        name = _serverName,
                        version = _serverVersion
                    },
                    // MCP spec: instructions is a top-level InitializeResult field (clients ignore serverInfo.instructions).
                    instructions = McpServerInstructions.ServerConnectionGuideShort
                };
            }

            if (string.Equals(method, "resources/list", StringComparison.Ordinal))
            {
                return new { resources = McpServerInstructions.BuildDocumentationResourceList() };
            }

            if (string.Equals(method, "resources/read", StringComparison.Ordinal))
            {
                var uri = TryGetMcpUriParameter(parameters);
                var markdown = McpServerInstructions.TryGetDocumentationMarkdown(uri);
                if (markdown != null)
                {
                    return BuildResourceReadResult(uri, markdown);
                }

                throw new InvalidOperationException(
                    "Unknown or missing resource uri. Supported: "
                    + string.Join(", ", McpServerInstructions.AllDocumentationResourceUris) + ".");
            }

            if (string.Equals(method, "prompts/list", StringComparison.Ordinal))
            {
                return new { prompts = McpPromptRegistry.BuildPromptList() };
            }

            if (string.Equals(method, "prompts/get", StringComparison.Ordinal))
            {
                return HandlePromptGet(parameters);
            }

            if (string.Equals(method, "ping", StringComparison.Ordinal))
            {
                return new { };
            }

            if (string.Equals(method, "tools/list", StringComparison.Ordinal))
            {
                return new { tools = McpToolRegistry.BuildToolList() };
            }

            if (string.Equals(method, "tools/call", StringComparison.Ordinal))
            {
                return await HandleToolCallAsync(parameters, client, ct).ConfigureAwait(false);
            }

            throw new McpMethodNotFoundException(method);
        }

        private static object HandlePromptGet(JsonElement parameters)
        {
            var promptName = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("name", out var nameEl)
                ? nameEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(promptName))
            {
                throw new InvalidOperationException("prompts/get requires params.name.");
            }

            var args = ExtractStringArguments(parameters);
            if (!McpPromptRegistry.TryRenderPrompt(promptName, args, out var text, out var error))
            {
                throw new InvalidOperationException(error);
            }

            var prompt = McpPromptRegistry.Prompts.FirstOrDefault(
                p => string.Equals(p.Name, promptName, StringComparison.OrdinalIgnoreCase));

            return new
            {
                description = prompt?.Description,
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text
                        }
                    }
                }
            };
        }

        private static object BuildResourceReadResult(string uri, string markdown)
        {
            return new
            {
                contents = new object[]
                {
                    new
                    {
                        uri,
                        mimeType = "text/markdown",
                        text = markdown
                    }
                }
            };
        }

        private async Task<object> HandleToolCallAsync(JsonElement parameters, McpClientContext client, CancellationToken ct)
        {
            var toolName = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("name", out var nameEl)
                ? nameEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(toolName))
            {
                throw new McpToolInvocationException("tools/call requires params.name.");
            }

            var args = ExtractStringArguments(parameters);
            args.TryGetValue(McpToolRegistry.WaitKey, out var waitRaw);
            args.Remove(McpToolRegistry.WaitKey);
            var prepared = new PreparedToolCall(toolName, args);
            var operation = prepared.Operation;
            var objectKind = prepared.ObjectKind;

            var startTimestamp = Stopwatch.GetTimestamp();
            McpBridgeCall call = null;
            try
            {
                if (McpToolRegistry.TryBuildHelp(toolName, args, out var help))
                {
                    var helpText = AppendDocsHint(BuildToolResultText(toolName, help));
                    LogLocalCall(toolName, operation, objectKind, args, client, helpText, startTimestamp);
                    return WrapToolText(helpText, isError: false);
                }

                prepared.Validate();
                var resolved = prepared.Resolved;

                if (string.Equals(resolved.BridgeMethod, McpToolRegistry.BatchRunMethod, StringComparison.Ordinal))
                {
                    return await HandleBatchAsync(args, waitRaw, client, startTimestamp, ct).ConfigureAwait(false);
                }

                if (resolved.IsDispatcherNative)
                {
                    var nativeResult = await HandleJobOperationAsync(resolved, args, waitRaw, client, ct).ConfigureAwait(false);
                    LogLocalCall(toolName, operation, objectKind, args, client, null, startTimestamp);
                    return nativeResult;
                }

                ct.ThrowIfCancellationRequested();
                call = prepared.CreateCall(client);
                LogCallStart(call);
                if (_options.JobsEnabled)
                {
                    return await InvokeAsJobAsync(call, waitRaw, startTimestamp, ct).ConfigureAwait(false);
                }

                var bridgeResult = await WithCancellation(_invoker(call, ct), ct).ConfigureAwait(false);
                var text = AppendCallFields(BuildToolResultText(toolName, bridgeResult), call, startTimestamp);
                LogCallEnd(call, "ok", null, text, startTimestamp);
                return WrapToolText(text, isError: false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Client cancellation keeps the JSON-RPC "Request cancelled." error.
                LogCallEnd(call, "cancelled", McpErrorCodes.Cancelled, null, startTimestamp);
                throw;
            }
            catch (Exception ex)
            {
                if (call == null)
                {
                    // Rejected before the bridge (unknown tool, operation or objectKind, unknown or missing arguments): log it
                    // as a call too, so the file log and the activity export show every attempt.
                    call = new McpBridgeCall(toolName, operation?.Trim(), objectKind?.Trim(), null, args, client);
                    LogCallStart(call);
                }

                var error = McpErrorMapper.Map(ex, toolName, operation);
                var text = AppendCallFields(BuildToolErrorText(toolName, operation, objectKind, error), call, startTimestamp);
                LogCallEnd(call, "error", error.Code, text, startTimestamp, error);
                return WrapToolText(text, isError: true);
            }
        }

        /// <summary>
        /// Adds call metadata to object results: durationMs/queueMs (when timing is enabled) and the
        /// defaulted arguments and notices the bridge reported.
        /// </summary>
        private string AppendCallFields(string text, McpBridgeCall call, long startTimestamp)
        {
            var fields = new List<KeyValuePair<string, object>>();
            if (_options.ResultTiming)
            {
                fields.Add(new KeyValuePair<string, object>("durationMs", ElapsedMs(startTimestamp)));
                if (call?.QueueMs != null)
                {
                    fields.Add(new KeyValuePair<string, object>("queueMs", call.QueueMs.Value));
                }
            }

            if (call != null)
            {
                var defaults = call.Defaults;
                if (defaults.Count > 0)
                {
                    fields.Add(new KeyValuePair<string, object>("defaulted", defaults));
                }

                var notices = call.Notices;
                if (notices.Count > 0)
                {
                    fields.Add(new KeyValuePair<string, object>("notices", notices));
                }

                var stopped = BuildStoppedField(call);
                if (stopped != null)
                {
                    fields.Add(new KeyValuePair<string, object>("stopped", stopped));
                }
            }

            return AppendDocsHint(McpToolResultText.AppendFields(text, fields, ToolCallTextOptions));
        }

        /// <summary>
        /// The <c>stopped</c> field of a call whose bulk loop ended early after cancellation (the result covers only the items
        /// processed before), or null.
        /// </summary>
        internal static object BuildStoppedField(McpBridgeCall call)
        {
            var stoppedAt = call?.StoppedAt;
            return stoppedAt == null
                ? null
                : new
                {
                    reason = "cancelled",
                    done = stoppedAt.Done,
                    total = stoppedAt.Total,
                    hint = "The call was cancelled while running; the result covers only the first " + stoppedAt.Done + " of "
                        + stoppedAt.Total + " items."
                };
        }

        /// <summary>
        /// Adds <c>docsHint</c> when a result names a tia-mcp://docs guide, so clients without resources/read learn
        /// about TiaServer(docs).
        /// </summary>
        internal static string AppendDocsHint(string text)
        {
            if (text == null
                || text.IndexOf(McpServerInstructions.DocumentationUriPrefix, StringComparison.Ordinal) < 0
                || text.IndexOf("TiaServer(docs)", StringComparison.Ordinal) >= 0)
            {
                return text;
            }

            return McpToolResultText.AppendFields(
                text,
                new[] { new KeyValuePair<string, object>("docsHint", McpServerInstructions.DocumentationToolHint) },
                ToolCallTextOptions);
        }

        /// <summary>
        /// Logs a call the dispatcher answers itself (help, docs, TiaJob), so the transcript export counts every call of a
        /// client (live test: 124 of 144 calls exported). The job result itself is logged with its call.
        /// </summary>
        private void LogLocalCall(
            string toolName,
            string operation,
            string objectKind,
            IDictionary<string, string> args,
            McpClientContext client,
            string resultText,
            long startTimestamp)
        {
            var call = new McpBridgeCall(toolName, operation?.Trim(), objectKind?.Trim(), null, args, client);
            LogCallStart(call);
            LogCallEnd(call, "ok", null, resultText, startTimestamp);
        }

        private void LogCallStart(McpBridgeCall call)
        {
            _options.Log.Write(
                "INFO",
                "call.start",
                ("id", call.Id),
                ("tool", call.ToolName),
                ("op", call.Operation),
                ("kind", call.ObjectKind),
                ("method", call.BridgeMethod),
                ("client", call.Client.DisplayName),
                ("clientId", new McpLogDetail(call.Client.Id)),
                ("instance", call.TargetProcessId),
                ("args", McpFileLog.FormatArguments(call.Arguments)),
                ("arguments", new McpLogDetail(McpFileLog.RedactArguments(call.Arguments))));
            call.TargetProcessIdChanged += LogCallRoute;
        }

        /// <summary>Logs the TIA process a running call was routed to (the activity log files it under that instance).</summary>
        private void LogCallRoute(McpBridgeCall call)
        {
            _options.Log.Write("INFO", "call.route", ("id", call.Id), ("instance", call.TargetProcessId));
        }

        /// <summary>
        /// Logs the end of a bridge call. Error message and hint go to the file; the full result text and the
        /// reported defaults/notices travel as <see cref="McpLogDetail"/> for in-process consumers only.
        /// </summary>
        private void LogCallEnd(
            McpBridgeCall call,
            string outcome,
            string errorCode,
            string resultText,
            long startTimestamp,
            McpToolError error = null,
            string jobId = null)
        {
            if (call == null)
            {
                return;
            }

            var defaults = call.Defaults;
            var notices = call.Notices;
            _options.Log.Write(
                outcome == "ok" ? "INFO" : "WARN",
                "call.end",
                ("id", call.Id),
                ("tool", call.ToolName),
                ("op", call.Operation),
                ("kind", call.ObjectKind),
                ("client", call.Client.DisplayName),
                ("instance", call.TargetProcessId),
                ("queueMs", call.QueueMs),
                ("execMs", call.ExecMs),
                ("durationMs", ElapsedMs(startTimestamp)),
                ("outcome", outcome),
                ("errorCode", errorCode),
                ("job", jobId),
                ("chars", resultText?.Length ?? 0),
                ("message", error?.Message),
                ("hint", error?.Hint),
                ("result", resultText == null ? null : new McpLogDetail(resultText)),
                ("defaulted", defaults.Count == 0 ? null : new McpLogDetail(defaults)),
                ("notices", notices.Count == 0 ? null : new McpLogDetail(notices)));
        }

        private static long ElapsedMs(long startTimestamp)
        {
            return (long)((Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency);
        }

        private static object WrapToolText(string text, bool isError)
        {
            return new
            {
                content = new[]
                {
                    new { type = "text", text }
                },
                isError
            };
        }

        /// <summary>
        /// Tool execution failure as MCP <c>isError</c> result whose text is compact JSON
        /// <c>{errorCode, message, hint, tool, operation, objectKind, exception, details}</c> (null fields omitted).
        /// </summary>
        public static object BuildToolErrorResult(string toolName, string operation, string objectKind, Exception exception)
        {
            var error = McpErrorMapper.Map(exception, toolName, operation);
            return WrapToolText(BuildToolErrorText(toolName, operation, objectKind, error), isError: true);
        }

        private static string BuildToolErrorText(string toolName, string operation, string objectKind, McpToolError error)
        {
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["errorCode"] = error.Code,
                ["message"] = error.Message
            };
            AddIfPresent(payload, "hint", error.Hint);
            AddIfPresent(payload, "tool", toolName);
            AddIfPresent(payload, "operation", operation);
            AddIfPresent(payload, "objectKind", objectKind);
            AddIfPresent(payload, "exception", error.ExceptionType);
            if (error.Details != null)
            {
                payload["details"] = error.Details;
            }

            return JsonSerializer.Serialize(payload, ToolCallTextOptions);
        }

        private static void AddIfPresent(IDictionary<string, object> payload, string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                payload[key] = value.Trim();
            }
        }

        /// <summary>
        /// Awaits <paramref name="task"/> but returns as soon as <paramref name="ct"/> is cancelled. Openness calls
        /// already running on the STA thread cannot be aborted; their late result or fault is observed and dropped.
        /// </summary>
        private static async Task<object> WithCancellation(Task<object> task, CancellationToken ct)
        {
            if (!ct.CanBeCanceled || task.IsCompleted)
            {
                return await task.ConfigureAwait(false);
            }

            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (ct.Register(() => cancelled.TrySetResult(true)))
            {
                var completed = await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false);
                if (completed != task)
                {
                    _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    ct.ThrowIfCancellationRequested();
                }
            }

            return await task.ConfigureAwait(false);
        }

        /// <summary>
        /// Wraps a tool result as compact JSON text. Results above <see cref="MaxInlineResultChars"/> are written to
        /// <see cref="LargeResultDirectory"/>; the inline text then carries a shape summary, a preview, and the file path
        /// so the client can read or search the full result locally.
        /// </summary>
        public static object BuildToolResult(string toolName, object result)
        {
            return WrapToolText(BuildToolResultText(toolName, result), isError: false);
        }

        /// <summary>Compact JSON text of a tool result, spilled to a file above <see cref="MaxInlineResultChars"/>.</summary>
        public static string BuildToolResultText(string toolName, object result)
        {
            var text = JsonSerializer.Serialize(result, ToolCallTextOptions);
            if (text.Length > MaxInlineResultChars)
            {
                text = SpillLargeResult(toolName, result, text);
            }

            return text;
        }

        private static string SpillLargeResult(string toolName, object result, string compactJson)
        {
            string path;
            try
            {
                var directory = LargeResultDirectory;
                Directory.CreateDirectory(directory);
                DeleteExpiredLargeResults(directory);
                path = Path.Combine(
                    directory,
                    (toolName ?? "tool") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-"
                    + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
                File.WriteAllText(path, JsonSerializer.Serialize(result, LargeResultFileOptions));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Without a spill file, return the full result inline rather than losing data.
                return compactJson;
            }

            var summary = new
            {
                truncated = true,
                totalChars = compactJson.Length,
                fullResultPath = path,
                hint = "Result too large to inline; truncated refers to this inline text only, the full result is complete. "
                    + "Read or search fullResultPath (indented JSON) for details; the operation's own fields (e.g. its "
                    + "truncated or hitCount) are in shape. Narrow the call (path, filter, single item) where the operation supports it.",
                shape = DescribeShape(result),
                preview = compactJson.Substring(0, LargeResultPreviewChars) + "..."
            };
            return JsonSerializer.Serialize(summary, ToolCallTextOptions);
        }

        /// <summary>Top-level shape of a result: property names with array lengths / scalar values.</summary>
        private static object DescribeShape(object result)
        {
            var element = JsonSerializer.SerializeToElement(result, ToolCallTextOptions);
            switch (element.ValueKind)
            {
                case JsonValueKind.Array:
                    return "array[" + element.GetArrayLength() + "]";
                case JsonValueKind.Object:
                    var shape = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var property in element.EnumerateObject())
                    {
                        switch (property.Value.ValueKind)
                        {
                            case JsonValueKind.Array:
                                shape[property.Name] = "array[" + property.Value.GetArrayLength() + "]";
                                break;
                            case JsonValueKind.Object:
                                shape[property.Name] = "object";
                                break;
                            case JsonValueKind.String:
                                var s = property.Value.GetString() ?? string.Empty;
                                shape[property.Name] = s.Length > 200 ? s.Substring(0, 200) + "..." : s;
                                break;
                            default:
                                shape[property.Name] = property.Value.Clone();
                                break;
                        }
                    }

                    return shape;
                default:
                    return element.ValueKind.ToString();
            }
        }

        private static void DeleteExpiredLargeResults(string directory)
        {
            var cutoff = DateTime.UtcNow - LargeResultRetention;
            foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // File in use or locked; retry on the next spill.
                }
            }
        }

        private static Dictionary<string, string> ExtractStringArguments(JsonElement parameters)
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (parameters.ValueKind != JsonValueKind.Object
                || !parameters.TryGetProperty("arguments", out var argumentsElement)
                || argumentsElement.ValueKind != JsonValueKind.Object)
            {
                return args;
            }

            foreach (var property in argumentsElement.EnumerateObject())
            {
                args[property.Name] = JsonValueToString(property.Value);
            }

            return args;
        }

        private static string TryGetMcpUriParameter(JsonElement parameters)
        {
            if (parameters.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (parameters.TryGetProperty("uri", out var uriEl) && uriEl.ValueKind == JsonValueKind.String)
            {
                return uriEl.GetString();
            }

            return null;
        }

        private static string TryGetClientInfoName(JsonElement parameters)
        {
            if (parameters.ValueKind == JsonValueKind.Object
                && parameters.TryGetProperty("clientInfo", out var info)
                && info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("name", out var name)
                && name.ValueKind == JsonValueKind.String)
            {
                var text = name.GetString();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }

            return null;
        }

        private string ResolveProtocolVersionForInitialize(JsonElement parameters)
        {
            if (parameters.ValueKind == JsonValueKind.Object
                && parameters.TryGetProperty("protocolVersion", out var pv)
                && pv.ValueKind == JsonValueKind.String)
            {
                var client = pv.GetString();
                if (!string.IsNullOrWhiteSpace(client))
                {
                    return client;
                }
            }

            return _protocolVersion;
        }

        private static string JsonValueToString(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return string.Empty;
                case JsonValueKind.String:
                    return value.GetString();
                case JsonValueKind.True:
                    return "true";
                case JsonValueKind.False:
                    return "false";
                case JsonValueKind.Number:
                    return value.ToString();
                default:
                    return value.GetRawText();
            }
        }

        public static object JsonRpcSuccessResponse(JsonElement id, object result)
        {
            return new
            {
                jsonrpc = "2.0",
                id = (object)id,
                result
            };
        }

        public static object JsonRpcErrorResponse(JsonElement? id, int code, string message)
        {
            return new
            {
                jsonrpc = "2.0",
                id = id.HasValue ? (object)id.Value : null,
                error = new { code, message }
            };
        }
    }

    /// <summary>Standard JSON-RPC 2.0 error codes used by <see cref="McpJsonRpcDispatcher"/>.</summary>
    /// <summary>The client called a JSON-RPC method this server does not have (error -32601, not a tool result).</summary>
    internal sealed class McpMethodNotFoundException : Exception
    {
        internal McpMethodNotFoundException(string method)
            : base("Unsupported method: " + method)
        {
        }
    }

    public static class JsonRpcErrorCodes
    {
        public const int ParseError = -32700;
        public const int InvalidRequest = -32600;
        public const int MethodNotFound = -32601;
        public const int InvalidParams = -32602;
        public const int InternalError = -32603;
    }
}
