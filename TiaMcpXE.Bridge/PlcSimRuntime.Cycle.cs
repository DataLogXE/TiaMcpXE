// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// PlcSimRuntime partial: cycle control (operating mode single step or time-span synchronized, RunToNextSyncPoint,
    /// StartProcessing) and the virtual system time of an instance.
    /// </summary>
    public sealed partial class PlcSimRuntime
    {
        internal const int MaxSteps = 10000;

        /// <summary>Instance IDs whose OnSyncPointReached event is registered (needed for WaitForOnSyncPointReachedEvent).</summary>
        private readonly HashSet<int> _syncRegistered = new HashSet<int>();

        /// <summary>Short names of the operating modes; the API enum names are accepted as well.</summary>
        internal static string OperatingModeName(string mode)
        {
            switch ((mode ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "default":
                case "free":
                case "freerunning":
                    return "Default";
                case "singlestep":
                case "step":
                case "cycle":
                    return "SingleStep_C";
                case "timespan":
                case "timespansynchronized":
                    return "TimespanSynchronized_C";
                default:
                    return mode?.Trim();
            }
        }

        private object CycleMode(object instance, string mode, string minimalCycleTimeMs, string sendSyncEvents, string cycleTimeMonitoring, string maxCycleTimeMs, string strictMotionTiming)
        {
            var changed = new List<string>();
            SetCycleTimeMonitoring(instance, cycleTimeMonitoring, maxCycleTimeMs, changed);
            if (!string.IsNullOrWhiteSpace(strictMotionTiming))
            {
                if (!IsState(instance, "Off"))
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "strictMotionTiming can be changed only while '" + Get(instance, "Name") + "' is off.", "TiaPlcSim(powerOff), change it, then TiaPlcSim(powerOn).");
                }

                Set(instance, "StrictMotionTiming", ParseBool(strictMotionTiming, "strictMotionTiming"));
                changed.Add("strictMotionTiming");
            }

            if (!string.IsNullOrWhiteSpace(mode))
            {
                var value = ParseEnum("EOperatingMode", OperatingModeName(mode), "mode");
                Set(instance, "OperatingMode", value);
                changed.Add("mode");
            }

            if (!string.IsNullOrWhiteSpace(minimalCycleTimeMs))
            {
                if (!double.TryParse(minimalCycleTimeMs, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || ms < 0 || ms > 6000)
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "minimalCycleTimeMs must be 0 (CPU setting) to 6000.");
                }

                Set(instance, "OverwrittenMinimalCycleTime_ns", (long)Math.Round(ms * 1000000));
                changed.Add("minimalCycleTimeMs");
            }

            if (!string.IsNullOrWhiteSpace(sendSyncEvents))
            {
                Set(instance, "IsSendSyncEventInDefaultModeEnabled", ParseBool(sendSyncEvents, "sendSyncEvents"));
                changed.Add("sendSyncEvents");
            }

            return new { name = Get(instance, "Name"), changed = changed.ToArray(), cycle = CycleState(instance) };
        }

        private object CycleState(object instance)
        {
            var minimal = Optional(instance, "OverwrittenMinimalCycleTime_ns");
            return new
            {
                mode = Get(instance, "OperatingMode")?.ToString(),
                operatingState = Get(instance, "OperatingState")?.ToString(),
                minimalCycleTimeMs = minimal == null ? (double?)null : Convert.ToInt64(minimal, CultureInfo.InvariantCulture) / 1000000.0,
                sendSyncEvents = Optional(instance, "IsSendSyncEventInDefaultModeEnabled"),
                cycleTimeMonitoring = CycleTimeMonitoring(instance),
                strictMotionTiming = Optional(instance, "StrictMotionTiming"),
                systemTime = SystemTimeText(instance)
            };
        }

        private string SystemTimeText(object instance)
        {
            var time = Optional(instance, "SystemTime");
            return time is DateTime value ? value.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture) : null;
        }

        /// <summary>
        /// Runs cycles: in single step mode RunToNextSyncPoint per cycle, in time-span mode StartProcessing(timeMs); waits for
        /// each sync point. Returns the cycles done and the last sync point.
        /// </summary>
        private object Step(object instance, int? cycles, string timeMs, uint waitMs)
        {
            var mode = Get(instance, "OperatingMode")?.ToString() ?? string.Empty;
            var state = Get(instance, "OperatingState")?.ToString();
            if (mode == "Default")
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "'" + Get(instance, "Name") + "' runs freely (mode Default); step needs single step or time-span mode.",
                    "TiaPlcSim(cycleMode) with mode singleStep (one cycle per step) or timespan (cycles within timeMs).");
            }

            // In single step and time-span mode a CPU in RUN waits at its sync point in the state Freeze.
            if (state != "Run" && state != "Freeze")
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "'" + Get(instance, "Name") + "' is " + state + "; step needs RUN.", "TiaPlcSim(run) first.");
            }

            var count = cycles ?? 1;
            if (count < 1 || count > MaxSteps)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "cycles must be 1 to " + MaxSteps + ".");
            }

            long spanNs = 0;
            var timespan = mode.StartsWith("Timespan", StringComparison.Ordinal);
            if (timespan)
            {
                if (!double.TryParse(timeMs, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || ms <= 0 || ms > 3600000)
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Time-span mode needs timeMs above 0 (virtual milliseconds to run per step).");
                }

                spanNs = (long)Math.Round(ms * 1000000);
            }

            var id = Convert.ToInt32(Get(instance, "ID"), CultureInfo.InvariantCulture);
            if (_syncRegistered.Add(id))
            {
                Call(instance, _instance, "RegisterOnSyncPointReachedEvent");
            }

            var clock = Stopwatch.StartNew();
            object last = null;
            var done = 0;
            for (; done < count; done++)
            {
                if (timespan)
                {
                    Call(instance, _instance, "StartProcessing", spanNs);
                }
                else
                {
                    Call(instance, _instance, "RunToNextSyncPoint");
                }

                last = Call(instance, _instance, "WaitForOnSyncPointReachedEvent", waitMs);
                if (last == null || !SyncReached(last))
                {
                    throw new TiaMcpException(
                        McpErrorCodes.Timeout,
                        "No sync point of '" + Get(instance, "Name") + "' within " + waitMs + " ms after " + done + " step(s).",
                        "Check that the CPU is in RUN; a longer cycle needs timeoutMs.");
                }
            }

            return new
            {
                name = Get(instance, "Name"),
                steps = done,
                mode,
                elapsedMs = Math.Round(clock.Elapsed.TotalMilliseconds, 1),
                lastSyncPoint = Fields(last),
                systemTime = SystemTimeText(instance)
            };
        }

        /// <summary>A WaitForOnSyncPointReachedEvent result counts when its error code is OK (or it has none).</summary>
        private static bool SyncReached(object result)
        {
            var field = result.GetType().GetField("Result") ?? result.GetType().GetField("ErrorCode");
            var code = field?.GetValue(result)?.ToString();
            return code == null || code == "OK";
        }

        /// <summary>The public fields of an API struct as name and value (enums and DateTime as text).</summary>
        internal static Dictionary<string, object> Fields(object value)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (value == null)
            {
                return result;
            }

            foreach (var field in value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var item = field.GetValue(value);
                result[char.ToLowerInvariant(field.Name[0]) + field.Name.Substring(1)] = item is Enum || item is DateTime
                    ? Convert.ToString(item, CultureInfo.InvariantCulture)
                    : item is Array array ? array.Cast<object>().Select(Convert.ToString).ToArray()
                    : item;
            }

            return result;
        }

        private object TimeSet(object instance, string time)
        {
            if (!DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "time must be an ISO date and time such as 2026-12-24T08:00:00 (UTC).");
            }

            var before = SystemTimeText(instance);
            Set(instance, "SystemTime", DateTime.SpecifyKind(value, DateTimeKind.Utc));
            return new { name = Get(instance, "Name"), previous = before, systemTime = SystemTimeText(instance) };
        }
    }
}
