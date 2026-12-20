// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// The TIA session a worker process serves: in production a <see cref="TiaBridgeService"/> bound to one TIA Portal
    /// process, in tests a fake. Members other than <see cref="ExecuteAsync"/> must not touch Openness, because the host
    /// calls them from the pipe reader while a long Openness call may be running.
    /// </summary>
    public interface IWorkerSessionTarget : IDisposable
    {
        /// <summary>Runs one bridge method (on the session's STA thread for Openness work).</summary>
        Task<object> ExecuteAsync(string method, IDictionary<string, string> arguments, CancellationToken cancellationToken, ITiaCallObserver observer);

        /// <summary>State snapshot from fields only (no Openness call).</summary>
        WorkerSessionState CaptureState();

        /// <summary>Ends the session for a <see cref="WorkerMessageTypes.Shutdown"/>; <paramref name="save"/> null keeps unsaved work open.</summary>
        void Shutdown(bool? save);

        event EventHandler<string> LogReceived;
    }

    /// <summary>
    /// Worker side of the worker pipe: checks the token, sends <c>hello</c>, runs calls concurrently
    /// (the target serializes Openness work itself), forwards call observer events, answers pings while calls run, and
    /// honors cancel and shutdown. One host serves exactly one orchestrator connection; when it ends, the worker exits.
    /// </summary>
    public sealed class WorkerHost
    {
        private readonly Stream _pipe;
        private readonly IWorkerSessionTarget _target;
        private readonly string _expectedToken;
        private readonly WorkerHello _hello;
        private readonly BlockingCollection<WorkerMessage> _outbox = new BlockingCollection<WorkerMessage>();
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _calls =
            new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, McpClientContext> _clients =
            new ConcurrentDictionary<string, McpClientContext>(StringComparer.Ordinal);
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        public WorkerHost(Stream pipe, IWorkerSessionTarget target, string expectedToken, WorkerHello hello)
        {
            _pipe = pipe ?? throw new ArgumentNullException(nameof(pipe));
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _expectedToken = expectedToken ?? throw new ArgumentNullException(nameof(expectedToken));
            _hello = hello ?? throw new ArgumentNullException(nameof(hello));
        }

        /// <summary>Why <see cref="RunAsync"/> ended (for the worker log and exit code).</summary>
        public string EndReason { get; private set; }

        /// <summary>
        /// Serves the connection until the orchestrator closes the pipe, sends <c>shutdown</c>, or authentication fails.
        /// Returns true for a regular end, false when the peer was refused.
        /// </summary>
        public async Task<bool> RunAsync()
        {
            var first = await ReadOrNullAsync().ConfigureAwait(false);
            if (first == null || first.Type != WorkerMessageTypes.Auth || !WorkerFraming.TokensEqual(_expectedToken, first.Token))
            {
                EndReason = "refused: first message was not a valid auth";
                return false;
            }

            // A dedicated thread: the writer blocks on the outbox for the whole connection.
            var writer = Task.Factory.StartNew(WriteLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _target.LogReceived += OnTargetLog;
            try
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Hello, Hello = _hello });
                while (!_stop.IsCancellationRequested)
                {
                    var message = await ReadOrNullAsync().ConfigureAwait(false);
                    if (message == null)
                    {
                        EndReason = EndReason ?? "orchestrator closed the pipe";
                        break;
                    }

                    Handle(message);
                }
            }
            finally
            {
                _target.LogReceived -= OnTargetLog;
                foreach (var call in _calls.Values)
                {
                    call.Cancel();
                }

                _outbox.CompleteAdding();
                await writer.ConfigureAwait(false);
            }

            return true;
        }

        /// <summary>
        /// Single writer of the pipe: keeps the order of all messages and lets the STA thread hand off notices and progress
        /// without waiting for the pipe.
        /// </summary>
        private void WriteLoop()
        {
            foreach (var message in _outbox.GetConsumingEnumerable())
            {
                try
                {
                    var frame = WorkerFraming.Encode(message);
                    _pipe.Write(frame, 0, frame.Length);
                    _pipe.Flush();
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    // The orchestrator is gone; stop reading as well so the worker exits.
                    EndReason = EndReason ?? "pipe write failed: " + ex.Message;
                    _stop.Cancel();
                    return;
                }
            }
        }

        /// <summary>Queues a message for the writer; dropped once the connection ended.</summary>
        internal void Send(WorkerMessage message)
        {
            try
            {
                _outbox.Add(message);
            }
            catch (InvalidOperationException)
            {
                // CompleteAdding ran: the connection is closed and nobody would read the message.
            }
        }

        /// <summary>
        /// Next message, or null when the pipe ended, a frame was malformed, or <c>shutdown</c> stopped the host (pipe
        /// reads of .NET Framework do not observe cancellation, so the stop signal is raced against the read).
        /// </summary>
        private async Task<WorkerMessage> ReadOrNullAsync()
        {
            var stopped = new TaskCompletionSource<WorkerMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (_stop.Token.Register(() => stopped.TrySetResult(null)))
            {
                try
                {
                    var read = WorkerFraming.ReadAsync(_pipe, _stop.Token);
                    var winner = await Task.WhenAny(read, stopped.Task).ConfigureAwait(false);
                    return await winner.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException
                                           || ex is InvalidDataException || ex is JsonException)
                {
                    EndReason = EndReason ?? "pipe read ended: " + ex.Message;
                    return null;
                }
            }
        }

        private void Handle(WorkerMessage message)
        {
            switch (message.Type)
            {
                case WorkerMessageTypes.Call:
                    StartCall(message);
                    break;
                case WorkerMessageTypes.Cancel:
                    if (message.CallId != null && _calls.TryGetValue(message.CallId, out var cts))
                    {
                        cts.Cancel();
                    }

                    break;
                case WorkerMessageTypes.Ping:
                    SendState();
                    break;
                case WorkerMessageTypes.Shutdown:
                    EndReason = "shutdown requested";
                    var save = message.Save;
                    _ = Task.Run(() => Shutdown(save));
                    break;
                default:
                    Send(new WorkerMessage
                    {
                        Type = WorkerMessageTypes.Log,
                        Text = "Worker ignored unknown message type '" + message.Type + "'."
                    });
                    break;
            }
        }

        private void Shutdown(bool? save)
        {
            try
            {
                _target.Shutdown(save);
            }
            catch (Exception ex)
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Log, Text = "Shutdown of the session failed: " + ex.Message });
            }
            finally
            {
                _stop.Cancel();
            }
        }

        private void StartCall(WorkerMessage message)
        {
            var callId = message.CallId;
            if (string.IsNullOrEmpty(callId))
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Log, Text = "Worker ignored a call without callId." });
                return;
            }

            var cts = new CancellationTokenSource();
            if (!_calls.TryAdd(callId, cts))
            {
                cts.Dispose();
                SendError(callId, new TiaMcpException(McpErrorCodes.InvalidArgument, "Duplicate worker callId " + callId + "."));
                return;
            }

            // The orchestrator sends the current allow list with every call; the latest one applies to all calls of this worker.
            AllowedTargetAddresses.SetAllowed(message.AllowedAddresses, message.AllowedWriteAddresses ?? new string[0]);
            AllowedProjectServers.SetAllowed(
                message.AllowedProjectServers,
                message.AllowedWriteProjectServers ?? new string[0],
                message.AllowedDeleteProjectServers ?? new string[0]);
            var observer = new ForwardingObserver(this, callId, ClientFor(message), message.ReadOnly ?? false);
            _ = Task.Run(async () =>
            {
                // The state goes out before the result: the orchestrator reads it (attached process, ownership) as soon as
                // the call returns.
                WorkerMessage outcome;
                try
                {
                    var result = await _target.ExecuteAsync(message.Method, message.Args, cts.Token, observer).ConfigureAwait(false);
                    outcome = new WorkerMessage { Type = WorkerMessageTypes.Result, CallId = callId, Result = ToElement(result) };
                }
                catch (Exception ex)
                {
                    outcome = new WorkerMessage { Type = WorkerMessageTypes.Error, CallId = callId, Error = ToWorkerError(ex, _hello.TiaVersion) };
                }

                _calls.TryRemove(callId, out _);
                cts.Dispose();
                SendState();
                Send(outcome);
            });
        }

        private McpClientContext ClientFor(WorkerMessage message)
        {
            if (string.IsNullOrEmpty(message.ClientId))
            {
                return null;
            }

            var context = _clients.GetOrAdd(message.ClientId, id => new McpClientContext(id, message.ClientName));
            if (message.ClientName != null)
            {
                context.Name = message.ClientName;
            }

            return context;
        }

        private static JsonElement? ToElement(object result)
        {
            return result == null ? (JsonElement?)null : (JsonElement)TiaBridgeResultMaterializer.Materialize(result);
        }

        private void SendError(string callId, Exception exception)
        {
            Send(new WorkerMessage { Type = WorkerMessageTypes.Error, CallId = callId, Error = ToWorkerError(exception) });
        }

        /// <summary>
        /// Maps an exception like the dispatcher would, so the orchestrator can rethrow it as <see cref="TiaMcpException"/>
        /// with the same code. Only a hint the exception carried itself travels; generic hints depend on the tool name and
        /// are added by the orchestrator.
        /// </summary>
        internal static WorkerError ToWorkerError(Exception exception, string tiaVersion = null)
        {
            var mapped = McpErrorMapper.Map(exception);
            var unwrapped = TiaOpennessExceptionClassifier.Unwrap(exception) ?? exception;
            if (IsMissingApi(unwrapped))
            {
                // Reflection found no such Openness type or member: the API of this TIA version lacks it.
                return new WorkerError
                {
                    Code = McpErrorCodes.NotSupportedInVersion,
                    Message = "TIA Portal " + (tiaVersion ?? "of this instance") + " does not offer this through Openness: "
                              + unwrapped.Message,
                    Hint = "Use an instance of a newer TIA Portal version (TiaInstance(versions), TiaInstance(acquire) with version) "
                           + "or do this step in TIA Portal itself.",
                    ExceptionType = unwrapped.GetType().Name
                };
            }

            string ownHint = null;
            if (unwrapped is TiaMcpException tme)
            {
                ownHint = tme.Hint;
            }
            else if (mapped.Hint != null && mapped.Hint != McpErrorMapper.HintFor(mapped.Code, null, null))
            {
                ownHint = mapped.Hint;
            }

            return new WorkerError
            {
                Code = mapped.Code,
                Message = mapped.Message,
                Hint = ownHint,
                Details = mapped.Details == null ? (JsonElement?)null : (JsonElement)TiaBridgeResultMaterializer.Materialize(mapped.Details),
                ExceptionType = mapped.ExceptionType
            };
        }

        /// <summary>A reflection lookup that failed because the loaded Openness assembly has no such type or member.</summary>
        internal static bool IsMissingApi(Exception exception)
        {
            return exception is TypeLoadException
                   || exception is MissingMemberException
                   || (exception is InvalidOperationException
                       && (exception.Message ?? string.Empty).IndexOf("is not available in loaded Openness assembly", StringComparison.Ordinal) >= 0);
        }

        private void SendState()
        {
            WorkerSessionState state;
            try
            {
                state = _target.CaptureState();
            }
            catch (Exception ex)
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Log, Text = "Reading the session state failed: " + ex.Message });
                return;
            }

            Send(new WorkerMessage { Type = WorkerMessageTypes.State, State = state });
        }

        private void OnTargetLog(object sender, string line)
        {
            Send(new WorkerMessage { Type = WorkerMessageTypes.Log, Text = line });
        }

        /// <summary>
        /// Call observer inside the worker: carries the calling client (fairness key of the STA scheduler) and read-only
        /// flag of the orchestrator's call, and forwards start, end, notices, defaults and progress over the pipe.
        /// </summary>
        private sealed class ForwardingObserver : ITiaCallObserver, ITiaCallContextSink, ITiaClientCall, ITiaCallControl
        {
            private readonly WorkerHost _host;
            private readonly string _callId;

            public ForwardingObserver(WorkerHost host, string callId, McpClientContext client, bool readOnly)
            {
                _host = host;
                _callId = callId;
                Client = client;
                IsReadOnly = readOnly;
            }

            public McpClientContext Client { get; }

            public int? TargetProcessId { get; set; }

            public bool IsReadOnly { get; }

            public void OnStarted()
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Started });
            }

            public void OnCompleted()
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Completed });
            }

            public void AddNotice(string notice)
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Notice, Text = notice });
            }

            public void RecordDefault(string key, string value)
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Default, Key = key, Value = value });
            }

            public void ReportProgress(int done, int total, string current)
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Progress, Done = done, Total = total, Current = current });
            }

            public void ReportStopped(int done, int total)
            {
                Send(new WorkerMessage { Type = WorkerMessageTypes.Stopped, Done = done, Total = total });
            }

            private void Send(WorkerMessage message)
            {
                // The outbox keeps the order of all events and never blocks the STA thread on the pipe.
                message.CallId = _callId;
                _host.Send(message);
            }
        }
    }
}
