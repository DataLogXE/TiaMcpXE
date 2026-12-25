// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Process life of the real <c>TiaMcpXE.OfflineReader.exe</c> (TiaProjectFile): result, full pipes, timeout, crash,
    /// cancel, memory limit, stop of the host, kill of the parent, 100 calls in sequence and 10 in parallel. After each
    /// test no OfflineReader process of this build may be left. The faults come from the self test operation of the
    /// reader, which only works with <see cref="SelfTestVariable"/> set.
    /// </summary>
    [TestClass]
    public sealed class OfflineReaderProcessTests
    {
        private const string SelfTestVariable = "TIAMCPXE_OFFLINE_READER_SELFTEST";
        private const string ProcessName = "TiaMcpXE.OfflineReader";

        /// <summary>A process this host ends must be gone this fast (the time limit itself not counted).</summary>
        private static readonly TimeSpan EndDeadline = TimeSpan.FromSeconds(10);

        internal static string ReaderExe()
        {
            var configuration = AppContext.BaseDirectory.IndexOf(@"\Release\", StringComparison.OrdinalIgnoreCase) >= 0 ? "Release" : "Debug";
            var path = Path.Combine(
                RepositorySource.RepositoryRoot, "TiaMcpXE.OfflineReader", "bin", configuration, "net10.0", "win-x64", "TiaMcpXE.OfflineReader.exe");
            Assert.IsTrue(File.Exists(path), "OfflineReader not built: " + path);
            return path;
        }

        /// <summary>OfflineReader processes of this build that still run (other installations are not counted).</summary>
        internal static List<int> RunningReaders()
        {
            var exe = ReaderExe();
            var ids = new List<int>();
            foreach (var process in Process.GetProcessesByName(ProcessName))
            {
                using (process)
                {
                    try
                    {
                        if (process.HasExited)
                        {
                            continue;
                        }

                        if (string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                        {
                            ids.Add(process.Id);
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                    {
                        // Ended in this moment (no module list any more).
                    }
                }
            }

            return ids;
        }

        /// <summary>Requirement: after each test the number of OfflineReader processes is 0.</summary>
        internal static void AssertNoReaderProcess(string when)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            List<int> left;
            do
            {
                left = RunningReaders();
                if (left.Count == 0)
                {
                    return;
                }

                Thread.Sleep(100);
            }
            while (DateTime.UtcNow < deadline);

            foreach (var id in left)
            {
                try
                {
                    using (var process = Process.GetProcessById(id))
                    {
                        process.Kill();
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                    // Gone by now.
                }
            }

            Assert.Fail(left.Count + " OfflineReader process(es) left " + when + ": " + string.Join(", ", left));
        }

        [TestInitialize]
        public void NoReaderBefore()
        {
            AssertNoReaderProcess("before the test");
        }

        [TestCleanup]
        public void NoReaderAfter()
        {
            AssertNoReaderProcess("after the test");
        }

        private static OfflineReaderRunOptions Options(int timeoutMs = 30000)
        {
            var options = new OfflineReaderRunOptions { ExecutablePath = ReaderExe(), TimeoutMs = timeoutMs };
            options.Environment[SelfTestVariable] = "1";
            return options;
        }

        private static OfflineReaderClient Client(OfflineReaderProcessHost host = null)
        {
            var client = new OfflineReaderClient(ReaderExe(), host);
            client.Environment[SelfTestVariable] = "1";
            return client;
        }

        private static string SelfTest(string mode, params (string Key, string Value)[] arguments)
        {
            var map = new Dictionary<string, string> { ["mode"] = mode };
            foreach (var (key, value) in arguments)
            {
                map[key] = value;
            }

            return OfflineReaderClient.BuildRequest("selfTest", null, map, 600000);
        }

        private static Dictionary<string, string> Mode(string mode, params (string Key, string Value)[] arguments)
        {
            var map = new Dictionary<string, string> { ["mode"] = mode };
            foreach (var (key, value) in arguments)
            {
                map[key] = value;
            }

            return map;
        }

        private static async Task<TiaMcpException> ExpectToolErrorAsync(Task task)
        {
            try
            {
                await task;
            }
            catch (TiaMcpException ex)
            {
                return ex;
            }

            Assert.Fail("The call did not fail.");
            return null;
        }

        private static void AssertGone(int processId)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    Assert.IsTrue(process.WaitForExit(2000), "Process " + processId + " still runs.");
                }
            }
            catch (ArgumentException)
            {
                // No such process: gone.
            }
        }

        [TestMethod]
        public async Task ResultComesBackAndTheProcessIsGone()
        {
            using (var host = new OfflineReaderProcessHost())
            {
                var run = await host.RunAsync(Options(), SelfTest("echo", ("text", "Füllstation ä€")), CancellationToken.None);

                Assert.AreEqual(OfflineReaderOutcome.Exited, run.Outcome);
                Assert.AreEqual(0, run.ExitCode);
                Assert.IsTrue(run.ProcessEnded);
                using (var document = JsonDocument.Parse(run.StandardOutput))
                {
                    Assert.IsTrue(document.RootElement.GetProperty("ok").GetBoolean());
                    Assert.AreEqual("Füllstation ä€", document.RootElement.GetProperty("data").GetProperty("echo").GetString(), "UTF-8 in both directions.");
                    Assert.AreEqual(run.ProcessId, document.RootElement.GetProperty("data").GetProperty("processId").GetInt32());
                }

                AssertGone(run.ProcessId);
                Assert.AreEqual(0, host.ActiveCount);
            }
        }

        [TestMethod]
        public async Task FullPipesDoNotBlockTheProcess()
        {
            // 8 MB on stderr first, then 8 MB on stdout: far more than a pipe buffer; both are read while the process runs.
            const int size = 8 * 1024 * 1024;
            using (var host = new OfflineReaderProcessHost())
            {
                var run = await host.RunAsync(Options(), SelfTest("flood", ("size", size.ToString())), CancellationToken.None);

                Assert.AreEqual(OfflineReaderOutcome.Exited, run.Outcome);
                Assert.AreEqual(0, run.ExitCode);
                Assert.IsTrue(run.StandardOutput.Length > size, "The whole stdout arrived: " + run.StandardOutput.Length);
                Assert.IsTrue(run.StandardError.Length > 0 && run.StandardError.Length <= OfflineReaderProcessHost.StandardErrorTailChars, "Only the end of stderr is kept.");
                using (var document = JsonDocument.Parse(run.StandardOutput))
                {
                    Assert.AreEqual(size, document.RootElement.GetProperty("data").GetProperty("payload").GetString().Length);
                }
            }
        }

        [TestMethod]
        public async Task OutputAboveTheLimitEndsTheProcess()
        {
            var options = Options();
            options.MaxOutputBytes = 64 * 1024;
            using (var host = new OfflineReaderProcessHost())
            {
                var run = await host.RunAsync(options, SelfTest("echo", ("size", (4 * 1024 * 1024).ToString())), CancellationToken.None);

                Assert.AreEqual(OfflineReaderOutcome.OutputTooLarge, run.Outcome);
                Assert.AreEqual(0, run.StandardOutput.Length);
                Assert.IsTrue(run.ProcessEnded);
                AssertGone(run.ProcessId);
            }
        }

        [TestMethod]
        public async Task TimeoutEndsTheProcess()
        {
            using (var host = new OfflineReaderProcessHost())
            {
                var stopwatch = Stopwatch.StartNew();
                var run = await host.RunAsync(Options(timeoutMs: 1500), SelfTest("sleep"), CancellationToken.None);
                stopwatch.Stop();

                Assert.AreEqual(OfflineReaderOutcome.TimedOut, run.Outcome);
                Assert.IsTrue(run.ProcessEnded);
                Assert.AreEqual(unchecked((int)OfflineReaderProcessHost.TerminatedExitCode), run.ExitCode, "Ended by the Job Object.");
                Assert.IsTrue(stopwatch.Elapsed < TimeSpan.FromMilliseconds(1500) + EndDeadline, "Ended in time: " + stopwatch.Elapsed);
                AssertGone(run.ProcessId);
                Assert.AreEqual(0, host.ActiveCount);
            }
        }

        [TestMethod]
        public async Task TimeoutIsReportedAsOfflineReaderTimeout()
        {
            using (var client = Client())
            {
                var error = await ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("sleep"), TimeSpan.FromSeconds(1), CancellationToken.None));

                Assert.AreEqual(McpErrorCodes.OfflineReaderTimeout, error.Code);
                StringAssert.Contains(error.Message, "within 1 s");
                StringAssert.Contains(error.Hint, "timeoutSeconds");
                Assert.AreEqual(0, client.Host.ActiveCount);
            }
        }

        [TestMethod]
        public async Task CrashOfTheChildIsReportedWithExitCodeAndStandardError()
        {
            using (var client = Client())
            {
                // An unhandled exception in the reader: the process ends at once, without a Windows error dialog.
                var stopwatch = Stopwatch.StartNew();
                var crash = await ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("crash"), TimeSpan.FromSeconds(30), CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.OfflineReaderFailed, crash.Code);
                Assert.IsTrue(stopwatch.Elapsed < EndDeadline, "A crash does not wait for the time limit: " + stopwatch.Elapsed);
                var details = JsonSerializer.SerializeToElement(crash.Details);
                Assert.AreNotEqual(0, details.GetProperty("exitCode").GetInt32());
                StringAssert.Contains(details.GetProperty("standardError").GetString(), "SelfTestCrashException");

                // The process ends with an exit code and no output.
                var exit = await ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("exit", ("code", "7")), TimeSpan.FromSeconds(30), CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.OfflineReaderFailed, exit.Code);
                Assert.AreEqual(7, JsonSerializer.SerializeToElement(exit.Details).GetProperty("exitCode").GetInt32());

                // Exit code 0, but stdout is no JSON.
                var garbage = await ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("garbage"), TimeSpan.FromSeconds(30), CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.OfflineReaderFailed, garbage.Code);

                // The next call works: a crash leaves nothing behind.
                var ok = await client.InvokeAsync("selfTest", null, Mode("echo", ("text", "after crash")), TimeSpan.FromSeconds(30), CancellationToken.None);
                Assert.AreEqual("after crash", ok.Data.GetProperty("echo").GetString());
                Assert.AreEqual(0, client.Host.ActiveCount);
            }
        }

        [TestMethod]
        public async Task CancelEndsTheProcess()
        {
            using (var client = Client())
            using (var cancel = new CancellationTokenSource())
            {
                var call = client.InvokeAsync("selfTest", null, Mode("sleep"), TimeSpan.FromSeconds(120), cancel.Token);
                await WaitForAsync(() => RunningReaders().Count == 1, "the reader process started");
                var stopwatch = Stopwatch.StartNew();
                cancel.Cancel();
                try
                {
                    await call;
                    Assert.Fail("The cancelled call returned a result.");
                }
                catch (OperationCanceledException)
                {
                }

                Assert.IsTrue(stopwatch.Elapsed < EndDeadline, "Cancel ends the process in time: " + stopwatch.Elapsed);
                Assert.AreEqual(0, client.Host.ActiveCount);
                Assert.AreEqual(0, RunningReaders().Count);
            }
        }

        [TestMethod]
        public async Task CancelBeforeTheStartStartsNoProcess()
        {
            using (var client = Client())
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                try
                {
                    await client.InvokeAsync("selfTest", null, Mode("sleep"), TimeSpan.FromSeconds(120), cancel.Token);
                    Assert.Fail("The cancelled call returned a result.");
                }
                catch (OperationCanceledException)
                {
                }

                Assert.AreEqual(0, RunningReaders().Count);
            }
        }

        [TestMethod]
        public async Task MemoryLimitEndsTheProcess()
        {
            using (var client = Client())
            {
                client.MemoryLimitBytes = 256L * 1024 * 1024;
                var error = await ExpectToolErrorAsync(
                    client.InvokeAsync("selfTest", null, Mode("allocate", ("megabytes", "2048")), TimeSpan.FromSeconds(60), CancellationToken.None));

                Assert.AreEqual(McpErrorCodes.OfflineReaderMemoryLimit, error.Code, error.Message);
                using (var details = JsonDocument.Parse(JsonSerializer.Serialize(error.Details)))
                {
                    Assert.AreEqual(256, details.RootElement.GetProperty("memoryLimitMb").GetInt64(), error.Message);
                    Assert.IsTrue(details.RootElement.GetProperty("peakMemoryMb").GetInt64() > 0, "Peak in the details: " + details.RootElement);
                    Assert.AreEqual(OfflineReaderMemorySettings.Variable, details.RootElement.GetProperty("variable").GetString());
                }

                StringAssert.Contains(error.Hint, OfflineReaderMemorySettings.Variable);

                // Below the limit the same operation works.
                var ok = await client.InvokeAsync("selfTest", null, Mode("allocate", ("megabytes", "32")), TimeSpan.FromSeconds(60), CancellationToken.None);
                Assert.AreEqual(32, ok.Data.GetProperty("allocatedMegabytes").GetInt32());
                Assert.IsTrue(ok.PeakMemoryBytes > 32L * 1024 * 1024, "The Job Object reports the peak memory: " + ok.PeakMemoryBytes);
            }
        }

        /// <summary>Stop of the UI: disposing the host ends every running reader and waits until they are gone.</summary>
        [TestMethod]
        public async Task StopOfTheHostEndsRunningProcesses()
        {
            var host = new OfflineReaderProcessHost(maxParallel: 3);
            var runs = Enumerable.Range(0, 5)
                .Select(_ => host.RunAsync(Options(timeoutMs: 120000), SelfTest("sleep"), CancellationToken.None))
                .ToArray();
            await WaitForAsync(() => RunningReaders().Count == 3, "three reader processes run (two calls wait for a slot)");

            var stopwatch = Stopwatch.StartNew();
            host.Dispose();
            stopwatch.Stop();

            Assert.IsTrue(stopwatch.Elapsed < EndDeadline, "Dispose ends the processes in time: " + stopwatch.Elapsed);
            Assert.AreEqual(0, RunningReaders().Count, "No reader process after Dispose returned.");
            foreach (var run in runs)
            {
                try
                {
                    var result = await run;
                    Assert.AreEqual(OfflineReaderOutcome.Cancelled, result.Outcome);
                    Assert.IsTrue(result.ProcessEnded);
                }
                catch (ObjectDisposedException)
                {
                    // A call that waited for a slot is refused after the stop.
                }
            }

            Assert.AreEqual(0, host.ActiveCount);
            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => host.RunAsync(Options(), SelfTest("echo"), CancellationToken.None));
        }

        /// <summary>
        /// Kill of the parent: a second process runs the host and starts a reader that sleeps; the request names no
        /// parent process, so only the Job Object (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE) can end the reader.
        /// </summary>
        [TestMethod]
        public void KillOfTheParentEndsTheChildThroughTheJobObject()
        {
            var script = Path.Combine(Path.GetTempPath(), "TiaMcpXE-OfflineReaderParent-" + Guid.NewGuid().ToString("N") + ".ps1");
            File.WriteAllText(
                script,
                "param([string]$Bridge, [string]$Exe)\r\n"
                + "$ErrorActionPreference = 'Stop'\r\n"
                + "[void][Reflection.Assembly]::LoadFrom($Bridge)\r\n"
                + "$readerHost = New-Object TiaMcpXE.Bridge.OfflineReaderProcessHost(0)\r\n"
                + "$options = New-Object TiaMcpXE.Bridge.OfflineReaderRunOptions\r\n"
                + "$options.ExecutablePath = $Exe\r\n"
                + "$options.TimeoutMs = 600000\r\n"
                + "$options.Environment['" + SelfTestVariable + "'] = '1'\r\n"
                + "$run = $readerHost.RunAsync($options, '{\"operation\":\"selfTest\",\"arguments\":{\"mode\":\"sleep\"}}', [Threading.CancellationToken]::None)\r\n"
                + "while ($readerHost.ActiveCount -lt 1) { Start-Sleep -Milliseconds 50 }\r\n"
                + "Start-Sleep -Milliseconds 500\r\n"
                + "$child = Get-CimInstance Win32_Process -Filter \"ParentProcessId = $PID AND Name = '" + ProcessName + ".exe'\"\r\n"
                + "[Console]::Out.WriteLine('CHILD ' + $child.ProcessId)\r\n"
                + "[Console]::Out.Flush()\r\n"
                + "Start-Sleep -Seconds 600\r\n",
                new UTF8Encoding(true));
            try
            {
                var startInfo = new ProcessStartInfo("powershell.exe")
                {
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\" -Bridge \""
                        + Path.Combine(AppContext.BaseDirectory, "TiaMcpXE.Bridge.dll") + "\" -Exe \"" + ReaderExe() + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var parent = Process.Start(startInfo))
                {
                    try
                    {
                        var errors = parent.StandardError.ReadToEndAsync();
                        var line = parent.StandardOutput.ReadLineAsync();
                        Assert.IsTrue(line.Wait(TimeSpan.FromSeconds(60)), "The parent process did not report its reader in time.");
                        Assert.IsTrue(
                            line.Result != null && line.Result.StartsWith("CHILD ", StringComparison.Ordinal),
                            "Unexpected output of the parent: " + line.Result + (errors.IsCompleted ? " | " + errors.Result : string.Empty));
                        var childId = int.Parse(line.Result.Substring(6).Trim());
                        using (var child = Process.GetProcessById(childId))
                        {
                            Assert.IsFalse(child.HasExited, "The reader runs while its parent lives.");

                            parent.Kill();

                            Assert.IsTrue(parent.WaitForExit(10000), "The parent ended.");
                            Assert.IsTrue(child.WaitForExit((int)EndDeadline.TotalMilliseconds), "Windows ended the reader with its parent.");
                        }
                    }
                    finally
                    {
                        if (!parent.HasExited)
                        {
                            parent.Kill();
                            parent.WaitForExit(10000);
                        }
                    }
                }
            }
            finally
            {
                File.Delete(script);
            }
        }

        /// <summary>
        /// The reader's own watch, without any Job Object: a reader started directly ends when the process named as
        /// parent in the request ends.
        /// </summary>
        [TestMethod]
        public void ReaderEndsItselfWhenItsParentEnds()
        {
            using (var fakeParent = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command Start-Sleep -Seconds 600")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            }))
            {
                try
                {
                    using (var reader = StartReaderDirectly())
                    {
                        var request = "{\"operation\":\"selfTest\",\"parentProcessId\":" + fakeParent.Id + ",\"timeoutMs\":600000,\"arguments\":{\"mode\":\"sleep\"}}";
                        var bytes = new UTF8Encoding(false).GetBytes(request);
                        reader.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        reader.StandardInput.BaseStream.Dispose();
                        Assert.IsFalse(reader.WaitForExit(1500), "The reader runs while the parent lives.");

                        fakeParent.Kill();

                        Assert.IsTrue(reader.WaitForExit((int)EndDeadline.TotalMilliseconds), "The reader ended itself after its parent ended.");
                        Assert.AreEqual(3, reader.ExitCode, "Exit code of the parent watch.");
                    }
                }
                finally
                {
                    if (!fakeParent.HasExited)
                    {
                        fakeParent.Kill();
                    }
                }
            }
        }

        /// <summary>A parent that ends before it wrote the request closes stdin: the reader ends without doing anything.</summary>
        [TestMethod]
        public void ReaderEndsWhenStandardInputClosesWithoutRequest()
        {
            using (var reader = StartReaderDirectly())
            {
                Assert.IsFalse(reader.WaitForExit(1000), "The reader waits for its request.");
                reader.StandardInput.BaseStream.Dispose();
                Assert.IsTrue(reader.WaitForExit((int)EndDeadline.TotalMilliseconds), "The reader ended at the end of stdin.");
                Assert.AreEqual(2, reader.ExitCode);
            }
        }

        /// <summary>The reader ends itself at its own time limit, also without a parent that ends it.</summary>
        [TestMethod]
        public void ReaderEndsItselfAtItsTimeLimit()
        {
            using (var reader = StartReaderDirectly())
            {
                // cooperativeSleep watches the time limit like the read operations do.
                var bytes = new UTF8Encoding(false).GetBytes("{\"operation\":\"selfTest\",\"timeoutMs\":1000,\"arguments\":{\"mode\":\"cooperativeSleep\"}}");
                reader.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                reader.StandardInput.BaseStream.Dispose();
                var output = reader.StandardOutput.ReadToEndAsync();
                Assert.IsTrue(reader.WaitForExit((int)EndDeadline.TotalMilliseconds), "The reader ended at its time limit.");
                Assert.AreEqual(1, reader.ExitCode);
                Assert.IsTrue(output.Wait(5000));
                using (var document = JsonDocument.Parse(output.Result))
                {
                    Assert.AreEqual("TIME_LIMIT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
                }
            }
        }

        private static Process StartReaderDirectly()
        {
            var startInfo = new ProcessStartInfo(ReaderExe())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.EnvironmentVariables[SelfTestVariable] = "1";
            return Process.Start(startInfo);
        }

        [TestMethod]
        public async Task SelfTestIsOffWithoutItsEnvironmentVariable()
        {
            using (var client = new OfflineReaderClient(ReaderExe()))
            {
                var error = await ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("sleep"), TimeSpan.FromSeconds(30), CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
            }
        }

        [TestMethod]
        public async Task HundredCallsInSequenceLeaveNoProcess()
        {
            using (var client = Client())
            {
                var stopwatch = Stopwatch.StartNew();
                var processIds = new HashSet<int>();
                for (var i = 0; i < 100; i++)
                {
                    var response = await client.InvokeAsync("selfTest", null, Mode("echo", ("text", "call " + i)), TimeSpan.FromSeconds(30), CancellationToken.None);
                    Assert.AreEqual("call " + i, response.Data.GetProperty("echo").GetString());
                    processIds.Add(response.ProcessId);
                    Assert.AreEqual(0, client.Host.ActiveCount, "No process between two calls (call " + i + ").");
                }

                Assert.AreEqual(0, RunningReaders().Count, "No reader process after 100 calls.");
                Console.WriteLine("100 calls in sequence: " + stopwatch.ElapsedMilliseconds + " ms, " + processIds.Count + " process ids.");
            }
        }

        [TestMethod]
        public async Task TenCallsInParallelLeaveNoProcess()
        {
            using (var client = Client())
            {
                var calls = Enumerable.Range(0, 10)
                    .Select(i => client.InvokeAsync(
                        "selfTest",
                        null,
                        Mode("echo", ("text", "parallel " + i), ("size", (512 * 1024).ToString())),
                        TimeSpan.FromSeconds(60),
                        CancellationToken.None))
                    .ToArray();
                var responses = await Task.WhenAll(calls);

                for (var i = 0; i < responses.Length; i++)
                {
                    Assert.AreEqual("parallel " + i, responses[i].Data.GetProperty("echo").GetString(), "Each call got its own answer.");
                    Assert.AreEqual(512 * 1024, responses[i].Data.GetProperty("payload").GetString().Length);
                }

                // On a busy computer the first process can end before the last one starts, and Windows gives its id to another one;
                // id and start time together name a process.
                Assert.AreEqual(
                    10,
                    responses.Select(r => r.ProcessId + "/" + r.Data.GetProperty("processStarted").GetInt64()).Distinct().Count(),
                    "One process per call: " + string.Join(", ", responses.Select(r => r.ProcessId + "/" + r.Data.GetProperty("processStarted").GetInt64())));
                Assert.AreEqual(0, client.Host.ActiveCount);
                Assert.AreEqual(0, RunningReaders().Count, "No reader process after 10 parallel calls.");
            }
        }

        /// <summary>Faults of different kinds at the same time: each call gets its own outcome and nothing stays.</summary>
        [TestMethod]
        public async Task MixedFaultsInParallelLeaveNoProcess()
        {
            using (var client = Client())
            {
                var echo = client.InvokeAsync("selfTest", null, Mode("echo", ("text", "ok")), TimeSpan.FromSeconds(60), CancellationToken.None);
                var sleep = ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("sleep"), TimeSpan.FromSeconds(2), CancellationToken.None));
                var crash = ExpectToolErrorAsync(client.InvokeAsync("selfTest", null, Mode("crash"), TimeSpan.FromSeconds(60), CancellationToken.None));
                var flood = client.InvokeAsync("selfTest", null, Mode("flood", ("size", (2 * 1024 * 1024).ToString())), TimeSpan.FromSeconds(60), CancellationToken.None);

                Assert.AreEqual("ok", (await echo).Data.GetProperty("echo").GetString());
                Assert.AreEqual(McpErrorCodes.OfflineReaderTimeout, (await sleep).Code);
                Assert.AreEqual(McpErrorCodes.OfflineReaderFailed, (await crash).Code);
                Assert.AreEqual(2 * 1024 * 1024, (await flood).Data.GetProperty("payload").GetString().Length);
                Assert.AreEqual(0, client.Host.ActiveCount);
            }
        }

        [TestMethod]
        public async Task MissingExecutableIsReportedWithoutStartingAnything()
        {
            using (var client = new OfflineReaderClient(Path.Combine(Path.GetTempPath(), "missing", OfflineReaderClient.ExecutableFileName)))
            {
                var error = await ExpectToolErrorAsync(client.InvokeAsync("probe", @"C:\x", null, TimeSpan.FromSeconds(5), CancellationToken.None));
                Assert.AreEqual(McpErrorCodes.OfflineReaderFailed, error.Code);
                StringAssert.Contains(error.Message, "missing");
            }
        }

        private static async Task WaitForAsync(Func<bool> condition, string what)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (!condition())
            {
                Assert.IsTrue(DateTime.UtcNow < deadline, "Timed out waiting until " + what + ".");
                await Task.Delay(50);
            }
        }
    }
}
