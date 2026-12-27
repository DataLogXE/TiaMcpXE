// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Shared handling of Openness download configurations (Siemens.Engineering.Download): builds the
    /// DownloadConfigurationDelegate callbacks, answers each DownloadConfiguration with a fixed policy and logs it, and
    /// validates download target addresses.
    /// </summary>
    public static class TiaOpennessDownloadSupport
    {
        /// <summary>
        /// CurrentSelection values chosen before the download, in priority order (Openness V21 manual, "Downloading to
        /// PLC devices"): consistent/full download, overwrite, accept differences and continue; for a station upload
        /// TryUpload (consistent upload of data from missing products).
        /// </summary>
        internal static readonly string[] PreDownloadSelectionPriority =
        {
            "ConsistentDownload", "DownloadAllBlocks", "Download", "Overwrite", "Load", "AcceptAll", "ContinueDownloading",
            "StopAll", "StopModule", "StopHSystem", "LoadData", "TryUpload"
        };

        /// <summary>
        /// CurrentSelection values chosen after the download: start the modules / runtime again and wait for the reboot of a
        /// PC station (WaitOnReboot). SwitchBackupToPrimary keeps NoAction: the download never swaps the roles of an R/H system.
        /// </summary>
        internal static readonly string[] PostDownloadSelectionPriority = { "StartModule", "AcceptAll", "Wait", "NoAction" };

        /// <summary>
        /// Credentials the caller passed for a protected CPU. Openness V21 asks for them through configuration objects
        /// (download and upload: *PasswordConfiguration.SetPassword; online: OnlineReadAccessPassword and
        /// OnlineAuthenticationConfiguration with OnlineCredentials Name, Type and SetPassword). The manual ("Downloading to
        /// PLC devices") lists the PLC protection passwords, the block binding password and the PLC Master Secret password as
        /// separate password types, so each has its own argument: Password answers module access (read / write access) and
        /// user authentication, MasterSecretPassword answers PlcMasterSecretPassword and BlockBindingPassword answers
        /// BlockBindingPassword. A request is never answered with the password of another kind. The passwords never appear in
        /// a result or log.
        /// </summary>
        public sealed class CpuCredentials
        {
            public string Password;
            public string UserName;
            public string UserType;
            public string MasterSecretPassword;
            public string BlockBindingPassword;

            public bool HasPassword => !string.IsNullOrEmpty(Password);

            internal static CpuCredentials From(
                string password, string userName, string userType, string masterSecretPassword = null, string blockBindingPassword = null)
            {
                return string.IsNullOrEmpty(password) && string.IsNullOrWhiteSpace(userName)
                    && string.IsNullOrEmpty(masterSecretPassword) && string.IsNullOrEmpty(blockBindingPassword)
                    ? null
                    : new CpuCredentials
                    {
                        Password = password,
                        UserName = userName?.Trim(),
                        UserType = userType?.Trim(),
                        MasterSecretPassword = masterSecretPassword,
                        BlockBindingPassword = blockBindingPassword
                    };
            }

            internal System.Security.SecureString SecurePassword()
            {
                return ToSecureString(Password);
            }

            /// <summary>UserType for OnlineCredentials: the given name, else ProjectUser with a user name, else PasswordOnly.</summary>
            internal string EffectiveUserType()
            {
                if (!string.IsNullOrWhiteSpace(UserType))
                {
                    return UserType;
                }

                return string.IsNullOrWhiteSpace(UserName) ? "PasswordOnly" : "ProjectUser";
            }
        }

        /// <summary>Prefix of the logged action of a password request that got no matching password.</summary>
        internal const string PasswordRequiredAction = "passwordRequired";

        /// <summary>Prefix of the logged action of a user authentication request without credentials.</summary>
        internal const string CredentialsRequiredAction = "credentialsRequired";

        /// <summary>Prefix of the logged action of a credential request whose answer TIA rejected.</summary>
        internal const string CredentialErrorAction = "error: ";

        private static System.Security.SecureString ToSecureString(string text)
        {
            var secure = new System.Security.SecureString();
            foreach (var c in text ?? string.Empty)
            {
                secure.AppendChar(c);
            }

            secure.MakeReadOnly();
            return secure;
        }

        /// <summary>
        /// The caller argument that answers a password configuration, by its type name: masterSecretPassword for
        /// PlcMasterSecretPassword, blockBindingPassword for BlockBindingPassword, else password (module read / write access,
        /// PasswordReadAccess, OnlineReadAccessPassword).
        /// </summary>
        internal static string PasswordArgumentFor(string configurationTypeName)
        {
            switch (configurationTypeName)
            {
                case "PlcMasterSecretPassword":
                    return "masterSecretPassword";
                case "BlockBindingPassword":
                    return "blockBindingPassword";
                default:
                    return "password";
            }
        }

        private static string PasswordFor(CpuCredentials credentials, string argument)
        {
            if (credentials == null)
            {
                return null;
            }

            switch (argument)
            {
                case "masterSecretPassword":
                    return credentials.MasterSecretPassword;
                case "blockBindingPassword":
                    return credentials.BlockBindingPassword;
                default:
                    return credentials.Password;
            }
        }

        /// <summary>
        /// Answers a configuration that asks for credentials: SetPassword(SecureString) for password configurations with the
        /// password of the matching kind (<see cref="PasswordArgumentFor"/>), and for OnlineAuthenticationConfiguration the
        /// OnlineCredentials (Name, Type, SetPassword). Returns the logged action ("passwordSet", "credentialsSet (...)",
        /// "passwordRequired", "passwordRequired (pass ...)", "credentialsRequired (...)" or "error: ..."), or null when the
        /// configuration asks for no credentials.
        /// </summary>
        internal static string AnswerCredentials(object configuration, CpuCredentials credentials)
        {
            var type = configuration.GetType();
            var onlineCredentials = type.GetProperty("OnlineCredentials", BindingFlags.Instance | BindingFlags.Public)?.GetValue(configuration, null);
            var setPassword = type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "SetPassword" && m.GetParameters().Length == 1);
            if (onlineCredentials == null && setPassword == null)
            {
                return null;
            }

            if (onlineCredentials != null && (credentials == null || (!credentials.HasPassword && string.IsNullOrWhiteSpace(credentials.UserName))))
            {
                return CredentialsRequiredAction + " (pass userName, password, userType)";
            }

            var argument = onlineCredentials != null ? "password" : PasswordArgumentFor(type.Name);
            var password = PasswordFor(credentials, argument);
            if (onlineCredentials == null && string.IsNullOrEmpty(password))
            {
                // Never answered with the password of another kind (e.g. the CPU access password as PLC Master Secret).
                return argument == "password" ? PasswordRequiredAction : PasswordRequiredAction + " (pass " + argument + ")";
            }

            try
            {
                if (onlineCredentials != null)
                {
                    var credentialType = onlineCredentials.GetType();
                    if (!string.IsNullOrWhiteSpace(credentials.UserName))
                    {
                        credentialType.GetProperty("Name")?.SetValue(onlineCredentials, credentials.UserName, null);
                    }

                    var typeProperty = credentialType.GetProperty("Type");
                    var userType = credentials.EffectiveUserType();
                    if (typeProperty != null && typeProperty.PropertyType.IsEnum)
                    {
                        var name = Enum.GetNames(typeProperty.PropertyType).FirstOrDefault(n => string.Equals(n, userType, StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException("userType must be one of: " + string.Join(", ", Enum.GetNames(typeProperty.PropertyType)) + ".");
                        typeProperty.SetValue(onlineCredentials, Enum.Parse(typeProperty.PropertyType, name), null);
                    }

                    if (credentials.HasPassword)
                    {
                        credentialType.GetMethod("SetPassword")?.Invoke(onlineCredentials, new object[] { credentials.SecurePassword() });
                    }

                    return "credentialsSet (" + userType + (string.IsNullOrWhiteSpace(credentials.UserName) ? string.Empty : ", " + credentials.UserName) + ")";
                }

                setPassword.Invoke(configuration, new object[] { ToSecureString(password) });
                return "passwordSet";
            }
            catch (TargetInvocationException ex)
            {
                // Reported, not swallowed: the configuration log carries it, CredentialIssues lists it, and the call gets a notice.
                var message = (ex.InnerException ?? ex).Message;
                TiaMcpCallContext.AddNotice(type.Name + " rejected the " + argument + " argument: " + message);
                return CredentialErrorAction + message;
            }
        }

        /// <summary>
        /// Credential requests of a configuration log that got no matching credentials or whose answer TIA rejected, e.g.
        /// "PlcMasterSecretPassword: passwordRequired (pass masterSecretPassword)". Empty when every request was answered.
        /// </summary>
        internal static string[] CredentialIssues(IEnumerable<ConfigurationLogEntry> log)
        {
            return (log ?? Enumerable.Empty<ConfigurationLogEntry>())
                .Where(e => e?.Action != null
                    && (e.Action.StartsWith(PasswordRequiredAction, StringComparison.Ordinal)
                        || e.Action.StartsWith(CredentialsRequiredAction, StringComparison.Ordinal)
                        || e.Action.StartsWith(CredentialErrorAction, StringComparison.Ordinal)))
                .Select(e => e.Type + ": " + e.Action)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>
        /// Runs a download or upload call; when it fails after credential requests stayed unanswered or were rejected, the
        /// error names those requests and the matching arguments instead of only the Openness abort message.
        /// </summary>
        internal static T RunReportingCredentialIssues<T>(Func<T> call, List<ConfigurationLogEntry> log, string operation)
        {
            try
            {
                return call();
            }
            catch (Exception ex) when (!(ex is TiaMcpException) && CredentialIssues(log).Length > 0)
            {
                throw new TiaMcpException(
                    McpErrorCodes.PermissionDenied,
                    operation + " failed after credential requests were not answered: " + string.Join("; ", CredentialIssues(log)) + ". "
                    + (ex.InnerException ?? ex).Message,
                    "Pass the password of each requested kind: password (CPU access / read access), masterSecretPassword (PLC Master Secret), "
                    + "blockBindingPassword (block binding); a password is never reused for another kind.",
                    ex);
            }
        }

        /// <summary>Logged action of a web application the caller left out with skipWebApplications.</summary>
        internal const string SkippedWebApplication = "skipped";

        /// <summary>One answered download configuration for the result log.</summary>
        internal sealed class ConfigurationLogEntry
        {
            public string Phase;
            public string Type;

            /// <summary>Name of the object the configuration is about (web applications); null for the others.</summary>
            public string Name;
            public string Message;
            public string Action;
            public string Value;
            public string[] Options;
        }

        /// <summary>
        /// Download selections the caller chose (manual "Running and stopping PLC" and "Downloading User Management data"):
        /// startAfterDownload false answers StartModules with NoAction; userManagementData keep, update or reset answers
        /// UserManagementDownload; waitOnReboot answers WaitOnReboot of a PC station. Null when nothing was chosen.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> PlcDownloadSelections(
            bool? startAfterDownload, string userManagementData, bool? waitOnReboot = null)
        {
            var selections = new Dictionary<string, string>(StringComparer.Ordinal);
            if (startAfterDownload.HasValue)
            {
                selections["StartModules"] = startAfterDownload.Value ? "StartModule" : "NoAction";
                selections["StartBackupModules"] = selections["StartModules"];
            }

            if (waitOnReboot.HasValue)
            {
                selections["WaitOnReboot"] = waitOnReboot.Value ? "Wait" : "NoAction";
            }

            if (!string.IsNullOrWhiteSpace(userManagementData))
            {
                switch (userManagementData.Trim().ToLowerInvariant())
                {
                    case "keep":
                        selections["UserManagementDownload"] = "KeepOnlineUserManagementData";
                        break;
                    case "update":
                        selections["UserManagementDownload"] = "UpdateUserManagementDataButKeepOnlinePassword";
                        break;
                    case "reset":
                        selections["UserManagementDownload"] = "DownloadAllUserManagementDataResetToProject";
                        break;
                    default:
                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "userManagementData must be keep, update or reset, not '" + userManagementData + "'.");
                }
            }

            return selections.Count == 0 ? null : selections;
        }

        /// <summary>Picks the first value of <paramref name="priority"/> that the enum offers; null when none matches.</summary>
        internal static string ChooseSelection(IEnumerable<string> available, IEnumerable<string> priority)
        {
            var names = available.ToList();
            return priority.FirstOrDefault(p => names.Any(n => string.Equals(n, p, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>
        /// Answers one DownloadConfiguration: check configurations are checked, selection configurations get the first
        /// matching value of the phase priority, password configurations get the caller's credentials (or are reported), any
        /// other configuration is information only.
        /// </summary>
        internal static ConfigurationLogEntry Handle(
            object configuration, bool postDownload, CpuCredentials credentials = null, bool simulationTarget = false,
            IReadOnlyDictionary<string, string> selections = null, IReadOnlyCollection<string> skippedWebApplications = null)
        {
            var type = configuration.GetType();
            var entry = new ConfigurationLogEntry
            {
                Phase = postDownload ? "post" : "pre",
                Type = type.Name,
                Message = TiaOpennessProjectOperations.GetStringProperty(configuration, "Message")
            };

            var checkedProperty = type.GetProperty("Checked", BindingFlags.Instance | BindingFlags.Public);
            if (checkedProperty != null && checkedProperty.CanWrite && checkedProperty.PropertyType == typeof(bool))
            {
                // DownloadWebApplication, UpdateWebApplication and DeleteWebApplication (View of Things) name their application.
                if (type.Name.IndexOf("WebApplication", StringComparison.Ordinal) >= 0)
                {
                    entry.Name = TiaOpennessProjectOperations.GetStringProperty(configuration, "Name");
                    if (skippedWebApplications != null && skippedWebApplications.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        checkedProperty.SetValue(configuration, false, null);
                        entry.Action = SkippedWebApplication;
                        entry.Value = "false";
                        return entry;
                    }
                }

                checkedProperty.SetValue(configuration, true, null);
                entry.Action = "checked";
                entry.Value = "true";
                return entry;
            }

            var selection = type.GetProperty("CurrentSelection", BindingFlags.Instance | BindingFlags.Public);
            if (selection != null && selection.CanWrite && selection.PropertyType.IsEnum)
            {
                entry.Options = Enum.GetNames(selection.PropertyType);
                // A selection the caller asked for (e.g. StartModules: NoAction, UserManagementDownload) wins over the policy.
                if (selections != null && selections.TryGetValue(type.Name, out var requested))
                {
                    var offered = ChooseSelection(entry.Options, new[] { requested });
                    if (offered != null)
                    {
                        selection.SetValue(configuration, Enum.Parse(selection.PropertyType, offered, true), null);
                        entry.Action = "selected";
                        entry.Value = offered;
                        return entry;
                    }

                    entry.Action = "kept (" + requested + " not offered)";
                    entry.Value = Convert.ToString(selection.GetValue(configuration, null), CultureInfo.InvariantCulture);
                    return entry;
                }

                // TargetForSoftware (manual "Downloading to PLC devices"): CPU or PlcSimulationAdvanced, by the PG/PC interface.
                var choice = string.Equals(type.Name, "TargetForSoftware", StringComparison.Ordinal)
                    ? ChooseSelection(entry.Options, new[] { simulationTarget ? "PlcSimulationAdvanced" : "CPU" })
                    : ChooseSelection(entry.Options, postDownload ? PostDownloadSelectionPriority : PreDownloadSelectionPriority);
                if (choice == null)
                {
                    entry.Action = "kept";
                    entry.Value = Convert.ToString(selection.GetValue(configuration, null), CultureInfo.InvariantCulture);
                    return entry;
                }

                selection.SetValue(configuration, Enum.Parse(selection.PropertyType, choice, true), null);
                entry.Action = "selected";
                entry.Value = choice;
                return entry;
            }

            var credentialAction = AnswerCredentials(configuration, credentials);
            if (credentialAction != null)
            {
                entry.Action = credentialAction;
                return entry;
            }

            entry.Action = "info";
            return entry;
        }

        /// <summary>
        /// Builds a DownloadConfigurationDelegate (or any single-parameter void delegate) that forwards each configuration
        /// to <see cref="Handle"/> and appends the log entry to <paramref name="log"/>.
        /// </summary>
        internal static Delegate CreateDelegate(
            Type delegateType, bool postDownload, List<ConfigurationLogEntry> log, CpuCredentials credentials = null, bool simulationTarget = false,
            IReadOnlyDictionary<string, string> selections = null,
            IReadOnlyCollection<string> skippedWebApplications = null)
        {
            var invoke = delegateType.GetMethod("Invoke")
                ?? throw new InvalidOperationException(delegateType.Name + " has no Invoke method.");
            var parameterType = invoke.GetParameters().Single().ParameterType;
            var parameter = Expression.Parameter(parameterType, "configuration");
            Action<object> handler = configuration => log.Add(Handle(configuration, postDownload, credentials, simulationTarget, selections, skippedWebApplications));
            var body = Expression.Invoke(Expression.Constant(handler), Expression.Convert(parameter, typeof(object)));
            return Expression.Lambda(delegateType, body, parameter).Compile();
        }

        /// <summary>True for 127.0.0.0/8, ::1 and localhost, the address of the local WinCC Unified simulation runtime.</summary>
        internal static bool IsLoopbackTarget(string address)
        {
            var trimmed = (address ?? string.Empty).Trim();
            if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
        }

        /// <summary>Parses "Software", "Hardware,Software" or "SoftwareOnlyChanges" into the DownloadOptions flags enum.</summary>
        internal static object ParseDownloadOptions(Type optionsType, string options)
        {
            var text = string.IsNullOrWhiteSpace(options) ? "Software" : options.Trim();
            var parts = text.Split(new[] { ',', '|', '+', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            long value = 0;
            foreach (var part in parts)
            {
                var name = Enum.GetNames(optionsType).FirstOrDefault(n => string.Equals(n, part.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException(
                        "Unknown download option '" + part + "'. Valid: " + string.Join(", ", Enum.GetNames(optionsType)) + ".");
                value |= Convert.ToInt64(Enum.Parse(optionsType, name), CultureInfo.InvariantCulture);
            }

            return Enum.ToObject(optionsType, value);
        }
    }
}
