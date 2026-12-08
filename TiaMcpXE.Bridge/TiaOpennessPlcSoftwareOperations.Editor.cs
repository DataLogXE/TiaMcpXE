// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Opens a block, PLC data type or tag table in its editor of the TIA Portal user interface (manual "Starting the block
    /// editor" and "Starting the PLC Tags editor": <c>PlcBlock.ShowInEditor</c>, <c>PlcType.ShowInEditor</c>,
    /// <c>PlcTagTable.ShowInEditor</c>). Needs an instance with user interface.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        public static object ShowPlcObjectInEditor(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string name,
            string groupPath)
        {
            var kind = KindByName(objectKind);
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for " + kind.BridgeMethodPrefix + ".editor.open.");
            }

            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind.BridgeMethodPrefix + ".editor.open", out var deviceName);
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var item = FindItemRecursive(startGroup, name.Trim(), kind, out var foundGroupPath, NormalizeGroupPath(groupPath));
            if (item == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    kind.Kind + " not found: " + name.Trim() + ".",
                    "TiaPlcSoftware(list) shows the names.");
            }

            ShowInEditor(item, null, kind.Kind + " '" + name.Trim() + "'");
            return new { opened = true, kind = kind.Kind, name = name.Trim(), device = deviceName, groupPath = foundGroupPath };
        }

        /// <summary>
        /// Calls <c>ShowInEditor</c> (or another editor method) on <paramref name="target"/>; <paramref name="view"/> is parsed
        /// into the enum type of the method's single parameter (Siemens.Engineering.HW.View for devices and projects).
        /// </summary>
        internal static void ShowInEditor(object target, string view, string what, string methodName = "ShowInEditor")
        {
            var withView = view != null;
            MethodInfo method = null;
            foreach (var candidate in target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (candidate.Name == methodName && candidate.GetParameters().Length == (withView ? 1 : 0))
                {
                    method = candidate;
                    break;
                }
            }

            if (method == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotSupportedInVersion,
                    target.GetType().Name + "." + methodName + " is not offered by the Openness of this TIA Portal version.");
            }

            var arguments = new object[0];
            if (withView)
            {
                var enumType = method.GetParameters()[0].ParameterType;
                if (!enumType.IsEnum || !TryParseEnumName(enumType, view, out var value))
                {
                    throw new ArgumentException("args.view must be one of: " + string.Join(", ", Enum.GetNames(enumType)) + ".");
                }

                arguments = new[] { value };
            }

            try
            {
                method.Invoke(target, arguments);
            }
            catch (TargetInvocationException ex)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "TIA Portal did not open " + what + " in the editor: " + DescribeOpennessError(ex.InnerException ?? ex),
                    "Editors open only in an instance with user interface (TiaInstance(info) mode WithUserInterface or Attach to a visible TIA Portal).");
            }
        }

        private static bool TryParseEnumName(Type enumType, string text, out object value)
        {
            foreach (var enumName in Enum.GetNames(enumType))
            {
                if (string.Equals(enumName, (text ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    value = Enum.Parse(enumType, enumName);
                    return true;
                }
            }

            value = null;
            return false;
        }
    }
}
