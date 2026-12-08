// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Decides whether a call that needs a TIA session may attach automatically: only when exactly one TIA Portal
    /// process runs (or exactly one with user interface), never by starting TIA, and never after an explicit
    /// disconnect or a recent failed attach to the same process.
    /// </summary>
    public static class TiaAutoAttachPolicy
    {
        public const string UserInterfaceMode = "WithUserInterface";

        public sealed class Decision
        {
            public bool Attach { get; set; }

            public int ProcessId { get; set; }

            public string Mode { get; set; }

            /// <summary>Why no attach happens (null when <see cref="Attach"/> is true).</summary>
            public string Reason { get; set; }
        }

        public static Decision Decide(
            IReadOnlyList<(int ProcessId, string Mode)> processes,
            bool enabled,
            bool suppressed,
            int? cooldownProcessId = null,
            IReadOnlyDictionary<int, string> usedByOtherClients = null)
        {
            if (!enabled)
            {
                return No("Auto-attach is disabled (TIA_MCP_AUTO_ATTACH=0).");
            }

            if (suppressed)
            {
                return No("Auto-attach is suspended after an explicit disconnect; attach with TiaInstance(attach).");
            }

            IReadOnlyList<(int ProcessId, string Mode)> list = processes ?? Array.Empty<(int, string)>();
            if (list.Count == 0)
            {
                return No("No TIA Portal process is running; start one with TiaInstance(start).");
            }

            // Instances other clients are bound to are never taken silently: a script client would change their project.
            // Sharing one stays possible on purpose with TiaInstance(attach).
            if (usedByOtherClients != null && usedByOtherClients.Count > 0)
            {
                var free = list.Where(p => !usedByOtherClients.ContainsKey(p.ProcessId)).ToList();
                if (free.Count == 0)
                {
                    return No(
                        "Every running TIA Portal instance is used by another client ("
                        + string.Join(", ", list.Select(p => p.ProcessId + ": " + usedByOtherClients[p.ProcessId]))
                        + "), so none is bound automatically. TiaInstance(acquire) starts a free one; TiaInstance(attach) with "
                        + "processId shares one on purpose.");
                }

                list = free;
            }

            (int ProcessId, string Mode) candidate;
            if (list.Count == 1)
            {
                candidate = list[0];
            }
            else
            {
                var withUi = list.Where(p => string.Equals(p.Mode, UserInterfaceMode, StringComparison.OrdinalIgnoreCase)).ToList();
                if (withUi.Count != 1)
                {
                    return No(
                        list.Count + " TIA Portal processes are running ("
                        + string.Join(", ", list.Select(p => p.ProcessId + " " + p.Mode))
                        + "); choose one with TiaInstance(attach) and processId.");
                }

                candidate = withUi[0];
            }

            if (cooldownProcessId.HasValue && cooldownProcessId.Value == candidate.ProcessId)
            {
                return No("Auto-attach to process " + candidate.ProcessId + " failed recently; attach with TiaInstance(attach).");
            }

            return new Decision { Attach = true, ProcessId = candidate.ProcessId, Mode = candidate.Mode };
        }

        private static Decision No(string reason)
        {
            return new Decision { Attach = false, Reason = reason };
        }
    }
}
