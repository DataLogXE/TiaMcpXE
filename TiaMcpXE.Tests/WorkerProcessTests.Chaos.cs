// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Chaos tests against a real TIA Portal through the session router, as the server runs it (the
    /// server must withstand any chaos and never behave unexpectedly). Each test checks three things: the affected call
    /// ends with a clear error instead of hanging, no process is left behind, and the client can work again afterwards.
    /// Live only: <c>TIA_MCP_LIVE_TIA_TESTS=1</c>. Every TIA instance runs without user interface and is closed by the test.
    /// </summary>
    public sealed partial class WorkerProcessTests
    {
        private static readonly TimeSpan ChaosCallDeadline = TimeSpan.FromSeconds(20);

        /// <summary>Killing the worker in the middle of an Openness call ends that call with SESSION_LOST at once.</summary>
        [TestMethod]
        public async Task ChaosWorkerKilledDuringACallFailsTheCallAndTheClientRecovers()
        {
            RequireLiveTia();
            using (var router = await StartChaosRouterAsync())
            {
                var client = ChaosClient("kill-worker");
                var tiaPid = await AcquireHeadlessAsync(router, client);
                var workerPid = WorkerOf(router, tiaPid);

                var call = router.ExecuteMcpInstanceMethodAsync("tia.project.create", NewProjectArgs("KillWorker"), CancellationToken.None, client);
                await Task.Delay(1500);
                Assert.IsFalse(call.IsCompleted, "The project creation is still running when the worker is killed.");
                var watch = Stopwatch.StartNew();
                Process.GetProcessById(workerPid).Kill();

                var error = await ExpectErrorAsync(call, ChaosCallDeadline);
                Trace.WriteLine("Running call failed " + watch.ElapsedMilliseconds + " ms after the worker was killed: " + error.Code + " " + error.Message);
                Assert.AreEqual(McpErrorCodes.SessionLost, error.Code);
                Assert.IsTrue(WaitGone(tiaPid, TimeSpan.FromSeconds(30)), "A TIA Portal without user interface ends with its worker.");

                var next = await ExpectErrorAsync(router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, client), ChaosCallDeadline);
                Assert.AreEqual(McpErrorCodes.SessionLost, next.Code, "The next call says that the bound instance ended.");
                StringAssert.Contains(next.Message, tiaPid.ToString(CultureInfo.InvariantCulture));

                var newPid = await AcquireHeadlessAsync(router, client);
                Assert.AreNotEqual(tiaPid, newPid);
                await router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, client);
                await ReleaseAsync(router, client, newPid);
            }

            AssertNoWorkerLeft();
        }

        /// <summary>A TIA Portal that dies while idle: the next call fails with SESSION_LOST and its worker ends.</summary>
        [TestMethod]
        public async Task ChaosTiaPortalKilledEndsItsWorkerAndTheNextCallReportsIt()
        {
            RequireLiveTia();
            using (var router = await StartChaosRouterAsync())
            {
                var client = ChaosClient("kill-tia");
                var tiaPid = await AcquireHeadlessAsync(router, client);
                var workerPid = WorkerOf(router, tiaPid);

                Process.GetProcessById(tiaPid).Kill();
                Assert.IsTrue(WaitGone(tiaPid, TimeSpan.FromSeconds(30)));

                var error = await ExpectErrorAsync(router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, client), ChaosCallDeadline);
                Trace.WriteLine("Call after TIA Portal was killed: " + error.Code + " " + error.Message);
                Assert.AreEqual(McpErrorCodes.SessionLost, error.Code);
                Assert.IsTrue(WaitGone(workerPid, TimeSpan.FromSeconds(30)), "The worker of a dead TIA Portal ends.");
                Assert.IsFalse(router.GetInstanceStatuses().Any(s => s.ProcessId == tiaPid), "The router forgets the dead instance.");

                var newPid = await AcquireHeadlessAsync(router, client);
                await ReleaseAsync(router, client, newPid);
            }

            AssertNoWorkerLeft();
        }

        /// <summary>
        /// A frozen worker (suspended process): the table shows it as not answering, a call with a deadline returns when its
        /// deadline expires, and after the worker runs again the session answers as before.
        /// </summary>
        [TestMethod]
        public async Task ChaosFrozenWorkerIsReportedAndRecoversWhenItRunsAgain()
        {
            RequireLiveTia();
            using (var router = await StartChaosRouterAsync())
            {
                var client = ChaosClient("freeze");
                var tiaPid = await AcquireHeadlessAsync(router, client);
                var workerPid = WorkerOf(router, tiaPid);
                using (var worker = Process.GetProcessById(workerPid))
                {
                    Assert.AreEqual(0, NtSuspendProcess(worker.Handle));
                    try
                    {
                        Assert.IsTrue(
                            SpinUntil(() => WorkerText(router, tiaPid).Contains("not answering"), TimeSpan.FromSeconds(10)),
                            "The sessions table shows the frozen worker: " + WorkerText(router, tiaPid));

                        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                        {
                            var watch = Stopwatch.StartNew();
                            var frozenCall = router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, deadline.Token, client);
                            var finished = await Task.WhenAny(frozenCall, Task.Delay(ChaosCallDeadline));
                            Assert.AreSame(frozenCall, finished, "A call to a frozen worker returns when its deadline expires.");
                            var outcome = await CaptureAsync(frozenCall);
                            Trace.WriteLine("Call to the frozen worker ended after " + watch.ElapsedMilliseconds + " ms: " + outcome);
                            Assert.IsTrue(outcome.StartsWith("cancelled", StringComparison.Ordinal) || outcome.StartsWith("error ", StringComparison.Ordinal), outcome);
                        }
                    }
                    finally
                    {
                        Assert.AreEqual(0, NtResumeProcess(worker.Handle));
                    }
                }

                Assert.IsTrue(SpinUntil(() => !WorkerText(router, tiaPid).Contains("not answering"), TimeSpan.FromSeconds(10)), "The worker answers again.");
                var list = (JsonElement)await WithDeadline(router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, client), ChaosCallDeadline);
                Assert.AreEqual(0, list.GetProperty("count").GetInt32());
                await ReleaseAsync(router, client, tiaPid);
            }

            AssertNoWorkerLeft();
        }

        /// <summary>Cancelling a long Openness call leaves the session usable; nothing is left half open.</summary>
        [TestMethod]
        public async Task ChaosCancelledLongCallLeavesTheSessionUsable()
        {
            RequireLiveTia();
            using (var router = await StartChaosRouterAsync())
            {
                var client = ChaosClient("cancel");
                var tiaPid = await AcquireHeadlessAsync(router, client);
                string outcome;
                using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500)))
                {
                    var watch = Stopwatch.StartNew();
                    outcome = await CaptureAsync(WithDeadline(
                        router.ExecuteMcpInstanceMethodAsync("tia.project.create", NewProjectArgs("Cancel"), cancel.Token, client),
                        TimeSpan.FromSeconds(120)));
                    Trace.WriteLine("Cancelled project creation ended after " + watch.ElapsedMilliseconds + " ms: " + outcome);
                    Assert.IsFalse(outcome.StartsWith("timeout", StringComparison.Ordinal), outcome);
                }

                // Whatever the cancel reached, the session answers and its state matches what the call reported: a running
                // Openness call finishes (the project exists), a call cancelled before it started did nothing.
                var list = (JsonElement)await WithDeadline(router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, client), TimeSpan.FromSeconds(120));
                var projects = list.GetProperty("count").GetInt32();
                Trace.WriteLine("Projects after the cancel: " + projects);
                Assert.AreEqual(outcome == "ok" ? 1 : 0, projects, "Outcome " + outcome + " must match the projects TIA Portal has open.");
                Assert.IsTrue(WorkerText(router, tiaPid).StartsWith("worker ", StringComparison.Ordinal) && !WorkerText(router, tiaPid).Contains("("));
                await ReleaseAsync(router, client, tiaPid);
            }

            AssertNoWorkerLeft();
        }

        /// <summary>Three clients on one instance call at the same time; every call succeeds and none waits unduly.</summary>
        [TestMethod]
        public async Task ChaosParallelClientsOnOneInstanceAllSucceed()
        {
            RequireLiveTia();
            using (var router = await StartChaosRouterAsync())
            {
                var owner = ChaosClient("parallel-a");
                var tiaPid = await AcquireHeadlessAsync(router, owner);
                var clients = new List<ClientCall> { owner, ChaosClient("parallel-b"), ChaosClient("parallel-c") };
                foreach (var other in clients.Skip(1))
                {
                    await router.ExecuteMcpInstanceMethodAsync("tia.instance.attach", new Dictionary<string, string> { ["processId"] = tiaPid.ToString(CultureInfo.InvariantCulture) }, CancellationToken.None, other);
                }

                var methods = new[] { "tia.project.list", "tia.instance.info", "tia.instance.list", "server.status" };
                var latencies = new List<long>();
                var calls = clients.SelectMany(c => Enumerable.Range(0, 15).Select(async i =>
                {
                    var watch = Stopwatch.StartNew();
                    await router.ExecuteMcpInstanceMethodAsync(methods[i % methods.Length], null, CancellationToken.None, c);
                    lock (latencies)
                    {
                        latencies.Add(watch.ElapsedMilliseconds);
                    }
                })).ToList();
                await WithDeadline(Task.WhenAll(calls), TimeSpan.FromSeconds(120));

                latencies.Sort();
                Trace.WriteLine("45 parallel calls of 3 clients: p50 " + latencies[latencies.Count / 2] + " ms, max " + latencies.Last() + " ms");
                Assert.AreEqual(45, latencies.Count);
                foreach (var other in clients.Skip(1))
                {
                    await router.ExecuteMcpInstanceMethodAsync("tia.instance.disconnect", null, CancellationToken.None, other);
                }

                await ReleaseAsync(router, owner, tiaPid);
            }

            AssertNoWorkerLeft();
        }

        /// <summary>Three clients acquire at the same moment: each gets its own instance, none is handed out twice.</summary>
        [TestMethod]
        public async Task ChaosConcurrentAcquireGivesEveryClientItsOwnInstance()
        {
            RequireLiveTia();
            using (var router = await StartChaosRouterAsync())
            {
                var clients = Enumerable.Range(0, 3).Select(i => ChaosClient("acquire-" + i)).ToList();
                var pids = await Task.WhenAll(clients.Select(c => AcquireHeadlessAsync(router, c)));
                Trace.WriteLine("Concurrent acquire: " + string.Join(", ", pids));
                Assert.AreEqual(3, pids.Distinct().Count(), "Every client gets its own instance: " + string.Join(", ", pids));
                foreach (var status in router.GetInstanceStatuses().Where(s => pids.Contains(s.ProcessId ?? 0)))
                {
                    Assert.AreEqual(1, status.Clients.Count, "Instance " + status.ProcessId + " has exactly one client.");
                }

                for (var i = 0; i < clients.Count; i++)
                {
                    await ReleaseAsync(router, clients[i], pids[i]);
                }
            }

            AssertNoWorkerLeft();
        }

        /// <summary>
        /// The orchestrator (TiaMcpXE.UI) dies while its worker runs an Openness call: the worker still ends within the
        /// exit deadline, and a TIA Portal without user interface ends with it.
        /// </summary>
        [TestMethod]
        public async Task ChaosOrchestratorKilledDuringACallLeavesNoWorker()
        {
            RequireLiveTia();
            var installation = Newest();
            using (TiaOpennessAccessDialogHandler.StartBackgroundWatcher(
                       new TiaConnectOptions { OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptOnce },
                       line => Trace.WriteLine(line)))
            using (var orchestrator = StartStandInOrchestrator())
            {
                var pipeName = "TiaMcpXE.Test." + Guid.NewGuid().ToString("N");
                var token = WorkerConnection.NewToken();
                int? tiaPid = null;
                using (var worker = StartWorker(WorkerExe(), pipeName, orchestrator.Id, installation.EntryAssemblyPath, token))
                using (var pipe = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous))
                {
                    try
                    {
                        pipe.Connect(10000);
                        var connection = await WorkerConnection.ConnectAsync(pipe, token, TimeSpan.FromSeconds(10), CancellationToken.None);
                        await connection.CallAsync("tia.instance.start", new Dictionary<string, string> { ["withUserInterface"] = "false" }, CancellationToken.None);
                        tiaPid = connection.LastState.AttachedProcessId;
                        Assert.IsTrue(tiaPid.HasValue);

                        var call = connection.CallAsync("tia.project.create", NewProjectArgs("KillUi"), CancellationToken.None);
                        await Task.Delay(1500);
                        Assert.IsFalse(call.IsCompleted, "The project creation runs when the orchestrator dies.");
                        var watch = Stopwatch.StartNew();
                        orchestrator.Kill();

                        Assert.IsTrue(worker.WaitForExit((int)OrphanDeadline.TotalMilliseconds),
                            "The worker must end within " + OrphanDeadline.TotalSeconds + " s although an Openness call runs.");
                        Trace.WriteLine("Worker ended " + watch.ElapsedMilliseconds + " ms after the orchestrator died during a call.");
                        Assert.IsTrue(WaitGone(tiaPid.Value, TimeSpan.FromSeconds(30)), "A TIA Portal without user interface ends with its worker.");
                    }
                    finally
                    {
                        KillIfRunning(worker);
                        if (tiaPid.HasValue && !WaitGone(tiaPid.Value, TimeSpan.Zero))
                        {
                            using (var tia = Process.GetProcessById(tiaPid.Value))
                            {
                                tia.Kill();
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Openness types the code uses with a fallback for older versions, so they need no capability feature: reason per type.
        /// </summary>
        private static readonly Dictionary<string, string> VersionFallbackTypes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Siemens.Engineering.Hmi.Globalization.GraphicsProvider"] = "V19 and V20 use Project.Graphics",
            ["Siemens.Engineering.HmiUnified.Cpm.PlantViewsProvider"] = "V19 and V20 use Project.PlantViews"
        };

        /// <summary>
        /// The capability table is measured, not assumed. For every installed version a worker of that version
        /// probes the table (the result must match <see cref="TiaVersionCapabilities.Feature.Since"/>) and checks every
        /// Openness type name the bridge source uses. A type that exists in one installed version but not in another must be
        /// covered by a capability feature or a documented fallback, so new version-dependent code cannot go unnoticed.
        /// Needs at least one installed TIA Portal, no running instance.
        /// </summary>
        [TestMethod]
        public async Task CapabilityTableMatchesEveryInstalledOpennessAndCoversEveryVersionDependentType()
        {
            var exe = WorkerExe();
            Newest();
            var literals = SourceOpennessTypeLiterals();
            var missingTypes = new Dictionary<string, HashSet<string>>();
            foreach (var installation in TiaOpennessInstallPaths.GetInstalledInstallations())
            {
                using (var connection = await WorkerConnection.StartAsync(new WorkerStartInfo
                {
                    ExecutablePath = exe,
                    OpennessDllPath = installation.EntryAssemblyPath,
                    Environment = NoDialogWatcher
                }, CancellationToken.None))
                {
                    var capabilities = (JsonElement)await connection.CallAsync(BridgeWorkerTarget.CapabilitiesMethod, null, CancellationToken.None);
                    var missing = capabilities.GetProperty("missing").EnumerateArray().Select(e => e.GetString()).OrderBy(s => s).ToArray();
                    var expected = TiaVersionCapabilities.Features.Where(f => f.Since > installation.MajorVersion).Select(f => f.Id).OrderBy(s => s).ToArray();
                    Trace.WriteLine(installation.VersionLabel + " lacks: " + string.Join(", ", missing));
                    CollectionAssert.AreEqual(expected, missing, installation.VersionLabel + ": probe result and measured Since disagree.");

                    var types = (JsonElement)await connection.CallAsync(
                        BridgeWorkerTarget.MissingTypesMethod,
                        new Dictionary<string, string> { ["names"] = string.Join(";", literals) },
                        CancellationToken.None);
                    missingTypes[installation.VersionLabel] = new HashSet<string>(types.GetProperty("missing").EnumerateArray().Select(e => e.GetString()), StringComparer.Ordinal);
                    await connection.ShutdownAsync(null, TimeSpan.FromSeconds(15));
                }
            }

            var dependent = literals
                .Where(n => missingTypes.Values.Any(s => s.Contains(n)) && missingTypes.Values.Any(s => !s.Contains(n)))
                .ToList();
            var covered = new HashSet<string>(TiaVersionCapabilities.Features.Where(f => f.TypeName != null).Select(f => f.TypeName), StringComparer.Ordinal);
            covered.UnionWith(TiaVersionCapabilities.Features.SelectMany(f => f.CompanionTypeNames));
            covered.UnionWith(VersionFallbackTypes.Keys);
            var uncovered = dependent.Where(n => !covered.Contains(n)).ToList();
            Trace.WriteLine("Version-dependent Openness types in the source: " + string.Join(", ", dependent));
            Assert.AreEqual(0, uncovered.Count,
                "Openness types used in the source exist only in some installed versions but no capability feature covers them: "
                + string.Join(", ", uncovered) + ". Add a feature to TiaVersionCapabilities or a documented fallback.");
        }

        private static List<string> SourceOpennessTypeLiterals()
        {
            var pattern = new System.Text.RegularExpressions.Regex("\"(Siemens\\.Engineering\\.[A-Za-z0-9_.]+)\"");
            return Directory.GetFiles(Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Bridge"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .SelectMany(f => pattern.Matches(File.ReadAllText(f)).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value))
                .Where(n => !n.EndsWith(".", StringComparison.Ordinal) && !n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }

        private static async Task<TiaSessionRouter> StartChaosRouterAsync()
        {
            var statePath = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N") + ".json");
            var router = new TiaSessionRouter(statePath) { WorkerExecutableOverride = WorkerExe() };
            router.LogReceived += (_, line) => Trace.WriteLine(line);
            await router.ConnectAsync(Newest().EntryAssemblyPath, new TiaConnectOptions { OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptOnce });
            return router;
        }

        private static ClientCall ChaosClient(string name)
        {
            return new ClientCall(new McpClientContext("chaos-" + name + "-" + Guid.NewGuid().ToString("N")));
        }

        private static async Task<int> AcquireHeadlessAsync(TiaSessionRouter router, ClientCall client)
        {
            var info = (JsonElement)await router.ExecuteMcpInstanceMethodAsync(
                "tia.instance.acquire",
                new Dictionary<string, string> { ["version"] = Newest().VersionLabel, ["withUserInterface"] = "false" },
                CancellationToken.None,
                client);
            return info.GetProperty("routing").GetProperty("client").GetProperty("boundProcessId").GetInt32();
        }

        private static async Task ReleaseAsync(TiaSessionRouter router, ClientCall client, int tiaPid)
        {
            await router.ExecuteMcpInstanceMethodAsync("tia.instance.release", new Dictionary<string, string> { ["save"] = "false" }, CancellationToken.None, client);
            Assert.IsTrue(WaitGone(tiaPid, TimeSpan.FromSeconds(60)), "release(save false) closes the instance the test started.");
        }

        private static Dictionary<string, string> NewProjectArgs(string name)
        {
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return new Dictionary<string, string> { ["directory"] = directory, ["name"] = name };
        }

        private static string WorkerText(TiaSessionRouter router, int tiaPid)
        {
            return router.GetInstanceStatuses().FirstOrDefault(s => s.ProcessId == tiaPid)?.Worker ?? "(no session)";
        }

        private static int WorkerOf(TiaSessionRouter router, int tiaPid)
        {
            var text = WorkerText(router, tiaPid);
            var digits = new string(text.Substring("worker ".Length).TakeWhile(char.IsDigit).ToArray());
            Assert.IsTrue(text.StartsWith("worker ", StringComparison.Ordinal) && digits.Length > 0, "Session runs in a worker: " + text);
            return int.Parse(digits, CultureInfo.InvariantCulture);
        }

        private static async Task<TiaMcpException> ExpectErrorAsync(Task<object> call, TimeSpan deadline)
        {
            var finished = await Task.WhenAny(call, Task.Delay(deadline));
            Assert.AreSame(call, finished, "The call must end within " + deadline.TotalSeconds + " s instead of hanging.");
            try
            {
                await call;
            }
            catch (TiaMcpException ex)
            {
                return ex;
            }

            Assert.Fail("The call succeeded, but an error was expected.");
            return null;
        }

        private static async Task<object> WithDeadline(Task<object> call, TimeSpan deadline)
        {
            var finished = await Task.WhenAny(call, Task.Delay(deadline));
            Assert.AreSame(call, finished, "The call must end within " + deadline.TotalSeconds + " s instead of hanging.");
            return await call;
        }

        private static async Task WithDeadline(Task call, TimeSpan deadline)
        {
            var finished = await Task.WhenAny(call, Task.Delay(deadline));
            Assert.AreSame(call, finished, "The calls must end within " + deadline.TotalSeconds + " s instead of hanging.");
            await call;
        }

        /// <summary>"ok", "cancelled", "error CODE message" or "timeout" (from <see cref="WithDeadline(Task{object},TimeSpan)"/>).</summary>
        private static async Task<string> CaptureAsync(Task<object> call)
        {
            try
            {
                await call;
                return "ok";
            }
            catch (OperationCanceledException)
            {
                return "cancelled";
            }
            catch (TiaMcpException ex)
            {
                return ex.Code == McpErrorCodes.Cancelled ? "cancelled (" + ex.Message + ")" : "error " + ex.Code + " " + ex.Message;
            }
            catch (AssertFailedException ex)
            {
                return "timeout " + ex.Message;
            }
        }

        private static bool SpinUntil(Func<bool> condition, TimeSpan timeout)
        {
            return SpinWait.SpinUntil(() =>
            {
                if (condition())
                {
                    return true;
                }

                Thread.Sleep(200);
                return false;
            }, timeout);
        }

        /// <summary>No worker started by this test process may survive its router.</summary>
        private static void AssertNoWorkerLeft()
        {
            var me = Process.GetCurrentProcess().Id;
            var left = SpinUntil(() => ChildWorkers(me).Count == 0, TimeSpan.FromSeconds(15));
            Assert.IsTrue(left, "Workers left behind: " + string.Join(", ", ChildWorkers(me)));
        }

        private static List<int> ChildWorkers(int parentId)
        {
            using (var searcher = new System.Management.ManagementObjectSearcher(
                       "SELECT ProcessId FROM Win32_Process WHERE Name='TiaMcpXE.Worker.exe' AND ParentProcessId=" + parentId.ToString(CultureInfo.InvariantCulture)))
            {
                return searcher.Get().Cast<System.Management.ManagementObject>().Select(o => Convert.ToInt32(o["ProcessId"], CultureInfo.InvariantCulture)).ToList();
            }
        }

        [DllImport("ntdll.dll")]
        private static extern int NtSuspendProcess(IntPtr processHandle);

        [DllImport("ntdll.dll")]
        private static extern int NtResumeProcess(IntPtr processHandle);
    }
}
