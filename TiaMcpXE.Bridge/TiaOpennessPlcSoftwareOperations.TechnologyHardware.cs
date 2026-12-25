// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Hardware connection of technology objects (Openness V21 "Connecting drives", "Connecting encoders", "Connecting
    /// telegram 750", "Connecting output cams and cam tracks to hardware", "Connecting measuring inputs to hardware"):
    /// GetService&lt;AxisHardwareConnectionProvider&gt; (ActorInterface, SensorInterface[0..3], TorqueInterface),
    /// EncoderHardwareConnectionProvider (SensorInterface), OutputCamHardwareConnectionProvider and
    /// MeasuringInputHardwareConnectionProvider, each with Connect overloads and Disconnect.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private const string MotionNamespace = "Siemens.Engineering.SW.TechnologicalObjects.Motion.";

        /// <summary>Read-only connection attributes documented for the hardware connection interfaces.</summary>
        private static readonly string[] HardwareConnectionAttributes =
        {
            "IsConnected", "InputOutputModule", "InputModule", "OutputModule", "InputAddress", "OutputAddress", "ConnectOption",
            "Channel", "ChannelIndex", "PathToDBMember", "OutputTag", "SensorIndexInActorTelegram"
        };

        /// <summary>Arguments of TiaPlcSoftware(hardwareConnect, technologyObject).</summary>
        public sealed class TechnologyHardwareTarget
        {
            public string TargetDevice;
            public string DeviceItem;
            public string InputDeviceItem;
            public string OutputDeviceItem;
            public int? ChannelIndex;
            public int? InputAddress;
            public int? OutputAddress;
            public int? Address;
            public string DbMember;
            public string PlcTag;
            public string ConnectOption;
        }

        /// <summary>Every hardware connection interface the technology object offers, with its connection state.</summary>
        public static object GetTechnologyObjectHardwareConnections(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath)
        {
            var method = TechnologyObjectKind.BridgeMethodPrefix + ".hardware_connection.get";
            var to = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TechnologyObjectKind, name, groupPath, method, out var deviceName, out _);
            var interfaces = EnumerateHardwareInterfaces(to)
                .Select(i => (object)DescribeHardwareInterface(i.Key, i.Value))
                .ToList();
            return new
            {
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(to, "Name"),
                count = interfaces.Count,
                interfaces,
                hint = interfaces.Count == 0
                    ? "This technology object offers no hardware connection service; S7-1200 axes are connected through parameters "
                        + "(Actor.Type, _Actor.Interface.PTO / ProfiDriveIn) with TiaPlcSoftware(parameterSet)."
                    : null
            };
        }

        /// <summary>Connects one interface of a technology object to a module, channel, address, DB member or PLC tag.</summary>
        public static object ConnectTechnologyObjectHardware(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string name,
            string groupPath,
            string interfaceName,
            TechnologyHardwareTarget target)
        {
            var method = TechnologyObjectKind.BridgeMethodPrefix + ".hardware_connection.connect";
            var to = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TechnologyObjectKind, name, groupPath, method, out var deviceName, out _);
            var selected = SelectHardwareInterface(to, interfaceName);
            var plcDevice = string.IsNullOrWhiteSpace(target.TargetDevice) ? deviceName : target.TargetDevice.Trim();
            var connectOption = ResolveConnectOption(selected.Value, target.ConnectOption);
            string usedOverload;
            object[] arguments;

            if (!string.IsNullOrWhiteSpace(target.DbMember))
            {
                usedOverload = "Connect(string pathToDBMember)";
                arguments = new object[] { target.DbMember.Trim() };
            }
            else if (!string.IsNullOrWhiteSpace(target.PlcTag))
            {
                var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out _);
                usedOverload = "Connect(PlcTag)";
                arguments = new[] { FindPlcTagByName(sw, target.PlcTag.Trim()) };
            }
            else if (target.InputAddress.HasValue || target.OutputAddress.HasValue)
            {
                usedOverload = "Connect(int addressIn, int addressOut, ConnectOption)";
                arguments = new[] { (object)(target.InputAddress ?? 0), target.OutputAddress ?? 0, connectOption };
            }
            else if (target.Address.HasValue)
            {
                usedOverload = "Connect(int address)";
                arguments = new object[] { target.Address.Value };
            }
            else if (!string.IsNullOrWhiteSpace(target.InputDeviceItem) || !string.IsNullOrWhiteSpace(target.OutputDeviceItem))
            {
                var input = FindDeviceItemOrThrow(tiaPortalInstance, tiaPortalType, projectKey, plcDevice, target.InputDeviceItem, "inputDeviceItem");
                var output = FindDeviceItemOrThrow(tiaPortalInstance, tiaPortalType, projectKey, plcDevice, target.OutputDeviceItem, "outputDeviceItem");
                usedOverload = "Connect(DeviceItem moduleIn, DeviceItem moduleOut, ConnectOption)";
                arguments = new[] { input, output, connectOption };
            }
            else if (!string.IsNullOrWhiteSpace(target.DeviceItem))
            {
                var module = FindDeviceItemOrThrow(tiaPortalInstance, tiaPortalType, projectKey, plcDevice, target.DeviceItem, "deviceItem");
                if (target.ChannelIndex.HasValue)
                {
                    // Connect(DeviceItem moduleIn, int channelIndex) is the documented overload where offered (measuring inputs:
                    // ChannelIndex is the "Index of connected channel with respect to InputModule"). Otherwise the HW.Channel is
                    // chosen by IoType and Number, not by its position in DeviceItem.Channels (which mixes inputs and outputs).
                    if (HasConnectOverload(selected.Value, module, target.ChannelIndex.Value))
                    {
                        usedOverload = "Connect(DeviceItem moduleIn, int channelIndex)";
                        arguments = new object[] { module, target.ChannelIndex.Value };
                    }
                    else
                    {
                        var channels = (TryGetProperty(module, "Channels") as IEnumerable ?? new object[0]).Cast<object>();
                        var ioType = string.Equals(selected.Key, "outputCam", StringComparison.Ordinal) ? "Output"
                            : string.Equals(selected.Key, "measuringInput", StringComparison.Ordinal) ? "Input"
                            : null;
                        usedOverload = "Connect(Channel)";
                        arguments = new[] { SelectChannel(channels, target.ChannelIndex.Value, ioType) };
                    }
                }
                else
                {
                    usedOverload = "Connect(DeviceItem moduleInOut)";
                    arguments = new[] { module };
                }
            }
            else
            {
                throw new ArgumentException(
                    "Pass a hardware target: deviceItem (+ optional channelIndex), inputDeviceItem + outputDeviceItem, inputAddress + "
                    + "outputAddress (bit addresses), address, dbMember or plcTag.");
            }

            try
            {
                InvokeConnect(selected.Value, arguments, usedOverload);
            }
            catch (Exception ex) when (!string.IsNullOrWhiteSpace(target.PlcTag) && string.Equals(selected.Key, "actor", StringComparison.OrdinalIgnoreCase)
                && !(ex is OutOfMemoryException))
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, TiaOpennessPlcSoftwareOperations.DescribeError(ex),
                    "A PLC tag drives an analog drive only: set the parameter Actor.Type to 0 (analog) with TiaPlcSoftware(parameterSet) first; "
                    + "the default 1 is PROFIdrive, which needs a telegram (deviceItem).");
            }

            return new
            {
                connected = true,
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(to, "Name"),
                @interface = selected.Key,
                overload = usedOverload,
                state = DescribeHardwareInterface(selected.Key, selected.Value)
            };
        }

        public static object DisconnectTechnologyObjectHardware(
            object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string groupPath, string interfaceName)
        {
            var method = TechnologyObjectKind.BridgeMethodPrefix + ".hardware_connection.disconnect";
            var to = ResolveKindItem(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, TechnologyObjectKind, name, groupPath, method, out var deviceName, out _);
            var selected = SelectHardwareInterface(to, interfaceName);
            InvokeMethodNamed(selected.Value, "Disconnect", new object[0]);
            return new
            {
                disconnected = true,
                device = deviceName,
                name = TiaOpennessProjectOperations.GetStringProperty(to, "Name"),
                @interface = selected.Key,
                state = DescribeHardwareInterface(selected.Key, selected.Value)
            };
        }

        /// <summary>Interface name → connection object (actor, sensor0..3, torque, encoder, outputCam, measuringInput).</summary>
        private static IEnumerable<KeyValuePair<string, object>> EnumerateHardwareInterfaces(object to)
        {
            var axis = GetMotionService(to, "AxisHardwareConnectionProvider");
            if (axis != null)
            {
                var actor = TryGetProperty(axis, "ActorInterface");
                if (actor != null)
                {
                    yield return new KeyValuePair<string, object>("actor", actor);
                }

                var sensors = TryGetProperty(axis, "SensorInterface");
                var index = 0;
                var sensorList = sensors is IEnumerable list
                    ? list.Cast<object>()
                    : sensors == null ? Enumerable.Empty<object>() : new[] { sensors };
                foreach (var sensor in sensorList)
                {
                    if (sensor != null)
                    {
                        yield return new KeyValuePair<string, object>("sensor" + index, sensor);
                    }

                    index++;
                }

                var torque = TryGetProperty(axis, "TorqueInterface");
                if (torque != null)
                {
                    yield return new KeyValuePair<string, object>("torque", torque);
                }
            }

            var encoder = GetMotionService(to, "EncoderHardwareConnectionProvider");
            var encoderSensor = encoder == null ? null : TryGetProperty(encoder, "SensorInterface");
            if (encoderSensor != null)
            {
                yield return new KeyValuePair<string, object>("encoder", encoderSensor);
            }

            var cam = GetMotionService(to, "OutputCamHardwareConnectionProvider");
            if (cam != null)
            {
                yield return new KeyValuePair<string, object>("outputCam", cam);
            }

            var measuring = GetMotionService(to, "MeasuringInputHardwareConnectionProvider");
            if (measuring != null)
            {
                yield return new KeyValuePair<string, object>("measuringInput", measuring);
            }
        }

        private static KeyValuePair<string, object> SelectHardwareInterface(object to, string interfaceName)
        {
            var available = EnumerateHardwareInterfaces(to).ToList();
            if (available.Count == 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    TiaOpennessProjectOperations.GetStringProperty(to, "Name") + " offers no hardware connection service.",
                    "S7-1200 axes connect through parameters (Actor.Type, _Actor.Interface.PTO, _Actor.Interface.ProfiDriveIn) with TiaPlcSoftware(parameterSet).");
            }

            var wanted = string.IsNullOrWhiteSpace(interfaceName) ? null : interfaceName.Trim();
            if (wanted == null)
            {
                return available[0];
            }

            if (string.Equals(wanted, "sensor", StringComparison.OrdinalIgnoreCase))
            {
                wanted = "sensor0";
            }

            var match = available.FirstOrDefault(i => string.Equals(i.Key, wanted, StringComparison.OrdinalIgnoreCase));
            if (match.Value == null)
            {
                throw new ArgumentException(
                    "interface '" + wanted + "' is not offered by this technology object. Available: " + string.Join(", ", available.Select(i => i.Key)) + ".");
            }

            return match;
        }

        private static Dictionary<string, object> DescribeHardwareInterface(string name, object connection)
        {
            var described = new Dictionary<string, object>(StringComparer.Ordinal) { ["interface"] = name };
            foreach (var attribute in HardwareConnectionAttributes)
            {
                var property = connection.GetType().GetProperty(attribute, BindingFlags.Instance | BindingFlags.Public);
                if (property == null)
                {
                    continue;
                }

                object value;
                try
                {
                    value = property.GetValue(connection, null);
                }
                catch (TargetInvocationException)
                {
                    // Openness throws for attributes that do not apply to the current kind of connection.
                    continue;
                }

                if (value == null)
                {
                    continue;
                }

                // Channels have no Name; describe them by their type and number.
                if (attribute == "Channel")
                {
                    value = TryGetProperty(value, "Type") + " " + TryGetProperty(value, "Number");
                }

                described[char.ToLowerInvariant(attribute[0]) + attribute.Substring(1)] = ToJsonFriendly(value);
            }

            return described;
        }

        private static object GetMotionService(object to, string serviceName)
        {
            var type = to.GetType().Assembly.GetType(MotionNamespace + serviceName, false)
                ?? AppDomain.CurrentDomain.GetAssemblies()
                    .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    .Select(a => a.GetType(MotionNamespace + serviceName, false))
                    .FirstOrDefault(t => t != null);
            return type == null ? null : TiaOpennessDeviceOperations.InvokeGetServiceAny(to, type);
        }

        private static object ResolveConnectOption(object connection, string value)
        {
            var optionType = connection.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == "Connect")
                .SelectMany(m => m.GetParameters())
                .Select(p => p.ParameterType)
                .FirstOrDefault(t => t.IsEnum && t.Name == "ConnectOption");
            if (optionType == null)
            {
                return null;
            }

            var text = string.IsNullOrWhiteSpace(value) ? "Default" : value.Trim();
            try
            {
                return Enum.Parse(optionType, text, true);
            }
            catch (ArgumentException)
            {
                throw new ArgumentException("connectOption must be one of: " + string.Join(", ", Enum.GetNames(optionType)) + ".");
            }
        }

        private static bool HasConnectOverload(object connection, object argument)
        {
            return connection.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Any(m => m.Name == "Connect" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(argument));
        }

        /// <summary>Invokes the Connect overload whose parameter types accept <paramref name="arguments"/>.</summary>
        private static void InvokeConnect(object connection, object[] arguments, string overload)
        {
            var method = connection.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == "Connect" && m.GetParameters().Length == arguments.Length)
                .FirstOrDefault(m => m.GetParameters().Select((p, i) => arguments[i] != null && (p.ParameterType.IsInstanceOfType(arguments[i]))).All(ok => ok));
            if (method == null)
            {
                var offered = connection.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Where(m => m.Name == "Connect")
                    .Select(m => "Connect(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name)) + ")");
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    overload + " is not offered by " + connection.GetType().Name + ". Offered: " + string.Join("; ", offered) + ".");
            }

            InvokeUnwrapped(method, connection, arguments);
        }

        private static object FindDeviceItemOrThrow(object tiaPortalInstance, Type tiaPortalType, string projectKey, string device, string path, string key)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("args." + key + " is required with this hardware target.");
            }

            if (!TiaOpennessNetworkOperations.TryFindDeviceItem(tiaPortalInstance, tiaPortalType, projectKey, device, path.Trim(), out var item, out var hint))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "DeviceItem not found on " + device + ": " + path.Trim() + ". " + hint,
                    "Paths as in TiaDevice(getDetails) or TiaDeviceItem(channelList); pass targetDevice when the module sits in another station (e.g. the drive).");
            }

            return item;
        }

        /// <summary>True when the interface offers Connect(DeviceItem, int) for these arguments.</summary>
        private static bool HasConnectOverload(object connection, object module, int channelIndex)
        {
            return connection.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Any(m => m.Name == "Connect"
                    && m.GetParameters().Length == 2
                    && m.GetParameters()[0].ParameterType.IsInstanceOfType(module)
                    && m.GetParameters()[1].ParameterType == typeof(int));
        }

        /// <summary>
        /// The HW.Channel with Number <paramref name="number"/> (and IoType <paramref name="ioType"/> when given: Input for
        /// measuring inputs, Output for output cams). A number shared by channels of different IoType without an ioType
        /// filter is refused rather than guessed.
        /// </summary>
        internal static object SelectChannel(IEnumerable<object> channels, int number, string ioType)
        {
            var all = channels.Where(c => c != null).ToList();
            string Describe(object c) => TryGetProperty(c, "IoType") + " " + TryGetProperty(c, "Number");
            var candidates = all
                .Where(c => ioType == null || string.Equals(TryGetProperty(c, "IoType")?.ToString(), ioType, StringComparison.OrdinalIgnoreCase))
                .Where(c => TryGetProperty(c, "Number") is IConvertible n && Convert.ToInt64(n, System.Globalization.CultureInfo.InvariantCulture) == number)
                .ToList();
            if (candidates.Count == 1)
            {
                return candidates[0];
            }

            var available = all.Count == 0 ? "none" : string.Join(", ", all.Select(Describe));
            if (candidates.Count == 0)
            {
                throw new ArgumentException(
                    "channelIndex " + number + " matches no " + (ioType == null ? string.Empty : ioType.ToLowerInvariant() + " ")
                    + "channel of the module. Channels (IoType Number): " + available + ".");
            }

            throw new ArgumentException(
                "channelIndex " + number + " matches several channels (" + string.Join(", ", candidates.Select(Describe))
                + "); this interface cannot tell which one is meant. Connect by address, dbMember or plcTag instead.");
        }

        private static object FindPlcTagByName(object plcSoftware, string tagName)
        {
            var start = GetProperty(plcSoftware, TagTableKind.RootGroupProperty);
            foreach (var table in CollectObjectRefs(start, string.Empty, TagTableKind, true).Select(r => r.Item))
            {
                var tags = GetProperty(table, "Tags");
                var found = tags == null ? null : InvokeMethod(tags, "Find", new object[] { tagName });
                if (found != null)
                {
                    return found;
                }
            }

            throw new TiaMcpException(McpErrorCodes.NotFound, "PLC tag not found: " + tagName + " (searched all tag tables).");
        }
    }
}
