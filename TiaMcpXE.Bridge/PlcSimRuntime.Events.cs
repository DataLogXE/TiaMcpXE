// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// PlcSimRuntime partial: I/O events of the simulated CPU — hardware (process) interrupts, diagnostic interrupts,
    /// pulling and plugging modules, rack or station failure — and the LEDs of the CPU.
    /// </summary>
    public sealed partial class PlcSimRuntime
    {
        /// <summary>Last LED modes per instance ID, from OnLedChanged (the API has no getter for LEDs).</summary>
        private readonly Dictionary<int, Dictionary<string, (string Mode, DateTime Time)>> _leds = new Dictionary<int, Dictionary<string, (string, DateTime)>>();

        private readonly Dictionary<int, Delegate> _ledHandlers = new Dictionary<int, Delegate>();

        private object ConfiguredEvents(object instance)
        {
            var events = (Array)Call(instance, _instance, "GetConfiguredProcessEvents") ?? Array.Empty<object>();
            var items = events.Cast<object>().Select(Fields).ToArray();
            return new
            {
                name = Get(instance, "Name"),
                count = items.Length,
                items,
                hint = items.Length == 0 ? "The downloaded hardware configuration enables no hardware interrupt; enable one on a module channel in TIA Portal and download again." : null
            };
        }

        private static ushort HardwareId(int? value)
        {
            if (!value.HasValue || value < 1 || value > ushort.MaxValue)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "hardwareId is required: the hardware identifier of the module (1 to 65535).",
                    "TiaPlcSim(eventList) lists the modules with configured hardware interrupts; TiaDeviceItem shows the hardware identifiers.");
            }

            return (ushort)value.Value;
        }

        private static ushort Channel(int? value)
        {
            var channel = value ?? 0;
            if (channel < 0 || channel > ushort.MaxValue)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "channel must be 0 to 65535.");
            }

            return (ushort)channel;
        }

        /// <summary>Methods with an out sequence number: invokes them and returns it.</summary>
        private ushort CallWithSequence(object instance, string method, params object[] arguments)
        {
            var info = _instance.GetMethods().FirstOrDefault(m => m.Name == method && m.GetParameters().Length == arguments.Length + 1)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "IInstance." + method + " is not available in " + _apiPath + ".");
            var all = arguments.Concat(new object[] { (ushort)0 }).ToArray();
            ForModule(instance, (ushort)arguments[0], () => info.Invoke(instance, all));
            return Convert.ToUInt16(all[all.Length - 1], CultureInfo.InvariantCulture);
        }

        /// <summary>Runs an event call; DoesNotExist names the hardware identifier instead of the tag hint.</summary>
        private void ForModule(object instance, ushort hardwareId, Action call)
        {
            try
            {
                call();
            }
            catch (TargetInvocationException ex) when (IsRuntimeError(ex.InnerException) && RuntimeCode(ex.InnerException) == "WrongModuleType")
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "The module with hardware identifier " + hardwareId + " of '" + Get(instance, "Name") + "' does not support this event (WrongModuleType).",
                    "stationFault needs the hardware identifier of a distributed I/O station (the station itself, the entry without path in TiaDeviceItem(hwIdentifierList) of the ET 200, not its interface module); processEvent a channel with a hardware interrupt (eventList).",
                    ex.InnerException);
            }
            catch (TargetInvocationException ex) when (IsRuntimeError(ex.InnerException) && RuntimeCode(ex.InnerException) == "DoesNotExist")
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "'" + Get(instance, "Name") + "' has no module or station with hardware identifier " + hardwareId + " (or none that supports this event).",
                    "Download the hardware configuration; TiaPlcSim(eventList) lists hardware interrupts, TiaDeviceItem the hardware identifiers.",
                    ex.InnerException);
            }
        }

        private object ProcessEvent(object instance, int? hardwareId, int? channel, string type)
        {
            var kind = ParseEnum("EProcessEventType", string.IsNullOrWhiteSpace(type) ? "RisingEdge" : type, "type");
            var sequence = CallWithSequence(instance, "ProcessEvent", HardwareId(hardwareId), Channel(channel), kind);
            return new { name = Get(instance, "Name"), hardwareId, channel = Channel(channel), type = kind.ToString(), sequenceNumber = sequence };
        }

        private object DiagnosticEvent(object instance, int? hardwareId, int? channel, int? errorType, string severity, bool going)
        {
            var code = errorType ?? 0;
            if (code < 1 || code > ushort.MaxValue)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "errorType is required: the channel error type, e.g. 1 short circuit, 6 wire break, 7 upper limit exceeded, 8 lower limit exceeded, 9 error.",
                    "The channel error types are listed in the PROFINET / S7-1500 diagnostics manuals.");
            }

            var description = Activator.CreateInstance(ApiType("SDiagExtChannelDescription"));
            var type = description.GetType();
            type.GetField("ChannelNumber").SetValue(description, Channel(channel));
            type.GetField("ErrorType").SetValue(description, (ushort)code);
            type.GetField("ExtErrorType").SetValue(description, (ushort)0);
            type.GetField("Severity").SetValue(description, ParseEnum("EDiagSeverity", string.IsNullOrWhiteSpace(severity) ? "Failure" : severity, "severity"));
            type.GetField("Direction").SetValue(description, ParseEnum("EDiagProperty", going ? "Disappear" : "Appear", "going"));
            var array = Array.CreateInstance(type, 1);
            array.SetValue(description, 0);
            var sequence = CallWithSequence(instance, "AlarmNotification", HardwareId(hardwareId), (ushort)0, (ushort)1, array);
            return new
            {
                name = Get(instance, "Name"),
                hardwareId,
                channel = Channel(channel),
                errorType = code,
                severity = type.GetField("Severity").GetValue(description).ToString(),
                direction = going ? "going (Disappear)" : "coming (Appear)",
                sequenceNumber = sequence
            };
        }

        private object PullOrPlug(object instance, int? hardwareId, string action)
        {
            var name = (action ?? string.Empty).Trim().ToLowerInvariant();
            var kind = name == "pull" ? "Pull" : name == "plug" ? "Plug" : name == "plugerrorremains" ? "PlugErrorRemains" : name == "plugwrongmodule" ? "PlugWrongModule" : null;
            if (kind == null)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "action must be pull, plug, plugErrorRemains or plugWrongModule.");
            }

            var sequence = CallWithSequence(instance, "PullOrPlugEvent", HardwareId(hardwareId), ParseEnum("EPullOrPlugEventType", kind, "action"));
            return new { name = Get(instance, "Name"), hardwareId, action = kind, sequenceNumber = sequence };
        }

        private object StationFault(object instance, int? hardwareId, bool returned)
        {
            ForModule(instance, HardwareId(hardwareId), () => Call(instance, _instance, "RackOrStationFaultEvent", HardwareId(hardwareId), ParseEnum("ERackOrStationFaultType", returned ? "Return" : "Fault", "returned")));
            return new { name = Get(instance, "Name"), hardwareId, @event = returned ? "Return" : "Fault" };
        }

        // ---- LEDs ----

        /// <summary>
        /// The LED modes seen since the first call for this instance (the API only reports changes), plus the RUN and STOP
        /// LEDs derived from the operating state while no change was seen.
        /// </summary>
        private object Leds(object instance)
        {
            var id = Convert.ToInt32(Get(instance, "ID"), CultureInfo.InvariantCulture);
            var first = !_ledHandlers.ContainsKey(id);
            if (first)
            {
                Subscribe(instance, id);
            }

            Dictionary<string, (string Mode, DateTime Time)> seen;
            lock (_leds)
            {
                seen = _leds.TryGetValue(id, out var list) ? new Dictionary<string, (string, DateTime)>(list) : new Dictionary<string, (string, DateTime)>();
            }

            var state = Get(instance, "OperatingState")?.ToString();
            var leds = Enum.GetNames(ApiType("ELEDType")).Select(led =>
            {
                var derived = led == "Run" ? (state == "Run" || state == "Freeze" ? "On" : state == "Startup" ? "FlashSlow" : "Off")
                    : led == "Stop" ? (state == "Stop" ? "On" : "Off")
                    : null;

                // The runtime reports the flashing during a start-up or download but not always the steady LED after it, so
                // RUN and STOP follow the operating state while it is steady.
                var steady = state == "Run" || state == "Stop" || state == "Freeze";
                if (seen.TryGetValue(led, out var item) && !(derived != null && steady))
                {
                    return new { led, mode = item.Mode, source = "event", time = (string)item.Time.ToString("o", CultureInfo.InvariantCulture) };
                }

                return new { led, mode = derived, source = derived == null ? "unknown" : "operatingState", time = (string)null };
            }).ToArray();
            return new
            {
                name = Get(instance, "Name"),
                operatingState = state,
                leds,
                note = first ? "LED changes are tracked from now on; the API reports changes only." : null
            };
        }

        private void Subscribe(object instance, int id)
        {
            var eventInfo = _instance.GetEvent("OnLedChanged");
            if (eventInfo == null)
            {
                _ledHandlers[id] = null;
                return;
            }

            var invoke = eventInfo.EventHandlerType.GetMethod("Invoke");
            var parameters = invoke.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
            var target = Expression.Constant(this);
            var body = Expression.Call(
                target,
                typeof(PlcSimRuntime).GetMethod(nameof(OnLedChanged), BindingFlags.NonPublic | BindingFlags.Instance),
                Expression.Constant(id),
                Expression.Convert(parameters[3], typeof(object)),
                Expression.Convert(parameters[4], typeof(object)),
                Expression.Convert(parameters[2], typeof(object)));
            var handler = Expression.Lambda(eventInfo.EventHandlerType, body, parameters).Compile();
            eventInfo.AddEventHandler(instance, handler);
            Call(instance, _instance, "RegisterOnLedChangedEvent");
            _ledHandlers[id] = handler;
        }

        private void OnLedChanged(int id, object led, object mode, object time)
        {
            lock (_leds)
            {
                if (!_leds.TryGetValue(id, out var list))
                {
                    _leds[id] = list = new Dictionary<string, (string, DateTime)>(StringComparer.Ordinal);
                }

                list[Convert.ToString(led, CultureInfo.InvariantCulture)] = (Convert.ToString(mode, CultureInfo.InvariantCulture), time is DateTime t ? t : DateTime.UtcNow);
            }
        }
    }
}
