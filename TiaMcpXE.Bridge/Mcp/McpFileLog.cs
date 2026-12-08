// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>Structured diagnostic log of the MCP layer (one key=value line per event).</summary>
    public interface IMcpLog
    {
        /// <summary>Writes one event; must never throw or block the caller.</summary>
        void Write(string level, string eventName, params (string Key, object Value)[] fields);
    }

    /// <summary>
    /// Field value meant for in-process log consumers only (e.g. the UI activity log: full result text, argument
    /// dictionary). <see cref="McpFileLog"/> skips such fields so the file keeps its compact one-line format.
    /// </summary>
    public sealed class McpLogDetail
    {
        public McpLogDetail(object value)
        {
            Value = value;
        }

        public object Value { get; }
    }

    public sealed class NullMcpLog : IMcpLog
    {
        public static readonly NullMcpLog Instance = new NullMcpLog();

        private NullMcpLog()
        {
        }

        public void Write(string level, string eventName, params (string Key, object Value)[] fields)
        {
        }
    }

    /// <summary>
    /// Rolling file log: <c>tiamcpxe-yyyyMMdd[.N].log</c> under <c>%LOCALAPPDATA%\DataLogXE\TiaMcpXE\logs</c> (override with
    /// <c>TIA_MCP_LOG_DIR</c>, disable with <c>TIA_MCP_LOG_LEVEL=off</c>). Lines are queued and written by one
    /// background thread; a new file starts per day and after <see cref="MaxFileBytes"/>; files older than the
    /// retention period are deleted. Values of secret-like keys (password, secret, token, pin) are redacted.
    /// </summary>
    public sealed class McpFileLog : IMcpLog, IDisposable
    {
        public const long MaxFileBytes = 10L * 1024 * 1024;
        private const int QueueCapacity = 10000;
        private const int MaxValueChars = 256;

        /// <summary>Limit for <c>message</c> fields: bridge diagnostics such as the hang report carry long state lines.</summary>
        private const int MaxMessageChars = 2000;

        private static readonly Regex SecretKey = new Regex("(password|secret|passphrase|token|pin)$", RegexOptions.IgnoreCase);

        private readonly BlockingCollection<string> _queue = new BlockingCollection<string>(QueueCapacity);
        private readonly Thread _writer;
        private readonly TimeSpan _retention;
        private readonly long _maxFileBytes;
        private StreamWriter _stream;
        private string _streamDay;
        private int _streamIndex;
        private long _streamBytes;
        private long _dropped;
        private bool _disposed;

        public McpFileLog(string directory, long maxFileBytes = MaxFileBytes, int retentionDays = 14)
        {
            Directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _maxFileBytes = maxFileBytes > 0 ? maxFileBytes : MaxFileBytes;
            _retention = TimeSpan.FromDays(retentionDays > 0 ? retentionDays : 14);
            _writer = new Thread(WriterLoop) { IsBackground = true, Name = "TiaMcpXE.Log" };
            _writer.Start();
        }

        /// <summary>Log directory.</summary>
        public string Directory { get; }

        /// <summary>File currently written (null before the first line).</summary>
        public string CurrentFile { get; private set; }

        /// <summary>Lines dropped because the queue was full or the directory was not writable.</summary>
        public long DroppedLines => Interlocked.Read(ref _dropped);

        /// <summary>Creates the log from environment settings, or returns null when logging is disabled.</summary>
        public static McpFileLog CreateDefault()
        {
            var level = Environment.GetEnvironmentVariable("TIA_MCP_LOG_LEVEL");
            if (string.Equals(level, "off", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var directory = Environment.GetEnvironmentVariable("TIA_MCP_LOG_DIR");
            if (string.IsNullOrWhiteSpace(directory))
            {
                directory = TiaMcpUserData.LogDirectory;
            }

            return new McpFileLog(directory);
        }

        public void Write(string level, string eventName, params (string Key, object Value)[] fields)
        {
            if (_disposed || _queue.IsAddingCompleted)
            {
                return;
            }

            try
            {
                if (!_queue.TryAdd(FormatLine(DateTimeOffset.Now, level, eventName, fields)))
                {
                    Interlocked.Increment(ref _dropped);
                }
            }
            catch (InvalidOperationException)
            {
                // Adding completed concurrently (shutdown).
            }
        }

        /// <summary>Formats one log line (public for tests).</summary>
        public static string FormatLine(DateTimeOffset timestamp, string level, string eventName, (string Key, object Value)[] fields)
        {
            var sb = new StringBuilder(128);
            sb.Append(timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture));
            sb.Append(' ').Append((level ?? "INFO").ToUpperInvariant());
            sb.Append(' ').Append(eventName ?? "event");
            if (fields != null)
            {
                foreach (var (key, value) in fields)
                {
                    if (string.IsNullOrEmpty(key) || value == null || value is McpLogDetail)
                    {
                        continue;
                    }

                    sb.Append(' ').Append(key).Append('=').Append(FormatValue(key, value));
                }
            }

            return sb.ToString();
        }

        /// <summary>Compact <c>k=v</c> rendering of call arguments with secrets redacted and long values cut.</summary>
        public static string FormatArguments(System.Collections.Generic.IDictionary<string, string> arguments)
        {
            if (arguments == null || arguments.Count == 0)
            {
                return string.Empty;
            }

            var text = string.Join(
                ",",
                arguments.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(p => p.Key + ":" + (SecretKey.IsMatch(p.Key) ? "***" : p.Value)));
            return text.Length > MaxValueChars ? text.Substring(0, MaxValueChars) + "..." : text;
        }

        /// <summary>Copy of call arguments sorted by key with secret-like values replaced by <c>***</c>.</summary>
        public static System.Collections.Generic.IReadOnlyList<System.Collections.Generic.KeyValuePair<string, string>> RedactArguments(
            System.Collections.Generic.IDictionary<string, string> arguments)
        {
            if (arguments == null || arguments.Count == 0)
            {
                return Array.Empty<System.Collections.Generic.KeyValuePair<string, string>>();
            }

            return arguments.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .Select(p => new System.Collections.Generic.KeyValuePair<string, string>(
                    p.Key,
                    SecretKey.IsMatch(p.Key) ? "***" : p.Value))
                .ToList();
        }

        private static string FormatValue(string key, object value)
        {
            if (SecretKey.IsMatch(key))
            {
                return "***";
            }

            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            text = text.Replace("\r", " ").Replace("\n", " ");
            var limit = string.Equals(key, "message", StringComparison.Ordinal) ? MaxMessageChars : MaxValueChars;
            if (text.Length > limit)
            {
                text = text.Substring(0, limit) + "...";
            }

            return text.IndexOfAny(new[] { ' ', '"', '=' }) >= 0
                ? "\"" + text.Replace("\"", "'") + "\""
                : text;
        }

        private void WriterLoop()
        {
            DeleteExpiredFiles();
            try
            {
                foreach (var line in _queue.GetConsumingEnumerable())
                {
                    try
                    {
                        EnsureStream();
                        _stream.WriteLine(line);
                        _streamBytes += Encoding.UTF8.GetByteCount(line) + 2;
                        if (_queue.Count == 0)
                        {
                            _stream.Flush();
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        Interlocked.Increment(ref _dropped);
                        CloseStream();
                    }
                }
            }
            finally
            {
                CloseStream();
            }
        }

        private void EnsureStream()
        {
            var day = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            if (_stream != null && _streamDay == day && _streamBytes < _maxFileBytes)
            {
                return;
            }

            if (_stream != null && _streamDay != day)
            {
                DeleteExpiredFiles();
                _streamIndex = 0;
            }
            else if (_stream != null)
            {
                _streamIndex++;
            }

            CloseStream();
            System.IO.Directory.CreateDirectory(Directory);
            while (true)
            {
                var path = Path.Combine(
                    Directory,
                    "tiamcpxe-" + day + (_streamIndex == 0 ? string.Empty : "." + _streamIndex) + ".log");
                if (File.Exists(path) && new FileInfo(path).Length >= _maxFileBytes)
                {
                    _streamIndex++;
                    continue;
                }

                var fileStream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                _streamBytes = fileStream.Length;
                _stream = new StreamWriter(fileStream, new UTF8Encoding(false));
                _streamDay = day;
                CurrentFile = path;
                return;
            }
        }

        private void CloseStream()
        {
            try
            {
                _stream?.Dispose();
            }
            catch (IOException)
            {
                // Best effort on shutdown or a vanished directory.
            }

            _stream = null;
        }

        private void DeleteExpiredFiles()
        {
            try
            {
                if (!System.IO.Directory.Exists(Directory))
                {
                    return;
                }

                var cutoff = DateTime.UtcNow - _retention;
                foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "tiamcpxe-*.log"))
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Retention is best effort; the next day change retries.
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queue.CompleteAdding();
            if (_writer.Join(TimeSpan.FromSeconds(2)))
            {
                _queue.Dispose();
            }
        }
    }
}
