// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace TiaMcpXE.Bridge
{
    /// <summary>Settings of one OfflineReader run.</summary>
    public sealed class OfflineReaderRunOptions
    {
        public const int DefaultTimeoutMs = 60000;
        public const long DefaultMemoryLimitBytes = 4L * 1024 * 1024 * 1024;
        public const int DefaultMaxOutputBytes = 512 * 1024 * 1024;

        /// <summary>Full path of TiaMcpXE.OfflineReader.exe.</summary>
        public string ExecutablePath { get; set; }

        /// <summary>Time from the start of the process to its end; after it the process is ended.</summary>
        public int TimeoutMs { get; set; } = DefaultTimeoutMs;

        /// <summary>Memory limit of the process (Job Object); 0 sets none.</summary>
        public long MemoryLimitBytes { get; set; } = DefaultMemoryLimitBytes;

        /// <summary>Where <see cref="MemoryLimitBytes"/> comes from (environment, default); for error details.</summary>
        public string MemoryLimitSource { get; set; } = OfflineReaderMemoryLimit.SourceDefault;

        /// <summary>Largest accepted stdout; a larger output ends the process.</summary>
        public int MaxOutputBytes { get; set; } = DefaultMaxOutputBytes;

        /// <summary>Environment variables added to those of this process.</summary>
        public IDictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>How an OfflineReader run ended.</summary>
    public enum OfflineReaderOutcome
    {
        /// <summary>The process ended on its own; see the exit code.</summary>
        Exited,

        /// <summary>The time limit passed; the process was ended.</summary>
        TimedOut,

        /// <summary>The caller cancelled or the host stopped; the process was ended.</summary>
        Cancelled,

        /// <summary>stdout exceeded the limit; the process was ended.</summary>
        OutputTooLarge
    }

    /// <summary>Result of one OfflineReader run. The process has ended when this object exists.</summary>
    public sealed class OfflineReaderRunResult
    {
        public OfflineReaderOutcome Outcome { get; set; }

        public int ProcessId { get; set; }

        /// <summary>Exit code of the process; null when Windows did not report one.</summary>
        public int? ExitCode { get; set; }

        /// <summary>stdout of the process (UTF-8); empty when the output was too large.</summary>
        public byte[] StandardOutput { get; set; }

        /// <summary>The end of stderr (at most <see cref="OfflineReaderProcessHost.StandardErrorTailChars"/> characters).</summary>
        public string StandardError { get; set; }

        public long ElapsedMs { get; set; }

        /// <summary>Highest memory use of the process in bytes; 0 when not known.</summary>
        public long PeakMemoryBytes { get; set; }

        /// <summary>False only when Windows did not end the process within the wait time (never seen; reported as an error).</summary>
        public bool ProcessEnded { get; set; }
    }

    /// <summary>
    /// Starts OfflineReader processes, one per call, and makes sure that none stays: each process is in its own Job Object
    /// with JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE (Windows ends it when this host ends in any way), has a time limit and a
    /// memory limit, and gets its request only after it is in the job. stdout and stderr are read while the process runs,
    /// so a full pipe cannot block it. Every path (result, error, timeout, cancel, <see cref="Dispose"/>) ends with a
    /// process that is gone and with closed handles. This class does not read the content of the output.
    /// </summary>
    public sealed class OfflineReaderProcessHost : IDisposable
    {
        public const int StandardErrorTailChars = 8192;

        /// <summary>Exit code given to a process this host ends.</summary>
        public const uint TerminatedExitCode = 0xDEAD;

        private const int ReadBufferBytes = 81920;
        private static readonly TimeSpan EndWait = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan DrainWait = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(30);

        private readonly object _gate = new object();
        private readonly HashSet<RunningProcess> _running = new HashSet<RunningProcess>();
        private readonly SemaphoreSlim _slots;
        private bool _disposed;

        /// <param name="maxParallel">Most processes at the same time; further calls wait. 0 selects a default from the CPU count.</param>
        public OfflineReaderProcessHost(int maxParallel = 0)
        {
            MaxParallel = maxParallel > 0 ? maxParallel : Math.Max(2, Math.Min(4, Environment.ProcessorCount / 2));
            _slots = new SemaphoreSlim(MaxParallel, MaxParallel);
        }

        public int MaxParallel { get; }

        /// <summary>Number of OfflineReader processes of this host that have not ended yet.</summary>
        public int ActiveCount
        {
            get
            {
                lock (_gate)
                {
                    return _running.Count;
                }
            }
        }

        /// <summary>
        /// Runs one process: writes <paramref name="requestJson"/> (UTF-8) to its stdin and returns its output after it
        /// ended. Throws <see cref="OperationCanceledException"/> when cancelled before the start, <see cref="Win32Exception"/>
        /// when Windows cannot start the process, and <see cref="ObjectDisposedException"/> after <see cref="Dispose"/>.
        /// </summary>
        public async Task<OfflineReaderRunResult> RunAsync(OfflineReaderRunOptions options, string requestJson, CancellationToken cancellationToken)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.ExecutablePath) || !File.Exists(options.ExecutablePath))
            {
                throw new FileNotFoundException("OfflineReader executable not found: " + options.ExecutablePath, options.ExecutablePath);
            }

            if (options.TimeoutMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "TimeoutMs must be greater than 0.");
            }

            ThrowIfDisposed();
            await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await RunOneAsync(options, new UTF8Encoding(false).GetBytes(requestJson ?? string.Empty), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _slots.Release();
            }
        }

        private async Task<OfflineReaderRunResult> RunOneAsync(OfflineReaderRunOptions options, byte[] request, CancellationToken cancellationToken)
        {
            var startInfo = new ProcessStartInfo(options.ExecutablePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(options.ExecutablePath)
            };
            foreach (var pair in options.Environment)
            {
                startInfo.EnvironmentVariables[pair.Key] = pair.Value;
            }

            var stopwatch = Stopwatch.StartNew();
            var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var job = OfflineReaderJobObject.Create(options.MemoryLimitBytes))
            using (var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true })
            using (var running = new RunningProcess(job))
            {
                process.Exited += (sender, e) => exited.TrySetResult(true);
                Register(running);
                var started = false;
                Stream stdin = null;
                Stream stdout = null;
                Stream stderr = null;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    process.Start();
                    started = true;
                    stdin = process.StandardInput.BaseStream;
                    stdout = process.StandardOutput.BaseStream;
                    stderr = process.StandardError.BaseStream;

                    // The process waits for its request on stdin and does nothing before; it gets the request only after
                    // it is in the job. If this host ends before, stdin closes and the process ends itself.
                    try
                    {
                        job.Assign(process.Handle);
                    }
                    catch (Win32Exception) when (HasExited(process))
                    {
                        // The process ended at once (start fault); its exit code and stderr are reported below.
                    }

                    var overflow = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var outputTask = ReadAllAsync(stdout, options.MaxOutputBytes, overflow);
                    var errorTask = ReadTailAsync(stderr);
                    var requestTask = WriteRequestAsync(stdin, request);

                    var outcome = await WaitForEndAsync(exited.Task, overflow.Task, options.TimeoutMs, cancellationToken, running.Stop.Token).ConfigureAwait(false);
                    if (outcome != OfflineReaderOutcome.Exited)
                    {
                        job.Terminate(TerminatedExitCode);
                    }

                    var ended = await WaitForExitAsync(process, exited.Task, job).ConfigureAwait(false);
                    await requestTask.ConfigureAwait(false);
                    await DrainAsync(outputTask, errorTask, stdout, stderr).ConfigureAwait(false);

                    var output = outputTask.Status == TaskStatus.RanToCompletion ? outputTask.Result : null;
                    return new OfflineReaderRunResult
                    {
                        Outcome = outcome,
                        ProcessId = process.Id,
                        ExitCode = ended ? TryGetExitCode(process) : null,
                        StandardOutput = outcome == OfflineReaderOutcome.OutputTooLarge || output == null ? Array.Empty<byte>() : output,
                        StandardError = errorTask.Status == TaskStatus.RanToCompletion ? errorTask.Result : string.Empty,
                        ElapsedMs = stopwatch.ElapsedMilliseconds,
                        PeakMemoryBytes = job.PeakMemoryBytes,
                        ProcessEnded = ended
                    };
                }
                finally
                {
                    if (started)
                    {
                        EndProcess(process, job);
                    }

                    // .NET Framework does not close the redirected streams with the Process object.
                    CloseQuietly(stdin);
                    CloseQuietly(stdout);
                    CloseQuietly(stderr);
                    Unregister(running);
                }
            }
        }

        private static async Task<OfflineReaderOutcome> WaitForEndAsync(
            Task exited,
            Task overflow,
            int timeoutMs,
            CancellationToken cancellationToken,
            CancellationToken hostStopped)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, hostStopped))
            {
                var delay = Task.Delay(timeoutMs, linked.Token);
                var first = await Task.WhenAny(exited, overflow, delay).ConfigureAwait(false);
                if (first == exited)
                {
                    linked.Cancel();
                    return OfflineReaderOutcome.Exited;
                }

                if (first == overflow)
                {
                    linked.Cancel();
                    return OfflineReaderOutcome.OutputTooLarge;
                }

                return delay.IsCanceled ? OfflineReaderOutcome.Cancelled : OfflineReaderOutcome.TimedOut;
            }
        }

        /// <summary>Waits until the process is gone; ends it when it does not go on its own. False when Windows did not end it.</summary>
        private static async Task<bool> WaitForExitAsync(Process process, Task exited, OfflineReaderJobObject job)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var deadline = DateTime.UtcNow + EndWait;
                while (DateTime.UtcNow < deadline)
                {
                    // The Exited event is the fast path; HasExited also works if the event is late.
                    if (exited.IsCompleted || HasExited(process))
                    {
                        return true;
                    }

                    await Task.WhenAny(exited, Task.Delay(50)).ConfigureAwait(false);
                }

                job.Terminate(TerminatedExitCode);
                KillQuietly(process);
            }

            return HasExited(process);
        }

        /// <summary>Last line of defence in every path: the process is gone when this returns.</summary>
        private static void EndProcess(Process process, OfflineReaderJobObject job)
        {
            if (HasExited(process))
            {
                return;
            }

            job.Terminate(TerminatedExitCode);
            KillQuietly(process);
            try
            {
                process.WaitForExit((int)EndWait.TotalMilliseconds);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception || ex is SystemException)
            {
                // No process to wait for.
            }
        }

        private static bool HasExited(Process process)
        {
            try
            {
                return process.HasExited;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
            {
                return true;
            }
        }

        private static int? TryGetExitCode(Process process)
        {
            try
            {
                return process.ExitCode;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static void KillQuietly(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
            {
                // Already gone, or ending right now.
            }
        }

        private static async Task WriteRequestAsync(Stream stdin, byte[] request)
        {
            try
            {
                await stdin.WriteAsync(request, 0, request.Length).ConfigureAwait(false);
                await stdin.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                // The process ended before it read the request; its exit code and stderr tell why.
            }
            finally
            {
                // End of file tells the process that the request is complete.
                CloseQuietly(stdin);
            }
        }

        private static async Task<byte[]> ReadAllAsync(Stream stream, int maxBytes, TaskCompletionSource<bool> overflow)
        {
            var buffer = new byte[ReadBufferBytes];
            using (var output = new MemoryStream())
            {
                var tooLarge = false;
                try
                {
                    while (true)
                    {
                        var read = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        if (tooLarge)
                        {
                            continue;
                        }

                        if (output.Length + read > maxBytes)
                        {
                            // Keep reading (and drop the data) so the process does not block before it is ended.
                            tooLarge = true;
                            output.SetLength(0);
                            overflow.TrySetResult(true);
                            continue;
                        }

                        output.Write(buffer, 0, read);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException)
                {
                    // The pipe broke or the read was cancelled after the process ended; what was read counts.
                }

                return output.ToArray();
            }
        }

        private static async Task<string> ReadTailAsync(Stream stream)
        {
            var buffer = new byte[8192];
            var tail = new StringBuilder();
            var decoder = new UTF8Encoding(false).GetDecoder();
            var chars = new char[8192 + 16];
            try
            {
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    var count = decoder.GetChars(buffer, 0, read, chars, 0);
                    tail.Append(chars, 0, count);
                    if (tail.Length > 2 * StandardErrorTailChars)
                    {
                        tail.Remove(0, tail.Length - StandardErrorTailChars);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException)
            {
                // See ReadAllAsync.
            }

            if (tail.Length > StandardErrorTailChars)
            {
                tail.Remove(0, tail.Length - StandardErrorTailChars);
            }

            return tail.ToString().Trim();
        }

        /// <summary>
        /// Waits for the end of both pipes after the process ended. If a pipe does not end (another process holds its
        /// write end), the pending read is cancelled, so no read and no handle stays.
        /// </summary>
        private static async Task DrainAsync(Task outputTask, Task errorTask, Stream stdout, Stream stderr)
        {
            var both = Task.WhenAll(outputTask, errorTask);
            if (await Task.WhenAny(both, Task.Delay(DrainWait)).ConfigureAwait(false) == both)
            {
                return;
            }

            CancelPendingIo(stdout);
            CancelPendingIo(stderr);
            await Task.WhenAny(both, Task.Delay(DrainWait)).ConfigureAwait(false);
        }

        private static void CancelPendingIo(Stream stream)
        {
            if (stream is FileStream file)
            {
                try
                {
                    CancelIoEx(file.SafeFileHandle, IntPtr.Zero);
                }
                catch (ObjectDisposedException)
                {
                    // Closed already.
                }
            }
        }

        private static void CloseQuietly(Stream stream)
        {
            try
            {
                stream?.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                // The other end is gone.
            }
        }

        private void Register(RunningProcess running)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(OfflineReaderProcessHost));
                }

                _running.Add(running);
            }
        }

        private void Unregister(RunningProcess running)
        {
            lock (_gate)
            {
                _running.Remove(running);
                Monitor.PulseAll(_gate);
            }
        }

        private void ThrowIfDisposed()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(OfflineReaderProcessHost));
                }
            }
        }

        /// <summary>Ends every running OfflineReader process, waits until they are gone and refuses new runs.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                foreach (var running in _running)
                {
                    running.End();
                }

                var deadline = DateTime.UtcNow + DisposeWait;
                while (_running.Count > 0)
                {
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero || !Monitor.Wait(_gate, remaining))
                    {
                        break;
                    }
                }
            }
        }

        /// <summary>One process that has not ended yet: its job and the signal that the host stops.</summary>
        private sealed class RunningProcess : IDisposable
        {
            private readonly OfflineReaderJobObject _job;

            public RunningProcess(OfflineReaderJobObject job)
            {
                _job = job;
            }

            public CancellationTokenSource Stop { get; } = new CancellationTokenSource();

            public void End()
            {
                try
                {
                    _job.Terminate(TerminatedExitCode);
                    Stop.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // The run ended in this moment.
                }
            }

            public void Dispose()
            {
                Stop.Dispose();
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped);
    }
}
