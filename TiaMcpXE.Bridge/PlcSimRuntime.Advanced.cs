// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// PlcSimRuntime partial: the further functions of the Simulation Runtime API — cycle time monitoring and strict motion
    /// timing, profile / status / update interrupts, the CPU display and the mapping of CPU interfaces to PC network
    /// adapters (TCP/IP mode of S7-PLCSIM Advanced).
    /// </summary>
    public sealed partial class PlcSimRuntime
    {
        /// <summary>Cycle time monitoring: Downloaded (the CPU setting), Ignored, or Specified with maxCycleTimeMs.</summary>
        private void SetCycleTimeMonitoring(object instance, string mode, string maxCycleTimeMs, List<string> changed)
        {
            if (string.IsNullOrWhiteSpace(mode) && string.IsNullOrWhiteSpace(maxCycleTimeMs))
            {
                return;
            }

            var state = Get(instance, "OperatingState")?.ToString();
            if (state != "Stop" && state != "Off")
            {
                throw new TiaMcpException(
                    McpErrorCodes.InvalidArgument,
                    "Cycle time monitoring of '" + Get(instance, "Name") + "' can be changed in STOP or while off, not in " + state + ".",
                    "TiaPlcSim(stop), change it, then TiaPlcSim(run).");
            }

            var name = string.IsNullOrWhiteSpace(mode) ? "Specified" : mode.Trim();
            var value = ParseEnum("ECycleTimeMonitoringMode", name, "cycleTimeMonitoring");
            if (value.ToString() == "Specified")
            {
                if (!double.TryParse(maxCycleTimeMs, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || ms <= 0 || ms > 6000)
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "cycleTimeMonitoring Specified needs maxCycleTimeMs above 0 up to 6000.");
                }

                Call(instance, _instance, "SetCycleTimeMonitoringMode", value, (long)Math.Round(ms * 1000000));
            }
            else
            {
                Call(instance, _instance, "SetCycleTimeMonitoringMode", value);
            }

            changed.Add("cycleTimeMonitoring");
        }

        private object CycleTimeMonitoring(object instance)
        {
            var method = _instance.GetMethod("GetCycleTimeMonitoringMode");
            if (method == null)
            {
                return null;
            }

            var arguments = new object[] { Activator.CreateInstance(ApiType("ECycleTimeMonitoringMode")), 0L };
            try
            {
                method.Invoke(instance, arguments);
            }
            catch (TargetInvocationException ex) when (IsRuntimeError(ex.InnerException))
            {
                return null;
            }

            return new { mode = arguments[0].ToString(), maxCycleTimeMs = Convert.ToInt64(arguments[1], CultureInfo.InvariantCulture) / 1000000.0 };
        }

        /// <summary>Profile, status or update interrupt of a module (OB 55, 56, 57).</summary>
        private object ModuleEvent(object instance, int? hardwareId, string kind, int? specifier)
        {
            var method = (kind ?? string.Empty).Trim().ToLowerInvariant();
            var api = method == "profile" ? "ProfileEvent" : method == "status" ? "StatusEvent" : method == "update" ? "UpdateEvent" : null;
            if (api == null)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "kind must be profile (OB 57), status (OB 55) or update (OB 56).");
            }

            var value = specifier ?? 0;
            if (value < 0 || value > ushort.MaxValue)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "specifier must be 0 to 65535.");
            }

            var id = HardwareId(hardwareId);
            ForModule(instance, id, () => Call(instance, _instance, api, id, (ushort)value));
            return new { name = Get(instance, "Name"), hardwareId, kind = method, specifier = value };
        }

        /// <summary>Saves the CPU display as image (png or bmp), or presses a display key and saves it afterwards when file is given.</summary>
        private object Display(object instance, string key, string file)
        {
            if (!(bool)Call(instance, _instance, "HasDisplay"))
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "'" + Get(instance, "Name") + "' has no display (CPU type " + Get(instance, "CPUType") + ").");
            }

            string pressed = null;
            if (!string.IsNullOrWhiteSpace(key))
            {
                var name = DisplayKeyName(key);
                var keyValue = ParseEnum("EDisplayKey", name, "key");
                var code = Call(instance, _instance, "DisplayKeyPress", keyValue)?.ToString();
                if (code != null && code != "OK")
                {
                    throw new TiaMcpException(PlcSimErrorCode(code), "DisplayKeyPress " + key + " returned " + code + ".", HintFor(code));
                }

                pressed = name;
            }

            if (string.IsNullOrWhiteSpace(file))
            {
                if (pressed == null)
                {
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "Pass key (up, down, left, right, ok, esc, longEsc) and / or file (.png or .bmp) for the display image.");
                }

                return new { name = Get(instance, "Name"), key = pressed };
            }

            var path = Path.GetFullPath(file.Trim());
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".png" && extension != ".bmp")
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "file must end in .png or .bmp.");
            }

            var data = Call(instance, _instance, "GetDisplayData");
            var type = data.GetType();
            var bytes = (byte[])type.GetField("displayData").GetValue(data);
            var length = Convert.ToInt32(type.GetField("dataLength").GetValue(data), CultureInfo.InvariantCulture);
            if (bytes == null || length <= 0)
            {
                throw new TiaMcpException(McpErrorCodes.PlcSimError, "The display of '" + Get(instance, "Name") + "' returned no image.", "Power the instance on first.");
            }

            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            int width;
            int height;
            using (var stream = new MemoryStream(bytes, 0, Math.Min(length, bytes.Length)))
            using (var image = Image.FromStream(stream))
            {
                width = image.Width;
                height = image.Height;
                image.Save(path, extension == ".png" ? ImageFormat.Png : ImageFormat.Bmp);
            }

            return new { name = Get(instance, "Name"), key = pressed, file = path, width, height, bytes = new FileInfo(path).Length };
        }

        internal static string DisplayKeyName(string key)
        {
            switch ((key ?? string.Empty).Trim().ToLowerInvariant().Replace("srfk_", string.Empty).Replace("_", string.Empty))
            {
                case "up":
                    return "SRFK_UP";
                case "down":
                    return "SRFK_DOWN";
                case "left":
                    return "SRFK_LEFT";
                case "right":
                    return "SRFK_RIGHT";
                case "ok":
                case "enter":
                    return "SRFK_OK";
                case "esc":
                case "escape":
                    return "SRFK_ESC";
                case "longesc":
                    return "SRFK_LONGESC";
                default:
                    throw new TiaMcpException(McpErrorCodes.InvalidArgument, "key must be up, down, left, right, ok, esc or longEsc, not '" + key + "'.");
            }
        }

        /// <summary>The network adapters of the PC the runtime offers, and the adapter each CPU interface of the instance uses.</summary>
        private object NetInterfaces(object instance)
        {
            var adapters = ((Array)ManagerGet("NetInterfaces") ?? Array.Empty<object>()).Cast<object>().Select(a => Fields(a)).ToArray();
            object mapping = null;
            if (instance != null)
            {
                mapping = Enum.GetNames(ApiType("EPLCInterface")).Select(plc =>
                {
                    try
                    {
                        var index = Convert.ToInt32(Call(instance, _instance, "GetNetInterfaceMapping", Enum.Parse(ApiType("EPLCInterface"), plc)), CultureInfo.InvariantCulture);
                        var adapter = adapters.FirstOrDefault(a => a.TryGetValue("interfaceIndex", out var i) && Convert.ToInt32(i, CultureInfo.InvariantCulture) == index);
                        return (object)new { plcInterface = plc, pcInterfaceIndex = index, pcInterface = adapter != null && adapter.TryGetValue("interfaceName", out var n) ? n : null };
                    }
                    catch (TargetInvocationException ex) when (IsRuntimeError(ex.InnerException))
                    {
                        return new { plcInterface = plc, pcInterfaceIndex = (int?)null, pcInterface = (object)RuntimeCode(ex.InnerException) };
                    }
                }).ToArray();
            }

            string check = null;
            if (instance != null)
            {
                try
                {
                    check = Call(instance, _instance, "CheckNetInterfaceMapping")?.ToString();
                }
                catch (TargetInvocationException ex) when (IsRuntimeError(ex.InnerException))
                {
                    check = RuntimeCode(ex.InnerException);
                }
            }

            return new
            {
                networkMode = ManagerGet("NetworkMode")?.ToString(),
                check,
                adapters = adapters.Select(a => a.Where(p => p.Key != "mACAddress").ToDictionary(p => p.Key, p => p.Value)).ToArray(),
                instance = instance == null ? null : Get(instance, "Name"),
                mapping
            };
        }

        /// <summary>
        /// Single adapter mode: binds the PLCSIM virtual switch to one PC adapter (SetNetInterfaceBindings(index)), by name or
        /// index. AccessDenied means it needs an elevated session.
        /// </summary>
        private void BindSingleAdapter(string adapter)
        {
            var mode = ManagerGet("NetworkMode")?.ToString();
            if (mode != "TCPIPSingleAdapter")
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "netAdapter binds the adapter in networkMode TCPIPSingleAdapter; the runtime is in " + mode + ".", "Pass networkMode TCPIPSingleAdapter in the same call.");
            }

            var index = AdapterIndex(adapter);
            var method = _manager.GetMethod("SetNetInterfaceBindings", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(uint) }, null)
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "SimulationRuntimeManager.SetNetInterfaceBindings is not available in " + _apiPath + ".");
            method.Invoke(null, new object[] { index });
        }

        /// <summary>A PC adapter by index or by name / description (TiaPlcSim(netInterfaces)).</summary>
        private uint AdapterIndex(string adapter)
        {
            var text = adapter.Trim();
            if (uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                return index;
            }

            var match = ((Array)ManagerGet("NetInterfaces") ?? Array.Empty<object>()).Cast<object>().Select(a => Fields(a))
                .FirstOrDefault(a => string.Equals(Convert.ToString(a["interfaceName"], CultureInfo.InvariantCulture), text, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Convert.ToString(a["interfaceDescription"], CultureInfo.InvariantCulture), text, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "No PC network adapter '" + text + "'.", "TiaPlcSim(netInterfaces) lists the adapters with name and index.");
            }

            return Convert.ToUInt32(match["interfaceIndex"], CultureInfo.InvariantCulture);
        }

        /// <summary>Maps a CPU interface (IE1 to IE3) to a PC network adapter by name or index (TCP/IP mode).</summary>
        private object MapNetInterface(object instance, string plcInterface, string pcInterface)
        {
            if (string.IsNullOrWhiteSpace(pcInterface))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument, "pcInterface is required: the name or index of a PC network adapter.", "TiaPlcSim(netInterfaces) lists them.");
            }

            var plc = ParseEnum("EPLCInterface", string.IsNullOrWhiteSpace(plcInterface) ? "IE1" : plcInterface, "plcInterface");
            Call(instance, _instance, "SetNetInterfaceMapping", plc, AdapterIndex(pcInterface));

            var check = Call(instance, _instance, "CheckNetInterfaceMapping")?.ToString();
            return new { name = Get(instance, "Name"), plcInterface = plc.ToString(), pcInterface = pcInterface.Trim(), check, interfaces = NetInterfaces(instance) };
        }
    }
}
