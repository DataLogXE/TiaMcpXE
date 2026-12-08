// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Diagnostics package: the UI log, the worker logs and the call transcripts of the last minutes in
    /// one ZIP file, each file cut to the time window, with <c>manifest.json</c> (server version, machine, the instances
    /// the caller passes, and every included file). For bug reports: the user sends one file instead of searching logs.
    /// </summary>
    public static class McpDiagnosticsPackage
    {
        /// <summary>Default and largest time window in minutes.</summary>
        public const int DefaultMinutes = 60;

        public const int MaxMinutes = 7 * 24 * 60;

        /// <summary>Folder of packages written without an explicit target: <c>%TEMP%\TiaMcpXE\diagnostics</c>.</summary>
        public static string DefaultDirectory => Path.Combine(Path.GetTempPath(), "TiaMcpXE", "diagnostics");

        private static readonly Regex JsonStartedAt = new Regex("\"startedAt\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        /// <summary>
        /// Log folders of this machine: the UI log folder (<c>TIA_MCP_LOG_DIR</c> or the default) and the default log folder,
        /// which also holds <c>workers</c> and <c>transcripts</c>.
        /// </summary>
        public static IReadOnlyList<string> DefaultLogDirectories()
        {
            var directories = new List<string>();
            var configured = Environment.GetEnvironmentVariable("TIA_MCP_LOG_DIR");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                directories.Add(configured);
            }

            directories.Add(TiaMcpUserData.LogDirectory);
            return directories
                .Select(d => Path.GetFullPath(d).TrimEnd('\\'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Writes the package. Files under <paramref name="logDirectories"/> changed since the window start are included,
        /// cut to the lines of the window (lines without a time stamp go with the line before them); the first folder's files
        /// keep their relative path, later folders get the prefix <c>log-folder-N/</c>.
        /// </summary>
        /// <param name="minutes">Time window, 1 to <see cref="MaxMinutes"/>.</param>
        /// <param name="state">Optional extra content for the manifest (e.g. the instances), serialized as JSON.</param>
        public static McpDiagnosticsPackageResult Create(
            int minutes = DefaultMinutes,
            IReadOnlyList<string> logDirectories = null,
            string targetFile = null,
            object state = null,
            DateTimeOffset? now = null)
        {
            if (minutes < 1 || minutes > MaxMinutes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(minutes), minutes, "minutes must be between 1 and " + MaxMinutes.ToString(CultureInfo.InvariantCulture) + ".");
            }

            var end = now ?? DateTimeOffset.Now;
            var since = end.AddMinutes(-minutes);
            var directories = logDirectories ?? DefaultLogDirectories();
            if (string.IsNullOrWhiteSpace(targetFile))
            {
                Directory.CreateDirectory(DefaultDirectory);
                targetFile = Path.Combine(
                    DefaultDirectory,
                    "TiaMcpXE-diagnostics-" + end.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip");
            }
            else
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(targetFile));
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }
            }

            var entries = new List<McpDiagnosticsFile>();
            var skipped = new List<string>();
            var temporary = targetFile + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                for (var index = 0; index < directories.Count; index++)
                {
                    var root = directories[index];
                    if (!Directory.Exists(root))
                    {
                        continue;
                    }

                    var prefix = index == 0 ? string.Empty : "log-folder-" + index.ToString(CultureInfo.InvariantCulture) + "/";
                    var nested = directories.Where((d, i) => i != index && IsBelow(d, root)).ToList();
                    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        if (nested.Any(n => IsBelow(file, n)))
                        {
                            continue; // another listed folder includes it
                        }

                        var info = new FileInfo(file);
                        if (info.LastWriteTime < since.LocalDateTime)
                        {
                            continue;
                        }

                        var name = prefix + file.Substring(root.Length).TrimStart('\\').Replace('\\', '/');
                        try
                        {
                            var lines = ReadShared(file);
                            var kept = FilterLines(lines, since, out var stamped);
                            if (kept.Count == 0)
                            {
                                continue;
                            }

                            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                            entry.LastWriteTime = info.LastWriteTime;
                            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                            {
                                foreach (var line in kept)
                                {
                                    writer.WriteLine(line);
                                }
                            }

                            entries.Add(new McpDiagnosticsFile
                            {
                                Name = name,
                                Source = file,
                                SourceBytes = info.Length,
                                Lines = kept.Count,
                                CutToWindow = stamped && kept.Count < lines.Count
                            });
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                            skipped.Add(name + ": " + ex.Message);
                        }
                    }
                }

                var manifest = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(manifest.Open(), new UTF8Encoding(false)))
                {
                    writer.Write(JsonSerializer.Serialize(
                        new
                        {
                            createdAt = end.ToString("o", CultureInfo.InvariantCulture),
                            windowStart = since.ToString("o", CultureInfo.InvariantCulture),
                            windowMinutes = minutes,
                            serverVersion = ServerVersion(),
                            machine = new
                            {
                                os = Environment.OSVersion.VersionString,
                                is64Bit = Environment.Is64BitOperatingSystem,
                                clr = Environment.Version.ToString(),
                                processors = Environment.ProcessorCount
                            },
                            logDirectories = directories,
                            files = entries.Select(e => new { name = e.Name, source = e.Source, sourceBytes = e.SourceBytes, lines = e.Lines, cutToWindow = e.CutToWindow }),
                            skipped,
                            state
                        },
                        new JsonSerializerOptions { WriteIndented = true }));
                }
            }

            if (File.Exists(targetFile))
            {
                File.Delete(targetFile);
            }

            File.Move(temporary, targetFile);
            return new McpDiagnosticsPackageResult
            {
                Path = targetFile,
                Bytes = new FileInfo(targetFile).Length,
                Files = entries,
                Skipped = skipped,
                WindowStart = since
            };
        }

        /// <summary>
        /// Lines written since <paramref name="since"/>. A line's time is its leading ISO time stamp
        /// (UI and worker logs) or its <c>startedAt</c> field (transcripts); a line without one goes with the line before it.
        /// A file without any time stamp is kept whole (<paramref name="stamped"/> false).
        /// </summary>
        internal static List<string> FilterLines(IReadOnlyList<string> lines, DateTimeOffset since, out bool stamped)
        {
            stamped = false;
            var kept = new List<string>();
            var include = false;
            foreach (var line in lines)
            {
                var time = LineTime(line);
                if (time.HasValue)
                {
                    stamped = true;
                    include = time.Value >= since;
                }

                if (include)
                {
                    kept.Add(line);
                }
            }

            return stamped ? kept : lines.ToList();
        }

        internal static DateTimeOffset? LineTime(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }

            string raw;
            if (line[0] == '{')
            {
                var match = JsonStartedAt.Match(line);
                if (!match.Success)
                {
                    return null;
                }

                raw = match.Groups[1].Value;
            }
            else
            {
                if (line.Length < 19 || !char.IsDigit(line[0]))
                {
                    return null;
                }

                var space = line.IndexOf(' ');
                raw = space > 0 ? line.Substring(0, space) : line;
            }

            return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time)
                ? time
                : (DateTimeOffset?)null;
        }

        private static List<string> ReadShared(string file)
        {
            // The UI and the workers keep their logs open for writing.
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                var lines = new List<string>();
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }

                return lines;
            }
        }

        private static bool IsBelow(string path, string folder)
        {
            var full = Path.GetFullPath(path).TrimEnd('\\');
            var root = Path.GetFullPath(folder).TrimEnd('\\');
            return full.Length > root.Length
                   && full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                   && full[root.Length] == '\\';
        }

        private static string ServerVersion()
        {
            var assembly = Assembly.GetEntryAssembly() ?? typeof(McpDiagnosticsPackage).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? assembly.GetName().Version?.ToString();
        }
    }

    public sealed class McpDiagnosticsPackageResult
    {
        public string Path { get; set; }

        public long Bytes { get; set; }

        public IReadOnlyList<McpDiagnosticsFile> Files { get; set; }

        public IReadOnlyList<string> Skipped { get; set; }

        public DateTimeOffset WindowStart { get; set; }
    }

    public sealed class McpDiagnosticsFile
    {
        public string Name { get; set; }

        public string Source { get; set; }

        public long SourceBytes { get; set; }

        public int Lines { get; set; }

        public bool CutToWindow { get; set; }
    }
}
