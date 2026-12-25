// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// What the server knows about a TIA Portal process beyond Openness: its label, whether the server started it, the
    /// names of the clients bound to it and the write lease. Kept in a file so a restarted server takes it over instead of
    /// treating its own instances as foreign.
    /// </summary>
    public sealed class TiaInstanceRecord
    {
        public int ProcessId { get; set; }

        /// <summary>Process start time (UTC, round-trip format); guards against a reused process id.</summary>
        public string ProcessStartUtc { get; set; }

        public string Label { get; set; }

        public bool StartedByServer { get; set; }

        /// <summary>Client names (MCP clientInfo.name) that were bound explicitly, i.e. by attach, acquire, start or use.</summary>
        public List<string> Clients { get; set; } = new List<string>();

        /// <summary>
        /// MCP session ids of those clients. Claude Code keeps its session id across a server restart and sends no new initialize,
        /// so the restarted server knows such a client only by this id, not by its name.
        /// </summary>
        public List<string> ClientIds { get; set; } = new List<string>();

        public string LeaseHolder { get; set; }

        public string LeaseHolderId { get; set; }

        public string LeaseExpiresUtc { get; set; }

        public int? LeaseTtlSeconds { get; set; }
    }

    public static class TiaInstanceStateStore
    {
        public const string FileName = "instances.json";

        /// <summary>
        /// State file of the server on <paramref name="httpPort"/>: <see cref="FileName"/> for the default port, otherwise
        /// instances-&lt;port&gt;.json. One file for all ports let a test UI take over the bindings of the main UI after a
        /// restart, and its client "default" then sent calls to another client's instance.
        /// </summary>
        public static string FileNameFor(int? httpPort)
        {
            return httpPort == null || httpPort.Value == TiaMcpDefaults.HttpMcpPort
                ? FileName
                : "instances-" + httpPort.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json";
        }

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true };

        /// <summary>Writes the records atomically (temporary file, then replace); failures are traced, never thrown.</summary>
        public static void Save(string path, IReadOnlyList<TiaInstanceRecord> records)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(records ?? Array.Empty<TiaInstanceRecord>(), Options));
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Trace.TraceWarning("Could not save the TIA instance state to " + path + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Records of processes that still run with the recorded start time; <paramref name="startTimeOf"/> returns null for a
        /// process that no longer runs.
        /// </summary>
        public static List<TiaInstanceRecord> Load(string path, Func<int, DateTime?> startTimeOf)
        {
            return Load(path, startTimeOf, out _);
        }

        /// <summary>
        /// Like <see cref="Load(string, Func{int, DateTime?})"/>; <paramref name="ended"/> receives the records of processes
        /// that ended while no server ran (the restarted server reports them).
        /// </summary>
        public static List<TiaInstanceRecord> Load(string path, Func<int, DateTime?> startTimeOf, out List<TiaInstanceRecord> ended)
        {
            ended = new List<TiaInstanceRecord>();
            List<TiaInstanceRecord> records;
            try
            {
                if (!File.Exists(path))
                {
                    return new List<TiaInstanceRecord>();
                }

                records = JsonSerializer.Deserialize<List<TiaInstanceRecord>>(File.ReadAllText(path)) ?? new List<TiaInstanceRecord>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                Trace.TraceWarning("Could not read the TIA instance state from " + path + ": " + ex.Message);
                return new List<TiaInstanceRecord>();
            }

            var running = new List<TiaInstanceRecord>();
            foreach (var record in records.Where(r => r != null && r.ProcessId > 0))
            {
                if (string.Equals(FormatTime(startTimeOf(record.ProcessId)), record.ProcessStartUtc, StringComparison.Ordinal))
                {
                    running.Add(record);
                }
                else
                {
                    ended.Add(record);
                }
            }

            return running;
        }

        public static string FormatTime(DateTime? time)
        {
            return time?.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Start time of a running process, or null.</summary>
        public static DateTime? ProcessStartTime(int processId)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    return ProcessLiveness.HasExited(process) ? (DateTime?)null : process.StartTime;
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                return null;
            }
        }
    }
}
