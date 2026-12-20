// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reader processes in serve mode (TiaMcpXE.OfflineReader.exe --serve) that keep their project open between calls,
    /// one process per project path, at most <see cref="MaxProcesses"/>. A call on a project that has not changed since
    /// the last call answers without loading it again (reader.cached true). Each process is in its own Job Object
    /// (memory limit, ended with this host); a call that takes too long, is cancelled or fails in the process ends the
    /// process, and a process idle for <see cref="IdleTimeout"/> is ended to give its memory back.
    /// </summary>
    public sealed class OfflineReaderWarmPool : IDisposable
    {
        public const int MaxProcesses = 2;

        public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(10);

        private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);

        private readonly object _gate = new object();
        private readonly List<WarmProcess> _processes = new List<WarmProcess>();
        private readonly Timer _sweep;
        private bool _disposed;

        public OfflineReaderWarmPool()
        {
            _sweep = new Timer(_ => Sweep(), null, SweepInterval, SweepInterval);
        }

        /// <summary>Number of serve-mode processes that run.</summary>
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _processes.Count;
                }
            }
        }

        /// <summary>Runs one request in the warm process of <paramref name="key"/> (started when there is none).</summary>
        public async Task<OfflineReaderRunResult> RunAsync(string key, OfflineReaderRunOptions options, string requestJson, CancellationToken cancellationToken)
        {
            WarmProcess process;
            while (true)
            {
                process = Take(key, options);
                await process.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (!process.Ended)
                {
                    break;
                }

                // Ended while this call waited (idle sweep, crash of the previous call): take a fresh one.
                Remove(process);
                process.Lock.Release();
            }

            var stopwatch = Stopwatch.StartNew();
            try
            {
                var payload = new UTF8Encoding(false).GetBytes(requestJson ?? string.Empty);
                var call = process.CallAsync(payload, options.MaxOutputBytes);
                var timeout = Task.Delay(options.TimeoutMs, cancellationToken);
                var first = await Task.WhenAny(call, timeout).ConfigureAwait(false);
                if (first != call)
                {
                    Remove(process);
                    process.End();
                    _ = call.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    return new OfflineReaderRunResult
                    {
                        Outcome = cancellationToken.IsCancellationRequested ? OfflineReaderOutcome.Cancelled : OfflineReaderOutcome.TimedOut,
                        ProcessId = process.ProcessId,
                        StandardOutput = Array.Empty<byte>(),
                        StandardError = process.ErrorTail(),
                        ElapsedMs = stopwatch.ElapsedMilliseconds,
                        PeakMemoryBytes = process.PeakMemoryBytes,
                        ProcessEnded = true
                    };
                }

                byte[] output;
                bool tooLarge;
                try
                {
                    (output, tooLarge) = await call.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    // The process ended during the call (crash, memory limit): report it like a one-call process.
                    Remove(process);
                    var exitCode = process.ExitCode;
                    process.End();
                    return new OfflineReaderRunResult
                    {
                        Outcome = OfflineReaderOutcome.Exited,
                        ProcessId = process.ProcessId,
                        ExitCode = exitCode,
                        StandardOutput = Array.Empty<byte>(),
                        StandardError = process.ErrorTail(),
                        ElapsedMs = stopwatch.ElapsedMilliseconds,
                        PeakMemoryBytes = process.PeakMemoryBytes,
                        ProcessEnded = true
                    };
                }

                if (tooLarge)
                {
                    Remove(process);
                    process.End();
                }

                process.LastUse = DateTime.UtcNow;
                return new OfflineReaderRunResult
                {
                    Outcome = tooLarge ? OfflineReaderOutcome.OutputTooLarge : OfflineReaderOutcome.Exited,
                    ProcessId = process.ProcessId,
                    ExitCode = 0,
                    StandardOutput = tooLarge ? Array.Empty<byte>() : output,
                    StandardError = string.Empty,
                    ElapsedMs = stopwatch.ElapsedMilliseconds,
                    PeakMemoryBytes = process.PeakMemoryBytes,
                    ProcessEnded = true
                };
            }
            finally
            {
                process.Lock.Release();
            }
        }

        private WarmProcess Take(string key, OfflineReaderRunOptions options)
        {
            WarmProcess evicted = null;
            WarmProcess process;
            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(OfflineReaderWarmPool));
                }

                process = _processes.FirstOrDefault(p => p.Key == key && !p.Ended && p.MemoryLimitBytes == options.MemoryLimitBytes);
                if (process != null)
                {
                    return process;
                }

                // The memory limit changed (setting): an idle process of this file with the old limit makes way.
                var outdated = _processes.FirstOrDefault(p => p.Key == key && !p.Ended && p.Lock.CurrentCount > 0);
                if (outdated != null)
                {
                    _processes.Remove(outdated);
                    evicted = outdated;
                }

                if (evicted == null && _processes.Count >= MaxProcesses)
                {
                    // The least recently used idle process makes room; when all are busy, the new one runs alongside.
                    evicted = _processes.Where(p => p.Lock.CurrentCount > 0).OrderBy(p => p.LastUse).FirstOrDefault();
                    if (evicted != null)
                    {
                        _processes.Remove(evicted);
                    }
                }

                process = WarmProcess.Start(key, options);
                _processes.Add(process);
            }

            evicted?.End();
            return process;
        }

        private void Remove(WarmProcess process)
        {
            lock (_gate)
            {
                _processes.Remove(process);
            }
        }

        /// <summary>Ends processes that were idle too long or ended by themselves.</summary>
        private void Sweep()
        {
            List<WarmProcess> ended;
            lock (_gate)
            {
                ended = _processes.Where(p => p.Ended || (p.Lock.CurrentCount > 0 && DateTime.UtcNow - p.LastUse > IdleTimeout)).ToList();
                foreach (var process in ended)
                {
                    _processes.Remove(process);
                }
            }

            foreach (var process in ended)
            {
                process.End();
            }
        }

        /// <summary>Ends every serve-mode process.</summary>
        public void EndAll()
        {
            List<WarmProcess> all;
            lock (_gate)
            {
                all = _processes.ToList();
                _processes.Clear();
            }

            foreach (var process in all)
            {
                process.End();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            _sweep.Dispose();
            EndAll();
        }

        private sealed class WarmProcess
        {
            private readonly Process _process;
            private readonly OfflineReaderJobObject _job;
            private readonly Stream _stdin;
            private readonly Stream _stdout;
            private readonly StringBuilder _errors = new StringBuilder();
            private int _ended;

            private WarmProcess(string key, Process process, OfflineReaderJobObject job, long memoryLimitBytes)
            {
                Key = key;
                MemoryLimitBytes = memoryLimitBytes;
                _process = process;
                _job = job;
                _stdin = process.StandardInput.BaseStream;
                _stdout = process.StandardOutput.BaseStream;
                ProcessId = process.Id;
                LastUse = DateTime.UtcNow;
                _ = DrainErrorsAsync(process.StandardError.BaseStream);
            }

            public string Key { get; }

            /// <summary>Memory limit of the job this process runs in.</summary>
            public long MemoryLimitBytes { get; }

            public int ProcessId { get; }

            public SemaphoreSlim Lock { get; } = new SemaphoreSlim(1, 1);

            public DateTime LastUse { get; set; }

            public bool Ended
            {
                get
                {
                    if (Volatile.Read(ref _ended) != 0)
                    {
                        return true;
                    }

                    try
                    {
                        return _process.HasExited;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                    {
                        return true;
                    }
                }
            }

            public int? ExitCode
            {
                get
                {
                    try
                    {
                        return _process.WaitForExit(2000) ? _process.ExitCode : (int?)null;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                    {
                        return null;
                    }
                }
            }

            public long PeakMemoryBytes
            {
                get
                {
                    try
                    {
                        return _job.PeakMemoryBytes;
                    }
                    catch (ObjectDisposedException)
                    {
                        return 0;
                    }
                }
            }

            public static WarmProcess Start(string key, OfflineReaderRunOptions options)
            {
                var startInfo = new ProcessStartInfo(options.ExecutablePath)
                {
                    Arguments = "--serve --parent " + Process.GetCurrentProcess().Id,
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

                var job = OfflineReaderJobObject.Create(options.MemoryLimitBytes);
                var process = new Process { StartInfo = startInfo };
                try
                {
                    process.Start();
                    job.Assign(process.Handle);
                }
                catch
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
                        // Not started or gone.
                    }

                    process.Dispose();
                    job.Dispose();
                    throw;
                }

                return new WarmProcess(key, process, job, options.MemoryLimitBytes);
            }

            /// <summary>Writes one request frame and reads one response frame; (output, tooLarge).</summary>
            public async Task<(byte[] Output, bool TooLarge)> CallAsync(byte[] payload, int maxOutputBytes)
            {
                await _stdin.WriteAsync(BitConverter.GetBytes(payload.Length), 0, 4).ConfigureAwait(false);
                await _stdin.WriteAsync(payload, 0, payload.Length).ConfigureAwait(false);
                await _stdin.FlushAsync().ConfigureAwait(false);

                var header = new byte[4];
                await ReadExactlyAsync(header).ConfigureAwait(false);
                var length = BitConverter.ToInt32(header, 0);
                if (length < 0)
                {
                    throw new InvalidOperationException("Invalid response frame length " + length + ".");
                }

                if (length > maxOutputBytes)
                {
                    return (Array.Empty<byte>(), true);
                }

                var output = new byte[length];
                await ReadExactlyAsync(output).ConfigureAwait(false);
                return (output, false);
            }

            private async Task ReadExactlyAsync(byte[] buffer)
            {
                var read = 0;
                while (read < buffer.Length)
                {
                    var n = await _stdout.ReadAsync(buffer, read, buffer.Length - read).ConfigureAwait(false);
                    if (n <= 0)
                    {
                        throw new IOException("The offline reader ended during the call.");
                    }

                    read += n;
                }
            }

            private async Task DrainErrorsAsync(Stream stderr)
            {
                var buffer = new byte[4096];
                try
                {
                    while (true)
                    {
                        var n = await stderr.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        if (n <= 0)
                        {
                            return;
                        }

                        lock (_errors)
                        {
                            _errors.Append(Encoding.UTF8.GetString(buffer, 0, n));
                            if (_errors.Length > OfflineReaderProcessHost.StandardErrorTailChars)
                            {
                                _errors.Remove(0, _errors.Length - OfflineReaderProcessHost.StandardErrorTailChars);
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                {
                    // The process ended.
                }
            }

            public string ErrorTail()
            {
                lock (_errors)
                {
                    return _errors.ToString().Trim();
                }
            }

            /// <summary>Ends the process (Job Object) and closes the handles; safe to call more than once.</summary>
            public void End()
            {
                if (Interlocked.Exchange(ref _ended, 1) != 0)
                {
                    return;
                }

                try
                {
                    _job.Terminate(OfflineReaderProcessHost.TerminatedExitCode);
                    if (!_process.HasExited)
                    {
                        _process.Kill();
                    }

                    _process.WaitForExit(10000);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                {
                    // Gone already.
                }

                foreach (var stream in new[] { _stdin, _stdout })
                {
                    try
                    {
                        stream.Dispose();
                    }
                    catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                    {
                        // The other end is gone.
                    }
                }

                _process.Dispose();
                _job.Dispose();
            }
        }
    }
}
