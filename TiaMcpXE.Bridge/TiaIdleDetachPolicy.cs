// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Decides when an attached TIA session is released after MCP inactivity: only sessions attached to a foreign
    /// TIA Portal process (never one started by the bridge, whose disposal would close TIA), only while no Openness
    /// work runs or waits, and only after <c>TIA_MCP_IDLE_DETACH_SECONDS</c> (default 600, 0 disables) without MCP calls.
    /// 600 s: an agent that writes a long source between two calls keeps its session; every re-attach can raise the
    /// "Openness access" dialog, which blocks the call until someone answers it (test run 2).
    /// </summary>
    public static class TiaIdleDetachPolicy
    {
        public const string EnvironmentVariable = "TIA_MCP_IDLE_DETACH_SECONDS";

        public static readonly TimeSpan DefaultDelay = TimeSpan.FromMinutes(10);

        private static readonly TimeSpan MinDelay = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan MaxDelay = TimeSpan.FromHours(24);

        /// <summary>Idle delay from the environment value; null disables idle detach.</summary>
        public static TimeSpan? ParseDelay(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return DefaultDelay;
            }

            var text = raw.Trim();
            if (string.Equals(text, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                || double.IsNaN(seconds)
                || double.IsInfinity(seconds))
            {
                return DefaultDelay;
            }

            if (seconds <= 0)
            {
                return null;
            }

            var delay = TimeSpan.FromSeconds(Math.Min(seconds, MaxDelay.TotalSeconds));
            return delay < MinDelay ? MinDelay : delay;
        }

        public static bool IsDue(
            TimeSpan? delay,
            bool sessionAttached,
            bool ownedByBridge,
            bool staIdle,
            DateTime lastActivityUtc,
            DateTime nowUtc)
        {
            return delay.HasValue
                && sessionAttached
                && !ownedByBridge
                && staIdle
                && nowUtc - lastActivityUtc >= delay.Value;
        }
    }
}
