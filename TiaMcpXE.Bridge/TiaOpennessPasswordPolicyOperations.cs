// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Project password policy via <c>Project.GetService&amp;lt;Umac.PasswordPolicyConfigurator&amp;gt;</c> (TIA V21: type in Siemens.Engineering.Base, reflection).
    /// </summary>
    internal static class TiaOpennessPasswordPolicyOperations
    {
        private const string PasswordPolicyConfiguratorTypeV21 = "Siemens.Engineering.Umac.PasswordPolicyConfigurator";

        private const string PasswordPolicyConfiguratorTypeLegacy = "Siemens.Engineering.PasswordPolicyConfigurator";

        private static readonly string[] SetArgumentKeys =
        {
            "includesLowerCaseAndUpperCaseCharacters",
            "minimumNumericCharacterLength",
            "minimumLength",
            "minimumSpecialCharacterLength",
            "enablePasswordAging",
            "passwordValidity",
            "passwordValidityPrewarningTime",
            "minimumUserPasswordsBlockedForReuse"
        };

        public static object GetPasswordPolicy(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var cfg = ResolvePasswordPolicyConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var t = cfg.GetType();

            return new
            {
                includesLowerCaseAndUpperCaseCharacters = ReadBool(t, cfg, "IncludesLowerCaseAndUpperCaseCharacters"),
                minimumNumericCharacterLength = ReadInt16(t, cfg, "MinimumNumericCharacterLength"),
                minimumLength = ReadInt16(t, cfg, "MinimumLength"),
                minimumSpecialCharacterLength = ReadInt16(t, cfg, "MinimumSpecialCharacterLength"),
                enablePasswordAging = ReadBool(t, cfg, "EnablePasswordAging"),
                passwordValidity = ReadInt16(t, cfg, "PasswordValidity"),
                passwordValidityPrewarningTime = ReadInt16(t, cfg, "PasswordValidityPrewarningTime"),
                minimumUserPasswordsBlockedForReuse = ReadInt16(t, cfg, "MinimumUserPasswordsBlockedForReuse")
            };
        }

        public static object SetPasswordPolicy(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            StringLookupArgs args)
        {
            if (args == null)
            {
                throw new ArgumentNullException(nameof(args));
            }

            var any = false;
            foreach (var k in SetArgumentKeys)
            {
                if (args.HasArgument(k))
                {
                    any = true;
                    break;
                }
            }

            if (!any)
            {
                throw new ArgumentException(
                    "Provide at least one policy field to set (e.g. minimumLength, enablePasswordAging). See tools/list inputSchema for tia.project.password_policy.set.");
            }

            var cfg = ResolvePasswordPolicyConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var type = cfg.GetType();

            if (args.HasArgument("includesLowerCaseAndUpperCaseCharacters"))
            {
                WriteBool(type, cfg, "IncludesLowerCaseAndUpperCaseCharacters", args.AsBool("includesLowerCaseAndUpperCaseCharacters"));
            }

            if (args.HasArgument("minimumNumericCharacterLength"))
            {
                WriteInt16(type, cfg, "MinimumNumericCharacterLength", ParseInt16(args, "minimumNumericCharacterLength"));
            }

            if (args.HasArgument("minimumLength"))
            {
                WriteInt16(type, cfg, "MinimumLength", ParseInt16(args, "minimumLength"));
            }

            if (args.HasArgument("minimumSpecialCharacterLength"))
            {
                WriteInt16(type, cfg, "MinimumSpecialCharacterLength", ParseInt16(args, "minimumSpecialCharacterLength"));
            }

            if (args.HasArgument("enablePasswordAging"))
            {
                WriteBool(type, cfg, "EnablePasswordAging", args.AsBool("enablePasswordAging"));
            }

            if (args.HasArgument("passwordValidity"))
            {
                WriteInt16(type, cfg, "PasswordValidity", ParseInt16(args, "passwordValidity"));
            }

            if (args.HasArgument("passwordValidityPrewarningTime"))
            {
                WriteInt16(type, cfg, "PasswordValidityPrewarningTime", ParseInt16(args, "passwordValidityPrewarningTime"));
            }

            if (args.HasArgument("minimumUserPasswordsBlockedForReuse"))
            {
                WriteInt16(type, cfg, "MinimumUserPasswordsBlockedForReuse", ParseInt16(args, "minimumUserPasswordsBlockedForReuse"));
            }

            return GetPasswordPolicy(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
        }

        private static object ResolvePasswordPolicyConfigurator(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var cfgType = asm.GetType(PasswordPolicyConfiguratorTypeV21, throwOnError: false)
                            ?? asm.GetType(PasswordPolicyConfiguratorTypeLegacy, throwOnError: false);
            if (cfgType == null)
            {
                throw new InvalidOperationException(
                    "Type not found: tried " + PasswordPolicyConfiguratorTypeV21 + " and " + PasswordPolicyConfiguratorTypeLegacy
                    + ". Requires a TIA Openness build that exposes PasswordPolicyConfigurator.");
            }

            var cfg = TiaOpennessEngineeringGetService.Invoke(project, cfgType);
            if (cfg == null)
            {
                throw new InvalidOperationException(
                    "GetService<PasswordPolicyConfigurator>() returned null. Password policy may be unavailable for this project or Openness version.");
            }

            return cfg;
        }

        private static PropertyInfo RequireProperty(Type t, string name)
        {
            var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                throw new InvalidOperationException("Property not found on PasswordPolicyConfigurator: " + name);
            }

            return p;
        }

        private static bool ReadBool(Type t, object o, string name)
        {
            var p = RequireProperty(t, name);
            try
            {
                var v = p.GetValue(o, null);
                return v != null && Convert.ToBoolean(v, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static short ReadInt16(Type t, object o, string name)
        {
            var p = RequireProperty(t, name);
            try
            {
                var v = p.GetValue(o, null);
                if (v == null)
                {
                    return 0;
                }

                return Convert.ToInt16(v, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static void WriteBool(Type t, object o, string name, bool value)
        {
            var p = RequireProperty(t, name);
            try
            {
                p.SetValue(o, value, null);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static void WriteInt16(Type t, object o, string name, short value)
        {
            var p = RequireProperty(t, name);
            try
            {
                p.SetValue(o, value, null);
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }
        }

        private static short ParseInt16(StringLookupArgs args, string key)
        {
            if (!args.TryGetRaw(key, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                throw new ArgumentException("Argument " + key + " requires a numeric value when present.");
            }

            if (!short.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var s))
            {
                throw new ArgumentException("Argument " + key + " must be a valid 16-bit integer (short).");
            }

            return s;
        }

        private static InvalidOperationException UnwrapInvocation(TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            return new InvalidOperationException(inner.Message, inner);
        }
    }
}
