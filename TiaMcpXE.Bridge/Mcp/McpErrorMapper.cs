// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>Structured tool error returned to MCP clients as <c>isError</c> result text.</summary>
    public sealed class McpToolError
    {
        public string Code { get; set; }

        public string Message { get; set; }

        public string Hint { get; set; }

        public string ExceptionType { get; set; }

        public object Details { get; set; }
    }

    /// <summary>
    /// Maps bridge / Openness exceptions to stable error codes (<see cref="McpErrorCodes"/>) with actionable hints.
    /// Order: explicit <see cref="TiaMcpException"/> codes, known exception types, session loss, then English and
    /// German message keywords (TIA Portal may report errors in its UI language).
    /// </summary>
    public static class McpErrorMapper
    {
        private static readonly Regex LegacyCodePrefix = new Regex("^(?<code>[A-Z][A-Z_]+): (?<message>.*)$", RegexOptions.Singleline);

        private static readonly (string Code, string[] Keywords)[] MessageRules =
        {
            // Projects.Open of a project another TIA Portal process holds (TIA Portal V21, English UI).
            (McpErrorCodes.ProjectInUse, new[] { "has already been opened by user" }),
            (McpErrorCodes.OnlineMode, new[] { "online mode", "go offline", "online-modus", "onlinemodus", "online-betrieb" }),
            (McpErrorCodes.NotConsistent, new[] { "not consistent", "inconsistent", "inkonsistent", "nicht konsistent" }),
            (McpErrorCodes.KnowHowProtected, new[] { "know-how protect", "know-how-schutz", "know-how-geschützt" }),
            (McpErrorCodes.AlreadyExists, new[] { "already exists", "already contains an object with the same", "existiert bereits", "bereits vorhanden" }),
            (McpErrorCodes.NotConnected, new[] { "not connected to an active tia portal session", "bridge is not connected", "no active tia portal session" }),
            (McpErrorCodes.NotFound, new[] { "not found", "does not exist", "nicht gefunden", "existiert nicht", "not in project library", "no network interface candidate matches", "not in global library", "no element '" }),
            (McpErrorCodes.PermissionDenied, new[] { "access denied", "zugriff verweigert", "denied" }),
            (McpErrorCodes.OperationNotSupported, new[] { "not supported", "nicht unterstützt", "not available" })
        };

        /// <summary>Hints per code; they reference tools in ToolName(operation) notation.</summary>
        internal static readonly IReadOnlyDictionary<string, string> StaticHints = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [McpErrorCodes.NotConnected] = "Attach a session: TiaInstance(list), then TiaInstance(attach) with a processId (or TiaInstance(start)).",
            [McpErrorCodes.SessionLost] = "The TIA Portal process ended or its Openness session broke. Re-attach: TiaInstance(list), then TiaInstance(attach).",
            [McpErrorCodes.NotConsistent] = "Compile first: TiaPlcSoftware(compile) for PLC objects (with name for one block) or TiaProject(compile), then retry.",
            [McpErrorCodes.OnlineMode] = "The PLC is connected online in TIA Portal: go offline with TiaDevice(goOffline) (or in TIA Portal), then retry.",
            [McpErrorCodes.AlreadyExists] = "Use another name or target, or remove the existing object or file first.",
            [McpErrorCodes.KnowHowProtected] = "Know-how protected objects cannot be changed via Openness until they are unprotected; an export holds only their public interface.",
            [McpErrorCodes.NotFound] = "Check the key with the matching list operation, e.g. TiaProject(list), TiaDevice(list) or TiaPlcSoftware(list).",
            [McpErrorCodes.NoOpenProject] = "Open or create a project first: TiaProject(open) or TiaProject(create). To only read a project file, TiaProjectFile needs no open project.",
            [McpErrorCodes.AmbiguousProject] = "Pass path (project name, file path or index from TiaProject(list)).",
            [McpErrorCodes.Cancelled] = "The call was cancelled; repeat it if still needed.",
            [McpErrorCodes.ProjectInUse] = "Another TIA Portal instance has this project open: TiaInstance(list) shows projectPath per instance; work there with TiaInstance(attach) or TiaInstance(use). TiaProjectFile reads its saved state without any instance.",
            [McpErrorCodes.VersionNotInstalled] = "TiaInstance(versions) lists the installed TIA Portal versions with Openness."
        };

        /// <summary>Maps an exception (any wrapper depth) to a tool error.</summary>
        public static McpToolError Map(Exception exception, string toolName = null, string operation = null)
        {
            var ex = TiaOpennessExceptionClassifier.Unwrap(exception) ?? exception;
            var error = new McpToolError
            {
                Message = FormatMessage(ex),
                ExceptionType = ex?.GetType().Name
            };

            switch (ex)
            {
                case TiaMcpException tme:
                    error.Code = tme.Code;
                    error.Hint = tme.Hint ?? HintFor(tme.Code, toolName, operation);
                    error.Details = tme.Details;
                    error.ExceptionType = null;
                    return error;
                case DeviceCreateFailureException dce:
                    error.Code = dce.Code;
                    error.Details = new { attemptedTypeIdentifier = dce.AttemptedTypeIdentifier, possibleCauses = dce.PossibleCauses };
                    error.ExceptionType = null;
                    return error;
                case McpToolInvocationException mie:
                    var legacy = LegacyCodePrefix.Match(mie.Message ?? string.Empty);
                    error.Code = legacy.Success ? legacy.Groups["code"].Value : McpErrorCodes.InvalidArgument;
                    error.Message = legacy.Success ? legacy.Groups["message"].Value : mie.Message;
                    error.Hint = HintFor(error.Code, toolName, operation);
                    error.ExceptionType = null;
                    return error;
                case OperationCanceledException _:
                    error.Code = McpErrorCodes.Cancelled;
                    break;
                case TimeoutException _:
                    error.Code = McpErrorCodes.Timeout;
                    break;
                case FileNotFoundException _:
                case DirectoryNotFoundException _:
                    error.Code = McpErrorCodes.NotFound;
                    break;
                case ArgumentException _:
                case FormatException _:
                case JsonException _:
                    error.Code = McpErrorCodes.InvalidArgument;
                    break;
            }

            if (error.Code == null && TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                error.Code = McpErrorCodes.SessionLost;
            }

            if (error.Code == null)
            {
                var typeName = ex?.GetType().Name ?? string.Empty;
                if (typeName == "EngineeringSecurityException")
                {
                    error.Code = McpErrorCodes.PermissionDenied;
                    if (error.Hint == null && IsOpennessAccessTimeout(ex?.Message))
                    {
                        error.Hint = OpennessAccessTimeoutHint;
                    }
                }
                else if (typeName == "EngineeringNotSupportedException")
                {
                    error.Code = McpErrorCodes.OperationNotSupported;
                }
                else if (TiaOpennessExceptionClassifier.IsObjectDisposed(ex))
                {
                    error.Code = McpErrorCodes.NotFound;
                    error.Hint = "The TIA object no longer exists (deleted or replaced earlier, or a stale reference); the session is still connected. List the objects again and retry.";
                    return error;
                }
            }

            if (error.Code == null && IsWrongPassword(ex?.Message))
            {
                error.Code = McpErrorCodes.PermissionDenied;
                error.Hint = WrongPasswordHint;
            }

            if (error.Code == null)
            {
                error.Code = MapMessage(ex?.Message);
            }

            if (error.Code == null)
            {
                error.Code = TiaOpennessExceptionClassifier.IsOpennessException(ex) || IsOpennessCallFailure(ex?.Message)
                    ? McpErrorCodes.OpennessError
                    : McpErrorCodes.InternalError;
            }

            error.Hint = error.Hint ?? HintFor(error.Code, toolName, operation);
            return error;
        }

        /// <summary>Message-keyword classification (EN/DE); null when no rule matches.</summary>
        public static string MapMessage(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return null;
            }

            foreach (var rule in MessageRules)
            {
                if (rule.Keywords.Any(k => message.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return rule.Code;
                }
            }

            return null;
        }

        /// <summary>Client-facing message of an (unwrapped) exception, including one level of inner detail.</summary>
        public static string FormatMessage(Exception ex)
        {
            if (ex == null)
            {
                return "Unknown error.";
            }

            var message = ex.Message ?? ex.GetType().Name;
            if (ex is TiaMcpException || ex is McpToolInvocationException || ex is DeviceCreateFailureException)
            {
                return message;
            }

            var inner = ex.InnerException == null ? null : TiaOpennessExceptionClassifier.Unwrap(ex.InnerException);
            if (inner != null && !string.IsNullOrWhiteSpace(inner.Message) && message.IndexOf(inner.Message, StringComparison.Ordinal) < 0)
            {
                message += " | Inner: " + inner.Message;
            }

            return message;
        }

        internal static string HintFor(string code, string toolName, string operation)
        {
            if (code == null)
            {
                return null;
            }

            if (code == McpErrorCodes.InvalidArgument && !string.IsNullOrWhiteSpace(toolName))
            {
                // A failed help call itself must not point to "topic=help".
                var isHelp = string.Equals(operation?.Trim(), McpToolRegistry.HelpOperation, StringComparison.OrdinalIgnoreCase);
                return "Call " + toolName + " with operation help"
                    + (string.IsNullOrWhiteSpace(operation) || isHelp ? string.Empty : " and topic=" + operation.Trim())
                    + (isHelp ? " and no topic to list its operations." : " for required arguments.");
            }

            if (code == McpErrorCodes.PermissionDenied && TiaOpennessGroup.ForCurrentProcess.IsMember == false)
            {
                return TiaOpennessGroup.ForCurrentProcess.Guidance;
            }

            return StaticHints.TryGetValue(code, out var hint) ? hint : null;
        }

        internal const string WrongPasswordHint =
            "TIA Portal refused the password. After a wrong password it also refuses the right one for a short time: wait a few "
            + "seconds before the next try. Nothing was changed.";

        /// <summary>True for the texts TIA Portal answers to a wrong password (safety program, know-how protection).</summary>
        internal static bool IsWrongPassword(string message)
        {
            return !string.IsNullOrEmpty(message)
                && (message.IndexOf("password was supplied", StringComparison.OrdinalIgnoreCase) >= 0
                    || message.IndexOf("password used was rejected", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>An Openness error text that a wrapping exception carries on (e.g. "Failed to set 'X': Error when calling method ...").</summary>
        internal static bool IsOpennessCallFailure(string message)
        {
            return !string.IsNullOrEmpty(message)
                && message.IndexOf("Error when calling method '", StringComparison.Ordinal) >= 0
                && message.IndexOf("of type 'Siemens.Engineering", StringComparison.Ordinal) >= 0;
        }

        internal const string OpennessAccessTimeoutHint =
            "TIA Portal waited for the user and got no answer: the \"Openness access\" dialog of TIA Portal, or the Windows prompt "
            + "\"TIA Portal Openness Firewall\" (User Account Control) that follows \"Yes to all\", was not answered in time. Ask the user "
            + "to answer both on the PC (they can lie behind other windows), then repeat the call.";

        /// <summary>True for the Openness security error of an access request that nobody answered in time.</summary>
        internal static bool IsOpennessAccessTimeout(string message)
        {
            return !string.IsNullOrEmpty(message)
                && message.IndexOf("Security error", StringComparison.OrdinalIgnoreCase) >= 0
                && message.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
