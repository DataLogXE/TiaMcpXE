// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One row of the session table of the server window: a client on a TIA instance.</summary>
    public sealed class McpSessionRow
    {
        public string Client { get; set; }

        public string Pid { get; set; }

        /// <summary>TIA Portal process id for the row actions; null for the header and starting instances.</summary>
        public int? ProcessId { get; set; }

        public string Version { get; set; }

        /// <summary>Worker process and state, or "in UI process".</summary>
        public string Worker { get; set; }

        public string Project { get; set; }

        public string State { get; set; }

        public string Call { get; set; }

        public string Queue { get; set; }

        public string Lease { get; set; }

        /// <summary>Bold for the header row, Normal otherwise (a FontWeight name the window binds to).</summary>
        public string Weight { get; set; } = "Normal";
    }

    /// <summary>
    /// Rows of the session table: a header, then one row per bound client of every TIA instance, or one row
    /// "(no client)" for an instance without clients. Built from <see cref="TiaSessionRouter.GetInstanceStatuses"/>.
    /// </summary>
    public static class McpSessionTable
    {
        public static List<McpSessionRow> Build(IEnumerable<TiaInstanceStatus> instances, DateTime nowUtc)
        {
            var rows = new List<McpSessionRow>
            {
                new McpSessionRow
                {
                    Client = "Client",
                    Pid = "TIA PID",
                    Version = "Version",
                    Worker = "Worker",
                    Project = "Project",
                    State = "State",
                    Call = "Running call",
                    Queue = "Queue",
                    Lease = "Write lease",
                    Weight = "SemiBold"
                }
            };

            foreach (var instance in instances ?? Enumerable.Empty<TiaInstanceStatus>())
            {
                var status = instance.Status;
                var project = status.Projects != null && status.Projects.Length > 0 ? string.Join(", ", status.Projects) : "-";
                var call = string.IsNullOrEmpty(status.BusyOperation)
                    ? "-"
                    : status.BusyOperation + (status.BusyElapsedMs.HasValue
                        ? " (" + (status.BusyElapsedMs.Value / 1000).ToString(CultureInfo.InvariantCulture) + " s)"
                        : string.Empty);
                var lease = instance.LeaseHolder == null
                    ? "-"
                    : instance.LeaseHolder + (instance.LeaseExpiresUtc.HasValue
                        ? " (" + Math.Max(0, (int)(instance.LeaseExpiresUtc.Value - nowUtc).TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min)"
                        : string.Empty);
                var clients = instance.Clients.Count > 0 ? instance.Clients : new[] { "(no client)" };
                foreach (var client in clients)
                {
                    rows.Add(new McpSessionRow
                    {
                        Client = client,
                        Pid = instance.ProcessId?.ToString(CultureInfo.InvariantCulture) ?? "starting",
                        ProcessId = instance.ProcessId,
                        Version = instance.Version ?? "-",
                        Worker = instance.Worker ?? "-",
                        Project = project,
                        State = DescribeState(instance, status),
                        Call = call,
                        Queue = instance.QueueDepth.ToString(CultureInfo.InvariantCulture),
                        Lease = lease
                    });
                }
            }

            return rows;
        }

        /// <summary>State with the facts that matter for a decision: headless, started by the server, orphaned.</summary>
        internal static string DescribeState(TiaInstanceStatus instance, TiaStatusSnapshot status)
        {
            var parts = new List<string> { status.State ?? "notAttached" };
            if (string.Equals(instance.Mode, "WithoutUserInterface", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add("no UI");
            }

            if (instance.OwnedByServer)
            {
                parts.Add("started by server");
            }

            if (instance.OrphanedFrom != null)
            {
                parts.Add("orphaned (unsaved, left by " + instance.OrphanedFrom + ")");
            }

            return string.Join(" · ", parts);
        }
    }
}
