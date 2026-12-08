// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Checks for WinCC Unified JavaScript that the TIA compiler accepts but runtime rejects: system functions called
    /// without their object (<c>ChangeScreen(...)</c> instead of <c>HMIRuntime.UI.SysFct.ChangeScreen(...)</c>), and
    /// builds the script for a single system function call (<c>itemEventCreate</c> with <c>systemFunction</c>).
    /// The function lists follow the V21 WinCC Unified object model (topics "SysFct (RT Unified)" under UI and Tags).
    /// </summary>
    public static class HmiUnifiedScriptCheck
    {
        public const string UiSysFctPrefix = "HMIRuntime.UI.SysFct.";

        public const string TagsSysFctPrefix = "HMIRuntime.Tags.SysFct.";

        /// <summary>HMIRuntime.UI.SysFct methods (V21 object model).</summary>
        public static readonly string[] UiSystemFunctions =
        {
            "ActivateCleanScreen", "ChangeScreen", "ChangeScreenAsync", "ChangeScreenAsyncByNumber", "ChangeScreenByNumber",
            "ChangeScreenNext", "ChangeScreenNextAsync", "ChangeScreenPrevious", "ChangeScreenPreviousAsync",
            "ClearScreenHistory", "ClosePopup", "GetPropertyValue", "LogOff", "OpenScreenByNumberInPopup",
            "OpenScreenInPopup", "OpenScreenInPopupAsync", "SetFocusOnElement", "SetLanguage", "SetPropertyValue",
            "ToggleLanguage"
        };

        /// <summary>HMIRuntime.Tags.SysFct methods (V21 object model).</summary>
        public static readonly string[] TagSystemFunctions =
        {
            "ChangeDBName", "CreateGetAndClearTagCommand", "CreateSetTagCommand", "DecreaseTag", "IncreaseTag",
            "InvertBitInTag", "ResetBitInTag", "SetBitInTag", "SetTagValue", "ShiftAndMask", "UpdateTag"
        };

        /// <summary>Names agents use for Unified system functions that V21 does not have, with the real call.</summary>
        private static readonly Dictionary<string, string> MisnamedSystemFunctions =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CloseScreenInPopup"] = UiSysFctPrefix + "ClosePopup(popupWindowPath)",
                ["ClosePopupScreen"] = UiSysFctPrefix + "ClosePopup(popupWindowPath)",
                ["OpenPopup"] = UiSysFctPrefix + "OpenScreenInPopup(...)",
                ["ActivateScreen"] = UiSysFctPrefix + "ChangeScreen(screenName, screenWindowPath)",
                ["SetBit"] = TagsSysFctPrefix + "SetBitInTag(tag, bitNumber)",
                ["ResetBit"] = TagsSysFctPrefix + "ResetBitInTag(tag, bitNumber)",
                ["InvertBit"] = TagsSysFctPrefix + "InvertBitInTag(tag, bitNumber)"
            };

        // Dotted qualifier (may be empty) directly before a known name followed by "(".
        private static readonly Regex CallPattern = new Regex(
            @"(?<![\w$.])(?<qualifier>(?:[A-Za-z_$][\w$]*\s*\.\s*)*)(?<name>[A-Za-z_$][\w$]*)\s*\(",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// Warnings for calls of known system functions without <c>UI.SysFct.</c> / <c>Tags.SysFct.</c>, with the wrong
        /// object, or under a name V21 does not have. Comment lines and function declarations are skipped.
        /// </summary>
        public static List<string> FindSystemFunctionCallWarnings(string script)
        {
            var warnings = new List<string>();
            if (string.IsNullOrWhiteSpace(script))
            {
                return warnings;
            }

            var lines = script.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = MaskCommentAndStrings(lines[i].TrimEnd('\r'));
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                foreach (Match match in CallPattern.Matches(line))
                {
                    var warning = DescribeCall(
                        match.Groups["name"].Value,
                        Regex.Replace(match.Groups["qualifier"].Value, @"\s+", string.Empty),
                        line.Substring(0, match.Index));
                    if (warning != null)
                    {
                        warnings.Add("Line " + (i + 1) + ": " + warning);
                    }
                }
            }

            return warnings.Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Script for one system function call, e.g. ChangeScreen with ["Screen_2", "~"] →
        /// <c>HMIRuntime.UI.SysFct.ChangeScreen("Screen_2", "~");</c>. Arguments are a JSON array (strings, numbers,
        /// booleans), written as JavaScript literals in the given order.
        /// </summary>
        public static string BuildSystemFunctionScript(string systemFunction, string argumentsJson)
        {
            var name = (systemFunction ?? string.Empty).Trim();
            var prefix = ResolvePrefix(name, out var canonical);
            if (prefix == null)
            {
                throw new ArgumentException(
                    "Unknown systemFunction '" + name + "'."
                    + (MisnamedSystemFunctions.TryGetValue(name, out var real) ? " Use " + real + "." : string.Empty)
                    + " UI functions: " + string.Join(", ", UiSystemFunctions)
                    + ". Tag functions: " + string.Join(", ", TagSystemFunctions) + ".");
            }

            var arguments = new List<string>();
            if (!string.IsNullOrWhiteSpace(argumentsJson))
            {
                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(argumentsJson);
                }
                catch (JsonException ex)
                {
                    throw new ArgumentException(
                        "args.systemFunctionArgs must be a JSON array, e.g. [\"Screen_2\", \"~\"]: " + ex.Message);
                }

                using (document)
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Array)
                    {
                        throw new ArgumentException(
                            "args.systemFunctionArgs must be a JSON array, e.g. [\"Screen_2\", \"~\"].");
                    }

                    foreach (var element in document.RootElement.EnumerateArray())
                    {
                        switch (element.ValueKind)
                        {
                            case JsonValueKind.String:
                            case JsonValueKind.Number:
                            case JsonValueKind.True:
                            case JsonValueKind.False:
                                arguments.Add(element.GetRawText());
                                break;
                            default:
                                throw new ArgumentException(
                                    "args.systemFunctionArgs takes strings, numbers and booleans only (got "
                                    + element.ValueKind + ").");
                        }
                    }
                }
            }

            return new StringBuilder(prefix).Append(canonical).Append('(')
                .Append(string.Join(", ", arguments)).Append(");").ToString();
        }

        private static string DescribeCall(string name, string qualifier, string textBefore)
        {
            if (Regex.IsMatch(textBefore, @"\bfunction\s*$"))
            {
                return null;
            }

            // Short names such as SetBit may be the project's own functions; flag them only behind SysFct.
            if (MisnamedSystemFunctions.TryGetValue(name, out var real)
                && (qualifier.EndsWith("SysFct.", StringComparison.Ordinal) || name.EndsWith("ScreenInPopup", StringComparison.Ordinal)
                    || name.EndsWith("PopupScreen", StringComparison.Ordinal)))
            {
                return name + " is not a WinCC Unified system function; use " + real + ".";
            }

            var prefix = ResolvePrefix(name, out var canonical);
            if (prefix == null || !string.Equals(canonical, name, StringComparison.Ordinal))
            {
                return null;
            }

            // [HMIRuntime.]UI.SysFct. and [HMIRuntime.]Tags.SysFct. are both valid (UI and Tags are aliases).
            var expected = prefix.Substring("HMIRuntime.".Length);
            if (qualifier.EndsWith(expected, StringComparison.Ordinal))
            {
                return null;
            }

            if (qualifier.Length == 0)
            {
                return name + "(...) is called without " + prefix + "; the compiler accepts it, but runtime does not "
                    + "find the function. Write " + prefix + name + "(...).";
            }

            if (qualifier.EndsWith("SysFct.", StringComparison.Ordinal))
            {
                return qualifier + name + "(...) uses the wrong object; " + name + " belongs to " + prefix
                    + " (write " + prefix + name + "(...)).";
            }

            // Another object's method of the same name (e.g. a faceplate interface), not a system function call.
            return null;
        }

        private static string ResolvePrefix(string name, out string canonical)
        {
            canonical = UiSystemFunctions.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
            if (canonical != null)
            {
                return UiSysFctPrefix;
            }

            canonical = TagSystemFunctions.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
            return canonical != null ? TagsSysFctPrefix : null;
        }

        /// <summary>
        /// Removes a trailing // comment and blanks the content of string literals, so neither is read as a call.
        /// </summary>
        private static string MaskCommentAndStrings(string line)
        {
            var masked = new StringBuilder(line.Length);
            char quote = '\0';
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quote != '\0')
                {
                    if (c == '\\' && i + 1 < line.Length)
                    {
                        masked.Append("  ");
                        i++;
                    }
                    else if (c == quote)
                    {
                        quote = '\0';
                        masked.Append(c);
                    }
                    else
                    {
                        masked.Append(' ');
                    }

                    continue;
                }

                if (c == '"' || c == '\'' || c == '`')
                {
                    quote = c;
                }
                else if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
                {
                    break;
                }

                masked.Append(c);
            }

            return masked.ToString();
        }
    }
}
