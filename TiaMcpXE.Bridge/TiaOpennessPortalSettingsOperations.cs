// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TIA Portal settings exposed by Openness (manual "Accessing general settings of the TIA Portal" and "Importing Simatic
    /// ML with inactive culture"): <c>TiaPortal.SettingsFolders</c> holds folders such as General (SearchInProject,
    /// UserInterfaceLanguage) and VCI (ProjectLanguageImportOptions), each with <c>Settings</c> of Name and Value.
    /// The settings belong to the TIA Portal installation of the user, not to a project.
    /// </summary>
    internal static class TiaOpennessPortalSettingsOperations
    {
        public static object GetSettings(object tiaPortalInstance, string folderName)
        {
            var folders = new List<object>();
            foreach (var folder in Folders(tiaPortalInstance))
            {
                var name = TiaOpennessProjectOperations.GetStringProperty(folder, "Name");
                if (!string.IsNullOrWhiteSpace(folderName) && !string.Equals(name, folderName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var settings = new List<object>();
                foreach (var setting in Settings(folder))
                {
                    var value = ReadValue(setting, out var problem);
                    settings.Add(new
                    {
                        name = TiaOpennessProjectOperations.GetStringProperty(setting, "Name"),
                        value = DescribeValue(value),
                        valueType = value?.GetType().Name,
                        writable = setting.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public)?.CanWrite ?? false,
                        error = problem
                    });
                }

                folders.Add(new { folder = name, settings });
            }

            if (folders.Count == 0 && !string.IsNullOrWhiteSpace(folderName))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "TIA Portal settings folder not found: " + folderName.Trim() + ".",
                    "TiaProject(settingsGet) without folder lists the folders.");
            }

            return new { count = folders.Count, folders };
        }

        public static object SetSetting(object tiaPortalInstance, string folderName, string settingName, string value)
        {
            if (string.IsNullOrWhiteSpace(folderName) || string.IsNullOrWhiteSpace(settingName) || value == null)
            {
                throw new ArgumentException("args.folder, args.setting and args.value are required for TiaProject(settingSet).");
            }

            object folder = null;
            foreach (var candidate in Folders(tiaPortalInstance))
            {
                if (string.Equals(TiaOpennessProjectOperations.GetStringProperty(candidate, "Name"), folderName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    folder = candidate;
                    break;
                }
            }

            object setting = null;
            foreach (var candidate in Settings(folder))
            {
                if (string.Equals(TiaOpennessProjectOperations.GetStringProperty(candidate, "Name"), settingName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    setting = candidate;
                    break;
                }
            }

            if (setting == null)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound,
                    "TIA Portal setting not found: " + folderName.Trim() + "/" + settingName.Trim() + ".",
                    "TiaProject(settingsGet) lists the folders and settings.");
            }

            var previous = ReadValue(setting, out var readProblem);
            if (readProblem != null)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError, "The current value could not be read: " + readProblem);
            }

            var converted = ConvertValue(previous, value.Trim());
            var property = setting.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
            try
            {
                property.SetValue(setting, converted, null);
            }
            catch (TargetInvocationException ex)
            {
                throw new TiaMcpException(McpErrorCodes.OpennessError,
                    "TIA Portal refused " + folderName.Trim() + "/" + settingName.Trim() + " = " + value.Trim() + ": "
                    + (ex.InnerException ?? ex).Message);
            }

            var current = ReadValue(setting, out _);
            return new
            {
                changed = !Equals(DescribeValue(previous), DescribeValue(current)),
                folder = folderName.Trim(),
                setting = settingName.Trim(),
                previousValue = DescribeValue(previous),
                value = DescribeValue(current)
            };
        }

        /// <summary>
        /// Converts <paramref name="text"/> to the type of the current value: Boolean (true/false), Int32 or an enum (number
        /// or name, e.g. ActivateInactiveCultures for ProjectLanguageImportOptions), CultureInfo (e.g. en-US).
        /// </summary>
        internal static object ConvertValue(object current, string text)
        {
            switch (current)
            {
                case bool _:
                    if (bool.TryParse(text, out var flag))
                    {
                        return flag;
                    }

                    throw new ArgumentException("args.value must be true or false.");
                case CultureInfo _:
                    try
                    {
                        return CultureInfo.GetCultureInfo(text);
                    }
                    catch (CultureNotFoundException)
                    {
                        throw new ArgumentException("args.value must be a culture name such as en-US.");
                    }

                case Enum e:
                    var enumType = e.GetType();
                    if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    {
                        return Enum.ToObject(enumType, number);
                    }

                    foreach (var name in Enum.GetNames(enumType))
                    {
                        if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
                        {
                            return Enum.Parse(enumType, name);
                        }
                    }

                    throw new ArgumentException("args.value must be one of: " + string.Join(", ", Enum.GetNames(enumType)) + ".");
                case int _:
                    if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
                    {
                        return integer;
                    }

                    // VCI/ProjectLanguageImportOptions is an Int32 holding VersionControl.ProjectLanguageImportOptions.
                    if (string.Equals(text, "ActivateInactiveCultures", StringComparison.OrdinalIgnoreCase))
                    {
                        return 1;
                    }

                    if (string.Equals(text, "DoNotActivateInactiveCultures", StringComparison.OrdinalIgnoreCase))
                    {
                        return 0;
                    }

                    throw new ArgumentException("args.value must be an integer.");
                case string _:
                    return text;
                default:
                    throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                        "Settings of type " + (current?.GetType().Name ?? "null") + " cannot be written through this operation.");
            }
        }

        internal static object DescribeValue(object value)
        {
            switch (value)
            {
                case null:
                    return null;
                case bool b:
                    return b;
                case CultureInfo culture:
                    return culture.Name;
                case Enum e:
                    return e.ToString() + " (" + Convert.ToInt64(e, CultureInfo.InvariantCulture) + ")";
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }

        private static object ReadValue(object setting, out string problem)
        {
            problem = null;
            try
            {
                return setting.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public)?.GetValue(setting, null);
            }
            catch (TargetInvocationException ex)
            {
                problem = (ex.InnerException ?? ex).Message;
                return null;
            }
        }

        private static IEnumerable<object> Folders(object tiaPortalInstance)
        {
            if (!(TiaOpennessDeviceOperations.GetPropertyValue(tiaPortalInstance, "SettingsFolders") is IEnumerable folders))
            {
                throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion,
                    "TiaPortal.SettingsFolders is not offered by the Openness of this TIA Portal version.");
            }

            foreach (var folder in folders)
            {
                if (folder != null)
                {
                    yield return folder;
                }
            }
        }

        private static IEnumerable<object> Settings(object folder)
        {
            if (folder != null && TiaOpennessDeviceOperations.GetPropertyValue(folder, "Settings") is IEnumerable settings)
            {
                foreach (var setting in settings)
                {
                    if (setting != null)
                    {
                        yield return setting;
                    }
                }
            }
        }
    }
}
