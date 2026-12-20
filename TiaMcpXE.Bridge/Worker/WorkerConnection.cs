// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>How the orchestrator starts a worker process.</summary>
    public sealed class WorkerStartInfo
    {
        /// <summary>Full path of <c>TiaMcpXE.Worker.exe</c>.</summary>
        public string ExecutablePath { get; set; }

        /// <summary>Openness entry assembly the worker loads (one TIA version per worker).</summary>
        public string OpennessDllPath { get; set; }

        /// <summary>Worker log folder; null uses the worker's default.</summary>
        public string LogDirectory { get; set; }

        /// <summary>Additional environment for the worker (e.g. the Openness dialog policy of the UI).</summary>
        public IDictionary<string, string> Environment { get; set; }

        /// <summary>Maximum time from process start to <c>hello</c> (10 s).</summary>
        public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(10);
    }

    /// <summary>Liveness of a worker as the orchestrator sees it.</summary>
    public enum WorkerConnectionState
    {
        Ready,
        Unresponsive,
        Lost
    }

    /// <summary>
    /// Orchestrator side of the worker pipe: starts the worker (or adopts a connected pipe in tests), authenticates with
    /// the token, checks the protocol version, routes calls and their observer events, pings every
    /// <see cref="HeartbeatInterval"/>, and fails all pending calls with <c>SESSION_LOST</c> when the worker ends.
    /// </summary>
    public sealed class WorkerConnection : IDisposable
    {
        /// <summary>Command line switch carrying the orchestrator process id (parent watch, stale worker sweep).</summary>
        public const string ParentPidSwitch = "--parent-pid";

        public const string PipeSwitch = "--pipe";

        public const string OpennessDllSwitch = "--openness-dll";

        public const string LogDirectorySwitch = "--log-dir";

        public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(2);

        private readonly Stream _pipe;
        private readonly Process _process;
        private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);
        private readonly ConcurrentDictionary<string, PendingCall> _pending =
            new ConcurrentDictionary<string, PendingCall>(StringComparer.Ordinal);
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private Timer _heartbeat;
        private long _lastMessageTicks;
        private int _state = (int)WorkerConnectionState.Ready;
        private string _lostReason;
        private WorkerSessionState _lastState;

        private WorkerConnection(Stream pipe, Process process)
        {
            _pipe = pipe;
            _process = process;
            _lastMessageTicks = DateTime.UtcNow.Ticks;
        }

        public WorkerHello Hello { get; private set; }

        /// <summary>Worker process, or null for a connection adopted from a test pipe.</summary>
        public Process Process => _process;

        public WorkerConnectionState State => (WorkerConnectionState)Volatile.Read(ref _state);

        /// <summary>Why the worker was lost (null while it is alive).</summary>
        public string LostReason => Volatile.Read(ref _lostReason);

        /// <summary>Latest session state the worker reported (after every call and every ping).</summary>
        public WorkerSessionState LastState => Volatile.Read(ref _lastState);

        public DateTime LastMessageUtc => new DateTime(Interlocked.Read(ref _lastMessageTicks), DateTimeKind.Utc);

        /// <summary>Bridge log lines of the worker.</summary>
        public event EventHandler<string> LogReceived;

        /// <summary>Raised once when the state changes to <see cref="WorkerConnectionState.Unresponsive"/>, back to Ready, or to Lost.</summary>
        public event EventHandler<WorkerConnectionState> StateChanged;

        /// <summary>Starts a worker process and completes the handshake.</summary>
        public static async Task<WorkerConnection> StartAsync(WorkerStartInfo info, CancellationToken cancellationToken)
        {
            if (info == null)
            {
                throw new ArgumentNullException(nameof(info));
            }

            if (!File.Exists(info.ExecutablePath))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Worker executable not found: " + info.ExecutablePath,
                    "Reinstall TiaMcpXE or rebuild the solution so TiaMcpXE.Worker.exe is next to TiaMcpXE.UI.exe.");
            }

            var orchestratorPid = Process.GetCurrentProcess().Id;
            var pipeName = "TiaMcpXE." + orchestratorPid.ToString(CultureInfo.InvariantCulture) + "." + Guid.NewGuid().ToString("N");
            var token = NewToken();
            var psi = new ProcessStartInfo(info.ExecutablePath)
            {
                Arguments = PipeSwitch + " " + pipeName
                    + " " + ParentPidSwitch + " " + orchestratorPid.ToString(CultureInfo.InvariantCulture)
                    + " " + OpennessDllSwitch + " " + Quote(info.OpennessDllPath)
                    + (string.IsNullOrEmpty(info.LogDirectory) ? string.Empty : " " + LogDirectorySwitch + " " + Quote(info.LogDirectory)),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                WorkingDirectory = Path.GetDirectoryName(info.ExecutablePath) ?? string.Empty
            };
            if (info.Environment != null)
            {
                foreach (var pair in info.Environment)
                {
                    psi.EnvironmentVariables[pair.Key] = pair.Value;
                }
            }

            var process = Process.Start(psi) ?? throw new InvalidOperationException("The worker process did not start.");
            try
            {
                // The token travels on stdin, never on the command line where other processes could read it.
                await process.StandardInput.WriteLineAsync(token).ConfigureAwait(false);
                process.StandardInput.Close();

                var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await ConnectPipeAsync(pipe, process, info.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
                var connection = new WorkerConnection(pipe, process);
                await connection.HandshakeAsync(token, info.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
                return connection;
            }
            catch
            {
                KillQuietly(process, "handshake failed");
                throw;
            }
        }

        /// <summary>Adopts an already connected pipe (tests, in-process hosts) and completes the handshake.</summary>
        public static async Task<WorkerConnection> ConnectAsync(Stream pipe, string token, TimeSpan handshakeTimeout, CancellationToken cancellationToken)
        {
            var connection = new WorkerConnection(pipe, null);
            await connection.HandshakeAsync(token, handshakeTimeout, cancellationToken).ConfigureAwait(false);
            return connection;
        }

        /// <summary>A random 256-bit token as hex.</summary>
        public static string NewToken()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            return BitConverter.ToString(bytes).Replace("-", string.Empty);
        }

        private static async Task ConnectPipeAsync(NamedPipeClientStream pipe, Process process, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (process.HasExited)
                {
                    throw new TiaMcpException(McpErrorCodes.SessionLost,
                        "The worker process ended during start (exit code " + process.ExitCode + ").",
                        "See the worker log under %LOCALAPPDATA%\\DataLogXE\\TiaMcpXE\\logs\\workers.");
                }

                try
                {
                    // Short connect attempts so a worker that died is noticed quickly.
                    await Task.Run(() => pipe.Connect(250), cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (TimeoutException)
                {
                    if (DateTime.UtcNow > deadline)
                    {
                        throw new TiaMcpException(McpErrorCodes.Timeout,
                            "The worker did not open its pipe within " + (int)timeout.TotalSeconds + " s.");
                    }
                }
            }
        }

        private async Task HandshakeAsync(string token, TimeSpan timeout, CancellationToken cancellationToken)
        {
            await SendAsync(new WorkerMessage { Type = WorkerMessageTypes.Auth, Token = token }, cancellationToken).ConfigureAwait(false);
            {
                // Pipe reads of .NET Framework ignore cancellation tokens, so the timeout is raced against the read; on a
                // timeout the pipe is closed, which also ends the abandoned read.
                var read = WorkerFraming.ReadAsync(_pipe, cancellationToken);
                if (await Task.WhenAny(read, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false) != read)
                {
                    _pipe.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TiaMcpException(McpErrorCodes.Timeout, "The worker sent no hello within " + (int)timeout.TotalSeconds + " s.");
                }

                WorkerMessage hello;
                try
                {
                    hello = await read.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException)
                {
                    throw new TiaMcpException(McpErrorCodes.InternalError, "The worker closed the connection during the handshake: " + ex.Message);
                }

                if (hello?.Type != WorkerMessageTypes.Hello || hello.Hello == null)
                {
                    throw new TiaMcpException(McpErrorCodes.InternalError, "The worker refused the connection or sent no hello.");
                }

                if (hello.Hello.ProtocolVersion != WorkerFraming.ProtocolVersion)
                {
                    throw new TiaMcpException(McpErrorCodes.InternalError,
                        "Worker protocol " + hello.Hello.ProtocolVersion + " does not match orchestrator protocol "
                        + WorkerFraming.ProtocolVersion + ".",
                        "Install orchestrator and worker from the same build.");
                }

                Hello = hello.Hello;
            }

            Touch();
            _ = Task.Run(ReadLoopAsync);
            _heartbeat = new Timer(_ => OnHeartbeat(), null, HeartbeatInterval, HeartbeatInterval);
        }

        /// <summary>
        /// Runs a bridge method in the worker. Observer events (start, end, notices, defaults, progress) arrive on the pipe
        /// reader thread in the worker's order. Cancellation is forwarded; Openness calls already running finish.
        /// </summary>
        public async Task<object> CallAsync(
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken,
            ITiaCallObserver observer = null)
        {
            ThrowIfLost();
            var callId = Guid.NewGuid().ToString("N");
            var pending = new PendingCall(observer);
            _pending[callId] = pending;
            var client = (observer as ITiaClientCall)?.Client;
            try
            {
                try
                {
                    // Waiting for the pipe may be cancelled; a frame that is being written is always finished.
                    await SendAsync(new WorkerMessage
                    {
                        Type = WorkerMessageTypes.Call,
                        CallId = callId,
                        Method = method,
                        Args = arguments == null
                            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, string>(arguments, StringComparer.OrdinalIgnoreCase),
                        ClientId = client?.Id,
                        ClientName = client?.Name,
                        ReadOnly = (observer as ITiaCallControl)?.IsReadOnly,
                        AllowedAddresses = AllowedTargetAddresses.Allowed.ToArray(),
                        AllowedWriteAddresses = AllowedTargetAddresses.AllowedWrite.ToArray(),
                        AllowedProjectServers = AllowedProjectServers.Allowed.ToArray(),
                        AllowedWriteProjectServers = AllowedProjectServers.AllowedWrite.ToArray(),
                        AllowedDeleteProjectServers = AllowedProjectServers.AllowedDelete.ToArray()
                    }, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(
                        "The call was cancelled before it reached the worker of this TIA instance; nothing ran.", cancellationToken);
                }

                using (cancellationToken.Register(() => OnCallCancelled(callId, pending)))
                {
                    return await pending.Completion.Task.ConfigureAwait(false);
                }
            }
            finally
            {
                _pending.TryRemove(callId, out _);
            }
        }

        /// <summary>
        /// Forwards the cancel to the worker, which drops a queued call and lets a running Openness call finish. A worker that
        /// does not answer its heartbeat (frozen, or stuck in native code) cannot answer the cancel either: the call then ends
        /// here with CANCELLED instead of keeping the caller waiting (chaos test).
        /// </summary>
        private void OnCallCancelled(string callId, PendingCall pending)
        {
            _ = SendCancelAsync(callId);
            _ = EndCancelledCallWhenSilentAsync(pending);
        }

        private async Task EndCancelledCallWhenSilentAsync(PendingCall pending)
        {
            while (!pending.Completion.Task.IsCompleted && State != WorkerConnectionState.Lost)
            {
                if (State == WorkerConnectionState.Unresponsive)
                {
                    // Same form as a cancellation the worker reports (ToException): OperationCanceledException.
                    pending.Completion.TrySetException(new OperationCanceledException(
                        "The call was cancelled while the worker of this TIA instance does not answer (it may be stuck in "
                        + "Openness). If the call had started, it may still finish when the worker answers again; "
                        + "TiaInstance(list) reports workerState per instance."));
                    return;
                }

                await Task.WhenAny(pending.Completion.Task, Task.Delay(500)).ConfigureAwait(false);
            }
        }

        private async Task SendCancelAsync(string callId)
        {
            try
            {
                await SendAsync(new WorkerMessage { Type = WorkerMessageTypes.Cancel, CallId = callId }, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (TiaMcpException)
            {
                // The worker is gone; the pending call fails with SESSION_LOST on its own.
            }
        }

        /// <summary>
        /// Asks the worker to end its session (save decision as in <c>release</c>) and waits until it exits; kills it after
        /// <paramref name="timeout"/>. Returns true when the worker ended by itself.
        /// </summary>
        public async Task<bool> ShutdownAsync(bool? save, TimeSpan timeout)
        {
            if (State != WorkerConnectionState.Lost)
            {
                try
                {
                    await SendAsync(new WorkerMessage { Type = WorkerMessageTypes.Shutdown, Save = save }, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (TiaMcpException)
                {
                    // Already gone; fall through to the exit check.
                }
            }

            var ended = await WaitForEndAsync(timeout).ConfigureAwait(false);
            if (!ended && _process != null)
            {
                KillQuietly(_process, "did not end within " + (int)timeout.TotalSeconds + " s after shutdown");
            }

            MarkLost(ended ? "worker shut down" : "worker killed after shutdown timeout");
            return ended;
        }

        private async Task<bool> WaitForEndAsync(TimeSpan timeout)
        {
            if (_process == null)
            {
                var closed = new TaskCompletionSource<bool>();
                using (_closed.Token.Register(() => closed.TrySetResult(true)))
                {
                    return await Task.WhenAny(closed.Task, Task.Delay(timeout)).ConfigureAwait(false) == closed.Task;
                }
            }

            return await Task.Run(() => _process.WaitForExit((int)timeout.TotalMilliseconds)).ConfigureAwait(false);
        }

        private async Task ReadLoopAsync()
        {
            string reason = "worker closed the pipe";
            try
            {
                while (true)
                {
                    var message = await WorkerFraming.ReadAsync(_pipe, _closed.Token).ConfigureAwait(false);
                    if (message == null)
                    {
                        break;
                    }

                    Touch();
                    Dispatch(message);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException
                                       || ex is InvalidDataException || ex is JsonException)
            {
                reason = "worker pipe failed: " + ex.Message;
            }

            if (_process != null && _process.HasExited)
            {
                reason += " (exit code " + _process.ExitCode + ")";
            }

            MarkLost(reason);
        }

        private void Dispatch(WorkerMessage message)
        {
            switch (message.Type)
            {
                case WorkerMessageTypes.State:
                    Volatile.Write(ref _lastState, message.State);
                    return;
                case WorkerMessageTypes.Log:
                    LogReceived?.Invoke(this, message.Text);
                    return;
            }

            if (message.CallId == null || !_pending.TryGetValue(message.CallId, out var pending))
            {
                return;
            }

            var observer = pending.Observer;
            switch (message.Type)
            {
                case WorkerMessageTypes.Result:
                    pending.Completion.TrySetResult(message.Result.HasValue ? (object)message.Result.Value : null);
                    break;
                case WorkerMessageTypes.Error:
                    pending.Completion.TrySetException(ToException(message.Error));
                    break;
                case WorkerMessageTypes.Started:
                    observer?.OnStarted();
                    break;
                case WorkerMessageTypes.Completed:
                    observer?.OnCompleted();
                    break;
                case WorkerMessageTypes.Notice:
                    (observer as ITiaCallContextSink)?.AddNotice(message.Text);
                    break;
                case WorkerMessageTypes.Default:
                    (observer as ITiaCallContextSink)?.RecordDefault(message.Key, message.Value);
                    break;
                case WorkerMessageTypes.Progress:
                    (observer as ITiaCallContextSink)?.ReportProgress(message.Done ?? 0, message.Total ?? 0, message.Current);
                    break;
                case WorkerMessageTypes.Stopped:
                    (observer as ITiaCallControl)?.ReportStopped(message.Done ?? 0, message.Total ?? 0);
                    break;
            }
        }

        /// <summary>Rebuilds the worker's error as the exception the in-process bridge would have thrown.</summary>
        internal static Exception ToException(WorkerError error)
        {
            if (error == null)
            {
                return new TiaMcpException(McpErrorCodes.InternalError, "The worker reported an error without details.");
            }

            if (error.Code == McpErrorCodes.Cancelled)
            {
                return new OperationCanceledException(error.Message);
            }

            // A worker refused an address: the window of this process shows it to the user as a suggestion.
            AllowedTargetAddresses.NoteRefusedFromDetails(error.Code, error.Details.HasValue ? (object)error.Details.Value : null);
            return new TiaMcpException(
                error.Code,
                error.Message,
                error.Hint,
                null,
                error.Details.HasValue ? (object)error.Details.Value : null);
        }

        private void OnHeartbeat()
        {
            if (State == WorkerConnectionState.Lost)
            {
                return;
            }

            if (_process != null && _process.HasExited)
            {
                MarkLost("worker process exited (exit code " + _process.ExitCode + ")");
                return;
            }

            var silence = DateTime.UtcNow - LastMessageUtc;
            if (silence > HeartbeatInterval + HeartbeatInterval && State == WorkerConnectionState.Ready)
            {
                SetState(WorkerConnectionState.Unresponsive);
            }

            _ = SendPingAsync();
        }

        private async Task SendPingAsync()
        {
            try
            {
                await SendAsync(new WorkerMessage { Type = WorkerMessageTypes.Ping }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TiaMcpException)
            {
                // MarkLost already ran in SendAsync.
            }
        }

        private void Touch()
        {
            Interlocked.Exchange(ref _lastMessageTicks, DateTime.UtcNow.Ticks);
            if (State == WorkerConnectionState.Unresponsive)
            {
                SetState(WorkerConnectionState.Ready);
            }
        }

        /// <summary>Switches between Ready and Unresponsive; Lost is final and only set by <see cref="MarkLost"/>.</summary>
        private void SetState(WorkerConnectionState state)
        {
            var expected = state == WorkerConnectionState.Ready ? WorkerConnectionState.Unresponsive : WorkerConnectionState.Ready;
            if (Interlocked.CompareExchange(ref _state, (int)state, (int)expected) == (int)expected)
            {
                StateChanged?.Invoke(this, state);
            }
        }

        private void MarkLost(string reason)
        {
            if (Interlocked.Exchange(ref _state, (int)WorkerConnectionState.Lost) == (int)WorkerConnectionState.Lost)
            {
                return;
            }

            Volatile.Write(ref _lostReason, reason);
            _heartbeat?.Dispose();
            _closed.Cancel();
            foreach (var pending in _pending.Values)
            {
                pending.Completion.TrySetException(LostException(reason));
            }

            StateChanged?.Invoke(this, WorkerConnectionState.Lost);
        }

        private static TiaMcpException LostException(string reason)
        {
            return new TiaMcpException(McpErrorCodes.SessionLost,
                "The worker serving this TIA instance ended: " + reason + ".",
                "Unsaved changes of an instance started with user interface stay in TIA Portal; TiaInstance(list), then TiaInstance(attach) or TiaInstance(acquire).");
        }

        private void ThrowIfLost()
        {
            if (State == WorkerConnectionState.Lost)
            {
                throw LostException(LostReason ?? "connection closed");
            }
        }

        private async Task SendAsync(WorkerMessage message, CancellationToken cancellationToken)
        {
            ThrowIfLost();
            // Only the wait may be cancelled: a frame cut off halfway would break the framing of every later message.
            await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await WorkerFraming.WriteAsync(_pipe, message, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                MarkLost("worker pipe write failed: " + ex.Message);
                throw LostException(LostReason);
            }
            finally
            {
                _writeGate.Release();
            }
        }

        private static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private static void KillQuietly(Process process, string why)
        {
            try
            {
                if (!process.HasExited)
                {
                    Trace.WriteLine("TiaMcpXE: killing worker " + process.Id + ": " + why);
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // Exited between the check and the kill.
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Trace.WriteLine("TiaMcpXE: could not kill worker " + process.Id + ": " + ex.Message);
            }
        }

        /// <summary>Ends the worker without a save decision: unsaved work stays open in TIA.</summary>
        public void Dispose()
        {
            if (State != WorkerConnectionState.Lost)
            {
                ShutdownAsync(null, TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            }

            _heartbeat?.Dispose();
            _pipe.Dispose();
            _process?.Dispose();
        }

        private sealed class PendingCall
        {
            public PendingCall(ITiaCallObserver observer)
            {
                Observer = observer;
            }

            public ITiaCallObserver Observer { get; }

            public TaskCompletionSource<object> Completion { get; } =
                new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
