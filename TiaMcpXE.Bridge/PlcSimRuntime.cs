// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Simulated CPUs of S7-PLCSIM V21 and S7-PLCSIM Advanced (TiaPlcSim). Both run their instances on the same Simulation
    /// Runtime (SimRT, one Runtime Manager per PC) and ship the same API, Siemens.Simatic.Simulation.Runtime.Api.x64.dll:
    /// S7-PLCSIM V21 in its own folder (API 8.0), S7-PLCSIM Advanced V6.0 and later under Common Files\Siemens\PLCSIMADV\API.
    /// This class loads one of them by reflection (<see cref="SelectApi"/>; nothing is shipped) and runs in the MCP host,
    /// independent of any TIA Portal session. Instances the runtime registers appear in S7-PLCSIM V21 as external PLCs and
    /// in the S7-PLCSIM Advanced control panel.
    /// </summary>
    public sealed partial class PlcSimRuntime
    {
        internal const string InstallRegistryKey = @"SOFTWARE\Siemens\Automation\_InstalledSW\PLCSIM_V21\Global";
        internal const string ApiRelativePath = @"resources\bin\wwwroot\assets\lib\runtime\Siemens.Simatic.Simulation.Runtime.Api.x64.dll";
        private const string Ns = "Siemens.Simatic.Simulation.Runtime.";
        private const uint DefaultTimeoutMs = 60000;
        private const int MaxAreaBytes = 1024;

        private readonly object _gate = new object();
        private Assembly _api;
        private string _apiPath;
        private Type _manager;
        private Type _instance;
        private Type _ioArea;
        private string _product;

        /// <summary>
        /// Runs one plcsim.* bridge method on the API thread (<see cref="OnApiThread"/>); returns a JSON-serializable result.
        /// </summary>
        public object Execute(string method, StringLookupArgs args)
        {
            return OnApiThread(() =>
            {
                lock (_gate)
                {
                    EnsureLoaded();
                    try
                    {
                        return Dispatch(method, args);
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException != null)
                    {
                        throw Translate(ex.InnerException);
                    }
                }
            });
        }

        private object Dispatch(string method, StringLookupArgs args)
        {
            switch (method)
            {
                case "plcsim.info":
                    return Info();
                case "plcsim.list":
                    return new { count = RegisteredInstances().Count, items = RegisteredInstances().Select(i => Describe(Interface(i.Id))).ToArray() };
                case "plcsim.create":
                    return Create(args);
                case "plcsim.delete":
                    return Delete(args);
                case "plcsim.power_on":
                    return PowerOn(args);
                case "plcsim.power_off":
                    return ChangeState("PowerOff", args);
                case "plcsim.run":
                    return ChangeState("Run", args);
                case "plcsim.stop":
                    return ChangeState("Stop", args);
                case "plcsim.memory_reset":
                    return ChangeState("MemoryReset", args);
                case "plcsim.tag.list":
                    return TagList(args);
                case "plcsim.read":
                    return Read(args);
                case "plcsim.write":
                    return Write(args);
                case "plcsim.ip.set":
                    return SetIp(args);
                case "plcsim.configure":
                    return Configure(args);
                case "plcsim.cycle.mode":
                    return CycleMode(Resolve(args), args.Get("mode", null), args.Get("minimalCycleTimeMs", null), args.Get("sendSyncEvents", null), args.Get("cycleTimeMonitoring", null), args.Get("maxCycleTimeMs", null), args.Get("strictMotionTiming", null));
                case "plcsim.cycle.step":
                    return Step(RequireRunningOrStopped(Resolve(args)), args.AsInt("cycles"), args.Get("timeMs", null), Timeout(args));
                case "plcsim.time":
                    return string.IsNullOrWhiteSpace(args.Get("time", null))
                        ? new { name = Get(Resolve(args), "Name"), cycle = CycleState(Resolve(args)) }
                        : TimeSet(RequireRunningOrStopped(Resolve(args)), args.Get("time", null));
                case "plcsim.event.list":
                    return ConfiguredEvents(RequireRunningOrStopped(Resolve(args)));
                case "plcsim.event.process":
                    return ProcessEvent(RequireRunningOrStopped(Resolve(args)), args.AsInt("hardwareId"), args.AsInt("channel"), args.Get("type", null));
                case "plcsim.event.diagnostic":
                    return DiagnosticEvent(RequireRunningOrStopped(Resolve(args)), args.AsInt("hardwareId"), args.AsInt("channel"), args.AsInt("errorType"), args.Get("severity", null), args.AsBool("going", false));
                case "plcsim.event.pull_plug":
                    return PullOrPlug(RequireRunningOrStopped(Resolve(args)), args.AsInt("hardwareId"), args.Get("action", null));
                case "plcsim.event.station":
                    return StationFault(RequireRunningOrStopped(Resolve(args)), args.AsInt("hardwareId"), args.AsBool("returned", false));
                case "plcsim.event.module":
                    return ModuleEvent(RequireRunningOrStopped(Resolve(args)), args.AsInt("hardwareId"), args.Get("kind", null), args.AsInt("specifier"));
                case "plcsim.display":
                    return Display(RequireRunningOrStopped(Resolve(args)), args.Get("key", null), args.Get("file", null));
                case "plcsim.net.list":
                    return NetInterfaces(RegisteredInstances().Count == 0 && string.IsNullOrWhiteSpace(args.Get("name", null)) ? null : Resolve(args));
                case "plcsim.net.map":
                    return MapNetInterface(Resolve(args), args.Get("plcInterface", null), args.Get("pcInterface", null));
                case "plcsim.leds":
                    return Leds(Resolve(args));
                case "plcsim.archive":
                    return Storage(true, args);
                case "plcsim.retrieve":
                    return Storage(false, args);
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown method: " + method);
            }
        }

        // ---- loading ----

        /// <summary>Install folder of S7-PLCSIM V21 from the Siemens installation registry; null when not installed.</summary>
        internal static string FindInstallFolder()
        {
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hive.OpenSubKey(InstallRegistryKey))
            {
                var path = key?.GetValue("Path") as string;
                return string.IsNullOrWhiteSpace(path) ? null : path.Trim();
            }
        }

        private void EnsureLoaded()
        {
            if (_api != null)
            {
                return;
            }

            var choice = SelectApi(FindInstallFolder(), FindAdvancedApis(), Environment.GetEnvironmentVariable(ApiPreferenceVariable));
            if (!Environment.Is64BitProcess)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "TiaPlcSim needs a 64-bit MCP host; it loads the x64 Simulation Runtime API.");
            }

            var api = Assembly.LoadFrom(choice.Path);
            _manager = api.GetType(Ns + "SimulationRuntimeManager", true);
            _instance = api.GetType(Ns + "IInstance", true);
            _ioArea = api.GetType(Ns + "IIOArea", true);
            _apiPath = choice.Path;
            _product = choice.Product;
            _api = api;
        }

        private Type ApiType(string name)
        {
            return _api.GetType(Ns + name, true);
        }

        private object ManagerGet(string property)
        {
            return _manager.GetProperty(property, BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
        }

        private object ManagerCall(string method, params object[] arguments)
        {
            var types = arguments.Select(a => a.GetType()).ToArray();
            var info = _manager.GetMethod(method, BindingFlags.Public | BindingFlags.Static, null, types, null)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "SimulationRuntimeManager." + method + " is not available in " + _apiPath + ".");
            return info.Invoke(null, arguments);
        }

        private object Get(object instance, string property)
        {
            return _instance.GetProperty(property).GetValue(instance, null);
        }

        private void Set(object instance, string property, object value)
        {
            _instance.GetProperty(property).SetValue(instance, value, null);
        }

        private object Call(object target, Type type, string method, params object[] arguments)
        {
            var types = arguments.Select(a => a.GetType()).ToArray();
            var info = type.GetMethod(method, types)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, type.Name + "." + method + " is not available in " + _apiPath + ".");
            return info.Invoke(target, arguments);
        }

        // ---- instances ----

        private List<(int Id, string Name)> RegisteredInstances()
        {
            var list = new List<(int, string)>();
            foreach (var info in (Array)ManagerGet("RegisteredInstanceInfo") ?? Array.Empty<object>())
            {
                var type = info.GetType();
                list.Add(((int)type.GetField("ID").GetValue(info), (string)type.GetField("Name").GetValue(info)));
            }

            return list;
        }

        /// <summary>
        /// The interfaces this process holds, by instance ID. An instance created here vanished from the runtime some seconds
        /// to minutes later when nothing referenced its interface object any more (released with the garbage collection). So
        /// every interface stays referenced here until TiaPlcSim(delete) or until the instance is gone.
        /// </summary>
        private readonly Dictionary<int, (string Name, object Instance)> _held = new Dictionary<int, (string, object)>();

        private object Interface(int id)
        {
            var name = RegisteredInstances().FirstOrDefault(i => i.Id == id).Name;
            if (_held.TryGetValue(id, out var held) && string.Equals(held.Name, name, StringComparison.Ordinal))
            {
                return held.Instance;
            }

            var instance = ManagerCall("CreateInterface", id);
            _held[id] = (name, instance);
            return instance;
        }

        private void Hold(object instance)
        {
            _held[Convert.ToInt32(Get(instance, "ID"), CultureInfo.InvariantCulture)] = ((string)Get(instance, "Name"), instance);
        }

        private void Release(object instance)
        {
            foreach (var id in _held.Where(h => ReferenceEquals(h.Value.Instance, instance)).Select(h => h.Key).ToList())
            {
                _held.Remove(id);
            }
        }

        /// <summary>The instance named by name (or its numeric ID); without name the only registered instance.</summary>
        private object Resolve(StringLookupArgs args)
        {
            var instances = RegisteredInstances();
            var key = args.Get("name", null)?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                if (instances.Count == 1)
                {
                    TiaMcpCallContext.RecordDefault("name", instances[0].Name);
                    return Interface(instances[0].Id);
                }

                throw new TiaMcpException(
                    instances.Count == 0 ? McpErrorCodes.NotFound : McpErrorCodes.InvalidArgument,
                    instances.Count == 0 ? "No S7-PLCSIM instance is registered." : "Several S7-PLCSIM instances are registered; pass name.",
                    instances.Count == 0
                        ? "Create one with TiaPlcSim(create), in S7-PLCSIM V21 or in the S7-PLCSIM Advanced control panel."
                        : "Instances: " + string.Join(", ", instances.Select(i => i.Name)) + ".");
            }

            var match = instances.FirstOrDefault(i => string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase));
            if (match.Name == null && int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                match = instances.FirstOrDefault(i => i.Id == id);
            }

            if (match.Name == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "S7-PLCSIM instance '" + key + "' is not registered.",
                    instances.Count == 0 ? "No instance is registered; TiaPlcSim(create) adds one." : "Instances: " + string.Join(", ", instances.Select(i => i.Name)) + ".");
            }

            return Interface(match.Id);
        }

        private object Describe(object instance)
        {
            return new
            {
                id = Get(instance, "ID"),
                name = Get(instance, "Name"),
                operatingState = Get(instance, "OperatingState")?.ToString(),
                cpuType = Get(instance, "CPUType")?.ToString(),
                articleNumber = Optional(instance, "ArticleNumber"),
                controllerName = Optional(instance, "ControllerName"),
                ipAddresses = (Optional(instance, "ControllerIP") as string[])?.Where(ip => ip != "0.0.0.0").ToArray(),
                communicationInterface = Get(instance, "CommunicationInterface")?.ToString(),
                scaleFactor = Optional(instance, "ScaleFactor"),
                licenseStatus = Optional(instance, "LicenseStatus")?.ToString(),
                storagePath = Get(instance, "StoragePath")
            };
        }

        /// <summary>
        /// Properties that only a powered-on instance answers (controller name, IP addresses, license): null while it is off,
        /// the runtime refuses them then with InstanceNotRunning.
        /// </summary>
        private object Optional(object instance, string property)
        {
            try
            {
                return Get(instance, property);
            }
            catch (TargetInvocationException ex) when (IsRuntimeError(ex.InnerException))
            {
                return null;
            }
        }

        private object Info()
        {
            var instances = RegisteredInstances();
            var version = Convert.ToUInt32(ManagerGet("Version"), CultureInfo.InvariantCulture);
            return new
            {
                product = _product,
                apiPath = _apiPath,
                products = InstalledProducts(),
                apiVersion = (version >> 16) + "." + (version & 0xFFFF),
                runtimeManagerAvailable = ManagerGet("IsRuntimeManagerAvailable"),
                networkMode = ManagerGet("NetworkMode")?.ToString(),
                defaultStoragePath = ManagerGet("DefaultStoragePath"),
                instanceCount = instances.Count,
                instances = instances.Select(i => i.Name).ToArray(),
                cpuTypes = Enum.GetNames(ApiType("ECPUType"))
            };
        }

        private object Create(StringLookupArgs args)
        {
            var name = Require(args.Get("name", null), "name");
            if (name.Length >= 64)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "name must be shorter than 64 characters.");
            }

            if (RegisteredInstances().Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "S7-PLCSIM instance '" + name + "' already exists.", "Use it, or TiaPlcSim(delete) it first.");
            }

            var cpuType = ParseEnum("ECPUType", args.Get("cpuType", "CPU1500_Unspecified"), "cpuType");
            var instance = ManagerCall("RegisterInstance", cpuType, name);
            Hold(instance);
            var storage = args.Get("storagePath", null);
            if (!string.IsNullOrWhiteSpace(storage))
            {
                Set(instance, "StoragePath", Path.GetFullPath(storage.Trim()));
            }

            return new { created = true, instance = Describe(instance) };
        }

        private object Delete(StringLookupArgs args)
        {
            Require(args.Get("name", null), "name");
            var instance = Resolve(args);
            var name = Get(instance, "Name");
            var wasOn = !IsState(instance, "Off");
            if (wasOn)
            {
                Call(instance, _instance, "PowerOff", Timeout(args));
            }

            var cleanup = args.AsBool("cleanupStorage", false);
            if (cleanup)
            {
                Call(instance, _instance, "CleanupStoragePath");
            }

            Call(instance, _instance, "UnregisterInstance");
            Release(instance);
            return new { deleted = true, name, poweredOffFirst = wasOn, storageDeleted = cleanup };
        }

        private object PowerOn(StringLookupArgs args)
        {
            var instance = Resolve(args);
            var code = Call(instance, _instance, "PowerOn", Timeout(args))?.ToString();
            if (code != null && code != "OK" && !code.StartsWith("Warning", StringComparison.Ordinal))
            {
                throw new TiaMcpException(PlcSimErrorCode(code), "PowerOn of '" + Get(instance, "Name") + "' returned " + code + ".", HintFor(code));
            }

            return new { result = code, instance = Describe(instance) };
        }

        private object ChangeState(string apiMethod, StringLookupArgs args)
        {
            var instance = Resolve(args);
            var previous = Get(instance, "OperatingState")?.ToString();
            if (apiMethod != "PowerOff" && previous == "Off")
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "S7-PLCSIM instance '" + Get(instance, "Name") + "' is off.",
                    "TiaPlcSim(powerOn) first.");
            }

            Call(instance, _instance, apiMethod, Timeout(args));
            return new { previousState = previous, instance = Describe(instance) };
        }

        // ---- tags ----

        private Array TagInfos(object instance, bool refresh)
        {
            if (refresh)
            {
                Call(instance, _instance, "UpdateTagList");
            }

            return (Array)Get(instance, "TagInfos") ?? Array.Empty<object>();
        }

        private static string Field(object value, string name)
        {
            return Convert.ToString(value.GetType().GetField(name).GetValue(value), CultureInfo.InvariantCulture);
        }

        private object TagList(StringLookupArgs args)
        {
            var instance = RequireRunningOrStopped(Resolve(args));
            var filter = args.Get("filter", null);
            var limit = Math.Max(1, args.AsInt("limit") ?? 500);
            var all = TagInfos(instance, true).Cast<object>()
                .Where(t => string.IsNullOrWhiteSpace(filter) || WildcardMatch(Field(t, "Name"), filter.Trim()))
                .ToList();
            return new
            {
                count = all.Count,
                truncated = all.Count > limit,
                items = all.Take(limit).Select(t => new
                {
                    name = Field(t, "Name"),
                    area = Field(t, "Area"),
                    dataType = Field(t, "DataType"),
                    primitiveType = Field(t, "PrimitiveDataType"),
                    offset = Field(t, "Offset"),
                    bit = Field(t, "Bit")
                }).ToArray()
            };
        }

        /// <summary>
        /// The runtime names DB members without quotes (SimData.Level); TIA writes "SimData".Level. Both are accepted.
        /// </summary>
        internal static string NormalizeTagName(string name)
        {
            return (name ?? string.Empty).Replace("\"", string.Empty).Trim();
        }

        /// <summary>Tag infos by name; the tag list is refreshed once when a name is unknown (e.g. after a download).</summary>
        private Dictionary<string, object> FindTags(object instance, IReadOnlyCollection<string> names)
        {
            names = names.Select(NormalizeTagName).ToList();
            Dictionary<string, object> index = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                index = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var tag in TagInfos(instance, attempt == 1))
                {
                    index[Field(tag, "Name")] = tag;
                }

                if (names.All(index.ContainsKey))
                {
                    return index;
                }
            }

            var missing = names.Where(n => !index.ContainsKey(n)).ToArray();
            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "Unknown tag(s) in '" + Get(instance, "Name") + "': " + string.Join(", ", missing) + ".",
                "TiaPlcSim(tagList) lists the names, e.g. \"Data_block_1\".Member or a PLC tag name; download the program first.");
        }

        private object Read(StringLookupArgs args)
        {
            var instance = RequireRunningOrStopped(Resolve(args));
            if (args.HasArgument("area"))
            {
                return ReadArea(instance, args);
            }

            var names = ParseNames(Require(args.Get("tags", null), "tags"));
            var tags = FindTags(instance, names);
            var values = new List<object>();
            foreach (var name in names)
            {
                var tag = tags[NormalizeTagName(name)];
                var dataType = Field(tag, "DataType");
                object value;
                switch (dataType)
                {
                    case "String":
                        value = Call(instance, _instance, "ReadString", Field(tag, "Name"));
                        break;
                    case "WString":
                        value = Call(instance, _instance, "ReadWString", Field(tag, "Name"));
                        break;
                    default:
                        value = DataValue(Call(instance, _instance, "Read", Field(tag, "Name")), Field(tag, "Name"));
                        break;
                }

                values.Add(new { name = Field(tag, "Name"), dataType, value });
            }

            return new { name = Get(instance, "Name"), operatingState = Get(instance, "OperatingState")?.ToString(), values = values.ToArray() };
        }

        /// <summary>SDataValue to a plain value by its primitive type.</summary>
        private static object DataValue(object dataValue, string tagName)
        {
            var type = dataValue.GetType();
            var primitive = Convert.ToString(type.GetProperty("Type").GetValue(dataValue, null), CultureInfo.InvariantCulture);
            var property = type.GetProperty(primitive);
            if (property == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Tag '" + tagName + "' has the primitive type " + primitive + " and cannot be read as one value.",
                    "Read its members (TiaPlcSim(tagList) with filter on the tag name).");
            }

            var value = property.GetValue(dataValue, null);
            return value is char c ? c.ToString() : value is sbyte s && primitive == "Char" ? ((char)(byte)s).ToString() : value;
        }

        private object Write(StringLookupArgs args)
        {
            var instance = RequireRunningOrStopped(Resolve(args));
            if (args.HasArgument("area"))
            {
                return WriteArea(instance, args);
            }

            var values = ParseValues(Require(args.Get("values", null), "values"));
            var tags = FindTags(instance, values.Keys.ToList());
            var written = new List<object>();
            foreach (var pair in values)
            {
                var tag = tags[NormalizeTagName(pair.Key)];
                var name = Field(tag, "Name");
                var dataType = Field(tag, "DataType");
                var primitive = Field(tag, "PrimitiveDataType");
                switch (dataType == "String" || dataType == "WString" ? dataType : primitive)
                {
                    case "String":
                        Call(instance, _instance, "WriteString", name, pair.Value);
                        break;
                    case "WString":
                        Call(instance, _instance, "WriteWString", name, pair.Value);
                        break;
                    case "Bool":
                        Call(instance, _instance, "WriteBool", name, ParseBool(pair.Value, name));
                        break;
                    case "Int8":
                        Call(instance, _instance, "WriteInt8", name, ParseNumber(pair.Value, name, s => sbyte.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "Int16":
                        Call(instance, _instance, "WriteInt16", name, ParseNumber(pair.Value, name, s => short.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "Int32":
                        Call(instance, _instance, "WriteInt32", name, ParseNumber(pair.Value, name, s => int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "Int64":
                        Call(instance, _instance, "WriteInt64", name, ParseNumber(pair.Value, name, s => long.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "UInt8":
                        Call(instance, _instance, "WriteUInt8", name, ParseNumber(pair.Value, name, s => byte.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "UInt16":
                        Call(instance, _instance, "WriteUInt16", name, ParseNumber(pair.Value, name, s => ushort.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "UInt32":
                        Call(instance, _instance, "WriteUInt32", name, ParseNumber(pair.Value, name, s => uint.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "UInt64":
                        Call(instance, _instance, "WriteUInt64", name, ParseNumber(pair.Value, name, s => ulong.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture)));
                        break;
                    case "Float":
                        Call(instance, _instance, "WriteFloat", name, ParseNumber(pair.Value, name, s => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)));
                        break;
                    case "Double":
                        Call(instance, _instance, "WriteDouble", name, ParseNumber(pair.Value, name, s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)));
                        break;
                    case "Char":
                        Call(instance, _instance, "WriteChar", name, (sbyte)SingleChar(pair.Value, name));
                        break;
                    case "WChar":
                        Call(instance, _instance, "WriteWChar", name, SingleChar(pair.Value, name));
                        break;
                    default:
                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "Tag '" + name + "' (" + dataType + ", " + primitive + ") cannot be written as one value.",
                            "Write its members; TiaPlcSim(tagList) lists them.");
                }

                written.Add(new { name, dataType, value = pair.Value });
            }

            return new { name = Get(instance, "Name"), written = written.ToArray() };
        }

        // ---- I/O areas ----

        private object Area(object instance, StringLookupArgs args, out string areaName)
        {
            var area = Require(args.Get("area", null), "area").ToLowerInvariant();
            areaName = area == "input" || area == "i" ? "Input" : area == "output" || area == "q" ? "Output" : area == "marker" || area == "m" ? "Marker" : null;
            if (areaName == null)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "area must be Input, Output or Marker, not '" + args.Get("area", null) + "'.");
            }

            return Get(instance, areaName + "Area");
        }

        private static uint Offset(StringLookupArgs args)
        {
            var offset = args.AsInt("offset") ?? throw new TiaMcpException(McpErrorCodes.InvalidArgument, "offset (byte address) is required with area.");
            if (offset < 0)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "offset must not be negative.");
            }

            return (uint)offset;
        }

        private static byte? Bit(StringLookupArgs args)
        {
            var bit = args.AsInt("bit");
            if (bit.HasValue && (bit < 0 || bit > 7))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "bit must be 0 to 7.");
            }

            return bit.HasValue ? (byte)bit.Value : (byte?)null;
        }

        private object ReadArea(object instance, StringLookupArgs args)
        {
            var area = Area(instance, args, out var areaName);
            var offset = Offset(args);
            var bit = Bit(args);
            if (bit.HasValue)
            {
                return new { area = areaName, offset, bit, value = Call(area, _ioArea, "ReadBit", offset, bit.Value) };
            }

            var length = args.AsInt("length") ?? 1;
            if (length < 1 || length > MaxAreaBytes)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "length must be 1 to " + MaxAreaBytes + ".");
            }

            var bytes = (byte[])Call(area, _ioArea, "ReadBytes", offset, (uint)length);
            return new { area = areaName, offset, length, hex = string.Join(" ", bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))) };
        }

        private object WriteArea(object instance, StringLookupArgs args)
        {
            var area = Area(instance, args, out var areaName);
            var offset = Offset(args);
            var bit = Bit(args);
            var value = Require(args.Get("value", null), "value");
            if (bit.HasValue)
            {
                var flag = ParseBool(value, areaName + " " + offset + "." + bit.Value);
                Call(area, _ioArea, "WriteBit", offset, bit.Value, flag);
                return new { area = areaName, offset, bit, value = flag };
            }

            var bytes = ParseHex(value);
            Call(area, _ioArea, "WriteBytes", offset, bytes);
            return new { area = areaName, offset, length = bytes.Length, hex = string.Join(" ", bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))) };
        }

        // ---- settings and storage ----

        private object SetIp(StringLookupArgs args)
        {
            var instance = Resolve(args);
            var address = Require(args.Get("ipAddress", null), "ipAddress");
            var suite = Activator.CreateInstance(
                ApiType("SIPSuite4"), address, args.Get("subnetMask", "255.255.255.0"), args.Get("gateway", "0.0.0.0"));
            var interfaceId = (uint)Math.Max(0, args.AsInt("interfaceIndex") ?? 0);
            Call(instance, _instance, "SetIPSuite", interfaceId, suite, args.AsBool("permanent", true));
            return new { interfaceIndex = interfaceId, ipAddress = address, instance = Describe(instance) };
        }

        private object Configure(StringLookupArgs args)
        {
            var changed = new List<string>();
            var networkMode = args.Get("networkMode", null);
            if (!string.IsNullOrWhiteSpace(networkMode))
            {
                var running = RegisteredInstances().Select(i => Interface(i.Id)).Where(i => !IsState(i, "Off")).Select(i => (string)Get(i, "Name")).ToList();
                if (running.Count > 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "networkMode changes the Simulation Runtime Manager for every instance; these are on: " + string.Join(", ", running) + ".",
                        "TiaPlcSim(powerOff) them first.");
                }

                if (string.Equals(networkMode.Trim(), "UnknownState", StringComparison.OrdinalIgnoreCase)
                    || !Enum.GetNames(ApiType("ENetworkMode")).Any(n => string.Equals(n, networkMode.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Unknown networkMode '" + networkMode.Trim() + "'.", "Valid: Softbus, TCPIPSingleAdapter, TCPIPMultipleAdapter.");
                }

                var mode = ParseEnum("ENetworkMode", networkMode, "networkMode");

                _manager.GetProperty("NetworkMode", BindingFlags.Public | BindingFlags.Static).SetValue(null, mode, null);
                changed.Add("networkMode");
            }

            var netAdapter = args.Get("netAdapter", null);
            if (!string.IsNullOrWhiteSpace(netAdapter))
            {
                BindSingleAdapter(netAdapter);
                changed.Add("netAdapter");
            }

            if (changed.Count > 0 && !args.HasArgument("scaleFactor") && !args.HasArgument("cpuType") && !args.HasArgument("storagePath"))
            {
                return new { changed = changed.ToArray(), networkMode = ManagerGet("NetworkMode")?.ToString(), hint = changed.Contains("networkMode") ? "Instances take the new mode when they are created or powered on; an instance created in Softbus stays Softbus (communicationInterface), create it again for TCP/IP." : null };
            }

            var instance = Resolve(args);
            var scale = args.Get("scaleFactor", null);
            if (!string.IsNullOrWhiteSpace(scale))
            {
                if (!double.TryParse(scale, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor) || factor <= 0 || factor > 1000)
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "scaleFactor must be a number above 0 and at most 1000 (1 = real time).");
                }

                Set(instance, "ScaleFactor", factor);
                changed.Add("scaleFactor");
            }

            var cpuType = args.Get("cpuType", null);
            if (!string.IsNullOrWhiteSpace(cpuType))
            {
                // CPUType is a property of IInstance in the managed API (SetCPUType exists only in the native one).
                Set(instance, "CPUType", ParseEnum("ECPUType", cpuType, "cpuType"));
                changed.Add("cpuType");
            }

            var storagePath = args.Get("storagePath", null);
            if (!string.IsNullOrWhiteSpace(storagePath))
            {
                if (!IsState(instance, "Off"))
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "storagePath can be changed only while the instance is off.", "TiaPlcSim(powerOff) first.");
                }

                Set(instance, "StoragePath", Path.GetFullPath(storagePath.Trim()));
                changed.Add("storagePath");
            }

            if (changed.Count == 0)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Nothing to configure.", "Pass scaleFactor, cpuType, storagePath or networkMode.");
            }

            return new { changed = changed.ToArray(), networkMode = ManagerGet("NetworkMode")?.ToString(), instance = Describe(instance) };
        }

        private object Storage(bool archive, StringLookupArgs args)
        {
            var instance = Resolve(args);
            var file = Path.GetFullPath(Require(args.Get("file", null), "file"));
            if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "file must be a .zip file.");
            }

            if (archive && File.Exists(file))
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "'" + file + "' already exists.", "Pass a new file name; archive never overwrites.");
            }

            if (!archive && !File.Exists(file))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "'" + file + "' does not exist.");
            }

            if (!IsState(instance, "Off"))
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "S7-PLCSIM instance '" + Get(instance, "Name") + "' must be off to " + (archive ? "archive" : "retrieve") + " its memory card.",
                    "TiaPlcSim(powerOff) first.");
            }

            Call(instance, _instance, archive ? "ArchiveStorage" : "RetrieveStorage", file);
            return new { name = Get(instance, "Name"), file, archived = archive, retrieved = !archive, bytes = new FileInfo(file).Length };
        }

        // ---- helpers ----

        private bool IsState(object instance, string state)
        {
            return string.Equals(Get(instance, "OperatingState")?.ToString(), state, StringComparison.Ordinal);
        }

        private object RequireRunningOrStopped(object instance)
        {
            var state = Get(instance, "OperatingState")?.ToString();
            if (state == "Off" || state == "Booting" || state == "ShuttingDown" || state == "InvalidOperatingState")
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "S7-PLCSIM instance '" + Get(instance, "Name") + "' is " + state + "; tags and I/O need a powered-on instance.",
                    "TiaPlcSim(powerOn) and download the program (TiaDevice(download) with pcInterface PLCSIM).");
            }

            return instance;
        }

        private static uint Timeout(StringLookupArgs args)
        {
            var timeout = args.AsInt("timeoutMs");
            return timeout.HasValue && timeout.Value > 0 ? (uint)timeout.Value : DefaultTimeoutMs;
        }

        private static string Require(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, key + " is required.");
            }

            return value.Trim();
        }

        private object ParseEnum(string typeName, string value, string argument)
        {
            var type = ApiType(typeName);
            var name = Enum.GetNames(type).FirstOrDefault(n => string.Equals(n, value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                var names = Enum.GetNames(type);
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Unknown " + argument + " '" + value + "'.",
                    "Valid: " + string.Join(", ", names.Length > 30 ? names.Take(30).Concat(new[] { "... (TiaPlcSim(info) lists all)" }) : names) + ".");
            }

            return Enum.Parse(type, name);
        }

        /// <summary>Tag names as a JSON array or comma separated (a name in quotes may contain commas only in JSON form).</summary>
        internal static List<string> ParseNames(string raw)
        {
            var text = raw.Trim();
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                using (var document = JsonDocument.Parse(text))
                {
                    return document.RootElement.EnumerateArray().Select(e => e.GetString()?.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
                }
            }

            return text.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        }

        /// <summary>Values as a JSON object {"tag": value}; numbers and booleans keep their JSON text.</summary>
        internal static Dictionary<string, string> ParseValues(string raw)
        {
            try
            {
                using (var document = JsonDocument.Parse(raw))
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        throw new TiaMcpException(McpErrorCodes.InvalidArgument, "values must be a JSON object such as {\"Start\": true, \"\\\"Data\\\".Level\": 42.5}.");
                    }

                    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        values[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : property.Value.GetRawText();
                    }

                    if (values.Count == 0)
                    {
                        throw new TiaMcpException(McpErrorCodes.InvalidArgument, "values is empty.");
                    }

                    return values;
                }
            }
            catch (JsonException ex)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "values is not valid JSON: " + ex.Message);
            }
        }

        internal static byte[] ParseHex(string raw)
        {
            var digits = new string(raw.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != ',').ToArray());
            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                digits = digits.Substring(2);
            }

            if (digits.Length == 0 || digits.Length % 2 != 0 || digits.Length / 2 > MaxAreaBytes
                || !digits.All(Uri.IsHexDigit))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "value must be hex bytes such as \"0A FF\" (1 to " + MaxAreaBytes + " bytes), or true/false with bit.");
            }

            return Enumerable.Range(0, digits.Length / 2)
                .Select(i => byte.Parse(digits.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                .ToArray();
        }

        private static bool ParseBool(string value, string name)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "true":
                case "1":
                    return true;
                case "false":
                case "0":
                    return false;
                default:
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "'" + name + "' needs true or false, not '" + value + "'.");
            }
        }

        private static T ParseNumber<T>(string value, string name, Func<string, T> parse)
        {
            try
            {
                return parse(value.Trim());
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "'" + name + "' needs a " + typeof(T).Name + " value, not '" + value + "'.");
            }
        }

        private static char SingleChar(string value, string name)
        {
            if (value == null || value.Length != 1)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "'" + name + "' needs exactly one character.");
            }

            return value[0];
        }

        internal static bool WildcardMatch(string text, string pattern)
        {
            var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return System.Text.RegularExpressions.Regex.IsMatch(text ?? string.Empty, regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        private static bool IsRuntimeError(Exception ex)
        {
            return ex != null && ex.GetType().FullName != null && ex.GetType().FullName.StartsWith(Ns, StringComparison.Ordinal);
        }

        private static string RuntimeCode(Exception ex)
        {
            return Convert.ToString(ex.GetType().GetProperty("RuntimeErrorCode")?.GetValue(ex, null), CultureInfo.InvariantCulture);
        }

        /// <summary>Simulation Runtime exceptions to MCP errors; other exceptions pass unchanged.</summary>
        private Exception Translate(Exception ex)
        {
            if (!IsRuntimeError(ex))
            {
                return ex;
            }

            var code = RuntimeCode(ex);
            var message = new StringBuilder("S7-PLCSIM runtime: ").Append(string.IsNullOrEmpty(code) ? ex.Message : code);
            if (!string.IsNullOrEmpty(ex.Message) && !ex.Message.Contains(code ?? "\u0000"))
            {
                message.Append(" (").Append(ex.Message.Trim()).Append(')');
            }

            return new TiaMcpException(PlcSimErrorCode(code), message.ToString(), HintFor(code), ex);
        }

        internal static string PlcSimErrorCode(string runtimeCode)
        {
            switch (runtimeCode)
            {
                case "DoesNotExist":
                case "SignalNameDoesNotExist":
                    return McpErrorCodes.NotFound;
                case "AlreadyExists":
                case "WarningAlreadyExists":
                    return McpErrorCodes.AlreadyExists;
                case "WrongArgument":
                case "TypeMismatch":
                case "SignalTypeMismatch":
                case "IndexOutOfRange":
                case "InvalidArchivePath":
                    return McpErrorCodes.InvalidArgument;
                case "Timeout":
                    return McpErrorCodes.Timeout;
                case "NoLicenseAvailable":
                case "LicenseNotFound":
                case "AccessDenied":
                    return McpErrorCodes.PermissionDenied;
                default:
                    return McpErrorCodes.PlcSimError;
            }
        }

        private static string HintFor(string runtimeCode)
        {
            switch (runtimeCode)
            {
                case "RuntimeNotAvailable":
                case "ApiNotInitialized":
                    return "Start S7-PLCSIM V21 or the S7-PLCSIM Advanced control panel (they start the Simulation Runtime Manager), then retry.";
                case "InstanceNotRunning":
                case "NotRunning":
                case "InvalidOperatingState":
                    return "Check operatingState with TiaPlcSim(list); powerOn first, archive and retrieve need the instance off.";
                case "NoLicenseAvailable":
                case "LicenseNotFound":
                    return "No license for the simulation (S7-PLCSIM V21 or S7-PLCSIM Advanced); check the Automation License Manager.";
                case "DoesNotExist":
                case "SignalNameDoesNotExist":
                    return "TiaPlcSim(tagList) lists the tag names of the downloaded program.";
                case "WrongCommunicationInterface":
                    return "TCP/IP functions need an instance created after TiaPlcSim(configure) networkMode TCP/IP (communicationInterface TCPIP). In multiple adapter mode a CPU interface maps to a physical PC adapter, not to the PLCSIM Virtual Ethernet Adapter.";
                case "VirtualSwitchMisconfigured":
                    return "The PLCSIM virtual switch is not bound to the mapped adapter; binding it needs an elevated (administrator) session, e.g. in the S7-PLCSIM Advanced control panel.";
                case "NotSupportedByModule":
                    return "The module does not support this event; TiaPlcSim(eventList) lists the hardware interrupts the configuration enables.";
                case "IsEmpty":
                    return "The instance has no program yet: download one with TiaDevice(download) and pcInterface PLCSIM.";
                case "NotUpToDate":
                    return "The tag list is outdated; TiaPlcSim(tagList) refreshes it.";
                default:
                    return null;
            }
        }
    }
}
