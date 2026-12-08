// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.UI
{
    /// <summary>
    /// One tab of the activity log: all entries (<see cref="ProcessId"/> null) or the entries of one TIA instance. The tab
    /// header shows a status dot (<see cref="State"/>, mapped to a theme brush in XAML), the label and the entry count; the
    /// count properties carry the names the filter segments bind to, so the selected tab is the toolbar's data context.
    /// </summary>
    internal sealed class ActivityInstanceTab : INotifyPropertyChanged
    {
        /// <summary>State of a tab whose TIA session no longer exists (its entries stay until the list is cleared).</summary>
        public const string EndedState = "ended";

        public ActivityInstanceTab(int? processId)
        {
            ProcessId = processId;
            Header = processId.HasValue ? "PID " + processId.Value : "All";
            State = "notAttached";
            ToolTipText = string.Empty;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>TIA Portal process of the tab; null for the "All" tab.</summary>
        public int? ProcessId { get; }

        public string Header { get; private set; }

        /// <summary>notAttached, starting, idle, busy, released, notResponding or <see cref="EndedState"/>.</summary>
        public string State { get; private set; }

        public string ToolTipText { get; private set; }

        /// <summary>True when the session ended; the tab header then shows a close button.</summary>
        public bool IsEnded => State == EndedState;

        /// <summary>When the session was seen as ended (UTC); restarts when the tab is reopened from the ended menu.</summary>
        public DateTime? EndedAtUtc { get; set; }

        /// <summary>The user closed the ended tab: it moves into the ended menu at once instead of after the grace period.</summary>
        public bool IsDismissed { get; set; }

        public string AutomationName => Header + ", " + StateText + ", " + TotalCount + " entries";

        public string StateText
        {
            get
            {
                switch (State)
                {
                    case "idle":
                        return "idle";
                    case "busy":
                        return "busy";
                    case "released":
                        return "released after idle";
                    case "notResponding":
                        return "not responding";
                    case "starting":
                        return "starting";
                    case EndedState:
                        return "session ended";
                    default:
                        return "not attached";
                }
            }
        }

        public int TotalCount { get; private set; }

        public int CallCount { get; private set; }

        public int ProblemCount { get; private set; }

        public int SystemCount { get; private set; }

        public int RunningCount { get; private set; }

        /// <summary>Updates label, state and tooltip; raises PropertyChanged only when something changed.</summary>
        public void SetStatus(string header, string state, string toolTip)
        {
            if (header == Header && state == State && toolTip == ToolTipText)
            {
                return;
            }

            Header = header;
            State = state;
            ToolTipText = toolTip;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        public void SetCounts(McpActivityCounts counts)
        {
            if (counts.Total == TotalCount
                && counts.Calls == CallCount
                && counts.Problems == ProblemCount
                && counts.System == SystemCount
                && counts.Running == RunningCount)
            {
                return;
            }

            TotalCount = counts.Total;
            CallCount = counts.Calls;
            ProblemCount = counts.Problems;
            SystemCount = counts.System;
            RunningCount = counts.Running;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }
}
