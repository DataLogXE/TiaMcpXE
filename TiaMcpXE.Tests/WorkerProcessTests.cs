// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
    /// End-to-end tests with the real <c>TiaMcpXE.Worker.exe</c> and the installed Openness assemblies (no TIA Portal
    /// process needed): one Openness version per worker, several versions side by side, and the no-orphan rule.
    /// Inconclusive when the worker was not built or no TIA Portal is installed.
    /// </summary>
    [TestClass]
    public sealed partial class WorkerProcessTests
    {
        /// <summary>A worker must be gone this long after its orchestrator ended.</summary>
        private static readonly TimeSpan OrphanDeadline = TimeSpan.FromSeconds(15);

        private static readonly Dictionary<string, string> NoDialogWatcher = new Dictionary<string, string>
        {
            // The orchestrator owns the only Openness access dialog watcher.
            ["TIA_OPENNESS_NO_AUTO_DISMISS"] = "1"
        };

        private static string WorkerExe()
        {
            var configuration = AppContext.BaseDirectory.IndexOf(@"\Release\", StringComparison.OrdinalIgnoreCase) >= 0 ? "Release" : "Debug";
            var path = Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Worker", "bin", configuration, "net48", "TiaMcpXE.Worker.exe");
            if (!File.Exists(path))
            {
                Assert.Inconclusive("Worker not built: " + path);
            }

            return path;
        }

        private static TiaOpennessInstallation Newest()
        {
            var installed = TiaOpennessInstallPaths.GetInstalledInstallations();
            if (installed.Count == 0)
            {
                Assert.Inconclusive("No TIA Portal with Openness installed.");
            }

            return installed[0];
        }

        [TestMethod]
        public async Task EveryInstalledVersionRunsInItsOwnWorkerSideBySide()
        {
            var exe = WorkerExe();
            Newest();
            var installed = TiaOpennessInstallPaths.GetInstalledInstallations();
            var connections = await Task.WhenAll(installed.Select(i => WorkerConnection.StartAsync(new WorkerStartInfo
            {
                ExecutablePath = exe,
                OpennessDllPath = i.EntryAssemblyPath,
                Environment = NoDialogWatcher
            }, CancellationToken.None)));
            try
            {
                for (var n = 0; n < installed.Count; n++)
                {
                    Assert.AreEqual(installed[n].VersionLabel, connections[n].Hello.TiaVersion);
                    Assert.AreEqual(installed[n].OpennessDirectory, connections[n].Hello.OpennessDirectory);
                    var info = (JsonElement)await connections[n].CallAsync("tia.version.info", null, CancellationToken.None);
                    Assert.AreEqual(installed[n].VersionLabel, info.GetProperty("tiaVersion").GetString());
                    Assert.IsFalse(info.GetProperty("sessionConnected").GetBoolean());
                    var loaded = (JsonElement)await connections[n].CallAsync(BridgeWorkerTarget.LoadedAssembliesMethod, null, CancellationToken.None);
                    var locations = loaded.GetProperty("assemblies").EnumerateArray().Select(e => e.GetString()).ToList();
                    Assert.IsTrue(locations.Count > 0, "The worker loaded Openness.");
                    var foreign = locations.Where(l => !string.Equals(Path.GetDirectoryName(l), installed[n].OpennessDirectory, StringComparison.OrdinalIgnoreCase)).ToList();
                    Assert.AreEqual(0, foreign.Count, installed[n].VersionLabel + " worker loaded Siemens assemblies from elsewhere: " + string.Join(", ", foreign));
                }
            }
            finally
            {
                foreach (var connection in connections)
                {
                    Assert.IsTrue(await connection.ShutdownAsync(null, TimeSpan.FromSeconds(15)), "Worker ends by itself after shutdown.");
                    Assert.IsTrue(connection.Process.HasExited);
                    connection.Dispose();
                }
            }
        }

        /// <summary>
        /// Memory of a worker with Openness loaded and no TIA session, per installed version (private bytes). A worker
        /// with an attached session and an open project stays in the same range (V21 after a full smoke test: 71 MB);
        /// TIA Portal itself takes 1-2 GB per instance.
        /// </summary>
        [TestMethod]
        public async Task WorkerMemoryMeetsQ8()
        {
            var exe = WorkerExe();
            Newest();
            foreach (var installation in TiaOpennessInstallPaths.GetInstalledInstallations())
            {
                using (var connection = await WorkerConnection.StartAsync(new WorkerStartInfo
                {
                    ExecutablePath = exe,
                    OpennessDllPath = installation.EntryAssemblyPath,
                    Environment = NoDialogWatcher
                }, CancellationToken.None))
                {
                    await connection.CallAsync("tia.version.info", null, CancellationToken.None);
                    connection.Process.Refresh();
                    var privateMb = connection.Process.PrivateMemorySize64 / (1024.0 * 1024.0);
                    var report = installation.VersionLabel + " worker with Openness loaded: "
                                 + privateMb.ToString("0", CultureInfo.InvariantCulture) + " MB private bytes";
                    Console.WriteLine(report);
                    Assert.IsTrue(privateMb < 150, report + "; budget 150 MB per worker without TIA content.");
                    await connection.ShutdownAsync(null, TimeSpan.FromSeconds(15));
                }
            }
        }

        /// <summary>
        /// Added latency of the process boundary, p95 below 5 ms per call without large payloads. Measured with a
        /// worker control call that does not touch Openness, so only the pipe, the worker host and the routing count.
        /// </summary>
        [TestMethod]
        public async Task ProcessBoundaryLatencyMeetsQ1()
        {
            var exe = WorkerExe();
            var installation = Newest();
            using (var connection = await WorkerConnection.StartAsync(new WorkerStartInfo
            {
                ExecutablePath = exe,
                OpennessDllPath = installation.EntryAssemblyPath,
                Environment = NoDialogWatcher
            }, CancellationToken.None))
            {
                var args = new Dictionary<string, string> { ["pinnedProcessId"] = "1" };
                for (var i = 0; i < 100; i++)
                {
                    await connection.CallAsync(BridgeWorkerTarget.ConfigureMethod, args, CancellationToken.None);
                }

                var samples = new List<double>();
                var watch = new Stopwatch();
                for (var i = 0; i < 1000; i++)
                {
                    watch.Restart();
                    await connection.CallAsync(BridgeWorkerTarget.ConfigureMethod, args, CancellationToken.None);
                    samples.Add(watch.Elapsed.TotalMilliseconds);
                }

                samples.Sort();
                var p50 = samples[samples.Count / 2];
                var p95 = samples[(int)(samples.Count * 0.95)];
                var report = "Worker round trip (separate process): p50 " + p50.ToString("0.00", CultureInfo.InvariantCulture)
                             + " ms, p95 " + p95.ToString("0.00", CultureInfo.InvariantCulture) + " ms";
                Console.WriteLine(report);
                Assert.IsTrue(p95 < 5, report + "; Q1 requires p95 < 5 ms.");
                await connection.ShutdownAsync(null, TimeSpan.FromSeconds(15));
            }
        }

        [TestMethod]
        public async Task WorkerEndsWhenItsOrchestratorIsKilled()
        {
            var exe = WorkerExe();
            var installation = Newest();
            using (var orchestrator = StartStandInOrchestrator())
            {
                var pipeName = "TiaMcpXE.Test." + Guid.NewGuid().ToString("N");
                var token = WorkerConnection.NewToken();
                using (var worker = StartWorker(exe, pipeName, orchestrator.Id, installation.EntryAssemblyPath, token))
                using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    try
                    {
                        pipe.Connect(10000);
                        using (var connection = await WorkerConnection.ConnectAsync(pipe, token, TimeSpan.FromSeconds(10), CancellationToken.None))
                        {
                            Assert.AreEqual(installation.VersionLabel, connection.Hello.TiaVersion);

                            orchestrator.Kill();
                            var stopwatch = Stopwatch.StartNew();
                            Assert.IsTrue(worker.WaitForExit((int)OrphanDeadline.TotalMilliseconds),
                                "The worker must end within " + OrphanDeadline.TotalSeconds + " s after its orchestrator was killed.");
                            Trace.WriteLine("Worker ended " + stopwatch.ElapsedMilliseconds + " ms after the orchestrator was killed.");
                        }
                    }
                    finally
                    {
                        KillIfRunning(worker);
                    }
                }
            }
        }

        [TestMethod]
        public void WorkerWithoutConnectionExits()
        {
            var exe = WorkerExe();
            var installation = Newest();
            using (var worker = StartWorker(exe, "TiaMcpXE.Test." + Guid.NewGuid().ToString("N"), Process.GetCurrentProcess().Id,
                       installation.EntryAssemblyPath, WorkerConnection.NewToken()))
            {
                try
                {
                    Assert.IsTrue(worker.WaitForExit(20000), "A worker nobody connects to must not stay behind.");
                    Assert.AreEqual(WorkerProcessMain.ExitNoConnection, worker.ExitCode);
                }
                finally
                {
                    KillIfRunning(worker);
                }
            }
        }

        [TestMethod]
        public async Task MissingWorkerExecutableIsReported()
        {
            var ex = await Assert.ThrowsExceptionAsync<TiaMcpException>(() => WorkerConnection.StartAsync(new WorkerStartInfo
            {
                ExecutablePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "TiaMcpXE.Worker.exe"),
                OpennessDllPath = "x"
            }, CancellationToken.None));
            Assert.AreEqual(McpErrorCodes.NotFound, ex.Code);
        }

        /// <summary>Set to 1 to run the tests that start TIA Portal (slow, need a license and a desktop).</summary>
        private const string LiveTiaVariable = "TIA_MCP_LIVE_TIA_TESTS";

        private static void RequireLiveTia()
        {
            if (Environment.GetEnvironmentVariable(LiveTiaVariable) != "1")
            {
                Assert.Inconclusive("Starts TIA Portal; set " + LiveTiaVariable + "=1 to run.");
            }
        }

        /// <summary>
        /// A TIA instance stays open unless a client closes it by command. When the orchestrator
        /// is killed, the worker ends and the TIA Portal it started (with user interface) keeps running.
        /// </summary>
        [TestMethod]
        public async Task WorkerLeavesTheTiaItStartedOpenWhenItsOrchestratorIsKilled()
        {
            RequireLiveTia();
            await RunWithStartedTia(modify: false, async (worker, tiaPid) =>
            {
                Assert.IsTrue(worker.WaitForExit((int)OrphanDeadline.TotalMilliseconds), "Worker ended.");
                Assert.IsFalse(WaitGone(tiaPid, TimeSpan.FromSeconds(5)), "The TIA Portal the worker started stays open.");
                await Task.CompletedTask;
            });
        }

        /// <summary>Unsaved work is never discarded by a vanished orchestrator; that TIA Portal stays open.</summary>
        [TestMethod]
        public async Task WorkerLeavesATiaWithUnsavedChangesOpenWhenItsOrchestratorIsKilled()
        {
            RequireLiveTia();
            await RunWithStartedTia(modify: true, async (worker, tiaPid) =>
            {
                Assert.IsTrue(worker.WaitForExit((int)OrphanDeadline.TotalMilliseconds), "Worker ended.");
                Assert.IsFalse(WaitGone(tiaPid, TimeSpan.FromSeconds(5)), "TIA Portal with unsaved changes must stay open.");
                await Task.CompletedTask;
            });
        }

        /// <summary>
        /// Plan phase 4: the router loads the newest Openness itself and runs an instance of an older installed version in
        /// a worker of that version; list and info report the version.
        /// </summary>
        [TestMethod]
        public async Task RouterRunsAnOlderTiaVersionInAWorkerOfThatVersion()
        {
            RequireLiveTia();
            var exe = WorkerExe();
            var installed = TiaOpennessInstallPaths.GetInstalledInstallations();
            if (installed.Count < 2)
            {
                Assert.Inconclusive("Needs two installed TIA Portal versions.");
            }

            var newest = installed[0];
            var older = installed[1];
            var statePath = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N") + ".json");
            using (var router = new TiaSessionRouter(statePath) { WorkerExecutableOverride = exe })
            {
                router.LogReceived += (_, line) => Trace.WriteLine(line);
                await router.ConnectAsync(newest.EntryAssemblyPath, new TiaConnectOptions { OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptOnce });
                var caller = new ClientCall(new McpClientContext("live-" + Guid.NewGuid().ToString("N")));
                try
                {
                    var versions = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.versions", null, CancellationToken.None, caller);
                    Assert.AreEqual(newest.VersionLabel, versions.GetProperty("defaultVersion").GetString());

                    await router.ExecuteMcpInstanceMethodAsync("tia.instance.acquire", new Dictionary<string, string>
                    {
                        ["version"] = older.VersionLabel,
                        ["withUserInterface"] = "false"
                    }, CancellationToken.None, caller);

                    var info = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.info", null, CancellationToken.None, caller);
                    Assert.AreEqual(older.VersionLabel, info.GetProperty("tiaVersion").GetString(), "The session runs the Openness of its TIA version.");

                    var list = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.list", null, CancellationToken.None, caller);
                    var mine = list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("isMine").GetBoolean());
                    Assert.AreEqual(older.VersionLabel, mine.GetProperty("version").GetString());
                    Assert.AreEqual("WithoutUserInterface", mine.GetProperty("mode").GetString(), "Openness details come from a discovery worker of that version.");

                    var projects = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.project.list", null, CancellationToken.None, caller);
                    Assert.AreEqual(0, projects.GetProperty("count").GetInt32());

                    // release: unsaved work needs a save decision; save false closes and ends the instance.
                    var projectDir = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(projectDir);
                    await router.ExecuteMcpInstanceMethodAsync("tia.project.create", new Dictionary<string, string> { ["directory"] = projectDir, ["name"] = "Release" }, CancellationToken.None, caller);
                    await router.ExecuteMcpInstanceMethodAsync("tia.project.devicegroup.create", new Dictionary<string, string> { ["name"] = "Unsaved" }, CancellationToken.None, caller);
                    var refused = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                        () => router.ExecuteMcpInstanceMethodAsync("tia.instance.release", null, CancellationToken.None, caller));
                    Assert.AreEqual(McpErrorCodes.ProjectUnsaved, refused.Code);
                    var tiaPid = mine.GetProperty("processId").GetInt32();
                    var released = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.release", new Dictionary<string, string> { ["save"] = "false" }, CancellationToken.None, caller);
                    Assert.IsTrue(released.GetProperty("closed").GetBoolean());
                    Assert.IsTrue(WaitGone(tiaPid, TimeSpan.FromSeconds(20)), "The released instance the server started has ended.");
                }
                finally
                {
                    // Cleanup when an assertion failed before release; after release the client is no longer bound.
                    try
                    {
                        await router.ExecuteMcpInstanceMethodAsync("tia.instance.terminate", null, CancellationToken.None, caller);
                    }
                    catch (TiaMcpException ex)
                    {
                        Trace.WriteLine("Cleanup terminate: " + ex.Message);
                    }
                }
            }
        }

        /// <summary>
        /// A client that vanishes without release closes nothing. An instance with
        /// unsaved work is reported as orphaned for another client to take over; a clean one stays open for reuse.
        /// </summary>
        [TestMethod]
        public async Task VanishedClientLeavesItsInstanceOpenAndUnsavedWorkOrphaned()
        {
            RequireLiveTia();
            var exe = WorkerExe();
            var newest = Newest();
            var statePath = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N") + ".json");
            using (var router = new TiaSessionRouter(statePath) { WorkerExecutableOverride = exe })
            {
                router.LogReceived += (_, line) => Trace.WriteLine(line);
                await router.ConnectAsync(newest.EntryAssemblyPath, new TiaConnectOptions { OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptOnce });
                var acquireArgs = new Dictionary<string, string> { ["version"] = newest.VersionLabel, ["withUserInterface"] = "false" };

                // Clean instance: stays open and is not orphaned.
                var clean = new ClientCall(new McpClientContext("clean-" + Guid.NewGuid().ToString("N")));
                var cleanInfo = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.acquire", acquireArgs, CancellationToken.None, clean);
                var cleanPid = cleanInfo.GetProperty("routing").GetProperty("client").GetProperty("boundProcessId").GetInt32();
                router.ReleaseClient(clean.Client);
                Assert.IsFalse(WaitGone(cleanPid, TimeSpan.FromSeconds(5)), "An instance stays open when its client vanishes.");

                // Unsaved work: stays open and orphaned until another client decides.
                var owner = new ClientCall(new McpClientContext("owner-" + Guid.NewGuid().ToString("N")));
                var info = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.acquire", acquireArgs, CancellationToken.None, owner);
                var pid = info.GetProperty("routing").GetProperty("client").GetProperty("boundProcessId").GetInt32();
                var projectDir = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(projectDir);
                await router.ExecuteMcpInstanceMethodAsync("tia.project.create", new Dictionary<string, string> { ["directory"] = projectDir, ["name"] = "Orphan" }, CancellationToken.None, owner);
                await router.ExecuteMcpInstanceMethodAsync("tia.project.devicegroup.create", new Dictionary<string, string> { ["name"] = "Unsaved" }, CancellationToken.None, owner);
                router.ReleaseClient(owner.Client);

                var other = new ClientCall(new McpClientContext("other-" + Guid.NewGuid().ToString("N")));
                JsonElement orphan = default;
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
                while (DateTime.UtcNow < deadline)
                {
                    var list = (JsonElement)await router.ExecuteMcpInstanceMethodAsync("tia.instance.list", null, CancellationToken.None, other);
                    orphan = list.GetProperty("items").EnumerateArray().First(i => i.GetProperty("processId").GetInt32() == pid);
                    if (orphan.GetProperty("orphaned").ValueKind == JsonValueKind.Object)
                    {
                        break;
                    }

                    await Task.Delay(500);
                }

                Assert.AreEqual(JsonValueKind.Object, orphan.GetProperty("orphaned").ValueKind, "The instance with unsaved changes is reported as orphaned.");
                StringAssert.Contains(orphan.GetProperty("orphaned").GetProperty("previousClient").GetString(), "owner-");
                Assert.IsFalse(WaitGone(pid, TimeSpan.FromSeconds(2)), "Unsaved work stays open.");

                await router.ExecuteMcpInstanceMethodAsync("tia.instance.attach", new Dictionary<string, string> { ["processId"] = pid.ToString(CultureInfo.InvariantCulture) }, CancellationToken.None, other);
                await router.ExecuteMcpInstanceMethodAsync("tia.instance.release", new Dictionary<string, string> { ["save"] = "false" }, CancellationToken.None, other);
                Assert.IsTrue(WaitGone(pid, TimeSpan.FromSeconds(30)), "The taking-over client closed the instance with release(save false).");
            }
        }

        private sealed class ClientCall : ITiaCallObserver, ITiaClientCall
        {
            public ClientCall(McpClientContext client)
            {
                Client = client;
            }

            public McpClientContext Client { get; }

            public int? TargetProcessId { get; set; }

            public void OnStarted()
            {
            }

            public void OnCompleted()
            {
            }
        }

        private static async Task RunWithStartedTia(bool modify, Func<Process, int, Task> afterOrchestratorKilled)
        {
            var exe = WorkerExe();
            var installation = Newest();
            var projectRoot = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "LiveWorkerTest", Guid.NewGuid().ToString("N"));
            int? tiaPid = null;
            // The test plays the orchestrator, which owns the only access dialog watcher (development confirmation).
            using (TiaOpennessAccessDialogHandler.StartBackgroundWatcher(
                       new TiaConnectOptions { OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptOnce },
                       line => Trace.WriteLine(line)))
            using (var orchestrator = StartStandInOrchestrator())
            {
                var pipeName = "TiaMcpXE.Test." + Guid.NewGuid().ToString("N");
                var token = WorkerConnection.NewToken();
                using (var worker = StartWorker(exe, pipeName, orchestrator.Id, installation.EntryAssemblyPath, token))
                using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    try
                    {
                        pipe.Connect(10000);
                        var connection = await WorkerConnection.ConnectAsync(pipe, token, TimeSpan.FromSeconds(10), CancellationToken.None);
                        await connection.CallAsync("tia.instance.start", new Dictionary<string, string> { ["withUserInterface"] = "true" }, CancellationToken.None);
                        tiaPid = connection.LastState.AttachedProcessId;
                        Assert.IsTrue(tiaPid.HasValue && connection.LastState.PortalOwned, "The worker started and owns TIA Portal.");
                        if (modify)
                        {
                            Directory.CreateDirectory(projectRoot);
                            await connection.CallAsync("tia.project.create", new Dictionary<string, string>
                            {
                                ["directory"] = projectRoot,
                                ["name"] = "WorkerLifecycle"
                            }, CancellationToken.None);
                            await connection.CallAsync("tia.project.devicegroup.create", new Dictionary<string, string>
                            {
                                ["name"] = "Unsaved"
                            }, CancellationToken.None);
                        }

                        orchestrator.Kill();
                        await afterOrchestratorKilled(worker, tiaPid.Value);
                    }
                    finally
                    {
                        KillIfRunning(worker);
                        if (tiaPid.HasValue)
                        {
                            // Test cleanup only: the project is a throwaway under %TEMP%.
                            TiaProcessCloser.Close(tiaPid.Value, TimeSpan.Zero, TimeSpan.FromSeconds(5), line => Trace.WriteLine(line));
                            if (!WaitGone(tiaPid.Value, TimeSpan.FromSeconds(10)))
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
        }

        private static bool WaitGone(int processId, TimeSpan timeout)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    return process.WaitForExit((int)timeout.TotalMilliseconds);
                }
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        [TestMethod]
        public void SweeperJudgesOrphansByTheirOrchestrator()
        {
            var workerStart = new DateTime(2026, 11, 6, 20, 0, 0);
            var worker = new WorkerProcessSweeper.WorkerProcessInfo { ProcessId = 10, StartTime = workerStart, ParentProcessId = 42 };

            Assert.IsFalse(WorkerProcessSweeper.IsOrphan(worker, pid => workerStart.AddMinutes(-5)), "Orchestrator alive and older: keep.");
            Assert.IsTrue(WorkerProcessSweeper.IsOrphan(worker, pid => null), "Orchestrator gone: orphan.");
            Assert.IsTrue(WorkerProcessSweeper.IsOrphan(worker, pid => workerStart.AddMinutes(1)), "Id reused by a younger process: orphan.");
            Assert.IsTrue(WorkerProcessSweeper.IsOrphan(new WorkerProcessSweeper.WorkerProcessInfo { ProcessId = 11 }, pid => DateTime.MinValue));

            Assert.AreEqual(4711, WorkerProcessSweeper.ParseParentPid("\"C:\\x\\TiaMcpXE.Worker.exe\" --pipe p --parent-pid 4711 --openness-dll \"y\""));
            Assert.IsNull(WorkerProcessSweeper.ParseParentPid("TiaMcpXE.Worker.exe --pipe p"));
        }

        [TestMethod]
        public void SweeperEndsAWorkerWhoseOrchestratorIsGone()
        {
            var exe = WorkerExe();
            var installation = Newest();
            var orchestrator = StartStandInOrchestrator();
            orchestrator.Kill();
            orchestrator.WaitForExit(5000);
            // The worker starts after its orchestrator ended, so its own parent watch fires at once as well; whichever acts
            // first, the worker must be gone.
            using (var worker = StartWorker(exe, "TiaMcpXE.Test." + Guid.NewGuid().ToString("N"), orchestrator.Id,
                       installation.EntryAssemblyPath, WorkerConnection.NewToken()))
            {
                try
                {
                    WorkerProcessSweeper.KillOrphans(line => Trace.WriteLine(line));
                    Assert.IsTrue(worker.WaitForExit((int)OrphanDeadline.TotalMilliseconds));
                }
                finally
                {
                    KillIfRunning(worker);
                    orchestrator.Dispose();
                }
            }
        }

        /// <summary>A process that plays the orchestrator and can be killed.</summary>
        private static Process StartStandInOrchestrator()
        {
            return Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 120 127.0.0.1 >nul")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }

        private static Process StartWorker(string exe, string pipeName, int parentPid, string dllPath, string token)
        {
            var psi = new ProcessStartInfo(exe)
            {
                Arguments = WorkerConnection.PipeSwitch + " " + pipeName + " " + WorkerConnection.ParentPidSwitch + " "
                            + parentPid.ToString(CultureInfo.InvariantCulture) + " " + WorkerConnection.OpennessDllSwitch + " \"" + dllPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true
            };
            psi.EnvironmentVariables["TIA_OPENNESS_NO_AUTO_DISMISS"] = "1";
            var process = Process.Start(psi);
            process.StandardInput.WriteLine(token);
            process.StandardInput.Close();
            return process;
        }

        private static void KillIfRunning(Process process)
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(5000);
            }
        }
    }
}
