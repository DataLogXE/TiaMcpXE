// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Entry point of <c>TiaMcpXE.Worker.exe</c>: one process serves one TIA session for the orchestrator that started
    /// it. Reads the token from stdin, loads exactly one Openness version, opens a pipe only the current user can reach,
    /// serves the orchestrator, and ends with it (parent watch).
    /// </summary>
    public static class WorkerProcessMain
    {
        public const int ExitOk = 0;
        public const int ExitBadArguments = 2;
        public const int ExitNoConnection = 3;
        public const int ExitRefused = 4;
        public const int ExitStartFailed = 5;

        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

        public static int Run(string[] args)
        {
            string pipeName = null;
            string dllPath = null;
            string logDirectory = null;
            int? parentPid = null;
            for (var i = 0; i + 1 < args.Length; i += 2)
            {
                switch (args[i])
                {
                    case WorkerConnection.PipeSwitch:
                        pipeName = args[i + 1];
                        break;
                    case WorkerConnection.OpennessDllSwitch:
                        dllPath = args[i + 1];
                        break;
                    case WorkerConnection.LogDirectorySwitch:
                        logDirectory = args[i + 1];
                        break;
                    case WorkerConnection.ParentPidSwitch:
                        parentPid = int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : (int?)null;
                        break;
                }
            }

            if (pipeName == null || dllPath == null || parentPid == null)
            {
                Console.Error.WriteLine("Usage: TiaMcpXE.Worker " + WorkerConnection.PipeSwitch + " <name> " + WorkerConnection.ParentPidSwitch
                                        + " <pid> " + WorkerConnection.OpennessDllSwitch + " <path> [" + WorkerConnection.LogDirectorySwitch + " <dir>]");
                return ExitBadArguments;
            }

            var token = Console.In.ReadLine();
            using (var log = new WorkerLog(logDirectory))
            {
                log.Write("Worker " + Process.GetCurrentProcess().Id + " for orchestrator " + parentPid + ", Openness " + dllPath);
                try
                {
                    return RunCore(pipeName, dllPath, parentPid.Value, token, log).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    log.Write("Worker failed: " + ex);
                    return ExitStartFailed;
                }
            }
        }

        private static async Task<int> RunCore(string pipeName, string dllPath, int parentPid, string token, WorkerLog log)
        {
            var bridge = new TiaBridgeService();
            var target = new BridgeWorkerTarget(bridge);
            target.LogReceived += (_, line) => log.Write(line);
            using (new ParentProcessWatch(parentPid, () => target.Shutdown(null), ParentProcessWatch.DefaultGracePeriod, log.Write))
            {
                await bridge.ConnectAsync(dllPath, TiaConnectOptions.FromEnvironmentOrDefault()).ConfigureAwait(false);
                var installation = TiaOpennessInstallPaths.LoadedInstallation;
                var hello = new WorkerHello
                {
                    ProtocolVersion = WorkerFraming.ProtocolVersion,
                    BuildId = BuildId(),
                    ProcessId = Process.GetCurrentProcess().Id,
                    TiaVersion = installation?.VersionLabel,
                    OpennessDirectory = installation?.OpennessDirectory
                };

                using (var pipe = CreatePipe(pipeName))
                {
                    var connect = pipe.WaitForConnectionAsync();
                    if (await Task.WhenAny(connect, Task.Delay(ConnectTimeout)).ConfigureAwait(false) != connect)
                    {
                        log.Write("No orchestrator connected within " + (int)ConnectTimeout.TotalSeconds + " s.");
                        target.Dispose();
                        return ExitNoConnection;
                    }

                    await connect.ConfigureAwait(false);
                    var host = new WorkerHost(pipe, target, token ?? string.Empty, hello);
                    var regular = await host.RunAsync().ConfigureAwait(false);
                    log.Write("Worker connection ended: " + host.EndReason);
                    target.Dispose();
                    return regular ? ExitOk : ExitRefused;
                }
            }
        }

        /// <summary>A pipe only the current Windows user can open, without remote clients.</summary>
        internal static NamedPipeServerStream CreatePipe(string pipeName)
        {
            var security = new PipeSecurity();
            var user = WindowsIdentity.GetCurrent().User;
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                64 * 1024,
                64 * 1024,
                security);
        }

        /// <summary>Informational version of the bridge assembly (orchestrator and worker come from one build).</summary>
        internal static string BuildId()
        {
            var assembly = typeof(WorkerProcessMain).Assembly;
            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            return info?.InformationalVersion ?? assembly.GetName().Version?.ToString();
        }

        /// <summary>Append-only log of one worker under <c>logs\workers</c>.</summary>
        private sealed class WorkerLog : IDisposable
        {
            private readonly object _gate = new object();
            private StreamWriter _writer;

            public WorkerLog(string directory)
            {
                var dir = directory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DataLogXE", "TiaMcpXE", "logs", "workers");
                try
                {
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, "worker-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-"
                                                 + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + ".log");
                    _writer = new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("Worker log unavailable: " + ex.Message);
                }
            }

            public void Write(string line)
            {
                lock (_gate)
                {
                    var text = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + line;
                    if (_writer != null)
                    {
                        _writer.WriteLine(text);
                    }
                    else
                    {
                        Console.Error.WriteLine(text);
                    }
                }
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    // Later lines (parent watch during exit) go to stderr instead of a disposed writer.
                    _writer?.Dispose();
                    _writer = null;
                }
            }
        }
    }
}
