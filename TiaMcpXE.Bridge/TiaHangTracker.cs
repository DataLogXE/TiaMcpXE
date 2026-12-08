// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Turns periodic responsiveness probes of the TIA Portal main window into hang start/end transitions
    /// (no Win32 or Openness access; see <see cref="TiaHangWatchdog"/>).
    /// </summary>
    public sealed class TiaHangTracker
    {
        /// <summary>
        /// How long the main window must stay hung before a hang counts (60 s). Long Openness calls such as
        /// compiles keep the window busy for a few seconds without TIA being stuck.
        /// </summary>
        public static readonly TimeSpan DefaultMinimumHangDuration = TimeSpan.FromSeconds(60);

        private readonly TimeSpan _minimumHangDuration;
        private DateTime? _firstHungProbeUtc;

        public TiaHangTracker()
            : this(DefaultMinimumHangDuration)
        {
        }

        public TiaHangTracker(TimeSpan minimumHangDuration)
        {
            _minimumHangDuration = minimumHangDuration;
        }

        public enum Transition
        {
            None,
            HangStarted,
            HangEnded
        }

        /// <summary>Process the last probe referred to, or null when no TIA process is watched.</summary>
        public int? ProcessId { get; private set; }

        /// <summary>First probe that reported the window as hung, or null while responsive.</summary>
        public DateTime? HungSinceUtc { get; private set; }

        public int HangCount { get; private set; }

        public DateTime? LastHangEndedUtc { get; private set; }

        public TimeSpan? LastHangDuration { get; private set; }

        /// <summary>
        /// Records one probe. <paramref name="hung"/> is true for a hung main window, false when it responds, and null
        /// when unknown (no process or no main window); unknown or a different process ends a running hang.
        /// </summary>
        public Transition Observe(int? processId, bool? hung, DateTime nowUtc)
        {
            if (processId != ProcessId)
            {
                _firstHungProbeUtc = null;
                var ended = HungSinceUtc.HasValue ? End(nowUtc) : Transition.None;
                ProcessId = processId;
                if (ended != Transition.None || !processId.HasValue)
                {
                    return ended;
                }
            }

            if (hung == true)
            {
                if (HungSinceUtc.HasValue)
                {
                    return Transition.None;
                }

                _firstHungProbeUtc = _firstHungProbeUtc ?? nowUtc;
                if (nowUtc - _firstHungProbeUtc.Value < _minimumHangDuration)
                {
                    return Transition.None;
                }

                HungSinceUtc = _firstHungProbeUtc;
                HangCount++;
                return Transition.HangStarted;
            }

            _firstHungProbeUtc = null;
            return HungSinceUtc.HasValue ? End(nowUtc) : Transition.None;
        }

        private Transition End(DateTime nowUtc)
        {
            LastHangDuration = nowUtc - HungSinceUtc.Value;
            LastHangEndedUtc = nowUtc;
            HungSinceUtc = null;
            return Transition.HangEnded;
        }
    }
}
