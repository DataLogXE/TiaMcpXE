// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Diagnostics ZIP of the last hour.</summary>
    [TestClass]
    public sealed class McpDiagnosticsPackageTests
    {
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.FromHours(1));

        private string _root;

        [TestInitialize]
        public void Init()
        {
            _root = Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", "diag-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try
            {
                Directory.Delete(_root, true);
            }
            catch (IOException)
            {
                // a virus scanner may still hold the ZIP; the temp folder is cleaned later
            }
        }

        [TestMethod]
        public void PackageCutsEveryLogToTheWindowAndListsItInTheManifest()
        {
            var logs = Path.Combine(_root, "logs");
            Write(Path.Combine(logs, "tiamcpxe-20261107.log"),
                "2026-11-07T10:30:00.000+01:00 INFO bridge message=\"too old\"",
                "2026-11-07T11:15:00.000+01:00 INFO bridge message=\"inside\"",
                "   continuation of the inside entry",
                "2026-11-07T11:59:00.000+01:00 WARN bridge message=\"also inside\"");
            // Worker logs carry local time without an offset, so these lines are written in the machine's time zone.
            Write(Path.Combine(logs, "workers", "worker-20261107-4711.log"),
                LocalStamp(Now.AddMinutes(-120)) + " Worker 4711 started",
                LocalStamp(Now.AddMinutes(-30)) + " Loading Openness assembly...");
            Write(Path.Combine(logs, "transcripts", "20261107", "claude__tia4711.jsonl"),
                "{\"startedAt\":\"2026-11-07T10:59:59+01:00\",\"id\":1}",
                "{\"startedAt\":\"2026-11-07T11:00:01+01:00\",\"id\":2}");
            var old = Path.Combine(logs, "tiamcpxe-20261106.log");
            Write(old, "2026-11-06T23:00:00.000+01:00 INFO bridge message=\"yesterday\"");
            File.SetLastWriteTime(old, Now.LocalDateTime.AddDays(-1));
            var target = Path.Combine(_root, "out", "diag.zip");

            var result = McpDiagnosticsPackage.Create(60, new[] { logs }, target, new { instances = new[] { new { processId = 4711 } } }, Now);

            Assert.AreEqual(target, result.Path);
            Assert.IsFalse(File.Exists(target + ".tmp"), "The temporary file is renamed.");
            using (var zip = ZipFile.OpenRead(target))
            {
                CollectionAssert.AreEquivalent(
                    new[] { "tiamcpxe-20261107.log", "workers/worker-20261107-4711.log", "transcripts/20261107/claude__tia4711.jsonl", "manifest.json" },
                    zip.Entries.Select(e => e.FullName).ToArray());
                CollectionAssert.AreEqual(
                    new[]
                    {
                        "2026-11-07T11:15:00.000+01:00 INFO bridge message=\"inside\"",
                        "   continuation of the inside entry",
                        "2026-11-07T11:59:00.000+01:00 WARN bridge message=\"also inside\""
                    },
                    ReadLines(zip, "tiamcpxe-20261107.log"));
                CollectionAssert.AreEqual(new[] { "{\"startedAt\":\"2026-11-07T11:00:01+01:00\",\"id\":2}" }, ReadLines(zip, "transcripts/20261107/claude__tia4711.jsonl"));
                Assert.AreEqual(1, ReadLines(zip, "workers/worker-20261107-4711.log").Length);

                using (var manifest = JsonDocument.Parse(string.Join("\n", ReadLines(zip, "manifest.json"))))
                {
                    var root = manifest.RootElement;
                    Assert.AreEqual(60, root.GetProperty("windowMinutes").GetInt32());
                    Assert.AreEqual(3, root.GetProperty("files").GetArrayLength());
                    Assert.IsTrue(root.GetProperty("files")[0].GetProperty("cutToWindow").GetBoolean() || root.GetProperty("files")[1].GetProperty("cutToWindow").GetBoolean());
                    Assert.AreEqual(4711, root.GetProperty("state").GetProperty("instances")[0].GetProperty("processId").GetInt32());
                    Assert.IsFalse(string.IsNullOrEmpty(root.GetProperty("serverVersion").GetString()));
                }
            }
        }

        [TestMethod]
        public void LogFileOpenForWritingIsIncluded()
        {
            var logs = Path.Combine(_root, "logs");
            var file = Path.Combine(logs, "tiamcpxe-20261107.log");
            Write(file, "2026-11-07T11:50:00.000+01:00 INFO bridge message=\"open\"");
            using (new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            {
                var result = McpDiagnosticsPackage.Create(60, new[] { logs }, Path.Combine(_root, "d.zip"), null, Now);

                Assert.AreEqual(1, result.Files.Count);
                Assert.AreEqual(0, result.Skipped.Count);
            }
        }

        [TestMethod]
        public void SecondFolderGetsAPrefixAndANestedFolderIsNotPackedTwice()
        {
            var main = Path.Combine(_root, "custom");
            var defaults = Path.Combine(_root, "logs");
            Write(Path.Combine(main, "tiamcpxe-20261107.log"), "2026-11-07T11:50:00.000+01:00 INFO a");
            Write(Path.Combine(defaults, "workers", "worker-20261107-1.log"), LocalStamp(Now.AddMinutes(-10)) + " b");

            var result = McpDiagnosticsPackage.Create(60, new[] { main, defaults }, Path.Combine(_root, "d.zip"), null, Now);

            CollectionAssert.AreEquivalent(
                new[] { "tiamcpxe-20261107.log", "log-folder-1/workers/worker-20261107-1.log" },
                result.Files.Select(f => f.Name).ToArray());

            var nested = McpDiagnosticsPackage.Create(60, new[] { defaults, Path.Combine(defaults, "workers") }, Path.Combine(_root, "n.zip"), null, Now);
            Assert.AreEqual(1, nested.Files.Count, "A folder below another listed folder is packed once.");
        }

        [TestMethod]
        public void FileWithoutTimeStampsIsKeptWhole()
        {
            var kept = McpDiagnosticsPackage.FilterLines(new List<string> { "plain", "text" }, Now.AddHours(-1), out var stamped);

            Assert.IsFalse(stamped);
            CollectionAssert.AreEqual(new[] { "plain", "text" }, kept);
        }

        [TestMethod]
        public void WindowOutsideTheLimitsIsRejected()
        {
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => McpDiagnosticsPackage.Create(0, new[] { _root }, Path.Combine(_root, "x.zip")));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => McpDiagnosticsPackage.Create(McpDiagnosticsPackage.MaxMinutes + 1, new[] { _root }, Path.Combine(_root, "x.zip")));
        }

        private static string LocalStamp(DateTimeOffset time)
        {
            return time.LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture);
        }

        private static void Write(string path, params string[] lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, lines);
            File.SetLastWriteTime(path, Now.LocalDateTime.AddMinutes(-1));
        }

        private static string[] ReadLines(ZipArchive zip, string name)
        {
            using (var reader = new StreamReader(zip.GetEntry(name).Open()))
            {
                return reader.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            }
        }
    }
}
