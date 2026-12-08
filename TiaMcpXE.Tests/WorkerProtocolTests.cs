// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Contract tests of the worker pipe (phase 2): handshake, token, calls with observer events,
    /// error mapping, cancellation, pings during a long call, and loss of the worker. The worker side runs in this process
    /// behind a real named pipe with a fake session.
    /// </summary>
    [TestClass]
    public sealed class WorkerProtocolTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        [TestMethod]
        public void FramesRoundTripAndRejectOversizedLength()
        {
            using (var stream = new MemoryStream())
            {
                var message = new WorkerMessage
                {
                    Type = WorkerMessageTypes.Call,
                    CallId = "c1",
                    Method = "tia.project.list",
                    Args = new Dictionary<string, string> { ["path"] = "Ü project" }
                };
                WorkerFraming.WriteAsync(stream, message, CancellationToken.None).GetAwaiter().GetResult();
                stream.Position = 0;

                var read = WorkerFraming.ReadAsync(stream, CancellationToken.None).GetAwaiter().GetResult();
                Assert.AreEqual("c1", read.CallId);
                Assert.AreEqual("Ü project", read.Args["path"]);
                Assert.IsNull(WorkerFraming.ReadAsync(stream, CancellationToken.None).GetAwaiter().GetResult(), "Clean end between frames.");
            }

            using (var stream = new MemoryStream(BitConverter.GetBytes(WorkerFraming.MaxFrameBytes + 1)))
            {
                Assert.ThrowsException<InvalidDataException>(() => WorkerFraming.ReadAsync(stream, CancellationToken.None).GetAwaiter().GetResult());
            }
        }

        [TestMethod]
        public void TokensCompareExactly()
        {
            Assert.IsTrue(WorkerFraming.TokensEqual("abc", "abc"));
            Assert.IsFalse(WorkerFraming.TokensEqual("abc", "abd"));
            Assert.IsFalse(WorkerFraming.TokensEqual("abc", "abcd"));
            Assert.IsFalse(WorkerFraming.TokensEqual("abc", null));
            Assert.AreEqual(64, WorkerConnection.NewToken().Length);
            Assert.AreNotEqual(WorkerConnection.NewToken(), WorkerConnection.NewToken());
        }

        [TestMethod]
        public async Task CallReturnsResultAndForwardsObserverEventsInOrder()
        {
            using (var pair = await PipePair.StartAsync(new FakeTarget()))
            {
                var observer = new RecordingObserver(new McpClientContext("client-a", "Claude"), readOnly: true);
                var result = (JsonElement)await pair.Connection.CallAsync("fake.echo", new Dictionary<string, string> { ["x"] = "1" }, CancellationToken.None, observer);

                Assert.AreEqual("1", result.GetProperty("x").GetString());
                Assert.AreEqual("client-a", result.GetProperty("client").GetString(), "The client id reaches the worker (fairness key).");
                Assert.IsTrue(result.GetProperty("readOnly").GetBoolean());
                CollectionAssert.AreEqual(
                    new[] { "started", "notice:hello", "default:path=P1", "progress:1/2:item", "completed" },
                    observer.Events.ToArray());
                Assert.AreEqual("V21", pair.Connection.Hello.TiaVersion);
            }
        }

        [TestMethod]
        public async Task ErrorsKeepCodeHintAndDetails()
        {
            using (var pair = await PipePair.StartAsync(new FakeTarget()))
            {
                var own = await AssertThrowsAsync<TiaMcpException>(() => pair.Connection.CallAsync("fake.fail", null, CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.ProjectUnsaved, own.Code);
                Assert.AreEqual("Save first.", own.Hint);
                Assert.AreEqual(true, ((JsonElement)own.Details).GetProperty("unsavedChanges").GetBoolean());

                var generic = await AssertThrowsAsync<TiaMcpException>(() => pair.Connection.CallAsync("fake.boom", null, CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.InvalidArgument, generic.Code);
                Assert.IsNull(generic.Hint, "A generic hint is left to the orchestrator, which knows the tool name.");
                StringAssert.Contains(generic.Message, "bad value");
            }
        }

        [TestMethod]
        public async Task CancelReachesARunningCall()
        {
            var target = new FakeTarget();
            using (var pair = await PipePair.StartAsync(target))
            using (var cts = new CancellationTokenSource())
            {
                var call = pair.Connection.CallAsync("fake.wait", null, cts.Token);
                Assert.IsTrue(target.WaitStarted.Wait(Timeout));
                cts.Cancel();
                await AssertThrowsAsync<OperationCanceledException>(() => call);
            }
        }

        [TestMethod]
        public async Task PingsAreAnsweredWhileACallBlocks()
        {
            var target = new FakeTarget();
            using (var pair = await PipePair.StartAsync(target))
            using (var cts = new CancellationTokenSource())
            {
                var call = pair.Connection.CallAsync("fake.wait", null, cts.Token);
                Assert.IsTrue(target.WaitStarted.Wait(Timeout));
                var deadline = DateTime.UtcNow + WorkerConnection.HeartbeatInterval + WorkerConnection.HeartbeatInterval + TimeSpan.FromSeconds(1);
                while (pair.Connection.LastState == null && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(100);
                }

                Assert.IsNotNull(pair.Connection.LastState, "The worker answered a ping although its call blocks.");
                Assert.AreEqual("busy-call", pair.Connection.LastState.StaCurrentWorkName);
                Assert.AreEqual(WorkerConnectionState.Ready, pair.Connection.State);
                cts.Cancel();
                await AssertThrowsAsync<OperationCanceledException>(() => call);
            }
        }

        [TestMethod]
        public async Task PendingCallsFailWithSessionLostWhenTheWorkerEnds()
        {
            var target = new FakeTarget();
            using (var pair = await PipePair.StartAsync(target))
            {
                var call = pair.Connection.CallAsync("fake.wait", null, CancellationToken.None);
                Assert.IsTrue(target.WaitStarted.Wait(Timeout));
                pair.ServerPipe.Dispose();

                var lost = await AssertThrowsAsync<TiaMcpException>(() => call);
                Assert.AreEqual(McpErrorCodes.SessionLost, lost.Code);
                Assert.AreEqual(WorkerConnectionState.Lost, pair.Connection.State);
                var next = await AssertThrowsAsync<TiaMcpException>(() => pair.Connection.CallAsync("fake.echo", null, CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.SessionLost, next.Code);
            }
        }

        [TestMethod]
        public async Task ShutdownPassesTheSaveDecisionAndEndsTheHost()
        {
            var target = new FakeTarget();
            using (var pair = await PipePair.StartAsync(target))
            {
                Assert.IsTrue(await pair.Connection.ShutdownAsync(false, Timeout));
                Assert.AreEqual(false, target.ShutdownSave);
                Assert.IsTrue(await pair.HostRun);
                Assert.AreEqual("shutdown requested", pair.Host.EndReason);
            }
        }

        [TestMethod]
        public async Task WrongTokenIsRefused()
        {
            var name = "TiaMcpXE.Test." + Guid.NewGuid().ToString("N");
            using (var server = WorkerProcessMain.CreatePipe(name))
            using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                var accept = server.WaitForConnectionAsync();
                client.Connect((int)Timeout.TotalMilliseconds);
                await accept;
                var host = new WorkerHost(server, new FakeTarget(), "right", new WorkerHello { ProtocolVersion = WorkerFraming.ProtocolVersion });
                var run = Task.Run(async () =>
                {
                    var regular = await host.RunAsync();
                    server.Dispose();
                    return regular;
                });

                var refused = await AssertThrowsAsync<TiaMcpException>(
                    () => WorkerConnection.ConnectAsync(client, "wrong", TimeSpan.FromSeconds(3), CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.InternalError, refused.Code, refused.Message);
                Assert.IsFalse(await run);
                StringAssert.StartsWith(host.EndReason, "refused");
            }
        }

        [TestMethod]
        public async Task ProtocolMismatchIsRefusedByTheOrchestrator()
        {
            var name = "TiaMcpXE.Test." + Guid.NewGuid().ToString("N");
            using (var server = WorkerProcessMain.CreatePipe(name))
            using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                var accept = server.WaitForConnectionAsync();
                client.Connect((int)Timeout.TotalMilliseconds);
                await accept;
                var host = new WorkerHost(server, new FakeTarget(), "t", new WorkerHello { ProtocolVersion = WorkerFraming.ProtocolVersion + 1 });
                _ = host.RunAsync();

                var ex = await AssertThrowsAsync<TiaMcpException>(() => WorkerConnection.ConnectAsync(client, "t", Timeout, CancellationToken.None));
                StringAssert.Contains(ex.Message, "protocol");
            }
        }

        [TestMethod]
        public void MissingOpennessApiBecomesNotSupportedInVersion()
        {
            var error = WorkerHost.ToWorkerError(
                new System.Reflection.TargetInvocationException(new TypeLoadException("Siemens.Engineering.SW.VirtualPlcSettingsProvider")),
                "V20");
            Assert.AreEqual(McpErrorCodes.NotSupportedInVersion, error.Code);
            StringAssert.Contains(error.Message, "V20");
            StringAssert.Contains(error.Hint, "TiaInstance(versions)");

            var plain = WorkerHost.ToWorkerError(new InvalidOperationException("Project has no public Close()."), "V20");
            Assert.AreNotEqual(McpErrorCodes.NotSupportedInVersion, plain.Code);
        }

        [TestMethod]
        public void WorkerErrorOfACancellationBecomesOperationCanceled()
        {
            var error = WorkerHost.ToWorkerError(new OperationCanceledException("stop"));
            Assert.AreEqual(McpErrorCodes.Cancelled, error.Code);
            Assert.IsInstanceOfType(WorkerConnection.ToException(error), typeof(OperationCanceledException));
        }

        private static async Task<T> AssertThrowsAsync<T>(Func<Task> action) where T : Exception
        {
            try
            {
                await action();
            }
            catch (T expected)
            {
                return expected;
            }
            catch (Exception other) when (typeof(T) == typeof(Exception))
            {
                return (T)other;
            }

            Assert.Fail("Expected " + typeof(T).Name + ".");
            return null;
        }

        /// <summary>A worker host on a real named pipe in this process and the orchestrator connection to it.</summary>
        private sealed class PipePair : IDisposable
        {
            public NamedPipeServerStream ServerPipe { get; private set; }

            public NamedPipeClientStream ClientPipe { get; private set; }

            public WorkerHost Host { get; private set; }

            public Task<bool> HostRun { get; private set; }

            public WorkerConnection Connection { get; private set; }

            public static async Task<PipePair> StartAsync(IWorkerSessionTarget target)
            {
                var name = "TiaMcpXE.Test." + Guid.NewGuid().ToString("N");
                var pair = new PipePair
                {
                    ServerPipe = WorkerProcessMain.CreatePipe(name),
                    ClientPipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous)
                };
                var accept = pair.ServerPipe.WaitForConnectionAsync();
                pair.ClientPipe.Connect((int)Timeout.TotalMilliseconds);
                await accept;
                pair.Host = new WorkerHost(pair.ServerPipe, target, "token", new WorkerHello
                {
                    ProtocolVersion = WorkerFraming.ProtocolVersion,
                    ProcessId = 1,
                    TiaVersion = "V21"
                });
                // Like WorkerProcessMain: the worker closes its pipe when the host ends.
                pair.HostRun = Task.Run(async () =>
                {
                    var regular = await pair.Host.RunAsync();
                    pair.ServerPipe.Dispose();
                    return regular;
                });
                pair.Connection = await WorkerConnection.ConnectAsync(pair.ClientPipe, "token", Timeout, CancellationToken.None);
                return pair;
            }

            public void Dispose()
            {
                ServerPipe.Dispose();
                ClientPipe.Dispose();
                Connection?.Dispose();
            }
        }

        private sealed class RecordingObserver : ITiaCallObserver, ITiaCallContextSink, ITiaClientCall, ITiaCallControl
        {
            public RecordingObserver(McpClientContext client, bool readOnly)
            {
                Client = client;
                IsReadOnly = readOnly;
            }

            public ConcurrentQueue<string> Events { get; } = new ConcurrentQueue<string>();

            public McpClientContext Client { get; }

            public int? TargetProcessId { get; set; }

            public bool IsReadOnly { get; }

            public void OnStarted() => Events.Enqueue("started");

            public void OnCompleted() => Events.Enqueue("completed");

            public void AddNotice(string notice) => Events.Enqueue("notice:" + notice);

            public void RecordDefault(string key, string value) => Events.Enqueue("default:" + key + "=" + value);

            public void ReportProgress(int done, int total, string current) => Events.Enqueue("progress:" + done + "/" + total + ":" + current);

            public void ReportStopped(int done, int total) => Events.Enqueue("stopped:" + done + "/" + total);
        }

        private sealed class FakeTarget : IWorkerSessionTarget
        {
            private volatile string _busy;

            public ManualResetEventSlim WaitStarted { get; } = new ManualResetEventSlim();

            public bool? ShutdownSave { get; private set; }

            public event EventHandler<string> LogReceived;

            public async Task<object> ExecuteAsync(string method, IDictionary<string, string> arguments, CancellationToken cancellationToken, ITiaCallObserver observer)
            {
                switch (method)
                {
                    case "fake.echo":
                        observer?.OnStarted();
                        var sink = (ITiaCallContextSink)observer;
                        sink?.AddNotice("hello");
                        sink?.RecordDefault("path", "P1");
                        sink?.ReportProgress(1, 2, "item");
                        observer?.OnCompleted();
                        return new
                        {
                            x = arguments != null && arguments.TryGetValue("x", out var x) ? x : null,
                            client = (observer as ITiaClientCall)?.Client?.Id,
                            readOnly = (observer as ITiaCallControl)?.IsReadOnly
                        };
                    case "fake.fail":
                        throw new TiaMcpException(McpErrorCodes.ProjectUnsaved, "Unsaved.", "Save first.", details: new { unsavedChanges = true });
                    case "fake.boom":
                        throw new ArgumentException("bad value");
                    case "fake.wait":
                        _busy = "busy-call";
                        WaitStarted.Set();
                        try
                        {
                            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
                        }
                        finally
                        {
                            _busy = null;
                        }

                        return null;
                    default:
                        LogReceived?.Invoke(this, "unknown " + method);
                        throw new InvalidOperationException("Unknown method: " + method);
                }
            }

            public WorkerSessionState CaptureState()
            {
                return new WorkerSessionState { ConnectionState = "Connected", StaCurrentWorkName = _busy };
            }

            public void Shutdown(bool? save)
            {
                ShutdownSave = save;
            }

            public void Dispose()
            {
            }
        }
    }
}
